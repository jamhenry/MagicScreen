// ============================================================================
//  UiKit —— 暗色界面基础控件（自绘：圆角卡片/按钮/开关/下拉/对话框）
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

public static class Theme
{
    // ---- 调色板（随白天/夜间切换，ApplyTheme 统一赋值）----
    public static Color Bg, Card, CardAlt, Control, Border, Text, SubText, Muted,
        Accent, AccentDim, Green, Red, Yellow,
        BtnDisabledFill, BtnDisabledText, ComboDisabled, SelectedFill,
        ToggleOff, ToggleOffHover, DangerFill;

    public static bool IsDark;
    public static Color[] Palette;

    // 顺序：Bg Card CardAlt Control Border Text SubText Muted Accent AccentDim
    //       Green Red Yellow BtnDisabledFill BtnDisabledText ComboDisabled
    //       SelectedFill ToggleOff ToggleOffHover DangerFill
    static readonly Color[] DarkPalette = new Color[]
    {
        Color.FromArgb(15, 17, 21),   Color.FromArgb(25, 29, 36),   Color.FromArgb(32, 36, 44),
        Color.FromArgb(30, 34, 42),   Color.FromArgb(42, 48, 59),   Color.FromArgb(229, 231, 235),
        Color.FromArgb(156, 163, 175),Color.FromArgb(107, 114, 128),Color.FromArgb(59, 130, 246),
        Color.FromArgb(37, 99, 235),  Color.FromArgb(34, 197, 94),  Color.FromArgb(239, 68, 68),
        Color.FromArgb(245, 158, 11), Color.FromArgb(26, 30, 37),   Color.FromArgb(90, 96, 106),
        Color.FromArgb(24, 27, 33),   Color.FromArgb(35, 68, 130),  Color.FromArgb(58, 64, 76),
        Color.FromArgb(76, 82, 94),   Color.FromArgb(60, 26, 30),
    };
    static readonly Color[] LightPalette = new Color[]
    {
        Color.FromArgb(243, 244, 247),Color.FromArgb(255, 255, 255),Color.FromArgb(238, 241, 246),
        Color.FromArgb(240, 242, 246),Color.FromArgb(214, 219, 227),Color.FromArgb(31, 41, 55),
        Color.FromArgb(92, 101, 116), Color.FromArgb(148, 155, 166),Color.FromArgb(59, 130, 246),
        Color.FromArgb(37, 99, 235),  Color.FromArgb(34, 197, 94),  Color.FromArgb(239, 68, 68),
        Color.FromArgb(245, 158, 11), Color.FromArgb(229, 232, 238),Color.FromArgb(156, 163, 175),
        Color.FromArgb(233, 236, 241),Color.FromArgb(219, 234, 254),Color.FromArgb(203, 208, 216),
        Color.FromArgb(176, 182, 191),Color.FromArgb(254, 226, 226),
    };

    static Theme() { ApplyTheme(true); }

    // 切换调色板，返回旧调色板（供上层把已有控件的旧色映射为新色）
    public static Color[] ApplyTheme(bool dark)
    {
        Color[] old = Palette;
        Palette = dark ? DarkPalette : LightPalette;
        IsDark = dark;
        Bg = Palette[0]; Card = Palette[1]; CardAlt = Palette[2]; Control = Palette[3];
        Border = Palette[4]; Text = Palette[5]; SubText = Palette[6]; Muted = Palette[7];
        Accent = Palette[8]; AccentDim = Palette[9]; Green = Palette[10]; Red = Palette[11];
        Yellow = Palette[12]; BtnDisabledFill = Palette[13]; BtnDisabledText = Palette[14];
        ComboDisabled = Palette[15]; SelectedFill = Palette[16]; ToggleOff = Palette[17];
        ToggleOffHover = Palette[18]; DangerFill = Palette[19];
        return old;
    }

