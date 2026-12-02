// ============================================================================
//  ParsecVdd —— Parsec 虚拟显示器驱动（WHQL）的检测与控制
//  接口协议参考官方 parsec-vdd.h（MIT）：SetupAPI 找设备 + DeviceIoControl
// ============================================================================

using System;
using System.Runtime.InteropServices;
using System.Threading;

public enum VddStatus
{
    Ok = 0,
    Inaccessible,
    Unknown,
    UnknownProblem,
    Disabled,
    DriverError,
    RestartRequired,
    DisabledService,
    NotInstalled
}

public static class ParsecVdd
{
    // 适配器设备接口 GUID：{00b41627-04c4-429e-a26e-0265cf50c8fa}
    public static readonly Guid AdapterGuid = new Guid("00b41627-04c4-429e-a26e-0265cf50c8fa");
    // 显示适配器类 GUID：{4d36e968-e325-11ce-bfc1-08002be10318}
    public static readonly Guid ClassGuid   = new Guid("4d36e968-e325-11ce-bfc1-08002be10318");
    public const string HardwareId = "Root\\Parsec\\VDA";
    public const string MonitorFriendlyName = "ParsecVDA";   // 远控端看到的显示器名称
    public const int MaxDisplays = 8;

    public const string DownloadUrl = "https://builds.parsec.app/vdd/parsec-vdd-0.41.0.0.exe";
    public const string HomePage    = "https://github.com/nomi-san/parsec-vdd";

    // IOCTL（METHOD_BUFFERED，输入固定 32 字节，输出 DWORD）
    const uint IOCTL_ADD     = 0x0022e004;
    const uint IOCTL_REMOVE  = 0x0022a008;
    const uint IOCTL_UPDATE  = 0x0022a00c;
    const uint IOCTL_VERSION = 0x0022e010;

    // ------------------------------------------------------------------
    //  P/Invoke
    // ------------------------------------------------------------------
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SP_DEVICE_INTERFACE_DETAIL_DATA
    {
        public uint cbSize;
        public char DevicePath;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr DeviceInfoSet, uint MemberIndex, ref SP_DEVINFO_DATA DeviceInfoData);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceRegistryProperty(IntPtr DeviceInfoSet, ref SP_DEVINFO_DATA DeviceInfoData,
        uint Property, out uint PropertyRegDataType, byte[] PropertyBuffer, uint PropertyBufferSize, out uint RequiredSize);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData,
        ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData,
        IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint Status, out uint ProblemNumber, uint DevInst, uint Flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFile(string FileName, uint DesiredAccess, uint ShareMode, IntPtr SecurityAttributes,
        uint CreationDisposition, uint FlagsAndAttributes, IntPtr TemplateFile);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(IntPtr hDevice, uint IoControlCode,
        byte[] InBuffer, uint InBufferSize, out uint OutBuffer, uint OutBufferSize,
        IntPtr BytesReturned, IntPtr OverlappedPtr);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetOverlappedResult(IntPtr hFile, IntPtr lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    const uint DIGCF_PRESENT = 0x2;
    const uint DIGCF_DEVICEINTERFACE = 0x10;
    const uint SPDRP_HARDWAREID = 0x1;
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2;
    const uint OPEN_EXISTING = 3;
    const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    const uint FILE_FLAG_NO_BUFFERING = 0x20000000;
    const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;
    const uint DN_DRIVER_LOADED = 0x2;
    const uint DN_STARTED = 0x8;
    const uint DN_HAS_PROBLEM = 0x400;
    const uint CM_PROB_NEED_RESTART = 0xE;
    const uint CM_PROB_DISABLED = 0x16;
    const uint CM_PROB_HARDWARE_DISABLED = 0x1D;
    const uint CM_PROB_DISABLED_SERVICE = 0x20;
    const uint CM_PROB_FAILED_POST_START = 0x2F;
    const uint INVALID_HANDLE_VALUE_32 = 0xFFFFFFFF;
    const int ERROR_IO_PENDING = 997;

    // ------------------------------------------------------------------
    //  设备状态检测
    // ------------------------------------------------------------------
    public static VddStatus QueryStatus()
    {
        Guid cls = ClassGuid;
        IntPtr devInfo = SetupDiGetClassDevs(ref cls, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(INVALID_HANDLE_VALUE_32))
            return VddStatus.NotInstalled;

        try
        {
            SP_DEVINFO_DATA data = new SP_DEVINFO_DATA();
            data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));

            for (uint i = 0; SetupDiEnumDeviceInfo(devInfo, i, ref data); i++)
            {
                if (!HardwareIdMatches(devInfo, ref data)) continue;

                uint status, problem;
                if (CM_Get_DevNode_Status(out status, out problem, data.DevInst, 0) != 0)
                    return VddStatus.NotInstalled;

                if ((status & (DN_DRIVER_LOADED | DN_STARTED)) != 0) return VddStatus.Ok;
                if ((status & DN_HAS_PROBLEM) == 0) return VddStatus.Unknown;

                switch (problem)
                {
                    case CM_PROB_NEED_RESTART: return VddStatus.RestartRequired;
                    case CM_PROB_DISABLED:
                    case CM_PROB_HARDWARE_DISABLED: return VddStatus.Disabled;
                    case CM_PROB_DISABLED_SERVICE: return VddStatus.DisabledService;
                    case CM_PROB_FAILED_POST_START: return VddStatus.DriverError;
                    default: return VddStatus.UnknownProblem;
                }
            }
            return VddStatus.NotInstalled;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    static bool HardwareIdMatches(IntPtr devInfo, ref SP_DEVINFO_DATA data)
    {
        uint regType, required;
        SetupDiGetDeviceRegistryProperty(devInfo, ref data, SPDRP_HARDWAREID,
            out regType, null, 0, out required);
        if (required == 0 || required > 4096) return false;

        byte[] buf = new byte[required];
        if (!SetupDiGetDeviceRegistryProperty(devInfo, ref data, SPDRP_HARDWAREID,
            out regType, buf, required, out required)) return false;

        string multi = System.Text.Encoding.Unicode.GetString(buf, 0, (int)required);
        foreach (string s in multi.Split('\0'))
            if (string.Equals(s.Trim(), HardwareId, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ------------------------------------------------------------------
    //  设备句柄
    // ------------------------------------------------------------------
    public static IntPtr Open()
    {
        Guid guid = AdapterGuid;
        IntPtr devInfo = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero,
            DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(INVALID_HANDLE_VALUE_32))
            return IntPtr.Zero;

        try
        {
            SP_DEVICE_INTERFACE_DATA ifData = new SP_DEVICE_INTERFACE_DATA();
            ifData.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));

            for (uint i = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref guid, i, ref ifData); i++)
            {
                uint required;
                SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out required, IntPtr.Zero);
                if (required == 0) continue;

                IntPtr detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detail, 0, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, detail, required, out required, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4));
                    IntPtr handle = CreateFile(path,
                        GENERIC_READ | GENERIC_WRITE,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero, OPEN_EXISTING,
                        FILE_ATTRIBUTE_NORMAL | FILE_FLAG_NO_BUFFERING | FILE_FLAG_OVERLAPPED | FILE_FLAG_WRITE_THROUGH,
                        IntPtr.Zero);

