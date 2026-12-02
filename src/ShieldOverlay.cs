// ============================================================================
//  ShieldOverlay —— 物理屏遮罩层（纯色 / 自定义图片）
//  遮罩方案期间铺在全部显示器上：本地只能看到遮罩，真实桌面仍可正常操作。
//  遮罩窗口对屏幕捕获不可见（WDA_EXCLUDEFROMCAPTURE），远程看到的是遮罩
//  下面的真实桌面；鼠标穿透（WS_EX_TRANSPARENT），远程点击直达下层窗口。
//  图片强制去透明（先铺所选底色），按"填满并保持比例"（cover）绘制。
//  窗口由 UI 线程创建/销毁，后台线程通过 MainForm 句柄封送。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

public static class ShieldOverlay
{
    static readonly object gate = new object();
    static Control invoker;
    static readonly List<Form> forms = new List<Form>();
    static string formKey = "";
    static bool wanted;
    static Bitmap image;
    static Color backColor = Color.Black;
    static HashSet<string> skipGdi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static int progress;
    static int required = 5;
    static string progressKey = "Z";

    public static void SetInvoker(Control c) { invoker = c; }

    // 后台线程调用：加载素材后封送到 UI 线程建窗
    public static void Show(Config cfg, HashSet<string> virtualGdi)
    {
        Color bg = ParseColor(cfg.OverlayColor);
        Bitmap bmp = cfg.OverlayMode == 1 ? LoadImage(cfg.OverlayImage) : null;
        lock (gate)
        {
            if (image != null && image != bmp) image.Dispose();
            image = bmp;
            backColor = bg;
            skipGdi = virtualGdi ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            wanted = true;
        }
        Log.Write("遮罩层：" + (bmp != null ? "图片 " + cfg.OverlayImage : "纯色 " + cfg.OverlayColor));
        RunOnUi(delegate { Rebuild(); });
    }

    public static void Hide()
    {
        lock (gate) wanted = false;
        RunOnUi(delegate
        {
            DestroyForms();
            lock (gate)
            {
                progress = 0;
                if (image != null) { image.Dispose(); image = null; }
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
            foreach (Form f in forms)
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
        lock (gate) { bmp = image; bg = backColor; }
        Log.Write("遮罩层窗口：" + targets.Count + " 块屏");
        foreach (Screen s in targets)
        {
            ShieldForm f = new ShieldForm(bmp, bg);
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
        foreach (Form f in forms)
        {
            try { if (!f.IsDisposed) f.Dispose(); } catch { }
        }
        forms.Clear();
        ShieldForm.AllClosing = false;
        formKey = "";
    }

    static void InvalidateAll()
    {
        foreach (Form f in forms) if (!f.IsDisposed) f.Invalidate();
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
            {
                int w = src.Width, h = src.Height;
                double cap = 8192.0 / Math.Max(w, h);
                if (cap < 1.0)
                {
                    w = Math.Max(1, (int)(w * cap));
                    h = Math.Max(1, (int)(h * cap));
                }
                // 24bpp 无 alpha：透明区域垫黑，避免透出桌面
                Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, new Rectangle(0, 0, w, h));
                }
                return bmp;
            }
        }
        catch (Exception ex)
        {
            Log.Write("遮罩图片加载失败：" + ex.Message + "（回退纯色）");
            return null;
        }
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

        public ShieldForm(Bitmap imageBmp, Color backColor)
        {
            image = imageBmp;
            color = backColor;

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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(color);
            if (image != null)
            {
                double scale = Math.Max((double)Width / image.Width, (double)Height / image.Height);
                int w = Math.Max(1, (int)(image.Width * scale));
                int h = Math.Max(1, (int)(image.Height * scale));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, (Width - w) / 2, (Height - h) / 2, w, h);
            }

            int count, total;
            string key;
            lock (gate) { count = progress; total = required; key = progressKey; }
            if (count <= 0) return;
            // 本地也能看到连按进度（远控端由 OSD 浮层显示）
            int d = 16, gap = 14;
            int x = (Width - (total * d + (total - 1) * gap)) / 2;
            int y = Height - 60;
            using (SolidBrush white = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
            {
                for (int i = 0; i < total; i++)
                    g.FillEllipse(i < count ? white : dim, x + i * (d + gap), y, d, d);
            }
            using (Font f = new Font("Microsoft YaHei UI", 10f))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
                g.DrawString("连按 " + key + " 键解除", f, tb,
                    x - 4, y - 28);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // 焦点理论上拿不到（NOACTIVATE），保险起见不响应
            base.OnKeyDown(e);
        }
    }
}
