[English](README.md) | [简体中文](README.zh-CN.md)

<div align="center">

<img src="./docs/images/app-icon.svg" width="100" alt="Headset Hotkey icon" />

# Headset Buttons → Voice Hotkeys

</div>

[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)
[![Windows x64](https://img.shields.io/badge/Windows-x64-blue)](https://github.com/Alervery/headset-hotkey/releases/latest)

Map **headset media-button events that Windows actually receives** to a voice application's hotkeys. Supports hold-to-talk, a single pulse, and toggled holding. Built with C# WinForms and native Windows APIs. It does not record or upload audio, or connect to an author service.

**It cannot make a 3.5 mm inline button work when the hardware sends no Windows button event. A complete real-headset-to-voice-application workflow has not yet been verified.** Read the device limits below before downloading.

![Application window](docs/images/overview.png)

This screenshot is the isolated `--preview` UI from this source. It reads no personal settings or devices and sends no hotkeys. It is not evidence that a headset was detected.

## Download, configure, and use

Targets Windows 10/11 x64 with .NET Framework 4.x. This is a desktop program, not a mobile app or headset firmware.

1. Download `headset-hotkey-v1.0.0-windows-x64.zip` from [Releases](https://github.com/Alervery/headset-hotkey/releases/latest), extract it, and open `HeadsetHotkey.exe`. Compare PowerShell `Get-FileHash` output with `SHA256SUMS`.
2. Configure a hotkey in your voice application first, such as F9. This tool includes no speech-recognition service.
3. Click **Detect headset button** (`识别耳机按钮`), then press and release the button. If captured, its source key appears in the UI. Typing on a normal keyboard does not verify a headset.
4. Click **Record target hotkey** (`录入目标热键`) and enter the voice application's shortcut. Key combinations and modifier-only combinations are supported. Select the application's trigger mode, then check **Enable mapping** (`启用映射`). **Mapping starts disabled on every launch.**
5. Check press, release, and stop behavior yourself. If something goes wrong, click **Release now / Stop** (`立即释放 / 停止`). Closing the window exits completely.

Choose **Single pulse** (`单击触发`) if the voice application uses the same hotkey to start and stop. Choose the default hold mode if it expects hold-to-talk. These modes are not interchangeable. The current application labels are Chinese; the labels above help identify each control.

### If the button is not detected

Keep the tool in the foreground. Click **Start 30-second diagnostics** (`开始 30 秒诊断`), press the button three times, then hold it for about three seconds and release it. Mapping is disabled during diagnostics. The tool observes keyboard media keys, HID media/call reports, `WM_APPCOMMAND` sent to the current window, device changes, and microphone endpoint state/mute/volume changes.

Audio-state changes show correlation, not a button event. Sampling every 500 ms can miss brief changes. `WM_APPCOMMAND` is not a global listener. A HID diagnostic event does not mean every HID report can become a global hotkey; actual mapping depends on a capturable keyboard source.

Sound hardware often handles 3.5 mm inline controls without reporting an event to Windows. Software, simulated regression, and device enumeration cannot create missing hardware support. Check the sound-card vendor's documentation, or try a legitimate USB/Bluetooth device that reports media keys. No arbitrary headset model is guaranteed to work.

## Local data, upgrades, and removal

Settings and logs are in `%LOCALAPPDATA%/HeadsetHotkey/`. Logs can contain device IDs, endpoint names, control events, and local paths. **Do not upload them directly to a public location.** The program records neither audio nor ordinary typing. Inspect and redact any necessary excerpts before sharing.

To upgrade, exit the old version and replace the EXE while retaining local settings. To remove it, close the window and delete the extracted directory. Delete the settings/log directory yourself if you also want to remove local data. There is no service, driver, startup task, account, or cloud sync.

Windows may block input from a lower-privilege process when the target runs as administrator. This tool does not bypass that restriction. Run both with matching privileges if needed.

## Build and verify from source

Run in Windows PowerShell. The 64-bit .NET Framework C# compiler is required:

```powershell
.\build.ps1
.\verify.ps1
```

`build.ps1` produces `HeadsetHotkey.exe`. `verify.ps1` runs simulated state regression and native audio enumeration on the current computer. Result files stay local and are not shipped. `HeadsetHotkey.exe --preview` shows the UI without devices or output.

These build and verification steps passed for this release, but **real headset → Windows key event → voice application** has not been verified. See the [verification record](docs/VERIFICATION.md).

## Origin, features, and changes

Alervery developed this Windows utility with AI assistance. There is no renamed third-party application upstream. WinForms, Win32, HID, and Core Audio are platform interfaces used by this project, not original platform implementations.

| Local development baseline | Public v1.0.0 |
| --- | --- |
| Media-key listening, key combinations, hold/pulse/toggle modes, stop/release | Preserves state handling, repeat suppression, and injected-input loop protection |
| Local device diagnostics | Retained with explicit hardware limits; simulation is not presented as a device test |
| Personal device wording and development output | Generic wording, separate source history, version metadata, isolated preview |

Code: [hotkey state and window](HeadsetHotkey.cs), [Windows diagnostics](Diagnostics.cs), and [diagnostic sessions](DiagnosticsSession.cs). See [CHANGELOG](CHANGELOG.md) for changes.

## License and references

Source uses [MIT](LICENSE). No voice software, drivers, or headset-vendor materials are included. This is not an official Microsoft, headset-vendor, or voice-software product.