                    if (handle != IntPtr.Zero && handle != new IntPtr(INVALID_HANDLE_VALUE_32))
                        return handle;
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
            return IntPtr.Zero;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    public static void Close(IntPtr vdd)
    {
        if (vdd != IntPtr.Zero && vdd != new IntPtr(INVALID_HANDLE_VALUE_32)) CloseHandle(vdd);
    }

    // ------------------------------------------------------------------
    //  IOCTL 封装
    // ------------------------------------------------------------------
    static int VddIoControl(IntPtr vdd, uint code, byte[] data)
    {
        if (vdd == IntPtr.Zero) return -1;

        byte[] inBuf = new byte[32];
        if (data != null)
            Array.Copy(data, inBuf, Math.Min(data.Length, inBuf.Length));

        IntPtr native = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeOverlapped)));
        IntPtr hEvent = CreateEvent(IntPtr.Zero, true, false, null);
        try
        {
            for (int i = 0; i < Marshal.SizeOf(typeof(NativeOverlapped)); i++) Marshal.WriteByte(native, i, 0);
            Marshal.WriteIntPtr(native, (int)Marshal.OffsetOf(typeof(NativeOverlapped), "EventHandle"), hEvent);

            uint outBuf;
            bool ok = DeviceIoControl(vdd, code, inBuf, (uint)inBuf.Length, out outBuf, sizeof(uint), IntPtr.Zero, native);

            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING) return -1;
                if (WaitForSingleObject(hEvent, 5000) != 0) return -1;
                uint transferred;
                if (!GetOverlappedResult(vdd, native, out transferred, false)) return -1;
            }
            return unchecked((int)outBuf);
        }
        finally
        {
            if (hEvent != IntPtr.Zero) CloseHandle(hEvent);
            Marshal.FreeHGlobal(native);
        }
    }

    public static int GetVersion(IntPtr vdd)
    {
        return VddIoControl(vdd, IOCTL_VERSION, null);
    }

    public static int Update(IntPtr vdd)
    {
        return VddIoControl(vdd, IOCTL_UPDATE, null);
    }

    public static int AddDisplay(IntPtr vdd)
    {
        int idx = VddIoControl(vdd, IOCTL_ADD, null);
        if (idx >= 0) Update(vdd);
        return idx;
    }

    public static void RemoveDisplay(IntPtr vdd, int index)
    {
        // 16 位大端索引（与官方 parsec-vdd.h 一致）
        ushort indexData = (ushort)(((index & 0xFF) << 8) | ((index >> 8) & 0xFF));
        byte[] raw = BitConverter.GetBytes(indexData);
        VddIoControl(vdd, IOCTL_REMOVE, raw);
        Update(vdd);
    }
}