    public static readonly Font F75  = new Font("Microsoft YaHei UI", 7.5f);
    public static readonly Font F9   = new Font("Microsoft YaHei UI", 9f);
    public static readonly Font F95  = new Font("Microsoft YaHei UI", 9.5f);
    public static readonly Font F10  = new Font("Microsoft YaHei UI", 10f);
    public static readonly Font F105 = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
    public static readonly Font F12  = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
    public static readonly Font F14  = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
    public static readonly Font F16  = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);

    // 窗口整体等比缩放系数（1 = 基础 940×680 画布）。字体按系数生成缓存副本。
    public static float UiScale = 1f;
    static readonly Dictionary<string, Font> scaledFonts = new Dictionary<string, Font>();

    public static Font Scaled(Font f)
    {
        if (UiScale <= 1.001f) return f;
        string key = UiScale.ToString("0.00") + "|" + f.FontFamily.Name + "|"
            + f.SizeInPoints.ToString("0.##") + "|" + (int)f.Style;
        Font r;
        if (scaledFonts.TryGetValue(key, out r)) return r;
        r = new Font(f.FontFamily, f.SizeInPoints * UiScale, f.Style);
        scaledFonts[key] = r;
        return r;
    }
}

public static class UiKit
{
    public static GraphicsPath RoundedPath(Rectangle rect, int radius)
    {
        GraphicsPath path = new GraphicsPath();
        int d = radius * 2;
        if (d <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Label MakeLabel(string text, Font font, Color color)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = font;
        l.ForeColor = color;
        l.BackColor = Theme.Card;
        l.AutoSize = true;
        return l;
    }

    public static DarkCombo MakeCombo(int width)
    {
        DarkCombo cb = new DarkCombo();
        cb.Width = width;
        cb.Height = 30;
        return cb;
    }
}

// ---------------------------------------------------------------------------
//  自绘下拉框（系统 ComboBox 开了视觉样式后不吃 BackColor，会露出白底）
// ---------------------------------------------------------------------------
public class DarkCombo : Control
{
    readonly List<object> items = new List<object>();
    int selectedIndex = -1;
    bool hover;
    ToolStripDropDown drop;

    public event EventHandler SelectedIndexChanged;

    public DarkCombo()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = Theme.F9;
        ForeColor = Theme.Text;
        Cursor = Cursors.Hand;
        Height = 30;
    }

    public List<object> Items { get { return items; } }

    public int SelectedIndex
    {
        get { return selectedIndex; }
        set
        {
            if (value < -1) value = -1;
            if (value >= items.Count) value = items.Count - 1;
            if (selectedIndex == value) return;
            selectedIndex = value;
            Invalidate();
            EventHandler h = SelectedIndexChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }

    public object SelectedItem
    {
        get { return selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null; }
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (!Enabled) return;
        ShowDrop();
    }

    void ShowDrop()
    {
        CloseDrop();
        if (items.Count == 0) return;

        ListBox lb = new ListBox();
        lb.BorderStyle = BorderStyle.None;
        lb.BackColor = Theme.Control;
        lb.ForeColor = Theme.Text;
        lb.Font = Font;
        int itemH = Font.Height + (int)Math.Round(8 * Theme.UiScale);
        lb.ItemHeight = itemH;
        lb.IntegralHeight = false;
        lb.DrawMode = DrawMode.OwnerDrawFixed;
        int listHeight = Math.Min((int)Math.Round(300 * Theme.UiScale),
            Math.Max(itemH + 2, items.Count * itemH + 2));
        lb.Width = Width;
        lb.Height = listHeight;
        for (int i = 0; i < items.Count; i++) lb.Items.Add(items[i]);
        if (selectedIndex >= 0 && selectedIndex < lb.Items.Count) lb.SelectedIndex = selectedIndex;

        lb.DrawItem += delegate(object s, DrawItemEventArgs de)
        {
            if (de.Index < 0) return;
            bool sel = (de.State & DrawItemState.Selected) != 0;
            using (SolidBrush b = new SolidBrush(sel ? Theme.AccentDim : Theme.Control))
                de.Graphics.FillRectangle(b, de.Bounds);
            object item = ((ListBox)s).Items[de.Index];
            string text = item == null ? "" : item.ToString();
            ResEntry re = item as ResEntry;
            int padX = (int)Math.Round(8 * Theme.UiScale);
            int padY = (int)Math.Round(4 * Theme.UiScale);
            if (re != null && !string.IsNullOrEmpty(re.Rates))
            {
                // 分辨率 + 小号字体刷新率后缀，如 "1920 × 1080   24/30/60/144/240Hz"
                Font small = Theme.Scaled(Theme.F75);
                TextRenderer.DrawText(de.Graphics, text, de.Font,
                    new Point(de.Bounds.X + padX, de.Bounds.Y + padY), Theme.Text);
                Size main = TextRenderer.MeasureText(de.Graphics, text, de.Font);
                TextRenderer.DrawText(de.Graphics, re.Rates, small,
                    new Point(de.Bounds.X + padX + main.Width + (int)Math.Round(12 * Theme.UiScale),
                        de.Bounds.Y + padY + de.Font.Height - small.Height),
                    Theme.SubText);
            }
            else
            {
                using (SolidBrush f = new SolidBrush(Theme.Text))
                    de.Graphics.DrawString(text, de.Font, f, de.Bounds.X + padX, de.Bounds.Y + padY);
            }
        };
        lb.Click += delegate
        {
            if (lb.SelectedIndex >= 0) SelectedIndex = lb.SelectedIndex;
            CloseDrop();
        };
        lb.KeyDown += delegate(object s, KeyEventArgs ke)
        {
            if (ke.KeyCode == Keys.Enter)
            {
                if (lb.SelectedIndex >= 0) SelectedIndex = lb.SelectedIndex;
                CloseDrop();
            }
            else if (ke.KeyCode == Keys.Escape)
            {
                CloseDrop();
            }
        };

        drop = new ToolStripDropDown();
        drop.AutoSize = false;
        drop.Padding = Padding.Empty;
        drop.Margin = Padding.Empty;
        drop.BackColor = Theme.Control;
        drop.Size = new Size(Width, listHeight);
        drop.MinimumSize = new Size(Width, listHeight);
        ToolStripControlHost host = new ToolStripControlHost(lb);
        host.AutoSize = false;
        host.Margin = Padding.Empty;
        host.Padding = Padding.Empty;
        host.Size = new Size(Width, listHeight);
        drop.Items.Add(host);
        drop.Closed += delegate { drop = null; };
        drop.Show(this, new Point(0, Height + 2), ToolStripDropDownDirection.BelowRight);
        lb.Width = Width;
        lb.Height = listHeight;
        lb.Focus();
    }

    void CloseDrop()
    {
        if (drop != null)
        {
            ToolStripDropDown d = drop;
            drop = null;
            try { d.Close(); d.Dispose(); } catch { }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Theme.UiScale;
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = !Enabled ? Theme.ComboDisabled : (hover ? Theme.CardAlt : Theme.Control);
        using (GraphicsPath p = UiKit.RoundedPath(rect, (int)Math.Round(6 * s)))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border, 1)) g.DrawPath(pen, p);
        }

