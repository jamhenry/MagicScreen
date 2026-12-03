// ============================================================================
//  ShieldOverlay —— 物理屏遮罩层（纯色 / 自定义图片 / 场景预设）
//  遮罩方案期间铺在全部显示器上：本地只能看到遮罩，真实桌面仍可正常操作。
//  遮罩窗口对屏幕捕获不可见（WDA_EXCLUDEFROMCAPTURE），远程看到的是遮罩
//  下面的真实桌面；鼠标穿透（WS_EX_TRANSPARENT），远程点击直达下层窗口。
//  场景预设 = 内置底图（嵌入资源）+ 运行时绘制的文字层，时钟 / 倒计时 /
//  任务时长每秒刷新（1 秒定时器 + 局部失效重绘）。
//  图片强制去透明（先铺所选底色），按"填满并保持比例"（cover）绘制。
//  窗口由 UI 线程创建/销毁，后台线程通过 MainForm 句柄封送。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

public static class ShieldOverlay
{
    static readonly object gate = new object();
    static Control invoker;
    static readonly List<ShieldForm> forms = new List<ShieldForm>();
    static string formKey = "";
    static bool wanted;
    static Bitmap image;
    static bool imageShared;           // true = 预设缓存位图，禁止 Dispose
    static Color backColor = Color.Black;
    static HashSet<string> skipGdi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static int progress;
    static int required = 5;
    static string progressKey = "Z";

    // ---- 场景预设运行时状态 ----
    static OverlayPreset preset;
    static DateTime? awayUntil;        // 暂时离开：预计返回时刻
    static DateTime? taskStart;        // 本地任务：开始计时时刻
    static System.Windows.Forms.Timer tick;
    static readonly Dictionary<string, Bitmap> presetCache =
        new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    static readonly CultureInfo zh = CultureInfo.GetCultureInfo("zh-CN");

    public static void SetInvoker(Control c) { invoker = c; }

    // 后台线程调用：加载素材后封送到 UI 线程建窗
    public static void Show(Config cfg, HashSet<string> virtualGdi)
    {
        OverlayPreset pre = cfg.OverlayMode == 2 ? OverlayPresets.Find(cfg.OverlayPreset) : null;
        Color bg = ParseColor(cfg.OverlayColor);
        Bitmap bmp = null;
        bool shared = false;
        if (pre != null)
        {
            bmp = GetPresetBitmap(pre);
            shared = bmp != null;
        }
        else if (cfg.OverlayMode == 1)
        {
            bmp = LoadImage(cfg.OverlayImage);
        }
        DateTime? au = null, ts = null;
        if (pre != null)
        {
            if (pre.Id == "away") au = DateTime.Now.AddMinutes(cfg.AwayMinutes);
            else if (pre.Id == "task") ts = DateTime.Now;
        }
        lock (gate)
        {
            if (image != null && !imageShared) image.Dispose();
            image = bmp;
            imageShared = shared;
            backColor = bg;
            preset = pre;
            awayUntil = au;
            taskStart = ts;
            skipGdi = virtualGdi ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            wanted = true;
        }
        Log.Write("遮罩层：" + StyleText(pre, cfg));
        RunOnUi(delegate { Rebuild(); EnsureTick(); });
    }

    // 遮罩可见期间切换场景（托盘快捷切换）：分钟数仅对 away 生效
    public static void ChangePreset(OverlayPreset pre, int awayMinutes)
    {
        if (pre == null) return;
        Bitmap bmp = GetPresetBitmap(pre);
        lock (gate)
        {
            if (!wanted) return;
            if (image != null && !imageShared) image.Dispose();
            image = bmp;
            imageShared = bmp != null;
            preset = pre;
            awayUntil = pre.Id == "away"
                ? DateTime.Now.AddMinutes(awayMinutes > 0 ? awayMinutes : 30)
                : (DateTime?)null;
            taskStart = pre.Id == "task" ? DateTime.Now : (DateTime?)null;
        }
        Log.Write("遮罩层切换场景：" + pre.Name);
        RunOnUi(delegate
        {
            DestroyForms();
            Rebuild();
            EnsureTick();
        });
    }

