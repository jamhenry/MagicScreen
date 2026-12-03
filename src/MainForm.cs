// ============================================================================
//  MainForm —— 设置窗口（无边框暗色 + 两列卡片）
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class ResEntry
{
    public int W, H;
    public string Rates = "";
    public ResEntry(int w, int h) { W = w; H = h; }
    public override string ToString() { return W + " × " + H; }
}

public class MainForm : Form
{
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    AppCtx ctx;
    Config cfg;
    bool loading;

    Label statusLabel;
    Label driverStatus;
    Panel driverDot;

    DarkCombo resCombo;
    DarkCombo rateCombo;
    DarkCombo pressCombo;
    Card cardB;
    Card cardC;
    Card cardD;
    Card cardGit;
    Label schemeLabel;
    Panel physPanel;
    MaskPreview preview;
    FlatButton addResBtn;
    FlatButton schemePhysBtn;
    FlatButton schemeMaskBtn;
    FlatButton maskColorBtn;
    FlatButton maskPresetBtn;
    FlatButton maskImageBtn;
    FlatButton overlayPickBtn;
    FlatButton overlayClearBtn;
    Panel maskPanel;
    Panel solidPanel;
    Panel presetPanel;
    Panel overlayPanel;
    readonly List<FlatButton> presetBtns = new List<FlatButton>();
    Panel colorSwatch;
    Label colorHex;
    Label overlayImageName;
    Label schemeHint;
    Label maskHint;
    FlatButton unlockKeyBtn;
    FlatButton hotkeyBtn;
    ToggleSwitch toggleStartMin;
    ToggleSwitch toggleAutoStart;

    FlatButton primaryBtn;
    FlatButton testBtn;
    FlatButton saveBtn;
    FlatButton minBtn;
    FlatButton maxBtn;
    FlatButton closeBtn;
    FlatButton themeDayBtn;
    FlatButton themeNightBtn;
    FlatButton themeAutoBtn;
    Card cardStart;
    Label modeLabel;
    Panel modeSwatch;
    bool layoutReady;

    // 等比缩放用的基准布局快照（S=1 时的控件边界与字体）
    class UiItem
    {
        public Control C;
        public Rectangle Base;
        public Font BaseFont;
    }
    readonly List<UiItem> uiItems = new List<UiItem>();

    public MainForm(AppCtx context, Config config)
    {
        ctx = context;
        cfg = config;
        Theme.ApplyTheme(ThemeDarkFor(cfg.ThemeMode));

        // 高 DPI 下整体布局随系统缩放放大（字体按磅值本来就物理放大）
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;

        Text = "MagicScreen";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(940, 680);
        BackColor = Theme.Bg;
        ShowInTaskbar = true;
        DoubleBuffered = true;
        KeyPreview = true;
        MaximizeBox = true;
        MinimizeBox = false;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        BuildTitleBar();
        BuildLeftColumn();
        BuildRightColumn();
        BuildBottomBar();
        RefreshResList();
        SyncFromConfig();
        UpdateDriverStatus();
        RefreshStatus();

        FormClosing += OnClosing;
        Activated += delegate { UpdateDriverStatus(); RefreshStatus(); };

        layoutReady = true;
    }

    // ------------------------------------------------------------------
    //  标题栏
    // ------------------------------------------------------------------
    void BuildTitleBar()
    {
        Label title = new Label();
        title.Text = "MagicScreen";
        title.Font = Theme.F14;
        title.ForeColor = Theme.Text;
        title.BackColor = Theme.Bg;
        title.AutoSize = true;
        title.Location = new Point(24, 11);
        title.MouseDown += DragWindow;
        Controls.Add(title);

        Label sub = new Label();
        sub.Text = "远程隐私屏 · 断开物理屏 / 本地遮罩 · 远端画面不受影响";
        sub.Font = Theme.F9;
        sub.ForeColor = Theme.SubText;
        sub.BackColor = Theme.Bg;
        sub.AutoSize = true;
        sub.Location = new Point(26, 36);
        sub.MouseDown += DragWindow;
        Controls.Add(sub);

        statusLabel = new Label();
        statusLabel.Text = "● 未运行";
        statusLabel.Font = Theme.F9;
        statusLabel.ForeColor = Theme.Muted;
        statusLabel.BackColor = Theme.Bg;
        statusLabel.AutoSize = false;
        statusLabel.Size = new Size(200, 22);
        statusLabel.TextAlign = ContentAlignment.MiddleRight;
        statusLabel.Location = new Point(ClientSize.Width - 24 - 36 - 8 - 36 - 8 - 36 - 12 - 200, 17);
        statusLabel.AutoEllipsis = true;
        statusLabel.MouseDown += DragWindow;
        Controls.Add(statusLabel);

        themeAutoBtn = MakeThemeButton("跟随系统", 78);
        themeAutoBtn.Location = new Point(statusLabel.Left - 12 - 78, 16);
        themeAutoBtn.Click += delegate { SetThemeMode(2); };
        Controls.Add(themeAutoBtn);

        themeNightBtn = MakeThemeButton("夜间", 44);
        themeNightBtn.Location = new Point(themeAutoBtn.Left - 4 - 44, 16);
        themeNightBtn.Click += delegate { SetThemeMode(1); };
        Controls.Add(themeNightBtn);

        themeDayBtn = MakeThemeButton("白天", 44);
        themeDayBtn.Location = new Point(themeNightBtn.Left - 4 - 44, 16);
        themeDayBtn.Click += delegate { SetThemeMode(0); };
        Controls.Add(themeDayBtn);
        UpdateThemeButtons();

        minBtn = MakeTitleButton("—");
        minBtn.Location = new Point(ClientSize.Width - 24 - 36 - 8 - 36 - 8 - 36, 14);
        minBtn.Click += delegate { HideToTray("已最小化到托盘运行"); };
        Controls.Add(minBtn);

        maxBtn = MakeTitleButton("□");
        maxBtn.Location = new Point(ClientSize.Width - 24 - 36 - 8 - 36, 14);
        maxBtn.Click += delegate { ToggleMaximize(); };
        Controls.Add(maxBtn);

        closeBtn = MakeTitleButton("×");
        closeBtn.Location = new Point(ClientSize.Width - 24 - 36, 14);
        closeBtn.Click += delegate { HideToTray("程序仍在托盘运行，右键托盘图标可退出"); };
        Controls.Add(closeBtn);
    }