        object item = SelectedItem;
        string text = item == null ? "" : item.ToString();
        Color textColor = Enabled ? Theme.Text : Theme.Muted;
        Rectangle textRect = new Rectangle((int)Math.Round(10 * s), 0,
            Width - (int)Math.Round(36 * s), Height);
        TextRenderer.DrawText(g, text, Font, textRect, textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        int cx = Width - (int)Math.Round(17 * s), cy = Height / 2;
        int a = Math.Max(2, (int)Math.Round(4 * s));
        using (Pen pen = new Pen(Enabled ? Theme.SubText : Theme.Muted, Math.Max(1f, 1.6f * s)))
        {
            g.DrawLine(pen, cx - a, cy - a / 2, cx, cy + a / 2);
            g.DrawLine(pen, cx, cy + a / 2, cx + a, cy - a / 2);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) CloseDrop();
        base.Dispose(disposing);
    }
}

// ---------------------------------------------------------------------------
//  自绘按钮
// ---------------------------------------------------------------------------
public class FlatButton : Control
{
    public bool Accent;
    public bool Danger;
    public bool Ghost;
    public bool Selected;

    bool hover;
    bool pressed;

    public FlatButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = Theme.F95;
        ForeColor = Theme.Text;
        Cursor = Cursors.Hand;
        Height = 36;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = (int)Math.Round(8 * Theme.UiScale);

