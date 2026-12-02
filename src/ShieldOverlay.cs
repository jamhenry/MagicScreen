// ============================================================================
//  ShieldOverlay —— 物理屏遮罩层（纯色 / 自定义图片）
//  远程模式期间铺在每块物理显示器上：本地只能看到遮罩，真实画面在虚拟屏。
//  图片强制去透明（先铺不透明底色），按"填满并保持比例"（cover）绘制。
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
    static Color color = Color.Black;
    static Bitmap image;
    static HashSet<string> skipGdi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static int progress;
    static int required = 5;
    static string progressKey = "Z";

    public static void SetInvoker(Control c) { invoker = c; }

    // 后台线程调用：加载素材后封送到 UI 线程建窗
    public static void Show(Config cfg, HashSet<string> virtualGdi)
    {
        Color c = ParseColor(cfg.OverlayColor);
        Bitmap bmp = cfg.OverlayMode == 1 ? LoadImage(cfg.OverlayImage) : null;
        lock (gate)
        {
            color = c;
            if (image != null && image != bmp) image.Dispose();
            image = bmp;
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

    public static Color ParseColor(string hex)
    {
        try { return Color.FromArgb(255, ColorTranslator.FromHtml((hex ?? "").Trim())); }
        catch { return Color.Black; }
    }

    public static string ToHex(Color c)
    {
        return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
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
        if (targets.Count == 0) return;

        Color c; Bitmap bmp;
        lock (gate) { c = color; bmp = image; }
        foreach (Screen s in targets)
        {
            ShieldForm f = new ShieldForm(c, bmp);
            f.Bounds = s.Bounds;
            f.Show();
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

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // ------------------------------------------------------------------
    //  单屏遮罩窗口
    // ------------------------------------------------------------------
    class ShieldForm : Form
    {
        public static bool AllClosing;

        readonly Color fill;
        readonly Bitmap image;

        public ShieldForm(Color fillColor, Bitmap imageBmp)
        {
            fill = fillColor;
            image = imageBmp;

            Text = "MagicScreen Overlay";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Black;
            Cursor = Cursors.Default;
            ImeMode = ImeMode.Disable;
            DoubleBuffered = true;
        }

        // 工具窗口（不进 Alt+Tab）+ 禁止点击抢焦点
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
                return cp;
            }
        }

        // 吞掉 Win+D 最小化 / Alt+F4
        protected override void WndProc(ref Message m)
        {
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
            g.Clear(fill);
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