    public static void Hide()
    {
        lock (gate)
        {
            wanted = false;
            preset = null;
            awayUntil = null;
            taskStart = null;
        }
        RunOnUi(delegate
        {
            DestroyForms();
            StopTick();
            lock (gate)
            {
                progress = 0;
                if (image != null)
                {
                    if (!imageShared) image.Dispose();
                    image = null;
                    imageShared = false;
                }
            }
        });
    }

    // 看门狗周期调用（后台线程）：重申尺寸/置顶，屏幕变化时重建
    public static void Reassert()
    {
        RunOnUi(delegate { if (wanted) Rebuild(); });
    }

    public static void SetProgress(int count, int total, string key)
    {
        lock (gate) { progress = count; required = total; progressKey = key ?? "Z"; }
        RunOnUi(delegate { InvalidateAll(); });
    }

    public static void ClearProgress()
    {
        lock (gate) progress = 0;
        RunOnUi(delegate { InvalidateAll(); });
    }

    static string StyleText(OverlayPreset pre, Config cfg)
    {
        if (pre != null) return "场景 " + pre.Name;
        if (cfg.OverlayMode == 1 && !string.IsNullOrEmpty(cfg.OverlayImage))
            return "图片 " + cfg.OverlayImage;
        return "纯色 " + cfg.OverlayColor;
    }

    // ------------------------------------------------------------------
    //  动态刷新（UI 线程）
    // ------------------------------------------------------------------
    static void EnsureTick()
    {
        bool need = wanted && preset != null && preset.Id != "remote";
        if (need)
        {
            if (tick == null)
            {
                tick = new System.Windows.Forms.Timer();
                tick.Interval = 1000;
                tick.Tick += delegate { InvalidateDynamicAll(); };
            }
            if (!tick.Enabled) tick.Start();
        }
        else StopTick();
    }

    static void StopTick()
    {
        if (tick != null && tick.Enabled) tick.Stop();
    }

    static void InvalidateDynamicAll()
    {
        foreach (ShieldForm f in forms)
            if (!f.IsDisposed) f.InvalidateDynamic();
    }

    // ------------------------------------------------------------------
    //  UI 线程部分
    // ------------------------------------------------------------------
    static void RunOnUi(Action a)
    {
        Control c = invoker;
        if (c == null || c.IsDisposed) return;
        try
        {
            if (c.InvokeRequired) c.BeginInvoke(a);
            else a();
        }
        catch { }
    }

    static void Rebuild()
    {
        if (!wanted) { DestroyForms(); return; }

        List<Screen> targets = new List<Screen>();
        foreach (Screen s in Screen.AllScreens)
            if (!skipGdi.Contains(s.DeviceName)) targets.Add(s);

        string key = "";
        foreach (Screen s in targets) key += s.DeviceName + "|" + s.Bounds + ";";
        if (key == formKey)
        {
            // 组合没变：重申覆盖范围与置顶层
            foreach (ShieldForm f in forms)
            {
                if (f.IsDisposed) continue;
                Screen sc = Screen.FromControl(f);
                if (sc != null && f.Bounds != sc.Bounds) f.Bounds = sc.Bounds;
                SetTopmost(f);
                if (!f.Visible) f.Show();
            }
            return;
        }

        DestroyForms();
        formKey = key;
        if (targets.Count == 0)
        {
            Log.Write("遮罩层：没有可覆盖的物理屏（0 块）");
            return;
        }

        Bitmap bmp;
        Color bg;
        OverlayPreset pre;
        lock (gate) { bmp = image; bg = backColor; pre = preset; }
        Log.Write("遮罩层窗口：" + targets.Count + " 块屏");
        foreach (Screen s in targets)
        {
            ShieldForm f = new ShieldForm(bmp, bg, pre);
            f.Bounds = s.Bounds;
            f.Show();
            // 显示后 DWM 才有重定向表面，此时设置捕获排除才可靠
            ExcludeFromCapture(f.Handle);
            forms.Add(f);
        }
    }