        if (!Enabled)
        {
            using (GraphicsPath p = UiKit.RoundedPath(rect, rad))
            using (SolidBrush b = new SolidBrush(Theme.BtnDisabledFill))
                g.FillPath(b, p);
            TextRenderer.DrawText(g, Text, Font, rect, Theme.BtnDisabledText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            return;
        }

        Color fill;
        Color border;
        Color textColor;

        if (Accent) { fill = hover ? Theme.Accent : Theme.AccentDim; border = fill; textColor = Color.White; }
        else if (Danger) { fill = hover ? Color.FromArgb(220, 38, 38) : Theme.DangerFill; border = Theme.Red; textColor = Theme.Red; }
        else if (Selected) { fill = Theme.SelectedFill; border = Theme.Accent; textColor = Theme.IsDark ? Theme.Text : Theme.AccentDim; }
        else if (Ghost) { fill = hover ? Theme.Control : Color.Transparent; border = hover ? Theme.Border : Color.Transparent; textColor = Theme.SubText; }
        else { fill = hover ? Theme.CardAlt : Theme.Control; border = Theme.Border; textColor = Theme.Text; }

        using (GraphicsPath p = UiKit.RoundedPath(rect, rad))
        {
            if (fill != Color.Transparent)
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            if (border != Color.Transparent)
                using (Pen pen = new Pen(border, 1)) g.DrawPath(pen, p);
        }

        if (pressed)
            using (SolidBrush b = new SolidBrush(Color.FromArgb(30, 0, 0, 0)))
            using (GraphicsPath p2 = UiKit.RoundedPath(rect, rad))
                g.FillPath(b, p2);

        TextRenderer.DrawText(g, Text, Font, rect, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

// ---------------------------------------------------------------------------
//  开关
// ---------------------------------------------------------------------------
public class ToggleSwitch : Control
{
    bool _checked;
    bool hover;
    public event EventHandler CheckedChanged;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(46, 26);
        Cursor = Cursors.Hand;
    }

    public bool Checked
    {
        get { return _checked; }
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            EventHandler h = CheckedChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = Width, h = Height;
        Rectangle track = new Rectangle(0, 0, w - 1, h - 1);
        Color fill = _checked ? (hover ? Theme.Accent : Theme.AccentDim) : (hover ? Theme.ToggleOffHover : Theme.ToggleOff);
        using (GraphicsPath p = UiKit.RoundedPath(track, h / 2))
        using (SolidBrush b = new SolidBrush(fill))
            g.FillPath(b, p);

        int m = Math.Max(2, (int)Math.Round(4 * Theme.UiScale));
        int knob = h - m * 2;
        int x = _checked ? w - knob - m : m;
        using (SolidBrush b = new SolidBrush(Color.White))
            g.FillEllipse(b, x, m, knob, knob);
    }
}

// ---------------------------------------------------------------------------
//  圆角卡片
// ---------------------------------------------------------------------------
public class Card : Panel
{
    public string Title = "";
    public string Subtitle = "";

    public Card()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = UiKit.RoundedPath(rect, (int)Math.Round(12 * Theme.UiScale)))
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border, 1)) g.DrawPath(pen, p);
        }
        float k = DeviceDpi / 96f * Theme.UiScale;
        if (Title.Length > 0)
            TextRenderer.DrawText(g, Title, Theme.Scaled(Theme.F105),
                new Point((int)(20 * k), (int)(16 * k)), Theme.Text);
        if (Subtitle.Length > 0)
            TextRenderer.DrawText(g, Subtitle, Theme.Scaled(Theme.F9),
                new Point((int)(20 * k), (int)(38 * k)), Theme.SubText);
        base.OnPaint(e);
    }
}

// ---------------------------------------------------------------------------
//  遮罩预览（小窗：纯色填充或图片拉伸，与遮罩层实际效果一致）
// ---------------------------------------------------------------------------
public class MaskPreview : Control
{
    public int Mode;                 // 0=纯色 1=图片 2=场景预设
    public Color Fill = Color.Black;
    public string ImageFile = "";
    public string PresetId = "";

    Image img;
    string loadedFile = "\0";

