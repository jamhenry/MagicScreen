// ============================================================================
//  Config —— MagicScreen 配置模型（ini 格式，存放在程序所在目录）
//  分辨率库来自 Parsec VDD 官方规格（driver 0.37+）
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

public class ResMode
{
    public int W, H, Hz;
    public ResMode(int w, int h, int hz) { W = w; H = h; Hz = hz; }
    public override string ToString() { return W + " × " + H + " @ " + Hz + " Hz"; }
}

// 虚拟屏驱动内置支持的所有分辨率和刷新率（Parsec VDD 默认 EDID）
public static class ModeDb
{
    public static readonly ResMode[] Builtins = new ResMode[]
    {
        //  分辨率         刷新率
        new ResMode(4096, 2160, 60),
        new ResMode(3840, 2160, 60),
        new ResMode(3840, 1600, 60),
        new ResMode(3840, 1080, 60),
        new ResMode(3440, 1440, 60),
        new ResMode(3240, 2160, 60),
        new ResMode(3200, 1800, 60),
        new ResMode(3000, 2000, 60),
        new ResMode(2880, 1800, 60),
        new ResMode(2880, 1620, 60),
        new ResMode(2736, 1824, 60),
        new ResMode(2560, 1600, 60),
        new ResMode(2560, 1440, 60),
        new ResMode(2560, 1080, 60),
        new ResMode(2496, 1664, 60),
        new ResMode(2256, 1504, 60),
        new ResMode(2048, 1152, 60),
        new ResMode(1920, 1200, 60),
        new ResMode(1920, 1080, 60),
        new ResMode(1800, 1200, 60),
        new ResMode(1680, 1050, 60),
        new ResMode(1600, 1200, 60),
        new ResMode(1600, 900, 60),
        new ResMode(1440, 900, 60),
        new ResMode(1366, 768, 60),
        new ResMode(1280, 800, 60),
        new ResMode(1280, 720, 60),
    };

    // 支持 24/30/60/144/240 五种刷新率的尺寸
    static readonly HashSet<string> highRefreshSizes = new HashSet<string>
    {
        "4096x2160", "3840x2160", "3840x1600", "3840x1080", "3440x1440",
        "3200x1800", "2880x1620", "2560x1600", "2560x1440", "2560x1080",
        "1920x1080", "1600x1200"
    };
    // 支持 60/144/240 的尺寸
    static readonly HashSet<string> midRefreshSizes = new HashSet<string>
    {
        "2048x1152", "1920x1200", "1680x1050", "1600x900", "1440x900", "1280x800", "1280x720"
    };

    public static int[] RefreshRatesOf(int w, int h)
    {
        string key = w + "x" + h;
        if (highRefreshSizes.Contains(key)) return new int[] { 24, 30, 60, 144, 240 };
        if (midRefreshSizes.Contains(key)) return new int[] { 60, 144, 240 };
        return new int[] { 60 };
    }

    public static bool IsBuiltin(int w, int h)
    {
        string key = w + "x" + h;
        if (key == "1366x768") return true;
        return highRefreshSizes.Contains(key) || midRefreshSizes.Contains(key)
            || key == "3240x2160" || key == "3000x2000" || key == "2880x1800"
            || key == "2736x1824" || key == "2496x1664" || key == "2256x1504"
            || key == "1800x1200";
    }
}

public class Config
{
    // ---- 虚拟屏 ----
    public int  ResWidth   = 1920;
    public int  ResHeight  = 1080;
    public int  Refresh    = 60;

    // ---- 防护方案 ----
    // TopologyMode：0=断开物理屏（独占拓扑，显示器无信号待机）
    //               1=遮罩层（不改拓扑：本地全屏遮盖，遮罩对屏幕捕获不可见，远端照常操作）
    public int  TopologyMode = 1;
    // 遮罩样式：0=纯色（OverlayColor） 1=自定义图片（OverlayImage） 2=场景预设（OverlayPreset）
    public int  OverlayMode = 0;
    public string OverlayColor = "#000000";
    public string OverlayImage = "";       // 图片文件名，相对程序目录（选择时复制为 overlay.ext）
    public string OverlayPreset = "away";  // 场景预设：away/remote/task/standby
    public int AwayMinutes = 30;           // 「暂时离开」默认时长（分钟）
    public List<string> CustomPresets = new List<string>(); // 额外自定义分辨率 "WxH@Hz"，最多 4 个（第 5 个槽留给当前选择）