    static void DestroyForms()
    {
        ShieldForm.AllClosing = true;
        foreach (ShieldForm f in forms)
        {
            try { if (!f.IsDisposed) f.Dispose(); } catch { }
        }
        forms.Clear();
        ShieldForm.AllClosing = false;
        formKey = "";
    }

    static void InvalidateAll()
    {
        foreach (ShieldForm f in forms) if (!f.IsDisposed) f.Invalidate();
    }

    static void SetTopmost(Form f)
    {
        try
        {
            if (!f.IsHandleCreated) return;
            SetWindowPos(f.Handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
        }
        catch { }
    }

    static Color ParseColor(string s)
    {
        try { return ColorTranslator.FromHtml(Config.NormalizeColor(s)); }
        catch { return Color.Black; }
    }

    // 预设底图：嵌入资源，解码一次后缓存共享（切换场景不重复加载）
    static Bitmap GetPresetBitmap(OverlayPreset pre)
    {
        if (string.IsNullOrEmpty(pre.Resource)) return null;
        lock (presetCache)
        {
            Bitmap cached;
            if (presetCache.TryGetValue(pre.Resource, out cached)) return cached;
        }
        try
        {
            using (Stream s = typeof(ShieldOverlay).Assembly
                .GetManifestResourceStream(pre.Resource))
            {
                if (s == null)
                {
                    Log.Write("预设底图缺失：" + pre.Resource + "（回退纯色）");
                    return null;
                }
                using (Image src = Image.FromStream(s))
                {
                    Bitmap bmp = ToOpaque(src);
                    lock (presetCache) presetCache[pre.Resource] = bmp;
                    return bmp;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("预设底图加载失败：" + ex.Message + "（回退纯色）");
            return null;
        }
    }

    // 设置页预览用：共享缓存，调用方不得释放返回的位图
    public static Bitmap GetPreviewBitmap(string presetId)
    {
        OverlayPreset pre = OverlayPresets.Find(presetId);
        return pre != null ? GetPresetBitmap(pre) : null;
    }

    static Bitmap LoadImage(string fileName)
    {
        try
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string path = Path.Combine(Config.DirPath, fileName);
            if (!File.Exists(path))
            {
                Log.Write("遮罩图片不存在：" + path + "（回退纯色）");
                return null;
            }
            using (Image src = Image.FromFile(path))
                return ToOpaque(src);
        }
        catch (Exception ex)
        {
            Log.Write("遮罩图片加载失败：" + ex.Message + "（回退纯色）");
            return null;
        }
    }

    // 24bpp 无 alpha：透明区域垫黑，避免透出桌面
    static Bitmap ToOpaque(Image src)
    {
        int w = src.Width, h = src.Height;
        double cap = 8192.0 / Math.Max(w, h);
        if (cap < 1.0)
        {
            w = Math.Max(1, (int)(w * cap));
            h = Math.Max(1, (int)(h * cap));
        }
        Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, new Rectangle(0, 0, w, h));
        }
        return bmp;
    }

