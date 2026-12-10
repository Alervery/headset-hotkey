using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

// Reads control reports and endpoint settings only. Does not open an audio capture stream.
internal sealed class InputDiagnostics
{
    private readonly Action<string> log;
    private readonly Dictionary<IntPtr, string> devices = new Dictionary<IntPtr, string>();
    public int Reports, Commands, DeviceChanges;
    public InputDiagnostics(Action<string> logger) { log = logger; }
    public void Register(IntPtr window)
    {
        foreach (ushort page in new ushort[] { 0x0C, 0x0B })
        {
            var registration = new RAWINPUTDEVICE[] { new RAWINPUTDEVICE { page = page, usage = 0, flags = 0x2120, target = window } };
            bool ok = RegisterRawInputDevices(registration, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            log(string.Format("[监听] HID {0}整页：{1}", page == 12 ? "媒体" : "通话", ok ? "成功（含后台事件、设备接入通知）" : "失败，错误 " + Marshal.GetLastWin32Error()));
        }
        Inventory();
    }
    public void Inventory()
    {
        uint count = 0; uint size = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
        if (GetRawInputDeviceList(IntPtr.Zero, ref count, size) == uint.MaxValue || count > 4096) { log("[设备] 枚举失败"); return; }
        if (count == 0) { log("[设备] 当前无 Raw Input 设备"); return; }
        IntPtr ptr = Marshal.AllocHGlobal(checked((int)(count * size)));
        try
        {
            uint actual = GetRawInputDeviceList(ptr, ref count, size);
            if (actual == uint.MaxValue) { log("[设备] 列表变化，请重新开始诊断"); return; }
            int relevant = 0;
            for (int i = 0; i < actual; i++)
            {
                var item = (RAWINPUTDEVICELIST)Marshal.PtrToStructure(IntPtr.Add(ptr, (int)(i * size)), typeof(RAWINPUTDEVICELIST));
                if (item.type != 2) continue;
                ushort page, usage; string info = Describe(item.device, out page, out usage);
                if (page != 11 && page != 12) continue;
                relevant++; log("[设备] " + info);
            }
            log("[设备] 媒体/通话 HID 集合共 " + relevant + " 个。存在设备不代表耳机按钮可用。");
        } finally { Marshal.FreeHGlobal(ptr); }
    }
    private string Describe(IntPtr device, out ushort page, out ushort usage)
    {
        page = usage = 0;
        IntPtr ptr = Marshal.AllocHGlobal(32);
        try
        {
            Marshal.WriteInt32(ptr, 32); uint bytes = 32;
            if (GetRawInputDeviceInfo(device, 0x2000000B, ptr, ref bytes) == uint.MaxValue) return "未知设备 handle=" + device.ToString("X");
            if (Marshal.ReadInt32(ptr, 4) != 2) return "非 HID 设备";
            page = (ushort)Marshal.ReadInt16(ptr, 20); usage = (ushort)Marshal.ReadInt16(ptr, 22);
            string description = string.Format("handle={0:X} VID={1:X4} PID={2:X4} Page={3:X4} Usage={4:X4}", device.ToInt64(), Marshal.ReadInt32(ptr, 8), Marshal.ReadInt32(ptr, 12), page, usage);
            devices[device] = description; return description;
        } finally { Marshal.FreeHGlobal(ptr); }
    }
    public void DeviceChanged(IntPtr kind, IntPtr device)
    {
        DeviceChanges++; devices.Remove(device);
        ushort page, usage;
        log("[HID 设备变化] " + (kind.ToInt64() == 1 ? "接入 " + Describe(device, out page, out usage) : "移除 handle=" + device.ToString("X")));
    }
    public void AppCommand(IntPtr parameter)
    {
        Commands++; log("[WM_APPCOMMAND] " + DecodeCommand(parameter) + "；此消息无松开边沿，仅记录，不自动映射。");
    }
    internal static string DecodeCommand(IntPtr parameter)
    {
        uint high = ((uint)parameter.ToInt64() >> 16) & 0xFFFF;
        int command = (int)(high & 0x0FFF);
        string name;
        switch (command)
        {
            case 8: name = "扬声器静音"; break;
            case 9: name = "音量减"; break;
            case 10: name = "音量加"; break;
            case 11: name = "下一曲"; break;
            case 12: name = "上一曲"; break;
            case 13: name = "停止"; break;
            case 14: name = "播放/暂停"; break;
            case 24: name = "麦克风静音"; break;
            case 25: name = "麦克风音量减"; break;
            case 26: name = "麦克风音量加"; break;
            case 44: name = "麦克风开关"; break;
            case 46: name = "播放"; break;
            case 47: name = "暂停"; break;
            default: name = "其他命令"; break;
        }
        return string.Format("{0} id={1} 来源标志=0x{2:X4}", name, command, high & 0xF000);
    }
    public void ReadReport(IntPtr input)
    {
        uint bytes = 0; uint header = (uint)(IntPtr.Size == 8 ? 24 : 16);
        if (GetRawInputData(input, 0x10000003, IntPtr.Zero, ref bytes, header) != 0 || bytes < header + 8 || bytes > 65536) return;
        IntPtr ptr = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (GetRawInputData(input, 0x10000003, ptr, ref bytes, header) != bytes || Marshal.ReadInt32(ptr) != 2) return;
            IntPtr device = Marshal.ReadIntPtr(ptr, 8);
            uint reportSize = (uint)Marshal.ReadInt32(ptr, (int)header);
            uint reportCount = (uint)Marshal.ReadInt32(ptr, (int)header + 4);
            if (!ValidReports(reportSize, reportCount, bytes - header - 8)) { log("[HID] 无效报告长度，已忽略"); return; }
            string description;
            if (!devices.TryGetValue(device, out description)) { ushort page, usage; description = Describe(device, out page, out usage); }
            for (uint i = 0; i < reportCount; i++)
            {
                var data = new byte[reportSize]; Marshal.Copy(IntPtr.Add(ptr, checked((int)(header + 8 + i * reportSize))), data, 0, data.Length);
                Reports++;
                int shown = Math.Min(data.Length, 64);
                log("[HID 报告] " + description + " data=" + BitConverter.ToString(data, 0, shown) + (shown < data.Length ? "…" : "") + DecodeUsages(device, data));
            }
        } finally { Marshal.FreeHGlobal(ptr); }
    }
    internal static bool ValidReports(uint size, uint count, uint available) { return size > 0 && count > 0 && (ulong)size * count <= available; }
    private static string DecodeUsages(IntPtr device, byte[] report)
    {
        uint size = 0;
        if (GetRawInputDeviceInfo(device, 0x20000005, IntPtr.Zero, ref size) == uint.MaxValue || size == 0 || size > 1048576) return "（无 HID 描述符）";
        IntPtr preparsed = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputDeviceInfo(device, 0x20000005, preparsed, ref size) == uint.MaxValue) return "（描述符读取失败）";
            var parts = new List<string>();
            foreach (ushort page in new ushort[] { 12, 11 })
            {
                ushort[] usages = new ushort[256]; uint count = (uint)usages.Length;
                int result = HidP_GetUsages(0, page, 0, usages, ref count, preparsed, report, (uint)report.Length);
                if (result != 0x110000) continue;
                var names = new List<string>();
                for (int i = 0; i < Math.Min(count, (uint)usages.Length); i++) names.Add(UsageName(page, usages[i]));
                parts.Add((page == 12 ? "媒体" : "通话") + "活动按钮=" + (names.Count == 0 ? "无（可能为释放）" : string.Join(",", names)));
            }
            return parts.Count == 0 ? "（按钮字段未解析；原始报告可继续分析）" : "；" + string.Join("；", parts);
        } finally { Marshal.FreeHGlobal(preparsed); }
    }
    internal static string UsageName(ushort page, ushort usage)
    {
        string name = "";
        if (page == 12) { if (usage == 0xCD) name = "播放/暂停"; if (usage == 0xE2) name = "静音"; if (usage == 0xE9) name = "音量加"; if (usage == 0xEA) name = "音量减"; }
        if (page == 11) { if (usage == 0x20) name = "摘机"; if (usage == 0x2F) name = "通话静音"; if (usage == 0xB0) name = "通话键"; }
        return string.Format("{0}(0x{1:X2}/0x{2:X2})", name, page, usage);
    }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICE { public ushort page, usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Sequential)] private struct RAWINPUTDEVICELIST { public IntPtr device; public uint type; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputDeviceList(IntPtr list, ref uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint header);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("hid.dll")] private static extern int HidP_GetUsages(int reportType, ushort page, ushort collection, [Out] ushort[] usages, ref uint count, IntPtr preparsed, byte[] report, uint length);
}