    public MaskPreview()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
    }

    public void SetState(int mode, Color fill, string file, string presetId)
    {
        Mode = mode;
        Fill = fill;
        ImageFile = file ?? "";
        PresetId = presetId ?? "";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Mode == 1) EnsureImage();
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = UiKit.RoundedPath(rect, (int)Math.Round(6 * Theme.UiScale)))
        {
            using (SolidBrush b = new SolidBrush(Fill)) g.FillPath(b, p);
            if (Mode == 1)
            {
                g.SetClip(p);
                if (img != null)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(img, rect);
                }
                else
                {
                    TextRenderer.DrawText(g, "未选择图片", Theme.Scaled(Theme.F9), rect, Theme.SubText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                g.ResetClip();
            }
            else if (Mode == 2)
            {
                g.SetClip(p);
                DrawPreset(g, rect);
                g.ResetClip();
            }
            using (Pen pen = new Pen(Theme.Border, 1)) g.DrawPath(pen, p);
        }
        base.OnPaint(e);
    }

    void DrawPreset(Graphics g, Rectangle rect)
    {
        OverlayPreset pre = OverlayPresets.Find(PresetId);
        if (pre == null)
        {
            TextRenderer.DrawText(g, "场景预设", Theme.Scaled(Theme.F9), rect, Theme.SubText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        Bitmap bg = ShieldOverlay.GetPreviewBitmap(pre.Id);
        if (bg != null)
        {
            float scale = Math.Max((float)rect.Width / bg.Width, (float)rect.Height / bg.Height);
            int w = (int)(bg.Width * scale) + 1, h = (int)(bg.Height * scale) + 1;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bg, new Rectangle(rect.X + (rect.Width - w) / 2,
                rect.Y + (rect.Height - h) / 2, w, h));
        }
        else
        {
            using (LinearGradientBrush lg = new LinearGradientBrush(rect,
                Color.FromArgb(0x0C, 0x10, 0x17), Color.FromArgb(0x1A, 0x25, 0x30), 90f))
                g.FillRectangle(lg, rect);
        }

        const TextFormatFlags center = TextFormatFlags.HorizontalCenter
            | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
            | TextFormatFlags.NoPrefix;
        Color titleColor = Color.FromArgb(238, 242, 247);
        Color subColor = Color.FromArgb(168, 180, 194);
        int h0 = rect.Height;
        if (pre.Layout == OverlayPresetLayout.Standard)
        {
            Band(g, pre.Title, Theme.Scaled(Theme.F9), titleColor, rect,
                0.38f, 0.60f, center);
            Band(g, pre.Subtitle, Theme.Scaled(Theme.F75), subColor, rect,
                0.62f, 0.76f, center);
        }
        else
        {
            Band(g, "10:24", Theme.Scaled(Theme.F12), titleColor, rect,
                0.12f, 0.46f, center);
            Band(g, pre.Title, Theme.Scaled(Theme.F75), titleColor, rect,
                0.48f, 0.62f, center);
            Band(g, pre.Subtitle, Theme.Scaled(Theme.F75), subColor, rect,
                0.64f, 0.78f, center);
        }
        Band(g, "MAGICSCREEN", Theme.Scaled(Theme.F75), Color.FromArgb(140, 152, 166),
            rect, 0.84f, 0.96f, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.NoPrefix);
    }

    static void Band(Graphics g, string text, Font font, Color color, Rectangle rect,
        float top, float bottom, TextFormatFlags flags)
    {
        if (string.IsNullOrEmpty(text)) return;
        Rectangle r = new Rectangle(rect.X + 4,
            rect.Y + (int)(rect.Height * top),
            rect.Width - 8,
            Math.Max(1, (int)(rect.Height * (bottom - top))));
        TextRenderer.DrawText(g, text, font, r, color, flags);
    }

    void EnsureImage()
    {
        string file = ImageFile;
        if (file == loadedFile) return;
        loadedFile = file;
        if (img != null) { img.Dispose(); img = null; }
        if (file.Length == 0) return;
        try
        {
            string path = Path.Combine(Config.DirPath, file);
            if (!File.Exists(path)) return;
            using (Image src = Image.FromFile(path))
                img = new Bitmap(src);
        }
        catch { img = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && img != null) { img.Dispose(); img = null; }
        base.Dispose(disposing);
    }
}

// ---------------------------------------------------------------------------
//  圆形头像（读取嵌入资源 avatar.png，缺失时显示占位）
// ---------------------------------------------------------------------------
public class AvatarBadge : Control
{
    static Image avatar;
    static bool avatarTried;