    // ------------------------------------------------------------------
    //  Win32
    // ------------------------------------------------------------------
    static readonly IntPtr HWND_TOPMOST = (IntPtr)(-1);
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    static bool captureExclusionLogged;
    static bool captureMonitorLogged;
    static bool captureFailLogged;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    // 让窗口对屏幕捕获不可见：Win10 2004+ 捕获时直接透出下层内容；
    // 旧系统退化为黑块（WDA_MONITOR），至少不泄露遮罩样式
    public static void ExcludeFromCapture(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            if (SetWindowDisplayAffinity(hwnd, 0x11)) // WDA_EXCLUDEFROMCAPTURE
            {
                if (!captureExclusionLogged)
                {
                    captureExclusionLogged = true;
                    Log.Write("遮罩层：已从屏幕捕获中排除（本地可见，远程透出下层桌面）");
                }
                return;
            }
            int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            if (SetWindowDisplayAffinity(hwnd, 0x01) && !captureMonitorLogged) // WDA_MONITOR
            {
                captureMonitorLogged = true;
                Log.Write("遮罩层：系统不支持捕获排除，已退化为捕获黑块（WDA_MONITOR）");
                return;
            }
            if (!captureFailLogged)
            {
                captureFailLogged = true;
                Log.Write("遮罩层：捕获排除设置失败（错误 " + err + "），远程端可能直接看到遮罩");
            }
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // ------------------------------------------------------------------
    //  单屏遮罩窗口
    // ------------------------------------------------------------------
    class ShieldForm : Form
    {
        public static bool AllClosing;

        readonly Bitmap image;
        readonly Color color;
        readonly OverlayPreset pre;

        public ShieldForm(Bitmap imageBmp, Color backColor, OverlayPreset preset)
        {
            image = imageBmp;
            color = backColor;
            pre = preset;

            Text = "MagicScreen Overlay";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = backColor;
            Cursor = Cursors.Default;
            ImeMode = ImeMode.Disable;
            DoubleBuffered = true;
        }

        // 工具窗口（不进 Alt+Tab）+ 禁止激活 + 鼠标穿透（远程点击直达下层桌面）
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000020;  // WS_EX_TRANSPARENT
                return cp;
            }
        }

