using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class MainForm : Form
{
    private static bool selfTesting;
    private static bool previewing;
    private static readonly List<string> testEvents = new List<string>();
    private readonly Label status = new Label();
    private readonly TextBox log = new TextBox();
    private readonly Button sourceButton = new Button();
    private readonly Button targetButton = new Button();
    private readonly CheckBox enabled = new CheckBox();
    private readonly ComboBox mode = new ComboBox();
    private readonly Timer learnTimer = new Timer();
    private readonly HashSet<int> captured = new HashSet<int>();
    private readonly List<int> captureOrder = new List<int>();
    private readonly List<int> ownedKeys = new List<int>();
    private int[] target = new int[] { 0x78 };
    private int source = 0xB3;
    private bool learningSource, learningTarget, sourceDown, outputDown;
    private IntPtr hook;
    private readonly HookProc callback;
    private readonly string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeadsetHotkey", "settings.txt");

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test") { SelfTest(); return; }
        if (args.Length == 1 && args[0] == "--preview") { selfTesting = true; previewing = true; }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var mutex = new System.Threading.Mutex(false, previewing ? "Local\\HeadsetHotkey.PublicPreview" : "Local\\HeadsetHotkey.SingleInstance"))
        {
            if (!mutex.WaitOne(0, false)) { MessageBox.Show("工具已经运行，请查看任务栏。"); return; }
            try { Application.Run(new MainForm()); } finally { mutex.ReleaseMutex(); }
        }
    }

    public MainForm()
    {
        Text = "耳机按钮 → 语音热键 v1.0.0";
        ClientSize = new Size(820, 570);
        MinimumSize = new Size(780, 560);
        Font = new Font("Microsoft YaHei UI", 10);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2, RowCount = 9 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        Controls.Add(panel);
        var intro = new Label { Text = "先点「识别耳机按钮」，按下并松开耳机按钮。\n只有 Windows 能识别的按钮才能映射；3.5 mm 接口可能不支持。", AutoSize = true, Margin = new Padding(0, 0, 0, 14) };
        panel.Controls.Add(intro, 0, 0); panel.SetColumnSpan(intro, 2);
        sourceButton.AutoSize = true;
        targetButton.AutoSize = true;
        panel.Controls.Add(sourceButton, 0, 1); panel.Controls.Add(targetButton, 1, 1);
        sourceButton.Click += delegate { BeginLearn(true); };
        targetButton.Click += delegate { BeginLearn(false); };
        mode.DropDownStyle = ComboBoxStyle.DropDownList; mode.Dock = DockStyle.Fill;
        mode.Items.AddRange(new object[] { "按住说话：按下热键，松开释放（默认）", "单击切换：第一次按住热键，再按释放", "单击触发：每次点击发送一次完整热键" });
        mode.SelectedIndex = 0;
        panel.Controls.Add(mode, 0, 2); panel.SetColumnSpan(mode, 2);
        var hint = new Label { Text = "支持组合键（也支持 Ctrl + Win 等仅修饰键组合）。\n若语音软件本身用同一热键开始和结束，请选「单击触发」。", AutoSize = true };
        panel.Controls.Add(hint, 0, 3); panel.SetColumnSpan(hint, 2);
        enabled.Text = "启用映射"; enabled.AutoSize = true;
        panel.Controls.Add(enabled, 0, 4);
        var stop = new Button { Text = "立即释放 / 停止", AutoSize = true };
        panel.Controls.Add(stop, 1, 4);
        stop.Click += delegate { enabled.Checked = false; ReleaseOutput(); };
        status.AutoSize = true; status.MaximumSize = new Size(740, 0); status.Text = "等待识别。默认目标热键 F9，可录入组合键。";
        panel.Controls.Add(status, 0, 5); panel.SetColumnSpan(status, 2);
        log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.Dock = DockStyle.Fill;
        InitializeDiagnostics(panel);
        panel.Controls.Add(log, 0, 7); panel.SetColumnSpan(log, 2);
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        for (int i = 1; i < 7; i++) panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var privacy = new Label { Text = "本地日志含设备标识和控制事件，不含录音及普通打字。关闭窗口退出。", AutoSize = true };
        panel.Controls.Add(privacy, 0, 8); panel.SetColumnSpan(privacy, 2);
        if (!selfTesting) LoadSettings(); UpdateButtons();
        enabled.CheckedChanged += delegate { ReleaseOutput(); sourceDown = false; status.Text = enabled.Checked ? "映射已启用。请先在语音软件设置相同热键。" : "映射已停止。"; };
        mode.SelectedIndexChanged += delegate { enabled.Checked = false; ReleaseOutput(); SaveSettings(); };
        learnTimer.Interval = 12000;
        learnTimer.Tick += delegate { bool wasSource = learningSource; CancelLearn(); status.Text = wasSource ? "未收到可映射的键盘事件。请运行 30 秒增强诊断。" : "热键录入超时，请重新录入。"; WriteLog(status.Text); };
        callback = OnKeyboard;
        if (selfTesting) {
            if (previewing) {
                Text += " · 界面预览";
                status.Text = "界面预览：不读取个人设置、不识别设备、不发送热键。";
                sourceButton.Enabled = targetButton.Enabled = enabled.Enabled = mode.Enabled = diagnosticButton.Enabled = false;
            }
            return;
        }
        using (var p = System.Diagnostics.Process.GetCurrentProcess())
        using (var module = p.MainModule)
            hook = SetWindowsHookEx(13, callback, GetModuleHandle(module.ModuleName), 0);
        if (hook == IntPtr.Zero) { enabled.Enabled = false; sourceButton.Enabled = false; targetButton.Enabled = false; WriteLog("安装按键监听失败：" + Marshal.GetLastWin32Error()); }
        Shown += delegate { diagnostics.Register(Handle); WriteLog("[就绪] 请点「开始 30 秒诊断」，保持此窗口在前台，短按 3 次、长按 3 秒后松开。"); };
        FormClosing += delegate { CancelLearn(); ReleaseOutput(); EndDiagnostics(); FlushLog(); logTimer.Stop(); logTimer.Dispose(); diagnosticTimer.Stop(); diagnosticTimer.Dispose(); learnTimer.Dispose(); if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook); };
    }

    private void BeginLearn(bool isSource)
    {
        enabled.Checked = false; ReleaseOutput(); CancelLearn();
        captured.Clear(); captureOrder.Clear();
        learningSource = isSource; learningTarget = !isSource;
        status.Text = isSource ? "12 秒内按下并松开耳机按钮；Esc 取消。" : "12 秒内按下整组目标热键，然后全部松开；Esc 取消。";
        learnTimer.Start();
    }
    private void CancelLearn() { learningSource = learningTarget = false; learnTimer.Stop(); }
    private void UpdateButtons()
    {
        sourceButton.Text = "识别耳机按钮（" + KeyName(source) + "）";
        targetButton.Text = "录入目标热键（" + string.Join(" + ", Array.ConvertAll(target, KeyName)) + "）";
    }
    private static bool IsModifier(int key) { return key == 0xA0 || key == 0xA1 || key == 0xA2 || key == 0xA3 || key == 0xA4 || key == 0xA5 || key == 0x5B || key == 0x5C; }
    private static string KeyName(int key) { return ((Keys)key).ToString(); }
    private IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0) return CallNextHookEx(hook, code, wParam, lParam);
        var data = (KeyboardData)Marshal.PtrToStructure(lParam, typeof(KeyboardData));
        if ((data.flags & 0x10) != 0) return CallNextHookEx(hook, code, wParam, lParam);
        int key = (int)data.vkCode, message = wParam.ToInt32();
        bool down = message == 0x100 || message == 0x104;
        bool up = message == 0x101 || message == 0x105;
        if (!down && !up) return CallNextHookEx(hook, code, wParam, lParam);
        if (learningSource || learningTarget)
        {
            if (key == 0x1B) { CancelLearn(); status.Text = "已取消录入。"; return new IntPtr(1); }
            if (learningSource)
            {
                if (down && !IsModifier(key)) { source = key; CancelLearn(); UpdateButtons(); SaveSettings(); WriteLog("识别到按键 " + KeyName(key) + "。请启用映射，再确认按下和松开都能收到。"); }
            }
            else
            {
                if (down) { captured.Add(key); if (!captureOrder.Contains(key)) captureOrder.Add(key); }
                if (up) captured.Remove(key);
                if (up && captured.Count == 0 && captureOrder.Count > 0)
                {
                    var keys = new List<int>(); foreach (int k in captureOrder) if (IsModifier(k)) keys.Add(k);
                    foreach (int k in captureOrder) if (!IsModifier(k)) keys.Add(k);
                    if (keys.Count > 8) { WriteLog("热键最多支持 8 个键，请重新录入。"); CancelLearn(); }
                    else { target = keys.ToArray(); CancelLearn(); UpdateButtons(); SaveSettings(); status.Text = "目标热键已保存。"; WriteLog(status.Text); }
                }
            }
            return new IntPtr(1);
        }
        if (key >= 0xAD && key <= 0xB7) { mediaEvents++; WriteLog("[媒体按键] " + KeyName(key) + (down ? " 按下" : " 松开")); }
        if (enabled.Checked && key == source)
        {
            if (down && !sourceDown)
            {
                sourceDown = true;
                if (mode.SelectedIndex == 0) PressOutput();
                else if (mode.SelectedIndex == 1) { if (outputDown) ReleaseOutput(); else PressOutput(); }
                else { PressOutput(); ReleaseOutput(); }
            }
            if (up) { sourceDown = false; if (mode.SelectedIndex == 0) ReleaseOutput(); }
            return new IntPtr(1);
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }
    private void PressOutput()
    {
        if (outputDown) return;
        ownedKeys.Clear();
        foreach (int k in target)
        {
            // Do not release physical modifiers already held by the user.
            if (!selfTesting && (GetAsyncKeyState(k) & 0x8000) != 0) continue;
            if (!SendKey(k, false)) { WriteLog("发送热键失败。目标程序若以管理员运行，本工具也需同等权限。"); ReleaseOutput(); return; }
            ownedKeys.Add(k);
        }
        outputDown = true; status.Text = "热键已按下";
    }
    private void ReleaseOutput()
    {
        for (int i = ownedKeys.Count - 1; i >= 0; i--)
            if (!SendKey(ownedKeys[i], true)) { WriteLog("释放按键失败，请手动按下并松开 " + KeyName(ownedKeys[i])); }
        ownedKeys.Clear(); outputDown = false;
        status.Text = "热键已释放";
    }
    private static bool SendKey(int key, bool up)
    {
        if (selfTesting) { testEvents.Add(key.ToString() + (up ? ":up" : ":down")); return true; }
        var input = new INPUT { type = 1, union = new InputUnion { keyboard = new KEYBDINPUT { vk = (ushort)key, flags = (up ? 2u : 0u) | (IsExtended(key) ? 1u : 0u) } } };
        return SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT))) == 1;
    }
    private static bool IsExtended(int k) { return k == 0xA3 || k == 0xA5 || k == 0x5B || k == 0x5C || (k >= 0x21 && k <= 0x2E) || k == 0x6F || (k >= 0xAD && k <= 0xB7); }
    private void WriteLog(string text)
    {
        if (!selfTesting) QueueLog(text);
    }
    private void SaveSettings()
    {
        if (selfTesting) {
            if (previewing) {
                Text += " · 界面预览";
                status.Text = "界面预览：不读取个人设置、不识别设备、不发送热键。";
                sourceButton.Enabled = targetButton.Enabled = enabled.Enabled = mode.Enabled = diagnosticButton.Enabled = false;
            }
            return;
        }
        try { Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)); File.WriteAllLines(settingsPath, new string[] { source.ToString(), string.Join(",", Array.ConvertAll(target, k => k.ToString())), mode.SelectedIndex.ToString() }); }
        catch (Exception e) { WriteLog("保存设置失败：" + e.Message); }
    }
    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(settingsPath)) return;
            string[] lines = File.ReadAllLines(settingsPath);
            int s = int.Parse(lines[0]); int[] t = Array.ConvertAll(lines[1].Split(','), int.Parse); int m = int.Parse(lines[2]);
            if (s < 1 || s > 254 || t.Length == 0 || t.Length > 8 || Array.Exists(t, k => k < 1 || k > 254) || m < 0 || m > 2) throw new FormatException();
            source = s; target = t; mode.SelectedIndex = m;
        } catch { WriteLog("设置无效，使用默认值。"); }
    }
    protected override void WndProc(ref Message m)
    {
        try
        {
            if (diagnostics != null && m.Msg == 0xFF) diagnostics.ReadReport(m.LParam);
            if (diagnostics != null && m.Msg == 0xFE) diagnostics.DeviceChanged(m.WParam, m.LParam);
            if (diagnostics != null && m.Msg == 0x319) diagnostics.AppCommand(m.LParam);
            if (diagnostics != null && m.Msg == 0x219) WriteLog("[系统设备变化] 类型=0x" + m.WParam.ToInt64().ToString("X") + "（不能单独证明耳机按钮已识别）");
        }
        catch (Exception e) { WriteLog("[诊断错误] " + e.GetType().Name + " 0x" + e.HResult.ToString("X8")); }
        base.WndProc(ref m);
    }
    private static void SelfTest()
    {
        selfTesting = true;
        if (Marshal.SizeOf(typeof(INPUT)) != (IntPtr.Size == 8 ? 40 : 28)) throw new Exception("INPUT layout mismatch");
        if (Marshal.SizeOf(typeof(RAWINPUTDEVICE)) != (IntPtr.Size == 8 ? 16 : 12)) throw new Exception("RAWINPUTDEVICE layout mismatch");
        if (!IsModifier(0xA2) || IsModifier(0x78) || !IsExtended(0xA3)) throw new Exception("Key classification failed");
        if (!InputDiagnostics.ValidReports(8, 2, 16) || InputDiagnostics.ValidReports(uint.MaxValue, 2, 16) || InputDiagnostics.ValidReports(0, 1, 16)) throw new Exception("HID bounds failed");
        if (!InputDiagnostics.DecodeCommand(new IntPtr(0x800E0000)).Contains("id=14")) throw new Exception("App command extraction failed");
        if (!InputDiagnostics.UsageName(11, 0x2F).Contains("通话静音")) throw new Exception("Telephony usage failed");
        using (var form = new MainForm())
        {
            form.BeginLearn(false);
            form.TestKey(0xA2, true); form.TestKey(0xA0, true); form.TestKey(0x78, true);
            form.TestKey(0x78, false); form.TestKey(0xA0, false); form.TestKey(0xA2, false);
            if (form.learningTarget || string.Join(",", form.target) != "162,160,120") throw new Exception("Combination capture failed");
            form.enabled.Checked = true;
            form.TestKey(0xB3, true); form.TestKey(0xB3, true); form.TestKey(0xB3, false);
            CheckEvents("162:down,160:down,120:down,120:up,160:up,162:up", "hold and repeat suppression");
            form.mode.SelectedIndex = 1; form.enabled.Checked = true;
            form.TestKey(0xB3, true); form.TestKey(0xB3, false);
            if (!form.outputDown) throw new Exception("Toggle did not remain pressed");
            form.TestKey(0xB3, true); form.TestKey(0xB3, false);
            CheckEvents("162:down,160:down,120:down,120:up,160:up,162:up", "toggle");
            form.mode.SelectedIndex = 2; form.enabled.Checked = true;
            form.TestKey(0xB3, true); form.TestKey(0xB3, false);
            CheckEvents("162:down,160:down,120:down,120:up,160:up,162:up", "pulse");
            form.mode.SelectedIndex = 0; form.enabled.Checked = true;
            form.TestKey(0xB3, true); form.enabled.Checked = false;
            CheckEvents("162:down,160:down,120:down,120:up,160:up,162:up", "stop release");
            form.TestKey(0xB3, true); form.TestKey(0xB3, false);
            CheckEvents("", "disabled mapping");
            form.enabled.Checked = true;
            form.TestKey(0xB3, true, 0x10); form.TestKey(0xB3, false, 0x10);
            CheckEvents("", "injected input ignored");
            form.BeginLearn(true); form.TestKey(0xB0, true); form.TestKey(0xB0, false);
            if (form.source != 0xB0 || form.learningSource) throw new Exception("Source capture failed");
            form.BeginLearn(false); form.TestKey(0xA2, true); form.TestKey(0x5B, true); form.TestKey(0x5B, false); form.TestKey(0xA2, false);
            if (string.Join(",", form.target) != "162,91") throw new Exception("Modifier-only combination failed");
        }
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "self-test-result.txt"), "PASS: native structure sizes; modifier classification; combination capture including modifier-only; hold/release; repeat suppression; toggle; pulse; stop release; disabled mapping; injection loop prevention; source capture; HID length/overflow validation; app command decoding; telephony usages. Simulated input/output only. Hardware, native key delivery and voice app not tested.");
    }
    private void TestKey(int key, bool down, uint flags = 0)
    {
        IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(KeyboardData)));
        try { Marshal.StructureToPtr(new KeyboardData { vkCode = (uint)key, flags = flags }, ptr, false); OnKeyboard(0, new IntPtr(down ? 0x100 : 0x101), ptr); }
        finally { Marshal.FreeHGlobal(ptr); }
    }
    private static void CheckEvents(string expected, string scenario)
    {
        string actual = string.Join(",", testEvents);
        testEvents.Clear();
        if (actual != expected) throw new Exception(scenario + ": " + actual);
    }
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardData { public uint vkCode, scanCode, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort usagePage, usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion union; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT keyboard; [FieldOffset(0)] public MOUSEINPUT mouse; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public UIntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint header);
}