    public AvatarBadge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        Cursor = Cursors.Hand;
    }

    static Image Avatar
    {
        get
        {
            if (!avatarTried)
            {
                avatarTried = true;
                try
                {
                    using (Stream s = typeof(AvatarBadge).Assembly
                        .GetManifestResourceStream("avatar.png"))
                        if (s != null) avatar = new Bitmap(s);
                }
                catch { }
            }
            return avatar;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(rect);
            using (SolidBrush b = new SolidBrush(Theme.CardAlt)) g.FillPath(b, p);
            Image img = Avatar;
            if (img != null)
            {
                GraphicsState st = g.Save();
                g.SetClip(p);
                float scale = Math.Max((float)Width / img.Width, (float)Height / img.Height);
                int w = (int)(img.Width * scale), h = (int)(img.Height * scale);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(img, new Rectangle((Width - w) / 2, (Height - h) / 2, w, h));
                g.Restore(st);
            }
            else
            {
                TextRenderer.DrawText(g, "GH", Theme.Scaled(Theme.F105), rect, Theme.SubText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            using (Pen pen = new Pen(Theme.Border, Math.Max(1f, 2 * Theme.UiScale))) g.DrawEllipse(pen, rect);
        }
        base.OnPaint(e);
    }
}

// ---------------------------------------------------------------------------
//  自定义分辨率对话框
// ---------------------------------------------------------------------------
public class CustomResDialog : Form
{
    TextBox tw, th, tz;
    public string Result;

    public CustomResDialog(int initW, int initH, int initHz)
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "自定义分辨率";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ClientSize = new Size(420, 268);
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;

        Label title = UiKit.MakeLabel("添加自定义分辨率", Theme.F105, Theme.Text);
        title.BackColor = Theme.Bg;
        title.Location = new Point(24, 20);
        Controls.Add(title);

        Label hint = UiKit.MakeLabel("仅虚拟屏支持；写入驱动预设可能需要管理员授权。", Theme.F9, Theme.SubText);
        hint.BackColor = Theme.Bg;
        hint.Location = new Point(24, 46);
        Controls.Add(hint);

        AddField("宽度", 24, 86, out tw, initW.ToString());
        AddField("高度", 160, 86, out th, initH.ToString());
        AddField("刷新率", 296, 86, out tz, initHz.ToString());

        FlatButton ok = new FlatButton();
        ok.Text = "确定";
        ok.Accent = true;
        ok.Location = new Point(ClientSize.Width - 220, ClientSize.Height - 56);
        ok.Size = new Size(92, 36);
        ok.Click += delegate { Ok(); };
        Controls.Add(ok);

        FlatButton cancel = new FlatButton();
        cancel.Text = "取消";
        cancel.Ghost = true;
        cancel.Location = new Point(ClientSize.Width - 116, ClientSize.Height - 56);
        cancel.Size = new Size(92, 36);
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);
    }

    void AddField(string label, int x, int y, out TextBox box, string value)
    {
        Label l = UiKit.MakeLabel(label, Theme.F9, Theme.SubText);
        l.BackColor = Theme.Bg;
        l.Location = new Point(x, y);
        Controls.Add(l);

        box = new TextBox();
        box.Text = value;
        box.Font = Theme.F10;
        box.BackColor = Theme.Control;
        box.ForeColor = Theme.Text;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.Location = new Point(x, y + 22);
        box.Size = new Size(100, 28);
        Controls.Add(box);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        if (keyData == Keys.Enter) { Ok(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void Ok()
    {
        int w, h, hz;
        if (!int.TryParse(tw.Text.Trim(), out w) || w < 640 || w > 7680
            || !int.TryParse(th.Text.Trim(), out h) || h < 480 || h > 4320
            || !int.TryParse(tz.Text.Trim(), out hz) || hz < 24 || hz > 240)
        {
            MessageBox.Show(this, "请输入有效数值：\n宽度 640-7680，高度 480-4320，刷新率 24-240。",
                "数值无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Result = w + "x" + h + "@" + hz;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (Pen pen = new Pen(Theme.Border, 1))
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
}

// ---------------------------------------------------------------------------
//  热键录制对话框
// ---------------------------------------------------------------------------
public class HotkeyDialog : Form
{
    Label preview;
    HotkeyDef captured;

    public string Result;

    public HotkeyDialog(string current)
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "录制热键";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ClientSize = new Size(420, 236);
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        ImeMode = ImeMode.Disable; // 中文输入法会把按键拦成 ProcessKey

        Label title = UiKit.MakeLabel("录制备用热键", Theme.F105, Theme.Text);
        title.BackColor = Theme.Bg;
        title.Location = new Point(24, 20);
        Controls.Add(title);

        Label hint = UiKit.MakeLabel("请按下组合键（必须包含 Ctrl / Alt / Shift / Win 至少一个）", Theme.F9, Theme.SubText);
        hint.BackColor = Theme.Bg;
        hint.Location = new Point(24, 46);
        Controls.Add(hint);

        preview = new Label();
        preview.Text = current.Length > 0 ? current : "等待按键…";
        preview.Font = Theme.F16;
        preview.ForeColor = Theme.Text;
        preview.BackColor = Theme.Control;
        preview.TextAlign = ContentAlignment.MiddleCenter;
        preview.BorderStyle = BorderStyle.FixedSingle;
        preview.Location = new Point(24, 82);
        preview.Size = new Size(ClientSize.Width - 48, 64);
        Controls.Add(preview);

        FlatButton ok = new FlatButton();
        ok.Text = "确定";
        ok.Accent = true;
        ok.Location = new Point(ClientSize.Width - 220, ClientSize.Height - 56);
        ok.Size = new Size(92, 36);
        ok.Click += delegate { Ok(); };
        Controls.Add(ok);

        FlatButton cancel = new FlatButton();
        cancel.Text = "取消";
        cancel.Ghost = true;
        cancel.Location = new Point(ClientSize.Width - 116, ClientSize.Height - 56);
        cancel.Size = new Size(92, 36);
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        if (key == Keys.Enter) { Ok(); return true; }
        if (key == Keys.ProcessKey) return true; // 输入法拦截事件，忽略
        if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu
            || key == Keys.LWin || key == Keys.RWin) return true;

        uint mods = HotkeyDef.ModsFromKeys(keyData & Keys.Modifiers);
        if (mods == 0) return true;

        HotkeyDef def = new HotkeyDef();
        def.Modifiers = mods;
        def.Vk = (uint)key;
        def.Text = HotkeyDef.Format(key, mods);
        captured = def;
        preview.Text = def.Text;
        return true;
    }

    void Ok()
    {
        if (captured == null)
        {
            MessageBox.Show(this, "请先按下一个包含修饰键的组合键。", "还没有热键",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Result = captured.Text;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (Pen pen = new Pen(Theme.Border, 1))
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
}

// ---------------------------------------------------------------------------
//  单键录制对话框（解锁键）
// ---------------------------------------------------------------------------
public class KeyCaptureDialog : Form
{
    Label preview;
    Keys captured = Keys.None;
    bool has;

    public string Result;

    public KeyCaptureDialog(string current)
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "录制解锁键";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ClientSize = new Size(420, 236);
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        ImeMode = ImeMode.Disable; // 中文输入法会把按键拦成 ProcessKey

        Label title = UiKit.MakeLabel("录制解锁键", Theme.F105, Theme.Text);
        title.BackColor = Theme.Bg;
        title.Location = new Point(24, 20);
        Controls.Add(title);

        Label hint = UiKit.MakeLabel("请按下用于解除的单键（字母、数字、F 键等，不含修饰键）", Theme.F9, Theme.SubText);
        hint.BackColor = Theme.Bg;
        hint.Location = new Point(24, 46);
        Controls.Add(hint);

        preview = new Label();
        preview.Font = Theme.F16;
        preview.ForeColor = Theme.Text;
        preview.BackColor = Theme.Control;
        preview.TextAlign = ContentAlignment.MiddleCenter;
        preview.BorderStyle = BorderStyle.FixedSingle;
        preview.Location = new Point(24, 82);
        preview.Size = new Size(ClientSize.Width - 48, 64);
        Keys cur;
        if (UnlockKeyDef.TryParse(current, out cur))
        {
            captured = cur;
            has = true;
            preview.Text = UnlockKeyDef.Name(cur);
        }
        else
        {
            preview.Text = "等待按键…";
        }
        Controls.Add(preview);

        FlatButton ok = new FlatButton();
        ok.Text = "确定";
        ok.Accent = true;
        ok.Location = new Point(ClientSize.Width - 220, ClientSize.Height - 56);
        ok.Size = new Size(92, 36);
        ok.Click += delegate { Ok(); };
        Controls.Add(ok);

        FlatButton cancel = new FlatButton();
        cancel.Text = "取消";
        cancel.Ghost = true;
        cancel.Location = new Point(ClientSize.Width - 116, ClientSize.Height - 56);
        cancel.Size = new Size(92, 36);
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        if (key == Keys.Enter) { Ok(); return true; }
        if (key == Keys.ProcessKey) return true; // 输入法拦截事件，忽略
        if (!UnlockKeyDef.IsValid(key)) return true;
        captured = key;
        has = true;
        preview.Text = UnlockKeyDef.Name(key);
        return true;
    }

    void Ok()
    {
        if (!has)
        {
            MessageBox.Show(this, "请先按下一个按键。", "还没有按键",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Result = captured.ToString();
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (Pen pen = new Pen(Theme.Border, 1))
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
}
