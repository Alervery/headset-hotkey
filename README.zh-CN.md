[English](README.md) | [简体中文](README.zh-CN.md)

<div align="center">

<img src="./docs/images/app-icon.svg" width="100" alt="耳机按钮 → 语音热键项目图标" />

# 耳机按钮 → 语音热键

</div>

[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)
[![Windows x64](https://img.shields.io/badge/Windows-x64-blue)](https://github.com/Alervery/headset-hotkey/releases/latest)

把 **Windows 能收到的耳机媒体按键** 映射成语音软件的快捷键，支持按住说话、单击触发、切换按住。C# WinForms + Windows 原生 API，不录音，不上传音频，不连接作者服务。

**它不能让没有 Windows 按键事件的 3.5 mm 线控凭空生效。当前尚未证明实物耳机按键到某个语音软件的完整联动。** 下载前请先看下面的设备限制。

![耳机工具界面](docs/images/overview.png)

截图是本次源码的隔离 `--preview` 界面，不读取个人设置、设备或发送热键；不作为耳机识别成功的证据。

## 下载、配置与使用

目标为 Windows 10/11 x64，需系统 .NET Framework 4.x。程序不是手机应用或耳机固件。

1. 从 [Releases](https://github.com/Alervery/headset-hotkey/releases/latest) 下载 `headset-hotkey-v1.0.0-windows-x64.zip`，解压后打开 `HeadsetHotkey.exe`。可用 PowerShell 的 `Get-FileHash` 对照 `SHA256SUMS`。
2. 在语音软件中先配置一个快捷键，例如 F9。此工具不自带语音识别服务。
3. 点「识别耳机按钮」，按下并松开按钮。若能捕获，界面会显示来源按键。不要用普通键盘打字来假装验证耳机。
4. 点「录入目标热键」，录入语音软件的快捷键，支持组合键和仅修饰键组合。选择符合该软件的触发模式，再勾选「启用映射」。**每次启动默认不启用映射。**
5. 自己确认按下、松开和停止均符合预期。异常时点「立即释放 / 停止」；关闭窗口完全退出。

如果语音软件使用同一个快捷键开始/结束，选「单击触发」。如果它使用按住说话，选默认的按住模式。两种模式不能互相替代。

### 没识别到按钮怎么办

保持工具窗口在前台，点「开始 30 秒诊断」，按三次按钮，再长按约三秒并松开。诊断期间映射关闭。它观察键盘媒体键、HID 媒体/通话报告、发给当前窗口的 `WM_APPCOMMAND`、设备变化，以及麦克风端点的状态/静音/音量变化。

音频状态变化只说明相关性，不等于按钮事件；500 ms 抽样也可能漏掉很短的变化。`WM_APPCOMMAND` 不是全局监听。HID 诊断发现事件也不代表所有 HID 都能映射成全局热键，实际映射以能捕获的键盘来源为准。

3.5 mm 耳机线控常由声卡/硬件处理，不一定向 Windows 上报事件。程序、模拟回归和设备枚举均不能补造硬件支持。可检查声卡厂家说明，或尝试确实上报媒体键的正规 USB/蓝牙设备；本项目不保证任意型号可用。

## 本地数据、升级与卸载

配置和日志位于 `%LOCALAPPDATA%/HeadsetHotkey/`。日志含设备标识、端点名称、控制事件和本机路径，**不要直接公开上传**。程序不记录音频与普通打字内容。可查看、脱敏后再分享必要片段。

升级时退出旧版，替换 EXE，保留本地配置。卸载时关闭窗口并删除解压目录；需要清除数据时自行删除上述配置/日志目录。无服务、驱动、自启动任务、账号或云同步。

目标程序如果以管理员运行，Windows 可能拦截低权限输入。本工具不绕过该限制；需要时由用户以相同权限运行。

## 从源码构建和验证

在 Windows PowerShell 中执行，需要 .NET Framework 64 位 C# 编译器：

```powershell
.\build.ps1
.\verify.ps1
```

`build.ps1` 生成 `HeadsetHotkey.exe`。`verify.ps1` 执行模拟状态回归与本机原生音频枚举；生成的结果文件只留在本地、不随发行包提供。`HeadsetHotkey.exe --preview` 用于无设备/无输出的界面演示。

本次上述构建和检查通过，但**未验证实物耳机 → Windows 按键 → 语音软件**。详见 [验证记录](docs/VERIFICATION.md)。

## 来源、特色与改动

本工具为 Alervery 在 AI 辅助下开发的 Windows 小工具，没有被改名打包的第三方应用上游。WinForms、Win32、HID、Core Audio 是所用的平台接口，不能视为原创实现。

| 本地开发基线 | 本次公开 v1.0.0 |
| --- | --- |
| 媒体键监听、组合键、按住/脉冲/切换和停止释放 | 保留状态机、重复抑制和注入回环防护 |
| 本地设备诊断 | 保留并清楚说明硬件限制，不宣称模拟等于真机 |
| 私人设备文案与开发产物 | 通用文案、独立源码历史、版本信息、隔离预览 |

实现见 [热键状态与窗口](HeadsetHotkey.cs)、[Windows 诊断](Diagnostics.cs)、[诊断会话](DiagnosticsSession.cs)。版本变化见 [CHANGELOG](CHANGELOG.md)。

## 许可与参考

源码采用 [MIT](LICENSE)。不附带语音软件、驱动或耳机厂商材料，也不代表 Microsoft 或任何耳机/语音软件厂商的官方产品。