    // ---- 解除方式 ----
    public string UnlockKey = "Z";               // 连按解除键（单键：字母/数字/F 键等）
    public string Hotkey = "Ctrl+Alt+Shift+F12"; // 备用退出热键
    public int  RequiredPresses = 5;             // 连按解锁键次数
    public int  MaxGapMs = 2000;                 // 连按间隔上限

    // ---- 启动项 ----
    public bool StartMinimized = false;    // 启动时最小化到托盘
    public bool AutoStart = false;         // 开机自启

    // ---- 界面 ----
    // 0=白天 1=夜间 2=跟随系统
    public int ThemeMode = 1;

    public static string DirPath  { get { return AppDomain.CurrentDomain.BaseDirectory; } }
    public static string FilePath { get { return Path.Combine(DirPath, "MagicScreen.ini"); } }
    public static string SnapshotPath { get { return Path.Combine(DirPath, "topology.snapshot"); } }

    static bool ParseBool(string v)
    {
        v = (v ?? "").Trim().ToLowerInvariant();
        return v == "true" || v == "1" || v == "yes" || v == "on";
    }

    public static Config Load()
    {
        Config c = new Config();
        try
        {
            if (File.Exists(FilePath))
            {
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    c.Set(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
                }
            }
        }
        catch { }
        c.Clamp();
        return c;
    }

    void Set(string k, string v)
    {
        int n;
        switch (k.ToLowerInvariant())
        {
            case "reswidth":     if (int.TryParse(v, out n)) ResWidth = n; break;
            case "resheight":    if (int.TryParse(v, out n)) ResHeight = n; break;
            case "refresh":      if (int.TryParse(v, out n)) Refresh = n; break;
            case "topologymode": if (int.TryParse(v, out n)) TopologyMode = n; break;
            case "overlaymode":  if (int.TryParse(v, out n)) OverlayMode = n; break;
            case "overlaycolor": OverlayColor = v; break;
            case "overlayimage": OverlayImage = v; break;
            case "overlaypreset": OverlayPreset = v; break;
            case "awayminutes":  if (int.TryParse(v, out n)) AwayMinutes = n; break;
            case "custompresets":
                CustomPresets.Clear();
                foreach (string p in (v ?? "").Split('|'))
                {
                    string t = p.Trim();
                    if (t.Length > 0 && CustomPresets.Count < 4) CustomPresets.Add(t);
                }
                break;
            case "unlockkey":    UnlockKey = v; break;
            case "hotkey":       Hotkey = v; break;
            case "requiredpresses": if (int.TryParse(v, out n)) RequiredPresses = n; break;
            case "maxgapms":     if (int.TryParse(v, out n)) MaxGapMs = n; break;
            case "startminimized": StartMinimized = ParseBool(v); break;
            case "autostart":    AutoStart = ParseBool(v); break;
            case "thememode":    if (int.TryParse(v, out n)) ThemeMode = n; break;
        }
    }