// ---------------------------------------------------------------------------
//  自定义分辨率预设：HKLM\SOFTWARE\Parsec\vdd\{0..4} 下的 width/height/hz
//  需要管理员权限；主程序以 asInvoker 运行，必要时自我提权写注册表
// ---------------------------------------------------------------------------
public static class ParsecPresets
{
    const string RegRoot = @"SOFTWARE\Parsec\vdd";
    public const int MaxSlots = 5;

    public static string PresetString(int w, int h, int hz)
    {
        return w + "x" + h + "@" + hz;
    }

    static bool ReadTriple(int slot, out int w, out int h, out int hz)
    {
        w = h = hz = 0;
        try
        {
            using (Microsoft.Win32.RegistryKey k =
                Microsoft.Win32.Registry.LocalMachine.OpenSubKey(RegRoot + "\\" + slot))
            {
                if (k == null) return false;
                object ow = k.GetValue("width");
                object oh = k.GetValue("height");
                object oz = k.GetValue("hz");
                if (ow == null || oh == null || oz == null) return false;
                w = Convert.ToInt32(ow);
                h = Convert.ToInt32(oh);
                hz = Convert.ToInt32(oz);
                return w > 0 && h > 0 && hz > 0;
            }
        }
        catch { return false; }
    }

    // 读取驱动当前全部预设
    public static System.Collections.Generic.List<string> ReadAll()
    {
        System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();
        for (int i = 0; i < MaxSlots; i++)
        {
            int w, h, hz;
            if (ReadTriple(i, out w, out h, out hz))
            {
                string s = PresetString(w, h, hz);
                if (!list.Contains(s)) list.Add(s);
            }
        }
        return list;
    }

    // 确保 needed 里的预设都存在于注册表；否则弹 UAC 提权写入
    public static bool Ensure(System.Collections.Generic.List<string> needed, out string error)
    {
        error = "";
        if (needed == null || needed.Count == 0) return true;

        System.Collections.Generic.List<string> have = ReadAll();
        bool all = true;
        foreach (string n in needed) if (!have.Contains(n)) { all = false; break; }
        if (all) return true;

        try
        {
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo();
            psi.FileName = System.Windows.Forms.Application.ExecutablePath;
            psi.Arguments = "--apply-presets=\"" + string.Join("|", needed.ToArray()) + "\"";
            psi.UseShellExecute = true;
            psi.Verb = "runas";              // 触发 UAC
            psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
            {
                if (p == null || !p.WaitForExit(60000))
                {
                    error = "写入自定义分辨率超时";
                    return false;
                }
                if (p.ExitCode != 0)
                {
                    error = "写入自定义分辨率失败（权限或注册表错误）";
                    return false;
                }
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            error = "已取消管理员授权，无法应用自定义分辨率";
            return false;
        }
        catch (Exception ex)
        {
            error = "写入自定义分辨率失败：" + ex.Message;
            return false;
        }

        have = ReadAll();
        foreach (string n in needed)
            if (!have.Contains(n)) { error = "写入后仍未检测到预设 " + n; return false; }
        return true;
    }

    // 提权子进程入口：把 needed 合并进 5 个槽位并写入
    public static int ApplyInElevatedProcess(string joined)
    {
        try
        {
            System.Collections.Generic.List<string> needed = new System.Collections.Generic.List<string>();
            foreach (string p in (joined ?? "").Split('|'))
                if (p.Trim().Length > 0) needed.Add(p.Trim());
            System.Collections.Generic.List<string> keep = ReadAll();
            foreach (string k in keep)
                if (!needed.Contains(k) && needed.Count < MaxSlots) needed.Add(k);
            if (needed.Count > MaxSlots) needed.RemoveRange(MaxSlots, needed.Count - MaxSlots);

            using (Microsoft.Win32.RegistryKey root =
                Microsoft.Win32.Registry.LocalMachine.CreateSubKey(RegRoot))
            {
                if (root == null) return 2;
                for (int i = 0; i < needed.Count; i++)
                {
                    int w, h, hz;
                    if (!Config.ParsePreset(needed[i], out w, out h, out hz)) continue;
                    using (Microsoft.Win32.RegistryKey k = root.CreateSubKey(i.ToString()))
                    {
                        if (k == null) return 3;
                        k.SetValue("width", w, Microsoft.Win32.RegistryValueKind.DWord);
                        k.SetValue("height", h, Microsoft.Win32.RegistryValueKind.DWord);
                        k.SetValue("hz", hz, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                }
                // 清掉超出本次数量的旧槽位，避免出现幽灵分辨率
                for (int i = needed.Count; i < MaxSlots; i++)
                {
                    try { root.DeleteSubKey(i.ToString(), false); } catch { }
                }
            }
            return 0;
        }
        catch
        {
            return 1;
        }
    }
}
