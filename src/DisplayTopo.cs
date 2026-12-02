// ============================================================================
//  DisplayTopo —— 显示拓扑控制（DisplayConfig / ChangeDisplaySettingsEx）
//  职责：
//   · 枚举活动显示器，识别 Parsec 虚拟屏
//   · 应用「虚拟屏主屏 + 物理扩展」拓扑（遮罩层需要物理屏保持活动）
//   · 设置虚拟屏分辨率/刷新率/主屏
//   · 变更前保存拓扑快照，恢复时原样还原（崩溃兜底）
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

[StructLayout(LayoutKind.Sequential)]
public struct LUID
{
    public uint LowPart;
    public int HighPart;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_RATIONAL
{
    public uint Numerator;
    public uint Denominator;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_PATH_SOURCE_INFO
{
    public LUID adapterId;
    public uint id;
    public uint modeInfoIdx;
    public uint statusFlags;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_PATH_TARGET_INFO
{
    public LUID adapterId;
    public uint id;
    public uint modeInfoIdx;
    public uint outputTechnology;
    public uint rotation;
    public uint scaling;
    public DISPLAYCONFIG_RATIONAL refreshRate;
    public uint scanLineOrdering;
    public int targetAvailable;
    public uint statusFlags;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_PATH_INFO
{
    public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
    public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
    public uint flags;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_2DREGION
{
    public uint cx;
    public uint cy;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_VIDEO_SIGNAL_INFO
{
    public ulong pixelRate;
    public DISPLAYCONFIG_RATIONAL hSyncFreq;
    public DISPLAYCONFIG_RATIONAL vSyncFreq;
    public DISPLAYCONFIG_2DREGION activeSize;
    public DISPLAYCONFIG_2DREGION totalSize;
    public uint videoStandardAndFlags;
    public uint scanLineOrdering;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_TARGET_MODE
{
    public DISPLAYCONFIG_VIDEO_SIGNAL_INFO targetVideoSignalInfo;
}

[StructLayout(LayoutKind.Sequential)]
struct POINTL
{
    public int x;
    public int y;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_SOURCE_MODE
{
    public uint width;
    public uint height;
    public uint pixelFormat;
    public POINTL position;
}

// 必须恰好 64 字节：结构与 Windows 原生一致（targetMode/sourceMode 是同一联合体的成员）。
// 若多出任何字段让 Marshal.SizeOf != 64，数组第二项起就会错位，读到的模式全是错的。
[StructLayout(LayoutKind.Explicit, Size = 64)]
struct DISPLAYCONFIG_MODE_INFO
{
    [FieldOffset(0)] public uint infoType;
    [FieldOffset(4)] public uint id;
    [FieldOffset(8)] public LUID adapterId;
    [FieldOffset(16)] public DISPLAYCONFIG_TARGET_MODE targetMode;
    [FieldOffset(16)] public DISPLAYCONFIG_SOURCE_MODE sourceMode;
}

[StructLayout(LayoutKind.Sequential)]
struct DISPLAYCONFIG_DEVICE_INFO_HEADER
{
    public uint type;
    public uint size;
    public LUID adapterId;
    public uint id;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
{
    public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string viewGdiDeviceName;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct DISPLAYCONFIG_TARGET_DEVICE_NAME
{
    public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
    public uint flags;
    public uint outputTechnology;
    public ushort edidManufactureId;
    public ushort edidProductCodeId;
    public uint connectorInstance;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string monitorFriendlyDeviceName;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string monitorDevicePath;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct DEVMODE
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string dmDeviceName;
    public ushort dmSpecVersion;
    public ushort dmDriverVersion;
    public ushort dmSize;
    public ushort dmDriverExtra;
    public uint dmFields;
    public int dmPositionX;
    public int dmPositionY;
    public uint dmDisplayOrientation;
    public uint dmDisplayFixedOutput;
    public short dmColor;
    public short dmDuplex;
    public short dmYResolution;
    public short dmTTOption;
    public short dmCollate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string dmFormName;
    public ushort dmLogPixels;
    public uint dmBitsPerPel;
    public uint dmPelsWidth;
    public uint dmPelsHeight;
    public uint dmDisplayFlags;
    public uint dmDisplayFrequency;
    public uint dmICMMethod;
    public uint dmICMIntent;
    public uint dmMediaType;
    public uint dmDitherType;
    public uint dmReserved1;
    public uint dmReserved2;
    public uint dmPanningWidth;
    public uint dmPanningHeight;
}

public class DisplayInfo
{
    public LUID AdapterId;
    public uint SourceId;
    public uint TargetId;
    public string GdiName = "";
    public string FriendlyName = "";
    public string DevicePath = "";
    public int X, Y;
    public uint Width, Height;
    public bool IsVirtual;
    internal DISPLAYCONFIG_PATH_INFO Path;
}

public static class DisplayTopo
{
    [DllImport("user32.dll")]
    static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);
    [DllImport("user32.dll")]
    static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathInfoArray, ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);
    [DllImport("user32.dll")]
    static extern int SetDisplayConfig(uint numPathArrayElements, [In] DISPLAYCONFIG_PATH_INFO[] pathArray,
        uint numModeInfoArrayElements, [In] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, uint flags);
    [DllImport("user32.dll")]
    static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);
    [DllImport("user32.dll")]
    static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode,
        IntPtr hwnd, uint dwflags, IntPtr lParam);

    const uint QDC_ALL_PATHS = 0x1;
    const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
    const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
    const uint DISPLAYCONFIG_MODE_IDX_INVALID = 0xFFFFFFFF;
    const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
    const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;
    const uint ERROR_INSUFFICIENT_BUFFER = 122;

    const uint SDC_VALIDATE = 0x40;
    const uint SDC_SAVE_TO_DATABASE = 0x200;
    const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20;
    const uint SDC_APPLY = 0x80;
    const uint SDC_ALLOW_CHANGES = 0x400;
    const uint SDC_ALLOW_PATH_ORDER_CHANGES = 0x2000;
    const uint SDC_VIRTUAL_MODE_AWARE = 0x8000;
    const uint SDC_TOPOLOGY_EXTEND = 0x4;

    const uint DM_POSITION = 0x20;
    const uint DM_BITSPERPEL = 0x40000;
    const uint DM_PELSWIDTH = 0x80000;
    const uint DM_PELSHEIGHT = 0x100000;
    const uint DM_DISPLAYFLAGS = 0x200000;
    const uint DM_DISPLAYFREQUENCY = 0x400000;
    const uint CDS_UPDATEREGISTRY = 0x1;
    const uint CDS_SET_PRIMARY = 0x10;
    const int ENUM_CURRENT_SETTINGS = -1;

    // ------------------------------------------------------------------
    //  查询
    // ------------------------------------------------------------------
    static bool QueryRaw(uint flags, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes, out int errorCode)
    {
        paths = null;
        modes = null;
        errorCode = 0;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            uint pathCount, modeCount;
            int rc = GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
            if (rc != 0) { errorCode = rc; return false; }
            // 多留余量，避免查询瞬间拓扑变化导致重试
            pathCount += 8;
            modeCount += 16;
            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            rc = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (rc == 0)
            {
                Array.Resize(ref paths, (int)pathCount);
                Array.Resize(ref modes, (int)modeCount);
                return true;
            }
            if (rc != ERROR_INSUFFICIENT_BUFFER) { errorCode = rc; return false; }
            Thread.Sleep(120);
        }
        errorCode = (int)ERROR_INSUFFICIENT_BUFFER;
        return false;
    }

    public static List<DisplayInfo> GetActiveDisplays()
    {
        List<DisplayInfo> list = new List<DisplayInfo>();
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        int err;
        if (!QueryRaw(QDC_ONLY_ACTIVE_PATHS, out paths, out modes, out err))
        {
            Log.Write("GetActiveDisplays: QueryDisplayConfig failed " + err);
            return list;
        }

        foreach (DISPLAYCONFIG_PATH_INFO p in paths)
        {
            if ((p.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0) continue;

            DisplayInfo di = new DisplayInfo();
            di.Path = p;
            di.AdapterId = p.targetInfo.adapterId;
            di.SourceId = p.sourceInfo.id;
            di.TargetId = p.targetInfo.id;

            DISPLAYCONFIG_SOURCE_DEVICE_NAME src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            src.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            src.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
            src.header.adapterId = p.sourceInfo.adapterId;
            src.header.id = p.sourceInfo.id;
            if (DisplayConfigGetDeviceInfo(ref src) == 0)
                di.GdiName = src.viewGdiDeviceName ?? "";

            DISPLAYCONFIG_TARGET_DEVICE_NAME tgt = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            tgt.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            tgt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
            tgt.header.adapterId = p.targetInfo.adapterId;
            tgt.header.id = p.targetInfo.id;
            if (DisplayConfigGetDeviceInfo(ref tgt) == 0)
            {
                di.FriendlyName = tgt.monitorFriendlyDeviceName ?? "";
                di.DevicePath = tgt.monitorDevicePath ?? "";
            }

            di.IsVirtual = IsVirtualName(di.FriendlyName, di.DevicePath);

            uint idx = p.sourceInfo.modeInfoIdx;
            if (idx != DISPLAYCONFIG_MODE_IDX_INVALID && idx < (uint)modes.Length
                && modes[idx].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
            {
                di.X = modes[idx].sourceMode.position.x;
                di.Y = modes[idx].sourceMode.position.y;
                di.Width = modes[idx].sourceMode.width;
                di.Height = modes[idx].sourceMode.height;
            }
            list.Add(di);
        }
        return list;
    }

    public static bool IsVirtualName(string friendly, string devicePath)
    {
        string f = (friendly ?? "").ToLowerInvariant();
        string d = (devicePath ?? "").ToLowerInvariant();
        return f.Contains("parsecvda") || d.Contains("psccdd") || d.Contains("parsec");
    }

    public static DisplayInfo FindVirtualDisplay()
    {
        foreach (DisplayInfo d in GetActiveDisplays()) if (d.IsVirtual) return d;
        return null;
    }

    public static DisplayInfo FindVirtualDisplay(int timeoutMs)
    {
        int waited = 0;
        while (waited <= timeoutMs)
        {
            DisplayInfo d = FindVirtualDisplay();
            if (d != null) return d;
            Thread.Sleep(250);
            waited += 250;
        }
        return null;
    }

    // ------------------------------------------------------------------
    //  应用拓扑
    // ------------------------------------------------------------------

    // 在活动路径里按 源/目标/adapter 匹配虚拟屏
    static int FindVirtualPathIndex(DISPLAYCONFIG_PATH_INFO[] paths, DisplayInfo vd)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            if ((paths[i].flags & DISPLAYCONFIG_PATH_ACTIVE) == 0) continue;
            if (paths[i].sourceInfo.id != vd.SourceId) continue;
            if (paths[i].targetInfo.id != vd.TargetId) continue;
            if (paths[i].targetInfo.adapterId.LowPart != vd.AdapterId.LowPart) continue;
            if (paths[i].targetInfo.adapterId.HighPart != vd.AdapterId.HighPart) continue;
            return i;
        }
        return -1;
    }

    // 校验 + 应用 supplied 配置（实测此机器上 SAVE/ALLOW 与其他标志组合会报 87，必须用这组）
    static int ValidateAndApply(DISPLAYCONFIG_PATH_INFO[] paths, DISPLAYCONFIG_MODE_INFO[] modes)
    {
        int rc = SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
            SDC_VALIDATE | SDC_USE_SUPPLIED_DISPLAY_CONFIG);
        if (rc != 0) return rc;
        return SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
            SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE);
    }

    static bool SameSource(DISPLAYCONFIG_PATH_INFO a, DISPLAYCONFIG_PATH_INFO b)
    {
        return a.sourceInfo.adapterId.LowPart == b.sourceInfo.adapterId.LowPart
            && a.sourceInfo.adapterId.HighPart == b.sourceInfo.adapterId.HighPart
            && a.sourceInfo.id == b.sourceInfo.id;
    }

    // 独占：只保留虚拟屏一条活动路径，物理输出全部断开（显示器无信号待机）。
    public static bool ApplyVirtualOnly(DisplayInfo vd, int w, int h, int hz, out string detail)
    {
        detail = "";
        DisplayInfo cur = FindVirtualDisplay(3000);
        if (cur == null) cur = vd;

        string modeDetail = "";
        bool modeOk = SetMode(cur.GdiName, w, h, hz, false, out modeDetail);
        if (!modeOk) Log.Write("ApplyVirtualOnly 设分辨率失败（先继续拓扑）：" + modeDetail);

        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        int err;
        if (!QueryRaw(QDC_ONLY_ACTIVE_PATHS, out paths, out modes, out err))
        {
            detail = "读取当前拓扑失败（" + err + "）";
            return false;
        }
        int vpidx = FindVirtualPathIndex(paths, cur);
        if (vpidx < 0)
        {
            detail = "未找到虚拟屏活动路径";
            return false;
        }

        // 只提交虚拟屏这一条路径：未提交的物理路径会被系统断开
        DISPLAYCONFIG_PATH_INFO vp = paths[vpidx];
        List<DISPLAYCONFIG_MODE_INFO> keep = new List<DISPLAYCONFIG_MODE_INFO>();
        uint ti = vp.targetInfo.modeInfoIdx;
        if (ti != DISPLAYCONFIG_MODE_IDX_INVALID && ti < (uint)modes.Length)
        {
            vp.targetInfo.modeInfoIdx = (uint)keep.Count;
            keep.Add(modes[ti]);
        }
        uint si = vp.sourceInfo.modeInfoIdx;
        if (si != DISPLAYCONFIG_MODE_IDX_INVALID && si < (uint)modes.Length)
        {
            DISPLAYCONFIG_MODE_INFO sm = modes[si];
            sm.sourceMode.position.x = 0;
            sm.sourceMode.position.y = 0;
            vp.sourceInfo.modeInfoIdx = (uint)keep.Count;
            keep.Add(sm);
        }

        int rc = ValidateAndApply(new DISPLAYCONFIG_PATH_INFO[] { vp }, keep.ToArray());
        if (rc != 0)
        {
            detail = "设置独占拓扑失败（代码 " + rc + "）" + (modeOk ? "" : "；" + modeDetail);
            Log.Write("ApplyVirtualOnly SetDisplayConfig rc=" + rc);
            return false;
        }

        Thread.Sleep(400);
        if (!modeOk)
        {
            DisplayInfo again = FindVirtualDisplay(3000);
            if (again != null) modeOk = SetMode(again.GdiName, w, h, hz, false, out modeDetail);
        }

        int virt = 0, phys = 0;
        foreach (DisplayInfo di in GetActiveDisplays())
        {
            if (di.IsVirtual) virt++;
            else phys++;
        }
        Log.Write("独占拓扑结果：虚拟屏 " + virt + " 台，物理屏 " + phys + " 台");
        if (virt == 0)
        {
            detail = "虚拟屏不在活动拓扑中";
            return false;
        }
        detail = phys > 0
            ? "仍检测到 " + phys + " 台物理屏（系统稍后可能断开）"
            : (modeOk ? "物理屏已断开" : ("物理屏已断开，但分辨率未生效：" + modeDetail));
        return true;
    }

    // 扩展：虚拟屏移到 (0,0) 做主屏，物理屏依次排在右侧。
    // 注意不能只按「当前活动路径」推排：物理屏可能被系统或上一次会话留在
    // 未激活状态，那样配置里根本没有它，扩展会退化成虚拟屏单屏（物理屏黑屏、
    // 遮罩层无屏可盖）。所以先应用系统「扩展」预设，把所有已连接显示器点亮。
    public static bool ApplyExtend(DisplayInfo vd, int w, int h, int hz, out string detail)
    {
        detail = "";
        string fd;
        if (ForceExtend(out fd))
            Thread.Sleep(800);
        else
            Log.Write("ApplyExtend：系统扩展预设失败，按当前活动路径继续（" + fd + "）");

        DisplayInfo cur = FindVirtualDisplay(3000);
        if (cur == null) cur = vd;

        string modeDetail = "";
        bool modeOk = SetMode(cur.GdiName, w, h, hz, false, out modeDetail);
        if (!modeOk) Log.Write("ApplyExtend 设分辨率失败（先继续拓扑）：" + modeDetail);

        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        int err;
        if (!QueryRaw(QDC_ONLY_ACTIVE_PATHS, out paths, out modes, out err))
        {
            detail = "读取当前拓扑失败（" + err + "）";
            return false;
        }
        int vpidx = FindVirtualPathIndex(paths, cur);
        if (vpidx < 0)
        {
            detail = "未找到虚拟屏活动路径";
            return false;
        }

        uint vmi = paths[vpidx].sourceInfo.modeInfoIdx;
        if (vmi == DISPLAYCONFIG_MODE_IDX_INVALID || vmi >= (uint)modes.Length)
        {
            detail = "虚拟屏源模式索引无效";
            return false;
        }
        modes[vmi].sourceMode.position.x = 0;
        modes[vmi].sourceMode.position.y = 0;
        uint cursorX = modes[vmi].sourceMode.width;

        for (int i = 0; i < paths.Length; i++)
        {
            if (i == vpidx) continue;
            // 与虚拟屏共用源的克隆路径：重排会互相覆盖，跳过
            if (SameSource(paths[i], paths[vpidx]))
            {
                Log.Write("ApplyExtend：检测到与虚拟屏共享源的克隆路径，跳过重排");
                continue;
            }
            uint si = paths[i].sourceInfo.modeInfoIdx;
            if (si == DISPLAYCONFIG_MODE_IDX_INVALID || si >= (uint)modes.Length) continue;
            modes[si].sourceMode.position.x = (int)cursorX;
            modes[si].sourceMode.position.y = 0;
            cursorX += modes[si].sourceMode.width;
        }

        int rc = ValidateAndApply(paths, modes);
        if (rc != 0)
        {
            detail = "设置扩展拓扑失败（代码 " + rc + "）" + (modeOk ? "" : "；" + modeDetail);
            Log.Write("ApplyExtend SetDisplayConfig rc=" + rc);
            return false;
        }

        Thread.Sleep(400);
        if (!modeOk)
        {
            DisplayInfo again = FindVirtualDisplay(3000);
            if (again != null) modeOk = SetMode(again.GdiName, w, h, hz, false, out modeDetail);
        }

        int virt = 0, phys = 0;
        foreach (DisplayInfo di in GetActiveDisplays())
        {
            if (di.IsVirtual) virt++;
            else phys++;
        }
        Log.Write("扩展拓扑结果：虚拟屏 " + virt + " 台，物理屏 " + phys + " 台");
        if (phys == 0)
        {
            Log.Write("警告：物理屏不在活动拓扑中（可能断电、休眠或信号线未连接）");
            detail = "物理屏未点亮（检查显示器电源/信号线）";
        }
        else
        {
            detail = modeOk ? modeDetail : ("拓扑已扩展，但分辨率未生效：" + modeDetail);
        }
        return true;
    }

    // 仅通过系统预设拓扑恢复扩展（作为兜底）
    public static bool ForceExtend(out string detail)
    {
        detail = "";
        // ALLOW_CHANGES 只能与 SUPPLIED 搭配，纯拓扑形式会报 87
        int rc = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
        if (rc != 0)
        {
            detail = "恢复扩展拓扑失败（代码 " + rc + "）";
            Log.Write("ForceExtend rc=" + rc);
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------
    //  分辨率
    // ------------------------------------------------------------------
    static DEVMODE NewDevMode()
    {
        DEVMODE dm = new DEVMODE();
        dm.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
        dm.dmDeviceName = "";
        dm.dmFormName = "";
        return dm;
    }

    public static bool SetMode(string gdiName, int w, int h, int hz, bool makePrimary, out string detail)
    {
        detail = "";
        if (string.IsNullOrEmpty(gdiName))
        {
            detail = "找不到虚拟屏的显示设备名";
            return false;
        }

        DEVMODE dm = NewDevMode();
        DEVMODE best = NewDevMode();
        bool found = false;
        int bestDelta = int.MaxValue;
        for (int i = 0; EnumDisplaySettings(gdiName, i, ref dm); i++)
        {
            if (dm.dmPelsWidth == (uint)w && dm.dmPelsHeight == (uint)h)
            {
                int delta = Math.Abs((int)dm.dmDisplayFrequency - hz);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = dm;
                    found = true;
                }
                if (delta == 0) break;
            }
            dm = NewDevMode();
        }

        if (!found)
        {
            detail = "虚拟屏未提供 " + w + "x" + h + " 模式（自定义分辨率可能需要重新插拔虚拟屏）";
            Log.Write("SetMode: no mode " + w + "x" + h + " on " + gdiName);
            return false;
        }

        best.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
        best.dmPelsWidth = (uint)w;
        best.dmPelsHeight = (uint)h;
        best.dmDisplayFrequency = (uint)hz;
        if (makePrimary)
        {
            best.dmFields |= DM_POSITION;
            best.dmPositionX = 0;
            best.dmPositionY = 0;
        }

        uint flags = CDS_UPDATEREGISTRY | (makePrimary ? CDS_SET_PRIMARY : 0);
        int rc = ChangeDisplaySettingsEx(gdiName, ref best, IntPtr.Zero, flags, IntPtr.Zero);
        if (rc != 0)
        {
            detail = "切换分辨率失败（代码 " + rc + "）";
            Log.Write("SetMode ChangeDisplaySettingsEx rc=" + rc + " " + w + "x" + h + "@" + hz);
            return false;
        }

        Thread.Sleep(250);
        DEVMODE cur = NewDevMode();
        if (EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref cur))
        {
            detail = "实际模式 " + cur.dmPelsWidth + "x" + cur.dmPelsHeight + "@" + cur.dmDisplayFrequency
                + "Hz（目标 " + w + "x" + h + "@" + hz + "）";
            if (cur.dmPelsWidth != (uint)w || cur.dmPelsHeight != (uint)h)
                Log.Write("SetMode verify mismatch: " + detail);
        }
        return true;
    }

    // ------------------------------------------------------------------
    //  拓扑快照（二进制文件，崩溃恢复用）
    // ------------------------------------------------------------------
    const string SnapshotMagic = "MSG1";

    public static bool SnapshotExists()
    {
        return File.Exists(Config.SnapshotPath);
    }

    public static bool SaveSnapshot(out string detail)
    {
        detail = "";
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        int err;
        if (!QueryRaw(QDC_ONLY_ACTIVE_PATHS, out paths, out modes, out err))
        {
            detail = "读取当前显示拓扑失败（" + err + "）";
            return false;
        }
        try
        {
            int pathSize = Marshal.SizeOf(typeof(DISPLAYCONFIG_PATH_INFO));
            int modeSize = Marshal.SizeOf(typeof(DISPLAYCONFIG_MODE_INFO));
            using (FileStream fs = new FileStream(Config.SnapshotPath + ".tmp", FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write(SnapshotMagic);
                bw.Write(1); // 版本
                bw.Write(paths.Length);
                bw.Write(modes.Length);
                bw.Write(pathSize);
                bw.Write(modeSize);
                IntPtr buf = Marshal.AllocHGlobal(pathSize);
                try
                {
                    foreach (DISPLAYCONFIG_PATH_INFO p in paths)
                    {
                        Marshal.StructureToPtr(p, buf, false);
                        byte[] bytes = new byte[pathSize];
                        Marshal.Copy(buf, bytes, 0, pathSize);
                        bw.Write(bytes);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }

                buf = Marshal.AllocHGlobal(modeSize);
                try
                {
                    foreach (DISPLAYCONFIG_MODE_INFO m in modes)
                    {
                        Marshal.StructureToPtr(m, buf, false);
                        byte[] bytes = new byte[modeSize];
                        Marshal.Copy(buf, bytes, 0, modeSize);
                        bw.Write(bytes);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            string tmp = Config.SnapshotPath + ".tmp";
            if (File.Exists(Config.SnapshotPath)) File.Replace(tmp, Config.SnapshotPath, null);
            else File.Move(tmp, Config.SnapshotPath);
            Log.Write("拓扑快照已保存：" + paths.Length + " 条路径，" + modes.Length + " 条模式");
            return true;
        }
        catch (Exception ex)
        {
            detail = "保存拓扑快照失败：" + ex.Message;
            return false;
        }
    }

    static bool LoadSnapshot(out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes, out string detail)
    {
        paths = null;
        modes = null;
        detail = "";
        try
        {
            using (FileStream fs = new FileStream(Config.SnapshotPath, FileMode.Open, FileAccess.Read))
            using (BinaryReader br = new BinaryReader(fs))
            {
                string magic = br.ReadString();
                int ver = br.ReadInt32();
                int pathCount = br.ReadInt32();
                int modeCount = br.ReadInt32();
                int pathSize = br.ReadInt32();
                int modeSize = br.ReadInt32();
                if (magic != SnapshotMagic || ver != 1 || pathCount < 0 || pathCount > 512
                    || modeCount < 0 || modeCount > 1024
                    || pathSize != Marshal.SizeOf(typeof(DISPLAYCONFIG_PATH_INFO))
                    || modeSize != Marshal.SizeOf(typeof(DISPLAYCONFIG_MODE_INFO)))
                {
                    detail = "快照文件格式不符";
                    return false;
                }
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                IntPtr buf = Marshal.AllocHGlobal(Math.Max(pathSize, modeSize));
                try
                {
                    for (int i = 0; i < pathCount; i++)
                    {
                        byte[] bytes = br.ReadBytes(pathSize);
                        Marshal.Copy(bytes, 0, buf, pathSize);
                        paths[i] = (DISPLAYCONFIG_PATH_INFO)Marshal.PtrToStructure(buf, typeof(DISPLAYCONFIG_PATH_INFO));
                    }
                    for (int i = 0; i < modeCount; i++)
                    {
                        byte[] bytes = br.ReadBytes(modeSize);
                        Marshal.Copy(bytes, 0, buf, modeSize);
                        modes[i] = (DISPLAYCONFIG_MODE_INFO)Marshal.PtrToStructure(buf, typeof(DISPLAYCONFIG_MODE_INFO));
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
                return true;
            }
        }
        catch (Exception ex)
        {
            detail = "读取快照失败：" + ex.Message;
            return false;
        }
    }

    public static bool RestoreSnapshot(out string detail)
    {
        detail = "";
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        string loadDetail;
        if (!LoadSnapshot(out paths, out modes, out loadDetail))
        {
            detail = loadDetail;
            return false;
        }

        int rc = ValidateAndApply(paths, modes);
        if (rc != 0)
        {
            Log.Write("RestoreSnapshot SetDisplayConfig rc=" + rc);
            string d2;
            if (ForceExtend(out d2))
            {
                detail = "快照还原失败（代码 " + rc + "），已回退到扩展拓扑";
                return true; // 显示器至少是亮的
            }
            detail = "快照还原失败（代码 " + rc + "）";
            return false;
        }
        Log.Write("拓扑快照已还原");
        return true;
    }

    public static void DeleteSnapshot()
    {
        try { if (File.Exists(Config.SnapshotPath)) File.Delete(Config.SnapshotPath); } catch { }
        try { if (File.Exists(Config.SnapshotPath + ".tmp")) File.Delete(Config.SnapshotPath + ".tmp"); } catch { }
    }

    // 自检用：保存 → 读回校验 → 删除（不应用到系统）
    public static bool SnapshotRoundtrip(out string detail)
    {
        detail = "";
        string d;
        if (!SaveSnapshot(out d)) { detail = d; return false; }
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        bool ok = LoadSnapshot(out paths, out modes, out d);
        if (ok) detail = "保存/读取成功（" + paths.Length + " 条路径，" + modes.Length + " 条模式）";
        else detail = d;
        DeleteSnapshot();
        return ok;
    }

    public static string DescribeDisplays()
    {
        List<DisplayInfo> list = GetActiveDisplays();
        List<string> lines = new List<string>();
        foreach (DisplayInfo d in list)
        {
            lines.Add((d.IsVirtual ? "[虚拟] " : "[物理] ") + (d.FriendlyName.Length > 0 ? d.FriendlyName : "?")
                + "  " + d.GdiName + "  " + d.Width + "x" + d.Height + " @ (" + d.X + "," + d.Y + ")");
        }
        return string.Join("\r\n", lines.ToArray());
    }

    // 诊断：输出活动路径与已连接（targetAvailable）的目标，用于排查扩展拓扑问题
    public static string DumpAllPaths()
    {
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        int err;
        if (!QueryRaw(QDC_ALL_PATHS, out paths, out modes, out err))
            return "QueryDisplayConfig(QDC_ALL_PATHS) 失败：" + err;
        List<string> lines = new List<string>();
        HashSet<string> seenTargets = new HashSet<string>();
        foreach (DISPLAYCONFIG_PATH_INFO p in paths)
        {
            bool active = (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
            if (!active && p.targetInfo.targetAvailable == 0) continue;
            string tkey = p.targetInfo.adapterId.LowPart + ":" + p.targetInfo.id;
            if (!active && !seenTargets.Add(tkey)) continue;
            string gdi = "?";
            DISPLAYCONFIG_SOURCE_DEVICE_NAME src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            src.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            src.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
            src.header.adapterId = p.sourceInfo.adapterId;
            src.header.id = p.sourceInfo.id;
            if (DisplayConfigGetDeviceInfo(ref src) == 0 && src.viewGdiDeviceName != null)
                gdi = src.viewGdiDeviceName;
            string name = "?";
            string devPath = "";
            DISPLAYCONFIG_TARGET_DEVICE_NAME tgt = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            tgt.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            tgt.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
            tgt.header.adapterId = p.targetInfo.adapterId;
            tgt.header.id = p.targetInfo.id;
            if (DisplayConfigGetDeviceInfo(ref tgt) == 0)
            {
                name = tgt.monitorFriendlyDeviceName ?? "?";
                devPath = tgt.monitorDevicePath ?? "";
            }
            string pos = "";
            uint si = p.sourceInfo.modeInfoIdx;
            if (si != DISPLAYCONFIG_MODE_IDX_INVALID && si < (uint)modes.Length)
            {
                if (modes[si].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                {
                    pos = "  " + modes[si].sourceMode.width + "x" + modes[si].sourceMode.height
                        + " @ (" + modes[si].sourceMode.position.x + "," + modes[si].sourceMode.position.y + ")";
                }
            }
            lines.Add((active ? "[活动] " : "[已连接未激活] ")
                + (IsVirtualName(name, devPath) ? "[虚拟] " : "[物理] ")
                + name + "  " + gdi + "  S" + p.sourceInfo.id + "→T" + p.targetInfo.id + pos);
        }
        return string.Join("\r\n", lines.ToArray());
    }
}
