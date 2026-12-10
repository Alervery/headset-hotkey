using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private InputDiagnostics diagnostics;
    private readonly ConcurrentQueue<string> pendingLog = new ConcurrentQueue<string>();
    private readonly Timer logTimer = new Timer();
    private readonly Timer diagnosticTimer = new Timer();
    private readonly Button diagnosticButton = new Button();
    private readonly string logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeadsetHotkey", "logs");
    private string logPath;
    private bool fileLogFailed, diagnosing, pollBusy, audioReadFailed;
    private int mediaEvents, startMedia, startReports, startCommands, startDeviceChanges, audioChanges, session;
    private Dictionary<string, string> audioSnapshot;
    private readonly Stopwatch diagnosticClock = new Stopwatch();
    private void InitializeDiagnostics(TableLayoutPanel panel)
    {
        diagnostics = new InputDiagnostics(WriteLog);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        diagnosticButton.Text = "开始 30 秒诊断"; diagnosticButton.AutoSize = true;
        diagnosticButton.Click += delegate { if (diagnosing) EndDiagnostics(); else StartDiagnostics(); };
        actions.Controls.Add(diagnosticButton);
        var folder = new Button { Text = "打开日志目录", AutoSize = true };
        folder.Click += delegate { try { FlushLog(); Directory.CreateDirectory(logDirectory); Process.Start("explorer.exe", logDirectory); } catch (Exception e) { status.Text = "无法打开日志目录：" + e.Message; } };
        if (previewing) folder.Enabled = false;
        actions.Controls.Add(folder);
        var note = new Label { Text = "不录音；媒体命令需此窗口在前台", AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        actions.Controls.Add(note); panel.Controls.Add(actions, 0, 6); panel.SetColumnSpan(actions, 2);
        logPath = Path.Combine(logDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log");
        logTimer.Interval = 100; logTimer.Tick += delegate { FlushLog(); };
        diagnosticTimer.Interval = 500; diagnosticTimer.Tick += async delegate { await PollDiagnostics(); };
        if (!selfTesting) { logTimer.Start(); WriteLog("[日志] " + logPath); }
    }
    private void QueueLog(string text)
    {
        // Logging never performs disk I/O inside the low-level keyboard hook.
        if (pendingLog.Count < 2000) pendingLog.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text);
    }
    private void FlushLog()
    {
        var buffer = new StringBuilder(); string entry; int count = 0;
        while (count++ < 500 && pendingLog.TryDequeue(out entry)) buffer.AppendLine(entry);
        if (buffer.Length == 0) return;
        if (log.TextLength > 60000) log.Clear();
        log.AppendText(buffer.ToString());
        if (fileLogFailed) return;
        try
        {
            Directory.CreateDirectory(logDirectory);
            if (File.Exists(logPath) && new FileInfo(logPath).Length > 2097152) logPath = Path.Combine(logDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log");
            File.AppendAllText(logPath, buffer.ToString(), Encoding.UTF8);
        }
        catch (Exception e) { fileLogFailed = true; log.AppendText("本地日志保存失败，窗口仍可诊断：" + e.Message + Environment.NewLine); }
    }
    private void StartDiagnostics()
    {
        enabled.Checked = false; ReleaseOutput(); CancelLearn();
        diagnosing = true; session++; audioSnapshot = null; audioChanges = 0; audioReadFailed = false;
        startMedia = mediaEvents; startReports = diagnostics.Reports; startCommands = diagnostics.Commands; startDeviceChanges = diagnostics.DeviceChanges;
        diagnosticClock.Restart(); diagnosticButton.Text = "结束诊断";
        status.Text = "诊断中：保持窗口在前台。先短按 3 次，再长按 3 秒后松开。";
        WriteLog("[诊断开始] 映射已关闭。短按 3 次，再长按 3 秒。WM_APPCOMMAND 仅接收发送给本窗口的命令，不是全局监听。");
        WriteLog("[范围] 监听键盘媒体键、媒体/通话 HID 全页与设备变化；每 500 ms 抽查麦克风端点状态、静音和音量。不会录音；可能漏掉极短音频状态变化。");
        diagnostics.Inventory(); diagnosticTimer.Start();
    }
    private async Task PollDiagnostics()
    {
        if (!diagnosing || pollBusy) return;
        if (diagnosticClock.Elapsed.TotalSeconds >= 30) { EndDiagnostics(); return; }
        int current = session; pollBusy = true;
        try
        {
            var snapshot = await Task.Run(() => AudioDiagnostics.Snapshot());
            if (!diagnosing || current != session || IsDisposed) return;
            foreach (string key in snapshot.Keys) if (key.StartsWith("error")) audioReadFailed = true;
            if (audioSnapshot == null)
            {
                foreach (string details in snapshot.Values) WriteLog("[麦克风基线] " + details);
                if (snapshot.Count == 0) WriteLog("[麦克风基线] 未发现录音端点");
            }
            else
            {
                foreach (var item in snapshot)
                {
                    string previous;
                    if (!audioSnapshot.TryGetValue(item.Key, out previous) || previous != item.Value) { audioChanges++; WriteLog("[麦克风状态变化] " + item.Value + "（仅相关性，不等同于按钮）"); }
                }
                foreach (var item in audioSnapshot) if (!snapshot.ContainsKey(item.Key)) { audioChanges++; WriteLog("[麦克风端点消失] " + item.Value); }
            }
            audioSnapshot = snapshot;
        }
        catch (Exception e) { audioReadFailed = true; if (!IsDisposed) WriteLog("[音频诊断错误] " + e.GetType().Name); }
        finally { pollBusy = false; }
    }
    private void EndDiagnostics()
    {
        if (!diagnosing) return;
        diagnosing = false; session++; diagnosticTimer.Stop(); diagnosticClock.Stop(); diagnosticButton.Text = "开始 30 秒诊断";
        int keys = mediaEvents - startMedia, reports = diagnostics.Reports - startReports, commands = diagnostics.Commands - startCommands;
        WriteLog(string.Format("[诊断结束] 用时 {0:F1}s，媒体键边沿={1}，HID 报告={2}，窗口媒体命令={3}，HID 接入变化={4}，音频状态变化={5}", diagnosticClock.Elapsed.TotalSeconds, keys, reports, commands, diagnostics.DeviceChanges - startDeviceChanges, audioChanges));
        status.Text = keys + reports + commands == 0 ? "本次未观测到控制事件；音频变化不代表按钮。尚不能据此断言硬件不支持。" : "已观测到控制事件，请结合按按钮时间与设备标识核对来源。";
        WriteLog("[结论] " + status.Text);
        if (audioReadFailed) { status.Text += " 音频读取曾失败，音频检查不完整。"; WriteLog("[限制] 音频读取曾失败，不能把音频变化为 0 当作已完成的阴性检查。"); }
        if (audioSnapshot == null) WriteLog("[限制] 本次未取得音频基线，请让诊断至少运行数秒。");
        FlushLog();
    }
}