internal static class AudioDiagnostics
{
    public static Dictionary<string, string> Snapshot()
    {
        var result = new Dictionary<string, string>();
        object enumeratorObject = null; IMMDeviceCollection collection = null;
        try
        {
            enumeratorObject = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            var enumerator = (IMMDeviceEnumerator)enumeratorObject;
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(1, 15, out collection));
            uint count; Marshal.ThrowExceptionForHR(collection.GetCount(out count));
            for (uint i = 0; i < count; i++)
            {
                IMMDevice device = null; IPropertyStore store = null; object volumeObject = null;
                try
                {
                    Marshal.ThrowExceptionForHR(collection.Item(i, out device));
                    string id; uint state;
                    Marshal.ThrowExceptionForHR(device.GetId(out id)); Marshal.ThrowExceptionForHR(device.GetState(out state));
                    string name = id;
                    if (device.OpenPropertyStore(0, out store) >= 0)
                    {
                        var key = new PROPERTYKEY { format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), id = 14 }; PROPVARIANT value;
                        if (store.GetValue(ref key, out value) >= 0)
                        {
                            try { if (value.type == 31 && value.pointer != IntPtr.Zero) name = Marshal.PtrToStringUni(value.pointer); }
                            finally { PropVariantClear(ref value); }
                        }
                    }
                    string details = name + " 状态=" + StateName(state);
                    if (state == 1)
                    {
                        Guid iid = typeof(IAudioEndpointVolume).GUID;
                        int hr = device.Activate(ref iid, 23, IntPtr.Zero, out volumeObject);
                        if (hr >= 0)
                        {
                            var volume = (IAudioEndpointVolume)volumeObject; bool mute; float level; uint hardware;
                            if (volume.GetMute(out mute) >= 0) details += " 静音=" + mute;
                            if (volume.GetMasterVolumeLevelScalar(out level) >= 0) details += " 音量=" + (level * 100).ToString("F1") + "%";
                            if (volume.QueryHardwareSupport(out hardware) >= 0) details += " 硬件控制标志=0x" + hardware.ToString("X");
                        } else details += " 端点控制读取失败=0x" + hr.ToString("X8");
                    }
                    result[id] = details;
                }
                catch (Exception e) { result["error:" + i] = "读取端点失败 " + e.GetType().Name + " 0x" + e.HResult.ToString("X8"); }
                finally { Release(volumeObject); Release(store); Release(device); }
            }
        }
        catch (Exception e) { result["error"] = "音频枚举失败 " + e.GetType().Name + " 0x" + e.HResult.ToString("X8"); }
        finally { Release(collection); Release(enumeratorObject); }
        return result;
    }
    internal static string StateName(uint state) { switch (state) { case 1: return "活动"; case 2: return "禁用"; case 4: return "不存在"; case 8: return "未插入"; default: return "0x" + state.ToString("X"); } }
    private static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid format; public uint id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort type; [FieldOffset(8)] public IntPtr pointer; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IMMDeviceCollection collection);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr callback);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr callback);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection { [PreserveSig] int GetCount(out uint count); [PreserveSig] int Item(uint index, out IMMDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count); [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value); [PreserveSig] int Commit();
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr callback); [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int GetChannelCount(out uint channels);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context); [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level); [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, IntPtr context); [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level); [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        [PreserveSig] int GetVolumeStepInfo(out uint step, out uint count); [PreserveSig] int VolumeStepUp(IntPtr context); [PreserveSig] int VolumeStepDown(IntPtr context);
        [PreserveSig] int QueryHardwareSupport(out uint support); [PreserveSig] int GetVolumeRange(out float minimum, out float maximum, out float increment);
    }
}