    void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        else WindowState = FormWindowState.Maximized;
    }

    FlatButton MakeTitleButton(string text)
    {
        FlatButton b = new FlatButton();
        b.Text = text;
        b.Ghost = true;
        b.Font = Theme.F10;
        b.Size = new Size(36, 30);
        return b;
    }

    FlatButton MakeThemeButton(string text, int width)
    {
        FlatButton b = new FlatButton();
        b.Text = text;
        b.Font = Theme.F9;
        b.Ghost = true;
        b.Size = new Size(width, 24);
        return b;
    }

    // ------------------------------------------------------------------
    //  界面主题：白天 / 夜间 / 跟随系统
    // ------------------------------------------------------------------
    static bool SystemUsesLightTheme()
    {
        try
        {
            object v = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0);
            return v != null && Convert.ToInt32(v) != 0;
        }
        catch { return false; }
    }

    static bool ThemeDarkFor(int mode)
    {
        if (mode == 0) return false;
        if (mode == 1) return true;
        return !SystemUsesLightTheme();
    }

    void SetThemeMode(int mode)
    {
        cfg.ThemeMode = mode;
        ApplyThemeNow();
    }

    void UpdateThemeButtons()
    {
        if (themeDayBtn == null) return;
        themeDayBtn.Selected = cfg.ThemeMode == 0;
        themeNightBtn.Selected = cfg.ThemeMode == 1;
        themeAutoBtn.Selected = cfg.ThemeMode == 2;
        themeDayBtn.Invalidate();
        themeNightBtn.Invalidate();
        themeAutoBtn.Invalidate();
    }

    void ApplyThemeNow()
    {
        if (cfg == null) return;
        UpdateThemeButtons();
        bool dark = ThemeDarkFor(cfg.ThemeMode);
        if (dark == Theme.IsDark) return;

        Color[] oldPal = Theme.ApplyTheme(dark);
        Dictionary<Color, Color> map = new Dictionary<Color, Color>();
        for (int i = 0; i < oldPal.Length; i++)
            if (oldPal[i] != Theme.Palette[i] && !map.ContainsKey(oldPal[i]))
                map[oldPal[i]] = Theme.Palette[i];
        RecolorTree(this, map);
        BackColor = Theme.Bg;

        if (layoutReady)
        {
            UpdateEffectState();
            RefreshStatus();
            UpdateDriverStatus();
        }
        Invalidate(true);
    }

    static void RecolorTree(Control parent, Dictionary<Color, Color> map)
    {
        foreach (Control c in parent.Controls)
        {
            Color col;
            if (map.TryGetValue(c.BackColor, out col)) c.BackColor = col;
            if (map.TryGetValue(c.ForeColor, out col)) c.ForeColor = col;
            RecolorTree(c, map);
            c.Invalidate();
        }
    }

    void DragWindow(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTAPI { public int x, y; }
    [StructLayout(LayoutKind.Sequential)]
    struct MINMAXINFO
    {
        public POINTAPI ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x1A) // WM_SETTINGCHANGE：跟随系统模式下，系统主题变化时实时切换
        {
            base.WndProc(ref m);
            if (layoutReady && cfg != null && cfg.ThemeMode == 2)
            {
                string area = m.LParam == IntPtr.Zero ? "" : (Marshal.PtrToStringUni(m.LParam) ?? "");
                if (area.IndexOf("ImmersiveColorSet", StringComparison.Ordinal) >= 0)
                    ApplyThemeNow();
            }
            return;
        }
        if (m.Msg == 0x24) // WM_GETMINMAXINFO：无边框窗口最大化时贴合工作区（不盖任务栏）
        {
            base.WndProc(ref m);
            MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
            Rectangle wa = Screen.FromHandle(Handle).WorkingArea;
            Rectangle mb = Screen.FromHandle(Handle).Bounds;
            mmi.ptMaxPosition.x = wa.Left - mb.Left;
            mmi.ptMaxPosition.y = wa.Top - mb.Top;
            mmi.ptMaxSize.x = wa.Width;
            mmi.ptMaxSize.y = wa.Height;
            Marshal.StructureToPtr(mmi, m.LParam, true);
            return;
        }
        if (m.Msg == 0x84) // WM_NCHITTEST
        {
            base.WndProc(ref m);
            if ((int)m.Result == 1)
            {
                int lp = (int)m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                Point p = PointToClient(new Point(x, y));
                if (WindowState == FormWindowState.Normal)
                {
                    int g = Sc(6);
                    bool left = p.X <= g, right = p.X >= ClientSize.Width - g;
                    bool top = p.Y <= g, bottom = p.Y >= ClientSize.Height - g;
                    if (left || right || top || bottom)
                    {
                        if (left && top) m.Result = (IntPtr)13;       // HTTOPLEFT
                        else if (right && top) m.Result = (IntPtr)14; // HTTOPRIGHT
                        else if (left && bottom) m.Result = (IntPtr)16;  // HTBOTTOMLEFT
                        else if (right && bottom) m.Result = (IntPtr)17; // HTBOTTOMRIGHT
                        else if (left) m.Result = (IntPtr)10;         // HTLEFT
                        else if (right) m.Result = (IntPtr)11;        // HTRIGHT
                        else if (top) m.Result = (IntPtr)12;          // HTTOP
                        else m.Result = (IntPtr)15;                   // HTBOTTOM
                        return;
                    }
                }
                if (p.Y >= 0 && p.Y < Sc(56) && p.X > 0 && p.X < Width - Sc(150))
                {
                    m.Result = (IntPtr)2; // HTCAPTION
                    return;
                }
            }
            return;
        }
        base.WndProc(ref m);
    }

    // ------------------------------------------------------------------
    //  左列
    // ------------------------------------------------------------------
    void BuildLeftColumn()
    {
        cardB = new Card();
        cardB.Title = "本地屏幕";
        cardB.Subtitle = "物理显示器的处理方式，远端画面不受影响";
        cardB.Location = new Point(24, 64);
        cardB.Size = new Size(434, 376);
        Controls.Add(cardB);

        schemeLabel = new Label();
        schemeLabel.Text = "防护方案";
        schemeLabel.Font = Theme.F9;
        schemeLabel.ForeColor = Theme.SubText;
        schemeLabel.BackColor = Theme.Card;
        schemeLabel.AutoSize = true;
        schemeLabel.Location = new Point(20, 58);
        cardB.Controls.Add(schemeLabel);

        schemePhysBtn = new FlatButton();
        schemePhysBtn.Text = "断开物理屏";
        schemePhysBtn.Size = new Size(140, 36);
        schemePhysBtn.Location = new Point(118, 52);
        schemePhysBtn.Click += delegate { SetTopology(0); };
        cardB.Controls.Add(schemePhysBtn);

        schemeMaskBtn = new FlatButton();
        schemeMaskBtn.Text = "遮罩层";
        schemeMaskBtn.Size = new Size(120, 36);
        schemeMaskBtn.Location = new Point(268, 52);
        schemeMaskBtn.Click += delegate { SetTopology(1); };
        cardB.Controls.Add(schemeMaskBtn);

        schemeHint = new Label();
        schemeHint.Font = Theme.F9;
        schemeHint.ForeColor = Theme.SubText;
        schemeHint.BackColor = Theme.Card;
        schemeHint.AutoSize = false;
        schemeHint.Size = new Size(394, 22);
        schemeHint.Location = new Point(20, 96);
        cardB.Controls.Add(schemeHint);

        // ── 断开物理屏专属：远端看到的虚拟屏分辨率 ─────────────
        physPanel = new Panel();
        physPanel.BackColor = Theme.Card;
        physPanel.Location = new Point(0, 120);
        physPanel.Size = new Size(434, 122);
        cardB.Controls.Add(physPanel);

        AddLabel(physPanel, "分辨率", 20, 6, Theme.F9, Theme.SubText);
        resCombo = UiKit.MakeCombo(230);
        resCombo.Location = new Point(118, 0);
        resCombo.SelectedIndexChanged += OnResolutionChanged;
        physPanel.Controls.Add(resCombo);

        AddLabel(physPanel, "刷新率", 20, 50, Theme.F9, Theme.SubText);
        rateCombo = UiKit.MakeCombo(230);
        rateCombo.Location = new Point(118, 44);
        rateCombo.SelectedIndexChanged += OnRateChanged;
        physPanel.Controls.Add(rateCombo);

        addResBtn = new FlatButton();
        addResBtn.Text = "添加自定义分辨率…";
        addResBtn.Ghost = true;
        addResBtn.Size = new Size(180, 32);
        addResBtn.Location = new Point(20, 84);
        addResBtn.Font = Theme.F9;
        addResBtn.Click += delegate { OnAddCustomResolution(); };
        physPanel.Controls.Add(addResBtn);

        // ── 遮罩层专属：遮罩内容 + 预览 ─────────────────────────
        maskPanel = new Panel();
        maskPanel.BackColor = Theme.Card;
        maskPanel.Location = new Point(0, 120);
        maskPanel.Size = new Size(434, 232);
        cardB.Controls.Add(maskPanel);

        AddLabel(maskPanel, "遮罩内容", 20, 6, Theme.F9, Theme.SubText);
        maskColorBtn = new FlatButton();
        maskColorBtn.Text = "纯色";
        maskColorBtn.Size = new Size(80, 32);
        maskColorBtn.Location = new Point(118, 0);
        maskColorBtn.Click += delegate { SetMaskStyle(0); };
        maskPanel.Controls.Add(maskColorBtn);

        maskPresetBtn = new FlatButton();
        maskPresetBtn.Text = "场景预设";
        maskPresetBtn.Size = new Size(104, 32);
        maskPresetBtn.Location = new Point(206, 0);
        maskPresetBtn.Click += delegate { SetMaskStyle(2); };
        maskPanel.Controls.Add(maskPresetBtn);

        maskImageBtn = new FlatButton();
        maskImageBtn.Text = "自定义图片";
        maskImageBtn.Size = new Size(108, 32);
        maskImageBtn.Location = new Point(318, 0);
        maskImageBtn.Click += delegate { SetMaskStyle(1); };
        maskPanel.Controls.Add(maskImageBtn);

        // 纯色子行
        solidPanel = new Panel();
        solidPanel.BackColor = Theme.Card;
        solidPanel.Location = new Point(0, 38);
        solidPanel.Size = new Size(434, 40);
        maskPanel.Controls.Add(solidPanel);

        colorSwatch = new Panel();
        colorSwatch.Size = new Size(24, 24);
        colorSwatch.Location = new Point(118, 8);
        solidPanel.Controls.Add(colorSwatch);

        colorHex = new Label();
        colorHex.Font = Theme.F9;
        colorHex.ForeColor = Theme.Text;
        colorHex.BackColor = Theme.Card;
        colorHex.AutoSize = false;
        colorHex.Size = new Size(96, 22);
        colorHex.TextAlign = ContentAlignment.MiddleLeft;
        colorHex.Location = new Point(150, 9);
        solidPanel.Controls.Add(colorHex);

        FlatButton pickColorBtn = new FlatButton();
        pickColorBtn.Text = "选择颜色…";
        pickColorBtn.Size = new Size(120, 32);
        pickColorBtn.Font = Theme.F9;
        pickColorBtn.Location = new Point(278, 4);
        pickColorBtn.Click += delegate { PickOverlayColor(); };
        solidPanel.Controls.Add(pickColorBtn);

        // 图片子行
        overlayPanel = new Panel();
        overlayPanel.BackColor = Theme.Card;
        overlayPanel.Location = new Point(0, 38);
        overlayPanel.Size = new Size(434, 40);
        maskPanel.Controls.Add(overlayPanel);

        overlayPickBtn = new FlatButton();
        overlayPickBtn.Text = "选择图片…";
        overlayPickBtn.Size = new Size(110, 32);
        overlayPickBtn.Font = Theme.F9;
        overlayPickBtn.Location = new Point(118, 4);
        overlayPickBtn.Click += delegate { PickOverlayImage(); };
        overlayPanel.Controls.Add(overlayPickBtn);

        overlayImageName = new Label();
        overlayImageName.Text = "未选择";
        overlayImageName.Font = Theme.F9;
        overlayImageName.ForeColor = Theme.SubText;
        overlayImageName.BackColor = Theme.Card;
        overlayImageName.AutoSize = false;
        overlayImageName.AutoEllipsis = true;
        overlayImageName.Size = new Size(96, 22);
        overlayImageName.TextAlign = ContentAlignment.MiddleLeft;
        overlayImageName.Location = new Point(234, 11);
        overlayPanel.Controls.Add(overlayImageName);

        overlayClearBtn = new FlatButton();
        overlayClearBtn.Text = "清除";
        overlayClearBtn.Ghost = true;
        overlayClearBtn.Size = new Size(64, 32);
        overlayClearBtn.Font = Theme.F9;
        overlayClearBtn.Location = new Point(344, 4);
        overlayClearBtn.Click += delegate
        {
            cfg.OverlayImage = "";
            UpdateEffectState();
        };
        overlayPanel.Controls.Add(overlayClearBtn);

        // 预设子行：场景 chips（选择即生效于保存后的遮罩）
        presetPanel = new Panel();
        presetPanel.BackColor = Theme.Card;
        presetPanel.Location = new Point(0, 38);
        presetPanel.Size = new Size(434, 40);
        maskPanel.Controls.Add(presetPanel);

        int chipGap = 8;
        int chipsW = 0;
        List<int> chipWidths = new List<int>();
        foreach (OverlayPreset p in OverlayPresets.All)
        {
            int w = TextRenderer.MeasureText(p.Name, Theme.F9,
                Size.Empty, TextFormatFlags.NoPadding).Width + 20;
            if (w < 64) w = 64;
            chipWidths.Add(w);
            chipsW += w;
        }
        chipsW += chipGap * (OverlayPresets.All.Length - 1);
        int chipX = (434 - chipsW) / 2;
        int ci = 0;
        foreach (OverlayPreset p in OverlayPresets.All)
        {
            OverlayPreset captured = p;
            int chipW = chipWidths[ci++];
            FlatButton chip = new FlatButton();
            chip.Text = p.Name;
            chip.Size = new Size(chipW, 30);
            chip.Font = Theme.F9;
            chip.Location = new Point(chipX, 4);
            chip.Click += delegate
            {
                cfg.OverlayPreset = captured.Id;
                UpdateEffectState();
            };
            presetPanel.Controls.Add(chip);
            presetBtns.Add(chip);
            chipX += chipW + chipGap;
        }

        // 预览（本地屏幕实际被遮盖的样子）
        AddLabel(maskPanel, "预览", 20, 133, Theme.F9, Theme.SubText);
        preview = new MaskPreview();
        preview.Location = new Point(118, 88);
        preview.Size = new Size(196, 110);
        maskPanel.Controls.Add(preview);

        maskHint = new Label();
        maskHint.Font = Theme.F9;
        maskHint.ForeColor = Theme.SubText;
        maskHint.BackColor = Theme.Card;
        maskHint.AutoSize = false;
        maskHint.Size = new Size(394, 22);
        maskHint.Location = new Point(20, 204);
        maskPanel.Controls.Add(maskHint);

        // 启动（固定位于左列下方，与右列 GitHub 卡片同高对齐）
        cardStart = new Card();
        cardStart.Title = "启动";
        cardStart.Subtitle = "";
        cardStart.Location = new Point(24, 452);
        cardStart.Size = new Size(434, 130);
        Controls.Add(cardStart);

        AddLabel(cardStart, "开机自动运行（最小化到托盘）", 20, 58, Theme.F95, Theme.Text);
        toggleAutoStart = new ToggleSwitch();
        toggleAutoStart.Location = new Point(434 - 20 - 46, 55);
        toggleAutoStart.CheckedChanged += delegate { cfg.AutoStart = toggleAutoStart.Checked; };
        cardStart.Controls.Add(toggleAutoStart);

        AddLabel(cardStart, "启动时最小化到托盘", 20, 94, Theme.F95, Theme.Text);
        toggleStartMin = new ToggleSwitch();
        toggleStartMin.Location = new Point(434 - 20 - 46, 91);
        toggleStartMin.CheckedChanged += delegate { cfg.StartMinimized = toggleStartMin.Checked; };
        cardStart.Controls.Add(toggleStartMin);
    }

    // ------------------------------------------------------------------
    //  右列
    // ------------------------------------------------------------------
    void BuildRightColumn()
    {
        int x = 482;

        cardC = new Card();
        cardC.Title = "虚拟显示器驱动";
        cardC.Subtitle = "Parsec Virtual Display Driver（WHQL 签名）";
        cardC.Location = new Point(x, 64);
        cardC.Size = new Size(434, 170);
        Controls.Add(cardC);

        driverDot = new Panel();
        driverDot.BackColor = Theme.Muted;
        driverDot.Size = new Size(10, 10);
        driverDot.Location = new Point(22, 80);
        cardC.Controls.Add(driverDot);

        driverStatus = new Label();
        driverStatus.Text = "检测中…";
        driverStatus.Font = Theme.F95;
        driverStatus.ForeColor = Theme.Text;
        driverStatus.BackColor = Theme.Card;
        driverStatus.AutoSize = false;
        driverStatus.Size = new Size(390, 24);
        driverStatus.Location = new Point(40, 73);
        cardC.Controls.Add(driverStatus);

        FlatButton installBtn = new FlatButton();
        installBtn.Text = "下载并安装驱动";
        installBtn.Size = new Size(150, 34);
        installBtn.Location = new Point(20, 105);
        installBtn.Click += delegate { OnInstallDriver(); };
        cardC.Controls.Add(installBtn);

        FlatButton recheckBtn = new FlatButton();
        recheckBtn.Text = "重新检测";
        recheckBtn.Ghost = false;
        recheckBtn.Size = new Size(100, 34);
        recheckBtn.Location = new Point(182, 105);
        recheckBtn.Click += delegate { UpdateDriverStatus(); };
        cardC.Controls.Add(recheckBtn);

        FlatButton homeBtn = new FlatButton();
        homeBtn.Text = "驱动主页";
        homeBtn.Ghost = true;
        homeBtn.Size = new Size(100, 34);
        homeBtn.Location = new Point(294, 105);
        homeBtn.Click += delegate
        {
            try { System.Diagnostics.Process.Start(ParsecVdd.HomePage); } catch { }
        };
        cardC.Controls.Add(homeBtn);

        Label drvHint = new Label();
        drvHint.Text = "支持 Win10 1909+ / Win11；安装需要管理员权限。";
        drvHint.Font = Theme.F9;
        drvHint.ForeColor = Theme.SubText;
        drvHint.BackColor = Theme.Card;
        drvHint.AutoSize = true;
        drvHint.Location = new Point(20, 146);
        cardC.Controls.Add(drvHint);

        cardD = new Card();
        cardD.Title = "解除方式（内置，必读）";
        cardD.Subtitle = "屏幕被遮蔽后，用下面任一方式恢复";
        cardD.Location = new Point(x, 250);
        cardD.Size = new Size(434, 190);
        Controls.Add(cardD);

        AddLabel(cardD, "解锁键", 20, 84, Theme.F9, Theme.SubText);
        unlockKeyBtn = new FlatButton();
        unlockKeyBtn.Text = cfg.UnlockKey;
        unlockKeyBtn.Size = new Size(64, 32);
        unlockKeyBtn.Location = new Point(118, 78);
        unlockKeyBtn.Font = Theme.F9;
        unlockKeyBtn.Click += delegate
        {
            using (KeyCaptureDialog dlg = new KeyCaptureDialog(cfg.UnlockKey))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Result != null)
                {
                    cfg.UnlockKey = dlg.Result;
                    Keys uk;
                    unlockKeyBtn.Text = UnlockKeyDef.TryParse(cfg.UnlockKey, out uk)
                        ? UnlockKeyDef.Name(uk) : cfg.UnlockKey;
                }
            }
        };
        cardD.Controls.Add(unlockKeyBtn);

        AddLabel(cardD, "连按次数", 200, 84, Theme.F9, Theme.SubText);
        pressCombo = UiKit.MakeCombo(100);
        for (int i = 2; i <= 10; i++) pressCombo.Items.Add(i + " 次");
        pressCombo.Location = new Point(434 - 20 - 100, 78);
        pressCombo.SelectedIndexChanged += delegate
        {
            if (loading) return;
            if (pressCombo.SelectedIndex >= 0) cfg.RequiredPresses = pressCombo.SelectedIndex + 2;
        };
        cardD.Controls.Add(pressCombo);

        AddLabel(cardD, "备用热键", 20, 126, Theme.F9, Theme.SubText);
        hotkeyBtn = new FlatButton();
        hotkeyBtn.Text = cfg.Hotkey;
        hotkeyBtn.Size = new Size(210, 32);
        hotkeyBtn.Location = new Point(118, 120);
        hotkeyBtn.Font = Theme.F9;
        hotkeyBtn.Click += delegate
        {
            using (HotkeyDialog dlg = new HotkeyDialog(cfg.Hotkey))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Result != null)
                {
                    cfg.Hotkey = dlg.Result;
                    hotkeyBtn.Text = dlg.Result;
                }
            }
        };
        cardD.Controls.Add(hotkeyBtn);

        AddLabel(cardD, "解锁键在远程模式期间会被拦截，不会输入到远控画面。", 20, 158, Theme.F9, Theme.SubText);

        // 作者（与左列“启动”卡片同尺寸对齐，整卡点击打开项目页）
        cardGit = new Card();
        cardGit.Title = "作者";
        cardGit.Subtitle = "";
        cardGit.Location = new Point(x, 452);
        cardGit.Size = new Size(434, 130);
        cardGit.Cursor = Cursors.Hand;
        cardGit.Click += delegate { OpenProjectPage(); };
        Controls.Add(cardGit);

        AvatarBadge avatar = new AvatarBadge();
        avatar.Size = new Size(64, 64);
        avatar.Location = new Point(56, 38);
        avatar.Click += delegate { OpenProjectPage(); };
        cardGit.Controls.Add(avatar);

        Label ghName = new Label();
        ghName.Text = "jamhenry";
        ghName.Font = Theme.F105;
        ghName.ForeColor = Theme.Text;
        ghName.BackColor = Theme.Card;
        ghName.AutoSize = true;
        ghName.Cursor = Cursors.Hand;
        ghName.Location = new Point(138, 58);
        ghName.Click += delegate { OpenProjectPage(); };
        cardGit.Controls.Add(ghName);

        Label ghArrow = new Label();
        ghArrow.Text = "↗";
        ghArrow.Font = Theme.F12;
        ghArrow.ForeColor = Theme.SubText;
        ghArrow.BackColor = Theme.Card;
        ghArrow.AutoSize = true;
        ghArrow.Cursor = Cursors.Hand;
        ghArrow.Location = new Point(398, 56);
        ghArrow.Click += delegate { OpenProjectPage(); };
        cardGit.Controls.Add(ghArrow);

        Label ghHint = new Label();
        ghHint.Text = "点击查看项目仓库";
        ghHint.Font = Theme.F9;
        ghHint.ForeColor = Theme.SubText;
        ghHint.BackColor = Theme.Card;
        ghHint.AutoSize = true;
        ghHint.Cursor = Cursors.Hand;
        Size ghHintSize = TextRenderer.MeasureText(ghHint.Text, ghHint.Font);
        ghHint.Location = new Point(398 - 8 - ghHintSize.Width, 56 + (ghArrow.PreferredHeight - ghHintSize.Height) / 2);
        ghHint.Click += delegate { OpenProjectPage(); };
        cardGit.Controls.Add(ghHint);
    }

    void OpenProjectPage()
    {
        try { System.Diagnostics.Process.Start("https://github.com/jamhenry/MagicScreen"); } catch { }
    }

    // ------------------------------------------------------------------
    //  底部
    // ------------------------------------------------------------------
    void BuildBottomBar()
    {
        testBtn = new FlatButton();
        testBtn.Text = "测试 15 秒";
        testBtn.Ghost = true;
        testBtn.Size = new Size(120, 40);
        testBtn.Location = new Point(24, 611);
        testBtn.Click += delegate { ctx.RunTest(15); RefreshStatus(); };
        Controls.Add(testBtn);

        saveBtn = new FlatButton();
        saveBtn.Text = "保存设置";
        saveBtn.Size = new Size(120, 40);
        saveBtn.Location = new Point(ClientSize.Width - 24 - 210 - 12 - 120, 611);
        saveBtn.Click += delegate
        {
            SaveFromUi();
            WarnOverlayIncomplete();
            ctx.Toast("设置已保存", cfg.ResWidth + "x" + cfg.ResHeight + "@" + cfg.Refresh
                + " · " + SchemeText());
        };
        Controls.Add(saveBtn);

        primaryBtn = new FlatButton();
        primaryBtn.Text = "保存并开启远程模式";
        primaryBtn.Accent = true;
        primaryBtn.Size = new Size(210, 40);
        primaryBtn.Location = new Point(ClientSize.Width - 24 - 210, 611);
        primaryBtn.Click += delegate
        {
            if (ctx.Session.CurrentState == RemoteSession.State.Active)
            {
                ctx.StopSession();
                return;
            }
            if (ctx.Session.CurrentState != RemoteSession.State.Idle) return;
            SaveFromUi();
            WarnOverlayIncomplete();
            ctx.StartSession();
            RefreshStatus();
        };
        Controls.Add(primaryBtn);

        // 底部状态行：当前工作模式
        modeSwatch = new Panel();
        modeSwatch.Size = new Size(14, 14);
        modeSwatch.Location = new Point(24, 657);
        modeSwatch.Visible = false;
        modeSwatch.Paint += delegate(object s, PaintEventArgs pe)
        {
            using (Pen pen = new Pen(Theme.Border))
                pe.Graphics.DrawRectangle(pen, 0, 0, modeSwatch.Width - 1, modeSwatch.Height - 1);
        };
        Controls.Add(modeSwatch);

        modeLabel = new Label();
        modeLabel.Font = Theme.F9;
        modeLabel.ForeColor = Theme.SubText;
        modeLabel.BackColor = Theme.Bg;
        modeLabel.AutoSize = true;
        modeLabel.Location = new Point(46, 657);
        Controls.Add(modeLabel);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (uiItems.Count == 0) CaptureUi(this);
        MinimumSize = new Size(
            (int)Math.Round(940 * DeviceDpi / 96.0),
            (int)Math.Round(680 * DeviceDpi / 96.0));
        ApplyLayout();
        LayoutCardB();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyLayout();
    }

    int Sc(int v) { return (int)Math.Round(v * DeviceDpi / 96.0 * Theme.UiScale); }

    void CaptureUi(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            UiItem it = new UiItem();
            it.C = c;
            it.Base = c.Bounds;
            it.BaseFont = c.Font;
            uiItems.Add(it);
            CaptureUi(c);
        }
    }

    void ApplyScale(float s)
    {
        Theme.UiScale = s;
        foreach (UiItem it in uiItems)
        {
            Rectangle b = it.Base;
            it.C.Bounds = new Rectangle((int)Math.Round(b.X * s), (int)Math.Round(b.Y * s),
                (int)Math.Round(b.Width * s), (int)Math.Round(b.Height * s));
            it.C.Font = Theme.Scaled(it.BaseFont);
            it.C.Invalidate();
        }
        LayoutCardB();
    }

    // 可缩放布局：卡片网格随窗口水平/垂直居中，底栏贴底（与上方卡片、窗口底边等距），
    // 状态行固定在底边上方。横纵同时放大时整体等比放大（取两轴比例较小者）。
    void ApplyLayout()
    {
        if (!layoutReady) return;
        int W = ClientSize.Width, H = ClientSize.Height;

        float kk = DeviceDpi / 96f;
        float s = Math.Min(W / (940f * kk), H / (680f * kk));
        s = (float)(Math.Round(Math.Max(1f, Math.Min(4f, s)) * 20) / 20.0);
        if (Math.Abs(s - Theme.UiScale) > 0.001f && uiItems.Count > 0)
            ApplyScale(s);

        int dx = Math.Max(0, (W - Sc(940)) / 2);
        int btnH = Sc(40);
        int btnY = H - Sc(29) - btnH;
        int gridH = Sc(518);
        int dy = Math.Max(0, ((btnY - Sc(24)) - Sc(64) - gridH) / 2);
        int gy = Sc(64) + dy;

        cardB.Location = new Point(dx + Sc(24), gy);
        cardB.Size = new Size(Sc(434), Sc(376));
        cardStart.Location = new Point(dx + Sc(24), gy + Sc(388));
        cardStart.Size = new Size(Sc(434), Sc(130));
        cardC.Location = new Point(dx + Sc(482), gy);
        cardC.Size = new Size(Sc(434), Sc(170));
        cardD.Location = new Point(dx + Sc(482), gy + Sc(186));
        cardD.Size = new Size(Sc(434), Sc(190));
        cardGit.Location = new Point(dx + Sc(482), gy + Sc(388));
        cardGit.Size = new Size(Sc(434), Sc(130));

        testBtn.Location = new Point(Sc(24), btnY);
        testBtn.Size = new Size(Sc(120), btnH);
        primaryBtn.Location = new Point(W - Sc(24) - Sc(210), btnY);
        primaryBtn.Size = new Size(Sc(210), btnH);
        saveBtn.Location = new Point(primaryBtn.Left - Sc(12) - Sc(120), btnY);
        saveBtn.Size = new Size(Sc(120), btnH);

        modeLabel.Location = new Point(Sc(46), H - Sc(8) - modeLabel.PreferredHeight);
        modeSwatch.Location = new Point(Sc(24), modeLabel.Top + (modeLabel.PreferredHeight - Sc(14)) / 2);
        modeSwatch.Size = new Size(Sc(14), Sc(14));

        closeBtn.Location = new Point(W - Sc(24) - Sc(36), Sc(14));
        maxBtn.Location = new Point(closeBtn.Left - Sc(8) - Sc(36), Sc(14));
        minBtn.Location = new Point(maxBtn.Left - Sc(8) - Sc(36), Sc(14));
        statusLabel.Location = new Point(minBtn.Left - Sc(12) - Sc(200), Sc(17));
        themeAutoBtn.Location = new Point(statusLabel.Left - Sc(12) - Sc(78), Sc(16));
        themeNightBtn.Location = new Point(themeAutoBtn.Left - Sc(4) - Sc(44), Sc(16));
        themeDayBtn.Location = new Point(themeNightBtn.Left - Sc(4) - Sc(44), Sc(16));
        maxBtn.Text = WindowState == FormWindowState.Maximized ? "❐" : "□";
    }

    // 卡片子标题由 Card 自己绘制（y=38*k 处），内容行必须按实测文字高度从子标题下方
    // 排起，任何 DPI/字体渲染差异或整体缩放比例下都不会与子标题重叠。
    void LayoutCardB()
    {
        float k = DeviceDpi / 96f * Theme.UiScale;
        int subBottom = (int)(38 * k) + TextRenderer.MeasureText(cardB.Subtitle, Theme.Scaled(Theme.F9)).Height;
        int rowY = subBottom + (int)(10 * k);

        schemePhysBtn.Top = rowY;
        schemeMaskBtn.Top = rowY;
        schemeLabel.Location = new Point(schemeLabel.Left,
            rowY + (schemePhysBtn.Height - schemeLabel.PreferredHeight) / 2);

        int hintY = rowY + schemePhysBtn.Height + (int)(8 * k);
        schemeHint.Location = new Point(schemeHint.Left, hintY);

        int panelY = hintY + schemeHint.Height + (int)(6 * k);
        physPanel.Top = panelY;
        maskPanel.Top = panelY;
    }

    // ------------------------------------------------------------------
    //  配置 <-> 界面
    // ------------------------------------------------------------------
    void SyncFromConfig()
    {
        loading = true;
        try
        {
            SetTopology(cfg.TopologyMode);
            SetMaskStyle(cfg.OverlayMode);
            UpdateEffectState();
            int presses = cfg.RequiredPresses;
            if (presses < 2) presses = 2;
            if (presses > 10) presses = 10;
            pressCombo.SelectedIndex = presses - 2;
            toggleStartMin.Checked = cfg.StartMinimized;
            toggleAutoStart.Checked = cfg.AutoStart;
            Keys uk;
            unlockKeyBtn.Text = UnlockKeyDef.TryParse(cfg.UnlockKey, out uk)
                ? UnlockKeyDef.Name(uk) : "Z";
            hotkeyBtn.Text = cfg.Hotkey;
        }
        finally { loading = false; }
    }

    public void ReloadFromConfig()
    {
        if (!IsHandleCreated || IsDisposed) return;
        SyncFromConfig();
    }

    void SaveFromUi()
    {
        cfg.TopologyMode = schemeMaskBtn.Selected ? 1 : 0;
        cfg.OverlayMode = maskPresetBtn.Selected ? 2 : (maskImageBtn.Selected ? 1 : 0);
        cfg.StartMinimized = toggleStartMin.Checked;
        cfg.AutoStart = toggleAutoStart.Checked;
        cfg.RequiredPresses = pressCombo.SelectedIndex >= 0 ? pressCombo.SelectedIndex + 2 : cfg.RequiredPresses;
        ctx.SaveConfig(cfg);
    }

    void SetTopology(int mode)
    {
        cfg.TopologyMode = mode == 0 ? 0 : 1;
        schemePhysBtn.Selected = cfg.TopologyMode == 0;
        schemeMaskBtn.Selected = cfg.TopologyMode == 1;
        schemePhysBtn.Invalidate();
        schemeMaskBtn.Invalidate();

        bool mask = cfg.TopologyMode == 1;
        physPanel.Visible = !mask;
        maskPanel.Visible = mask;
        schemeHint.Text = mask
            ? "只盖住本地屏幕；远端照常看到并操作遮罩下的桌面。"
            : "独占拓扑：物理屏完全断开，只保留虚拟屏。";
        LayoutCardB();
        UpdateEffectState();
    }

    void SetMaskStyle(int style)
    {
        cfg.OverlayMode = style < 0 || style > 2 ? 0 : style;
        maskColorBtn.Selected = cfg.OverlayMode == 0;
        maskPresetBtn.Selected = cfg.OverlayMode == 2;
        maskImageBtn.Selected = cfg.OverlayMode == 1;
        maskColorBtn.Invalidate();
        maskPresetBtn.Invalidate();
        maskImageBtn.Invalidate();
        solidPanel.Visible = cfg.OverlayMode == 0;
        presetPanel.Visible = cfg.OverlayMode == 2;
        overlayPanel.Visible = cfg.OverlayMode == 1;
        UpdateEffectState();
    }

    void UpdateEffectState()
    {
        colorSwatch.BackColor = ParseOverlayColor(cfg.OverlayColor);
        colorHex.Text = Config.NormalizeColor(cfg.OverlayColor);
        overlayImageName.Text = string.IsNullOrEmpty(cfg.OverlayImage) ? "未选择" : cfg.OverlayImage;
        foreach (FlatButton chip in presetBtns)
        {
            bool sel = string.Equals((string)chip.Text, ChipName(cfg.OverlayPreset),
                StringComparison.Ordinal);
            if (chip.Selected != sel) { chip.Selected = sel; chip.Invalidate(); }
        }
        OverlayPreset pre = OverlayPresets.Find(cfg.OverlayPreset);
        if (cfg.OverlayMode == 2 && pre != null)
            maskHint.Text = PresetHint(pre);
        else if (cfg.OverlayMode == 1 && !string.IsNullOrEmpty(cfg.OverlayImage))
            maskHint.Text = "图片盖住本地屏幕；远端仍看到并可操作遮罩下的桌面。";
        else if (cfg.OverlayMode == 1)
            maskHint.Text = "尚未选择图片，开启时将回退为纯色遮罩。";
        else
            maskHint.Text = "纯色盖住本地屏幕；远端照常看到桌面，遮罩对屏幕捕获不可见。";
        preview.SetState(cfg.OverlayMode, ParseOverlayColor(cfg.OverlayColor),
            cfg.OverlayImage, cfg.OverlayPreset);
        UpdateModeStatus();
    }

    static string ChipName(string presetId)
    {
        OverlayPreset p = OverlayPresets.Find(presetId);
        return p != null ? p.Name : "";
    }

    string PresetHint(OverlayPreset pre)
    {
        switch (pre.Id)
        {
            case "away":
                return "底图 + 预计返回倒计时（默认 " + cfg.AwayMinutes + " 分钟）· 托盘可快捷切换";
            case "remote":
                return "底图 + 远程会话指示 · 托盘可快捷切换";
            case "task":
                return "底图 + 实时已运行时长 · 托盘可快捷切换";
            case "standby":
                return "夜景底图 + 实时时钟日期 · 托盘可快捷切换";
            default:
                return "纯渐变 + 大时钟日期 · 托盘可快捷切换";
        }
    }

    void UpdateModeStatus()
    {
        if (cfg.TopologyMode == 0)
        {
            modeLabel.Text = "当前工作模式：断开物理屏（本地熄屏）· 远端虚拟屏 "
                + cfg.ResWidth + " × " + cfg.ResHeight + " @ " + cfg.Refresh + "Hz";
            modeSwatch.Visible = false;
        }
        else if (cfg.OverlayMode == 0)
        {
            modeLabel.Text = "当前工作模式：遮罩层 · 纯色覆盖 "
                + Config.NormalizeColor(cfg.OverlayColor);
            modeSwatch.BackColor = ParseOverlayColor(cfg.OverlayColor);
            modeSwatch.Visible = true;
            modeSwatch.Invalidate();
        }
        else if (cfg.OverlayMode == 2)
        {
            OverlayPreset pre = OverlayPresets.Find(cfg.OverlayPreset);
            modeLabel.Text = "当前工作模式：遮罩层 · 场景 "
                + (pre != null ? pre.Name : cfg.OverlayPreset);
            modeSwatch.Visible = false;
        }
        else
        {
            modeLabel.Text = string.IsNullOrEmpty(cfg.OverlayImage)
                ? "当前工作模式：遮罩层 · 图片未选择（开启时回退纯色覆盖）"
                : "当前工作模式：遮罩层 · 图片覆盖 · " + cfg.OverlayImage;
            modeSwatch.Visible = false;
        }
    }

    Color ParseOverlayColor(string s)
    {
        try { return ColorTranslator.FromHtml(Config.NormalizeColor(s)); }
        catch { return Color.Black; }
    }

    string SchemeText()
    {
        if (cfg.TopologyMode == 0) return "断开物理屏";
        if (cfg.OverlayMode == 2)
        {
            OverlayPreset pre = OverlayPresets.Find(cfg.OverlayPreset);
            return "遮罩场景 " + (pre != null ? pre.Name : cfg.OverlayPreset);
        }
        return cfg.OverlayMode == 1
            ? "遮罩图片"
            : "遮罩纯色 " + Config.NormalizeColor(cfg.OverlayColor);
    }

    void PickOverlayColor()
    {
        using (ColorDialog dlg = new ColorDialog())
        {
            dlg.FullOpen = true;
            dlg.Color = ParseOverlayColor(cfg.OverlayColor);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            cfg.OverlayColor = "#" + dlg.Color.R.ToString("X2")
                + dlg.Color.G.ToString("X2") + dlg.Color.B.ToString("X2");
            UpdateEffectState();
        }
    }

    void WarnOverlayIncomplete()
    {
        if (cfg.TopologyMode == 1 && cfg.OverlayMode == 1
            && string.IsNullOrEmpty(cfg.OverlayImage))
            MessageBox.Show(this,
                "已选择“自定义图片”，但还没有选择图片。\n开启后将回退为纯色遮罩。",
                "遮罩图片未选择", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void PickOverlayImage()
    {
        using (OpenFileDialog dlg = new OpenFileDialog())
        {
            dlg.Title = "选择遮罩图片（将复制到程序目录，并强制转为不透明）";
            dlg.Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg"
                    && ext != ".bmp" && ext != ".gif") ext = ".png";
                string destName = "overlay" + ext;
                string dest = Path.Combine(Config.DirPath, destName);
                if (!string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(dest),
                        StringComparison.OrdinalIgnoreCase))
                    File.Copy(dlg.FileName, dest, true);
                if (!string.IsNullOrEmpty(cfg.OverlayImage)
                    && !string.Equals(cfg.OverlayImage, destName, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(Path.Combine(Config.DirPath, cfg.OverlayImage)); } catch { }
                }
                cfg.OverlayImage = destName;
                UpdateEffectState();
                ctx.Toast("遮罩图片已设置", destName + "（保存后生效）");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "图片处理失败：" + ex.Message, "遮罩图片",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    void AddLabel(Control parent, string text, int x, int y, Font font, Color color)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = font;
        l.ForeColor = color;
        l.BackColor = Theme.Card;
        l.AutoSize = true;
        l.Location = new Point(x, y);
        parent.Controls.Add(l);
    }

    // ------------------------------------------------------------------
    //  分辨率/刷新率
    // ------------------------------------------------------------------
    void RefreshResList()
    {
        loading = true;
        try
        {
            resCombo.Items.Clear();
            List<string> seen = new List<string>();
            foreach (ResMode m in ModeDb.Builtins)
            {
                string k = m.W + "x" + m.H;
                if (seen.Contains(k)) continue;
                seen.Add(k);
                ResEntry e = new ResEntry(m.W, m.H);
                e.Rates = RatesText(m.W, m.H);
                resCombo.Items.Add(e);
            }
            foreach (string p in cfg.CustomPresets)
            {
                int w, h, hz;
                if (!Config.ParsePreset(p, out w, out h, out hz)) continue;
                string k = w + "x" + h;
                if (seen.Contains(k)) continue;
                seen.Add(k);
                ResEntry e = new ResEntry(w, h);
                e.Rates = RatesText(w, h);
                resCombo.Items.Add(e);
            }
            int idx = FindResIndex(cfg.ResWidth, cfg.ResHeight);
            if (idx < 0)
            {
                ResEntry e = new ResEntry(cfg.ResWidth, cfg.ResHeight);
                e.Rates = RatesText(cfg.ResWidth, cfg.ResHeight);
                resCombo.Items.Add(e);
                idx = resCombo.Items.Count - 1;
            }
            resCombo.SelectedIndex = idx;
        }
        finally { loading = false; }
        RefreshRateList();
    }

    // 分辨率下拉项后缀：该尺寸支持的全部刷新率（内置 + 自定义预设）
    string RatesText(int w, int h)
    {
        List<int> rates = new List<int>();
        if (ModeDb.IsBuiltin(w, h))
            foreach (int r in ModeDb.RefreshRatesOf(w, h))
                if (!rates.Contains(r)) rates.Add(r);
        foreach (string p in cfg.CustomPresets)
        {
            int pw, ph, phz;
            if (Config.ParsePreset(p, out pw, out ph, out phz) && pw == w && ph == h)
                if (!rates.Contains(phz)) rates.Add(phz);
        }
        rates.Sort();
        if (rates.Count == 0) return "";
        return string.Join("/", rates.ConvertAll(x => x.ToString()).ToArray()) + "Hz";
    }

    int FindResIndex(int w, int h)
    {
        for (int i = 0; i < resCombo.Items.Count; i++)
        {
            ResEntry re = resCombo.Items[i] as ResEntry;
            if (re != null && re.W == w && re.H == h) return i;
        }
        return -1;
    }

    void RefreshRateList()
    {
        loading = true;
        try
        {
            rateCombo.Items.Clear();
            ResEntry re = resCombo.SelectedItem as ResEntry;
            int w = re != null ? re.W : cfg.ResWidth;
            int h = re != null ? re.H : cfg.ResHeight;

            List<int> rates = new List<int>();
            if (ModeDb.IsBuiltin(w, h))
                foreach (int r in ModeDb.RefreshRatesOf(w, h)) if (!rates.Contains(r)) rates.Add(r);
            foreach (string p in cfg.CustomPresets)
            {
                int pw, ph, phz;
                if (Config.ParsePreset(p, out pw, out ph, out phz) && pw == w && ph == h)
                    if (!rates.Contains(phz)) rates.Add(phz);
            }
            if (w == cfg.ResWidth && h == cfg.ResHeight && cfg.Refresh > 0 && !rates.Contains(cfg.Refresh))
                rates.Add(cfg.Refresh);
            if (rates.Count == 0) rates.Add(60);
            rates.Sort();

            foreach (int r in rates) rateCombo.Items.Add(r + " Hz");
            int sel = rates.IndexOf(cfg.Refresh);
            if (sel < 0)
            {
                // 选择最接近目标刷新率的一项
                int bestDelta = int.MaxValue;
                for (int i = 0; i < rates.Count; i++)
                {
                    int d = Math.Abs(rates[i] - cfg.Refresh);
                    if (d < bestDelta) { bestDelta = d; sel = i; }
                }
            }
            if (sel < 0) sel = 0;
            rateCombo.SelectedIndex = sel;
            if (w == cfg.ResWidth && h == cfg.ResHeight) cfg.Refresh = rates[sel];
        }
        finally { loading = false; }
    }

    void OnResolutionChanged(object sender, EventArgs e)
    {
        if (loading) return;
        ResEntry re = resCombo.SelectedItem as ResEntry;
        if (re == null) return;
        cfg.ResWidth = re.W;
        cfg.ResHeight = re.H;
        RefreshRateList();
        UpdateModeStatus();
    }

    void OnRateChanged(object sender, EventArgs e)
    {
        if (loading) return;
        string t = rateCombo.SelectedItem as string;
        if (t == null) return;
        int hz;
        if (int.TryParse(t.Replace(" Hz", ""), out hz))
        {
            cfg.Refresh = hz;
            UpdateModeStatus();
        }
    }

    void OnAddCustomResolution()
    {
        using (CustomResDialog dlg = new CustomResDialog(cfg.ResWidth, cfg.ResHeight, cfg.Refresh))
        {
            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result == null) return;
            int w, h, hz;
            if (!Config.ParsePreset(dlg.Result, out w, out h, out hz)) return;

            bool builtin = false;
            if (ModeDb.IsBuiltin(w, h))
                foreach (int r in ModeDb.RefreshRatesOf(w, h))
                    if (r == hz) { builtin = true; break; }

            if (!builtin)
            {
                if (!cfg.CustomPresets.Contains(dlg.Result))
                {
                    if (cfg.CustomPresets.Count >= 4)
                    {
                        MessageBox.Show(this, "最多保存 4 个自定义分辨率（第 5 个位置保留给当前选择）。\n请先在设置里删掉不用的（编辑 ini 或在下方重新选择）。",
                            "达到上限", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    cfg.CustomPresets.Add(dlg.Result);
                }
            }
            cfg.ResWidth = w;
            cfg.ResHeight = h;
            cfg.Refresh = hz;
            RefreshResList();
            ctx.Toast("已添加分辨率", dlg.Result + (builtin ? "（驱动内置，无需授权）" : "（开启时需管理员授权）"));
        }
    }

    // ------------------------------------------------------------------
    //  状态刷新
    // ------------------------------------------------------------------
    public void RefreshStatus()
    {
        RemoteSession s = ctx.Session;
        if (s.CurrentState == RemoteSession.State.Active)
        {
            statusLabel.Text = "● " + s.StatusText;
            statusLabel.ForeColor = Theme.Green;
            primaryBtn.Text = "结束远程模式";
            primaryBtn.Accent = false;
            primaryBtn.Danger = true;
            primaryBtn.Enabled = true;
        }
        else if (s.CurrentState == RemoteSession.State.Starting)
        {
            statusLabel.Text = "● 正在启动…";
            statusLabel.ForeColor = Theme.Yellow;
            primaryBtn.Text = "正在启动…";
            primaryBtn.Accent = false;
            primaryBtn.Danger = false;
            primaryBtn.Enabled = false;
        }
        else if (s.CurrentState == RemoteSession.State.Stopping)
        {
            statusLabel.Text = "● 正在恢复显示…";
            statusLabel.ForeColor = Theme.Yellow;
            primaryBtn.Text = "正在恢复…";
            primaryBtn.Accent = false;
            primaryBtn.Danger = false;
            primaryBtn.Enabled = false;
        }
        else
        {
            statusLabel.Text = s.LastError.Length > 0 ? "● " + s.LastError : "● 未运行";
            statusLabel.ForeColor = s.LastError.Length > 0 ? Theme.Red : Theme.Muted;
            primaryBtn.Text = "保存并开启远程模式";
            primaryBtn.Accent = true;
            primaryBtn.Danger = false;
            primaryBtn.Enabled = true;
        }
        if (primaryBtn.Danger != false || primaryBtn.Accent != false) primaryBtn.Invalidate();
        testBtn.Enabled = s.CurrentState == RemoteSession.State.Idle;
        testBtn.Invalidate();
    }

    void UpdateDriverStatus()
    {
        VddStatus st = ParsecVdd.QueryStatus();
        driverStatus.Text = RemoteSession.VddStatusText(st);
        if (st == VddStatus.Ok) driverDot.BackColor = Theme.Green;
        else if (st == VddStatus.NotInstalled) driverDot.BackColor = Theme.Red;
        else driverDot.BackColor = Theme.Yellow;
    }

    // ------------------------------------------------------------------
    //  驱动安装
    // ------------------------------------------------------------------
    void OnInstallDriver()
    {
        DialogResult r = MessageBox.Show(this,
            "将从 Parsec 官方服务器下载并安装虚拟显示器驱动（约 3MB，WHQL 签名）。\n\n"
            + "安装过程需要管理员权限，部分系统安装后需要重启。\n是否继续？",
            "安装虚拟显示器驱动", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r != DialogResult.Yes) return;

        Cursor.Current = Cursors.WaitCursor;
        string err;
        try { err = DriverInstaller.DownloadAndInstall(); }
        finally { Cursor.Current = Cursors.Default; }

        UpdateDriverStatus();
        if (err.Length == 0)
            MessageBox.Show(this, "驱动安装完成，现在可以开启远程模式了。", "安装成功",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        else
            MessageBox.Show(this, err, "驱动安装", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ------------------------------------------------------------------
    //  关闭 = 隐藏到托盘
    // ------------------------------------------------------------------
    void HideToTray(string tip)
    {
        Hide();
        ctx.Toast("MagicScreen", tip);
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (!ctx.Exiting)
        {
            e.Cancel = true;
            HideToTray("程序仍在托盘运行，右键托盘图标可退出");
        }
    }
}