    public void Save()
    {
        Clamp();
        List<string> lines = new List<string>();
        lines.Add("# MagicScreen 配置文件（可手动编辑）");
        lines.Add("# 虚拟屏分辨率与刷新率");
        lines.Add("ResWidth=" + ResWidth);
        lines.Add("ResHeight=" + ResHeight);
        lines.Add("Refresh=" + Refresh);
        lines.Add("# 防护方案：0=断开物理屏（独占，无信号） 1=遮罩层（仅本地遮盖，不改拓扑）");
        lines.Add("TopologyMode=" + TopologyMode);
        lines.Add("# 遮罩样式：0=纯色 1=自定义图片（图片放在程序目录） 2=场景预设");
        lines.Add("OverlayMode=" + OverlayMode);
        lines.Add("OverlayColor=" + OverlayColor);
        lines.Add("OverlayImage=" + OverlayImage);
        lines.Add("# 场景预设：away=暂时离开 remote=远程协作 task=本地任务运行 standby=待机中");
        lines.Add("OverlayPreset=" + OverlayPreset);
        lines.Add("# 「暂时离开」默认时长（分钟，5-720）");
        lines.Add("AwayMinutes=" + AwayMinutes);
        lines.Add("CustomPresets=" + string.Join("|", CustomPresets.ToArray()));
        lines.Add("# 解除方式");
        lines.Add("UnlockKey=" + UnlockKey);
        lines.Add("Hotkey=" + Hotkey);
        lines.Add("RequiredPresses=" + RequiredPresses);
        lines.Add("MaxGapMs=" + MaxGapMs);
        lines.Add("StartMinimized=" + (StartMinimized ? "true" : "false"));
        lines.Add("AutoStart=" + (AutoStart ? "true" : "false"));
        lines.Add("# 界面主题：0=白天 1=夜间 2=跟随系统");
        lines.Add("ThemeMode=" + ThemeMode);
        string tmp = FilePath + ".tmp";
        try
        {
            File.WriteAllLines(tmp, lines.ToArray(), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    public void Clamp()
    {
        if (ResWidth  < 640) ResWidth = 640;
        if (ResWidth  > 7680) ResWidth = 7680;
        if (ResHeight < 480) ResHeight = 480;
        if (ResHeight > 4320) ResHeight = 4320;
        if (Refresh < 24) Refresh = 24;
        if (Refresh > 240) Refresh = 240;
        if (OverlayMode < 0 || OverlayMode > 2) OverlayMode = 0;
        // 旧配置的 idle（待机钟面）已并入 standby（待机中）
        if (string.Equals(OverlayPreset, "idle", StringComparison.OrdinalIgnoreCase))
            OverlayPreset = "standby";
        if (!OverlayPresets.IsValid(OverlayPreset)) OverlayPreset = "away";
        if (AwayMinutes < 5) AwayMinutes = 5;
        if (AwayMinutes > 720) AwayMinutes = 720;
        if (TopologyMode < 0 || TopologyMode > 1) TopologyMode = 1;
        if (ThemeMode < 0 || ThemeMode > 2) ThemeMode = 1;
        OverlayColor = NormalizeColor(OverlayColor);
        OverlayImage = OverlayImage == null ? "" : Path.GetFileName(OverlayImage.Trim());
        if (RequiredPresses < 2) RequiredPresses = 2;
        if (RequiredPresses > 20) RequiredPresses = 20;
        if (MaxGapMs < 500) MaxGapMs = 500;
        if (MaxGapMs > 10000) MaxGapMs = 10000;
        HotkeyDef hk;
        if (!HotkeyDef.TryParse(Hotkey, out hk)) Hotkey = "Ctrl+Alt+Shift+F12";
        Keys uk;
        if (!UnlockKeyDef.TryParse(UnlockKey, out uk)) UnlockKey = "Z";
        else UnlockKey = uk.ToString();
        // 自定义分辨率去重、校验
        for (int i = CustomPresets.Count - 1; i >= 0; i--)
        {
            int w, h, hz;
            if (!ParsePreset(CustomPresets[i], out w, out h, out hz)) { CustomPresets.RemoveAt(i); continue; }
            string canon = w + "x" + h + "@" + hz;
            CustomPresets[i] = canon;
            for (int j = 0; j < i; j++)
                if (CustomPresets[j] == canon) { CustomPresets.RemoveAt(i); break; }
        }
        while (CustomPresets.Count > 4) CustomPresets.RemoveAt(CustomPresets.Count - 1);
    }

    // "#RRGGBB" 规范化（非法值回退纯黑，去掉 alpha）
    public static string NormalizeColor(string s)
    {
        try
        {
            Color c = ColorTranslator.FromHtml((s ?? "").Trim());
            c = Color.FromArgb(255, c);
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }
        catch { return "#000000"; }
    }

    public static bool ParsePreset(string s, out int w, out int h, out int hz)
    {
        w = h = hz = 0;
        try
        {
            string t = s.Trim().ToLowerInvariant().Replace(" ", "");
            int x1 = t.IndexOf('x');
            int a1 = t.IndexOf('@');
            if (x1 <= 0 || a1 <= x1) return false;
            w = int.Parse(t.Substring(0, x1));
            h = int.Parse(t.Substring(x1 + 1, a1 - x1 - 1));
            hz = int.Parse(t.Substring(a1 + 1));
            return w >= 640 && w <= 7680 && h >= 480 && h <= 4320 && hz >= 24 && hz <= 240;
        }
        catch { return false; }
    }

    // 当前选择是否属于自定义（不在驱动内置列表 = 需要写注册表预设）
    public bool SelectionNeedsPreset()
    {
        if (!ModeDb.IsBuiltin(ResWidth, ResHeight)) return true;
        int[] rates = ModeDb.RefreshRatesOf(ResWidth, ResHeight);
        for (int i = 0; i < rates.Length; i++) if (rates[i] == Refresh) return false;
        return true; // 内置尺寸但刷新率不在支持列表 → 也按自定义处理
    }

    // 需要写入驱动的全部预设（当前选择 + 额外自定义，去重，最多 5）
    public List<string> PresetsToWrite()
    {
        List<string> list = new List<string>();
        if (SelectionNeedsPreset())
            list.Add(ResWidth + "x" + ResHeight + "@" + Refresh);
        foreach (string p in CustomPresets)
            if (!list.Contains(p) && list.Count < 5) list.Add(p);
        return list;
    }
}

// ---------------------------------------------------------------------------
//  全局热键解析：字符串 <-> RegisterHotKey 参数
// ---------------------------------------------------------------------------
public class HotkeyDef
{
    public uint Modifiers;
    public uint Vk;
    public string Text;

    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8;

    public static bool TryParse(string s, out HotkeyDef def)
    {
        def = null;
        if (string.IsNullOrEmpty(s)) return false;
        string[] parts = s.Split('+');
        if (parts.Length < 2) return false;
        uint mods = 0;
        Keys key = Keys.None;
        foreach (string raw in parts)
        {
            string p = raw.Trim();
            string low = p.ToLowerInvariant();
            if (low == "ctrl" || low == "control") mods |= MOD_CONTROL;
            else if (low == "alt") mods |= MOD_ALT;
            else if (low == "shift") mods |= MOD_SHIFT;
            else if (low == "win") mods |= MOD_WIN;
            else
            {
                Keys k;
                if (!Enum.TryParse<Keys>(p, true, out k)) return false;
                if (k == Keys.None || k == Keys.ShiftKey || k == Keys.ControlKey
                    || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) return false;
                if (k == Keys.ProcessKey) return false; // IME 拦截键
                key = k;
            }
        }
        if (key == Keys.None || mods == 0) return false;
        def = new HotkeyDef();
        def.Modifiers = mods;
        def.Vk = (uint)key;
        def.Text = Format(key, mods);
        return true;
    }

    public static string Format(Keys key, uint mods)
    {
        List<string> parts = new List<string>();
        if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts.ToArray());
    }

    public static uint ModsFromKeys(Keys k)
    {
        uint mods = 0;
        if ((k & Keys.Control) != 0) mods |= MOD_CONTROL;
        if ((k & Keys.Alt) != 0) mods |= MOD_ALT;
        if ((k & Keys.Shift) != 0) mods |= MOD_SHIFT;
        return mods;
    }
}

// ---------------------------------------------------------------------------
//  连按解除键：单键解析（字母/数字/F 键/空格等，不含修饰键）
//  配置里存 Keys 枚举名：Z、F8、D5……；显示时数字键还原成 0-9
// ---------------------------------------------------------------------------
public static class UnlockKeyDef
{
    public static bool TryParse(string s, out Keys key)
    {
        key = Keys.None;
        if (string.IsNullOrEmpty(s)) return false;
        s = s.Trim();
        if (s.Length == 1 && s[0] >= '0' && s[0] <= '9')
        {
            key = (Keys)((int)Keys.D0 + (s[0] - '0'));
            return true;
        }
        Keys k;
        if (!Enum.TryParse<Keys>(s, true, out k)) return false;
        if (!IsValid(k)) return false;
        key = k;
        return true;
    }

    public static bool IsValid(Keys k)
    {
        if (k == Keys.None) return false;
        if ((k & Keys.Modifiers) != 0) return false; // Control/Shift/Alt 修饰位
        if (k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu
            || k == Keys.LWin || k == Keys.RWin) return false;
        if (k == Keys.Escape || k == Keys.Enter) return false;
        if (k == Keys.ProcessKey) return false; // 输入法（IME）拦截键，不代表真实按键
        return true;
    }

    public static string Name(Keys k)
    {
        int v = (int)k;
        if (v >= (int)Keys.D0 && v <= (int)Keys.D9)
            return ((char)('0' + (v - (int)Keys.D0))).ToString();
        return k.ToString();
    }
}