        // 吞掉 Win+D 最小化 / Alt+F4；命中测试返回 HTTRANSPARENT 保证点击穿透
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) // WM_NCHITTEST
            {
                m.Result = (IntPtr)(-1); // HTTRANSPARENT
                return;
            }
            if (m.Msg == 0x0112)
            {
                int cmd = m.WParam.ToInt32() & 0xFFF0;
                if (cmd == 0xF020 || cmd == 0xF060) return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!AllClosing) e.Cancel = true;
        }

        // 秒级动态元素（时钟 / 倒计时 / 任务时长）只重绘所在区域
        public void InvalidateDynamic()
        {
            if (pre == null || IsDisposed) return;
            Rectangle r;
            if (pre.Layout == OverlayPresetLayout.Standard)
                r = Band(0.78f, 0.87f);   // 动态行
            else
                r = Band(0.25f, 0.64f);   // 大时钟 + 日期
            Invalidate(r);
        }

        Rectangle Band(float y0, float y1)
        {
            int top = (int)(Height * y0);
            int bot = (int)(Height * y1);
            return new Rectangle(0, Math.Max(0, top), Width, Math.Max(1, bot - top));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(color);
            if (image != null)
            {
                double scale = Math.Max((double)Width / image.Width, (double)Height / image.Height);
                int w = Math.Max(1, (int)(image.Width * scale));
                int h = Math.Max(1, (int)(image.Height * scale));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, (Width - w) / 2, (Height - h) / 2, w, h);
            }
            else if (pre != null)
            {
                DrawGradientBackdrop(g);
            }

            if (pre != null) DrawPreset(g);
            DrawProgress(g);
        }

        // 底图缺失时的兜底：深色冷调对角渐变
        void DrawGradientBackdrop(Graphics g)
        {
            using (LinearGradientBrush b = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Color.FromArgb(12, 16, 23),
                Color.FromArgb(26, 37, 50),
                90f))
            {
                g.FillRectangle(b, 0, 0, Width, Height);
            }
        }

        void DrawPreset(Graphics g)
        {
            float h = Height;
            float cx = Width / 2f;
            DateTime now = DateTime.Now;

            if (pre.Layout == OverlayPresetLayout.Standard)
            {
                DrawStandard(g, h, cx, now);
            }
            else
            {
                DrawClock(g, h, cx, now);
            }
        }

        // 标题 + 分割线 + 副标题 + 动态行 + 角标
        void DrawStandard(Graphics g, float h, float cx, DateTime now)
        {
            float titlePx = h * 0.046f;
            using (Font f = FitFont(g, pre.Title, "Microsoft YaHei UI Light", titlePx, Width * 0.9f))
                DrawTracked(g, pre.Title, f, Color.FromArgb(246, 255, 255, 255),
                    cx, h * 0.285f, titlePx * 0.1f);

            DrawCenterLine(g, cx, h * 0.362f, h * 0.09f,
                Color.FromArgb(200, 255, 255, 255), Math.Max(1f, h * 0.0016f));

            float subPx = h * 0.0205f;
            using (Font f = FitFont(g, pre.Subtitle, "Microsoft YaHei UI Light", subPx, Width * 0.9f))
                DrawTracked(g, pre.Subtitle, f, Color.FromArgb(190, 255, 255, 255),
                    cx, h * 0.418f, subPx * 0.1f);

            float dynPx = h * 0.0185f;
            string dyn = DynamicText(now);
            if (dyn.Length > 0)
            {
                using (Font f = FitFont(g, dyn, "Microsoft YaHei UI Light", dynPx, Width * 0.9f))
                {
                    float y = h * 0.825f;
                    if (pre.Dot)
                    {
                        float textW = g.MeasureString(dyn, f).Width;
                        float dotR = h * 0.0065f;
                        float gap = h * 0.014f;
                        float total = dotR * 2 + gap + textW;
                        using (SolidBrush dot = new SolidBrush(Color.FromArgb(235, 59, 130, 246)))
                            g.FillEllipse(dot, cx - total / 2f, y - dotR, dotR * 2, dotR * 2);
                        using (SolidBrush tb = new SolidBrush(Color.FromArgb(160, 255, 255, 255)))
                            g.DrawString(dyn, f, tb,
                                cx - total / 2f + dotR * 2 + gap,
                                y - g.MeasureString(dyn, f).Height / 2f);
                    }
                    else
                    {
                        DrawTracked(g, dyn, f, Color.FromArgb(160, 255, 255, 255),
                            cx, y, dynPx * 0.1f);
                    }
                }
            }

            DrawCaption(g, h, cx);
        }

        // 待机中：小标题 + 大时钟 + 日期 + 副标题
        void DrawClock(Graphics g, float h, float cx, DateTime now)
        {
            if (pre.Title.Length > 0)
            {
                float tPx = h * 0.026f;
                using (Font f = FitFont(g, pre.Title, "Microsoft YaHei UI Light", tPx, Width * 0.9f))
                    DrawTracked(g, pre.Title, f, Color.FromArgb(230, 255, 255, 255),
                        cx, h * 0.20f, tPx * 0.25f);
            }

            float clockPx = h * 0.21f;
            string time = now.ToString("HH:mm");
            using (Font f = FitFont(g, time, "Segoe UI Light", clockPx, Width * 0.62f))
                DrawTracked(g, time, f, Color.FromArgb(245, 255, 255, 255),
                    cx, h * 0.385f, clockPx * 0.02f);

            float datePx = h * 0.023f;
            string date = now.ToString("M月d日 dddd", zh);
            using (Font f = FitFont(g, date, "Microsoft YaHei UI Light", datePx, Width * 0.9f))
                DrawTracked(g, date, f, Color.FromArgb(185, 255, 255, 255),
                    cx, h * 0.548f, datePx * 0.08f);

            float subPx = h * 0.0185f;
            using (Font f = FitFont(g, pre.Subtitle, "Microsoft YaHei UI Light", subPx, Width * 0.9f))
                DrawTracked(g, pre.Subtitle, f, Color.FromArgb(150, 255, 255, 255),
                    cx, h * 0.782f, subPx * 0.1f);

            DrawCaption(g, h, cx);
        }

        string DynamicText(DateTime now)
        {
            if (pre.Id == "away")
            {
                if (!awayUntil.HasValue) return "";
                if (now >= awayUntil.Value) return "预计返回时间已过，马上回来";
                int secs = (int)Math.Ceiling((awayUntil.Value - now).TotalSeconds);
                int mins = secs / 60, ss = secs % 60;
                string eta = "预计 " + awayUntil.Value.ToString("HH:mm") + " 回来 · 还有 ";
                return mins > 0
                    ? eta + mins + " 分 " + ss.ToString("00") + " 秒"
                    : eta + ss + " 秒";
            }
            if (pre.Id == "task")
            {
                if (!taskStart.HasValue) return "";
                int secs = (int)Math.Max(0, (now - taskStart.Value).TotalSeconds);
                int hh = secs / 3600, mm = (secs % 3600) / 60, ss = secs % 60;
                return hh > 0
                    ? "已运行 " + hh + " 小时 " + mm.ToString("00") + " 分 " + ss.ToString("00") + " 秒"
                    : "已运行 " + mm + " 分 " + ss.ToString("00") + " 秒";
            }
            if (pre.Id == "remote") return "远程会话进行中";
            return "";
        }

        void DrawCaption(Graphics g, float h, float cx)
        {
            float capPx = h * 0.0125f;
            using (Font f = MakeFont("Segoe UI", capPx))
                DrawTracked(g, "MAGICSCREEN", f, Color.FromArgb(120, 255, 255, 255),
                    cx, h * 0.94f, capPx * 0.55f);
        }

        // 连按进度（本地也能看到；远控端由 OSD 浮层显示）
        void DrawProgress(Graphics g)
        {
            int count, total;
            string key;
            lock (gate) { count = progress; total = required; key = progressKey; }
            if (count <= 0) return;

            int d = 16, gap = 14;
            int x = (Width - (total * d + (total - 1) * gap)) / 2;
            int y = pre != null ? (int)(Height * 0.895) : Height - 60;
            using (SolidBrush white = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
            {
                for (int i = 0; i < total; i++)
                    g.FillEllipse(i < count ? white : dim, x + i * (d + gap), y, d, d);
            }
            using (Font f = new Font("Microsoft YaHei UI", 10f))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
            {
                string tip = "连按 " + key + " 键解除";
                SizeF tipSize = g.MeasureString(tip, f);
                g.DrawString(tip, f, tb, (Width - tipSize.Width) / 2, y - 28);
            }
        }
    }

    // ------------------------------------------------------------------
    //  文字绘制助手
    // ------------------------------------------------------------------
    static Font MakeFont(string family, float pixelSize)
    {
        try { return new Font(family, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel); }
        catch { return new Font("Microsoft YaHei UI", pixelSize, FontStyle.Regular, GraphicsUnit.Pixel); }
    }

    // 超宽时按比例缩小字号，保证在窄屏 / 竖屏上不裁切
    static Font FitFont(Graphics g, string text, string family, float pixelSize, float maxWidth)
    {
        Font f = MakeFont(family, pixelSize);
        if (string.IsNullOrEmpty(text)) return f;
        float w = g.MeasureString(text, f).Width;
        if (w > maxWidth && w > 0f)
        {
            float np = Math.Max(8f, pixelSize * maxWidth / w);
            f.Dispose();
            f = MakeFont(family, np);
        }
        return f;
    }

    // 带字距的居中绘制（GDI+ 无原生字距，逐字排布）
    static void DrawTracked(Graphics g, string text, Font font, Color color,
        float centerX, float centerY, float tracking)
    {
        if (string.IsNullOrEmpty(text)) return;
        StringFormat sf = StringFormat.GenericTypographic;
        float total = 0f;
        for (int i = 0; i < text.Length; i++)
            total += g.MeasureString(text[i].ToString(), font, PointF.Empty, sf).Width
                + (i > 0 ? tracking : 0f);
        float y = centerY - g.MeasureString(text, font, PointF.Empty, sf).Height / 2f;
        float x = centerX - total / 2f;
        using (SolidBrush b = new SolidBrush(color))
        {
            for (int i = 0; i < text.Length; i++)
            {
                string ch = text[i].ToString();
                g.DrawString(ch, font, b, x, y, sf);
                x += g.MeasureString(ch, font, PointF.Empty, sf).Width + tracking;
            }
        }
    }

    static void DrawCenterLine(Graphics g, float cx, float y, float width, Color color, float thickness)
    {
        using (Pen p = new Pen(color, thickness))
            g.DrawLine(p, cx - width / 2f, y, cx + width / 2f, y);
    }
}
