// ============================================================================
//  Ddc —— 物理显示器电源控制（DDC/CI VCP 0xD6）与系统级唤醒
//  虚拟屏不能走 DDC；通过 GDI 设备名把虚拟屏的 HMONITOR 排除掉。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

public class PhysicalMonitor
{
    public IntPtr Handle;
    public string GdiName = "";
    public string Description = "";
}

public static class Ddc
{
    const byte VCP_POWER = 0xD6;
    public const uint POWER_ON = 1;
    public const uint POWER_SOFT_OFF = 4;
    public const uint POWER_HARD_OFF = 5;

    const uint WM_SYSCOMMAND = 0x0112;
    const int SC_MONITORPOWER = 0xF170;
    static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

    const uint ES_CONTINUOUS = 0x80000000;
    const uint ES_DISPLAY_REQUIRED = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint number);
    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint arraySize,
        [Out] PHYSICAL_MONITOR[] physicalMonitorArray);
    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);
    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode,
        IntPtr pvct, out uint currentValue, out uint maximumValue);
    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool DestroyPhysicalMonitor(IntPtr hMonitor);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint esFlags);
    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")]
    static extern bool SetCursorPos(int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int x, y;
    }

    // ------------------------------------------------------------------
    //  句柄收集（排除虚拟屏）
    // ------------------------------------------------------------------
    public static List<PhysicalMonitor> Collect(HashSet<string> excludeGdiNames)
    {
        // 部分驱动（NVIDIA）在进程内第一次枚举会返回空，重试几次
        for (int attempt = 0; attempt < 4; attempt++)
        {
            List<PhysicalMonitor> list = CollectOnce(excludeGdiNames);
            if (list.Count > 0) return list;
            Thread.Sleep(250);
        }
        return new List<PhysicalMonitor>();
    }

    static List<PhysicalMonitor> CollectOnce(HashSet<string> excludeGdiNames)
    {
        List<PhysicalMonitor> list = new List<PhysicalMonitor>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hMon, IntPtr hdc, ref RECT rect, IntPtr data)
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFOEX));
                if (!GetMonitorInfo(hMon, ref mi)) return true;

                string gdi = mi.szDevice ?? "";
                if (excludeGdiNames != null)
                {
                    bool skip = false;
                    foreach (string e in excludeGdiNames)
                        if (string.Equals(e, gdi, StringComparison.OrdinalIgnoreCase)) { skip = true; break; }
                    if (skip) return true;
                }

                uint count;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) || count == 0) return true;
                if (count > 16) count = 16;
                PHYSICAL_MONITOR[] arr = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, arr)) return true;

                for (int i = 0; i < count; i++)
                {
                    if (arr[i].hPhysicalMonitor == IntPtr.Zero) continue;
                    PhysicalMonitor pm = new PhysicalMonitor();
                    pm.Handle = arr[i].hPhysicalMonitor;
                    pm.Description = arr[i].szPhysicalMonitorDescription ?? "";
                    pm.GdiName = gdi;
                    list.Add(pm);
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            Log.Write("Ddc.Collect 异常：" + ex.Message);
        }
        return list;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    // 诊断：逐台显示器输出 DDC 探测结果
    public static string Diagnose()
    {
        List<string> lines = new List<string>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hMon, IntPtr hdc, ref RECT rect, IntPtr data)
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFOEX));
                if (!GetMonitorInfo(hMon, ref mi))
                {
                    lines.Add("HMONITOR " + hMon + " GetMonitorInfo 失败，错误 " + Marshal.GetLastWin32Error());
                    return true;
                }
                lines.Add("显示器 " + mi.szDevice + "  " + (mi.rcMonitor.right - mi.rcMonitor.left) + "x"
                    + (mi.rcMonitor.bottom - mi.rcMonitor.top));

                uint count;
                bool ok = GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count);
                int err = Marshal.GetLastWin32Error();
                lines.Add("  GetNumberOfPhysicalMonitors: ok=" + ok + " count=" + count + " err=" + err);

                if (ok && count > 0)
                {
                    if (count > 16) count = 16;
                    PHYSICAL_MONITOR[] arr = new PHYSICAL_MONITOR[count];
                    bool ok2 = GetPhysicalMonitorsFromHMONITOR(hMon, count, arr);
                    int err2 = Marshal.GetLastWin32Error();
                    lines.Add("  GetPhysicalMonitors: ok=" + ok2 + " err=" + err2);
                    if (ok2)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            uint cur, max;
                            bool okv = GetVCPFeatureAndVCPFeatureReply(arr[i].hPhysicalMonitor, VCP_POWER,
                                IntPtr.Zero, out cur, out max);
                            int errv = Marshal.GetLastWin32Error();
                            lines.Add("  [" + i + "] " + arr[i].szPhysicalMonitorDescription
                                + " 电源读取 ok=" + okv + " value=" + cur + " err=" + errv);
                            if (arr[i].hPhysicalMonitor != IntPtr.Zero)
                                DestroyPhysicalMonitor(arr[i].hPhysicalMonitor);
                        }
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            lines.Add("诊断异常：" + ex.Message);
        }
        return string.Join("\r\n", lines.ToArray());
    }

    // ------------------------------------------------------------------
    //  电源控制
    // ------------------------------------------------------------------
    public static bool SetPower(PhysicalMonitor pm, uint value)
    {
        if (pm == null || pm.Handle == IntPtr.Zero) return false;
        try
        {
            return SetVCPFeature(pm.Handle, VCP_POWER, value);
        }
        catch { return false; }
    }

    public static int PowerOffAll(List<PhysicalMonitor> monitors, int value)
    {
        int ok = 0;
        uint v = unchecked((uint)value);
        foreach (PhysicalMonitor pm in monitors)
            if (SetPower(pm, v)) ok++;
        return ok;
    }

    public static bool TryReadPower(PhysicalMonitor pm, out uint current)
    {
        current = 0;
        if (pm == null || pm.Handle == IntPtr.Zero) return false;
        try
        {
            uint max;
            return GetVCPFeatureAndVCPFeatureReply(pm.Handle, VCP_POWER, IntPtr.Zero, out current, out max);
        }
        catch { return false; }
    }

    public static void DestroyAll(List<PhysicalMonitor> monitors)
    {
        if (monitors == null) return;
        foreach (PhysicalMonitor pm in monitors)
        {
            try { if (pm.Handle != IntPtr.Zero) DestroyPhysicalMonitor(pm.Handle); } catch { }
            pm.Handle = IntPtr.Zero;
        }
        monitors.Clear();
    }

    // ------------------------------------------------------------------
    //  唤醒
    // ------------------------------------------------------------------
    public static void WakeSystemWide()
    {
        try { SendMessage(HWND_BROADCAST, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(-1)); }
        catch { }
    }

    // 部分显示器对 DDC 点亮有延迟/不响应，轻微移动光标可强制系统重发显示唤醒
    static void NudgeCursor()
    {
        try
        {
            POINT p;
            if (GetCursorPos(out p))
            {
                SetCursorPos(p.x + 1, p.y);
                Thread.Sleep(30);
                SetCursorPos(p.x, p.y);
            }
        }
        catch { }
    }

    // 唤醒物理屏：广播唤醒 + 光标抖动 + DDC 点亮，最多重试几轮（显示器唤醒需要时间）
    public static void WakePhysicalMonitors(int rounds)
    {
        SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED);
        for (int i = 0; i < rounds; i++)
        {
            WakeSystemWide();
            NudgeCursor();
            List<PhysicalMonitor> list = Collect(null);
            foreach (PhysicalMonitor pm in list) SetPower(pm, POWER_ON);
            DestroyAll(list);
            Thread.Sleep(300);
        }
        SetThreadExecutionState(ES_CONTINUOUS);
    }
}
