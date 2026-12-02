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
    public ResEntry(int w, int h) { W = w; H = h; }
    public override string ToString() { return W + " × " + H; }
}

public class MainForm : Form
{
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);

    AppCtx ctx;
    Config cfg;
    bool loading;

    Label statusLabel;
    Label driverStatus;
    Panel driverDot;

    DarkCombo resCombo;
    DarkCombo rateCombo;
    DarkCombo pressCombo;
    Card cardA;
    Card cardB;
    Label schemeLabel;
    int effectYMask = 214;
    int effectYPhys = 124;
    FlatButton addResBtn;
    FlatButton schemePhysBtn;
    FlatButton schemeMaskBtn;
    FlatButton maskColorBtn;
    FlatButton maskImageBtn;
    FlatButton overlayPickBtn;
    FlatButton overlayClearBtn;
    Panel maskPanel;
    Panel solidPanel;
    Panel overlayPanel;
    Panel colorSwatch;
    Label colorHex;
    Label overlayImageName;
    Label schemeHint;
    Label effectHint;
    FlatButton unlockKeyBtn;
    FlatButton hotkeyBtn;
    ToggleSwitch toggleStartMin;
    ToggleSwitch toggleAutoStart;

    FlatButton primaryBtn;
    FlatButton testBtn;

    public MainForm(AppCtx context, Config config)
    {
        ctx = context;
        cfg = config;

        // 高 DPI 下整体布局随系统缩放放大（字体按磅值本来就物理放大）
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;

        Text = "MagicScreen";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(940, 660);
        BackColor = Theme.Bg;
        ShowInTaskbar = true;
        DoubleBuffered = true;
        KeyPreview = true;
        MaximizeBox = false;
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
        statusLabel.Size = new Size(240, 22);
        statusLabel.TextAlign = ContentAlignment.MiddleRight;
        statusLabel.Location = new Point(ClientSize.Width - 24 - 36 - 8 - 36 - 12 - 240, 17);
        statusLabel.AutoEllipsis = true;
        statusLabel.MouseDown += DragWindow;
        Controls.Add(statusLabel);

        FlatButton minBtn = MakeTitleButton("—");
        minBtn.Location = new Point(ClientSize.Width - 24 - 36 - 8 - 36, 14);
        minBtn.Click += delegate { HideToTray("已最小化到托盘运行"); };
        Controls.Add(minBtn);

        FlatButton closeBtn = MakeTitleButton("×");
        closeBtn.Location = new Point(ClientSize.Width - 24 - 36, 14);
        closeBtn.Click += delegate { HideToTray("程序仍在托盘运行，右键托盘图标可退出"); };
        Controls.Add(closeBtn);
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

    void DragWindow(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) // WM_NCHITTEST
        {
            base.WndProc(ref m);
            if ((int)m.Result == 1)
            {
                int lp = (int)m.LParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                Point p = PointToClient(new Point(x, y));
                if (p.Y >= 0 && p.Y < 56 && p.X > 0 && p.X < Width - 120)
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
        cardA = new Card();
        cardA.Title = "虚拟屏";
        cardA.Subtitle = "远端看到的显示器和分辨率（仅“断开物理屏”方案使用）";
        cardA.Location = new Point(24, 64);
        cardA.Size = new Size(434, 240);
        Controls.Add(cardA);

        AddLabel(cardA, "分辨率", 20, 80, Theme.F9, Theme.SubText);
        resCombo = UiKit.MakeCombo(230);
        resCombo.Location = new Point(118, 74);
        resCombo.SelectedIndexChanged += OnResolutionChanged;
        cardA.Controls.Add(resCombo);

        AddLabel(cardA, "刷新率", 20, 124, Theme.F9, Theme.SubText);
        rateCombo = UiKit.MakeCombo(230);
        rateCombo.Location = new Point(118, 118);
        rateCombo.SelectedIndexChanged += OnRateChanged;
        cardA.Controls.Add(rateCombo);

        addResBtn = new FlatButton();
        addResBtn.Text = "添加自定义分辨率…";
        addResBtn.Ghost = true;
        addResBtn.Size = new Size(180, 32);
        addResBtn.Location = new Point(20, 158);
        addResBtn.Font = Theme.F9;
        addResBtn.Click += delegate { OnAddCustomResolution(); };
        cardA.Controls.Add(addResBtn);

        cardB = new Card();
        cardB.Title = "本地屏幕";
        cardB.Subtitle = "物理显示器的处理方式，远端画面不受影响";
        cardB.Location = new Point(24, 320);
        cardB.Size = new Size(434, 252);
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

        // 遮罩层专属选项（仅遮罩方案显示）
        maskPanel = new Panel();
        maskPanel.BackColor = Theme.Card;
        maskPanel.Location = new Point(0, 120);
        maskPanel.Size = new Size(434, 88);
        cardB.Controls.Add(maskPanel);

        AddLabel(maskPanel, "遮罩内容", 20, 12, Theme.F9, Theme.SubText);
        maskColorBtn = new FlatButton();
        maskColorBtn.Text = "纯色";
        maskColorBtn.Size = new Size(96, 32);
        maskColorBtn.Location = new Point(118, 6);
        maskColorBtn.Click += delegate { SetMaskStyle(0); };
        maskPanel.Controls.Add(maskColorBtn);

        maskImageBtn = new FlatButton();
        maskImageBtn.Text = "自定义图片";
        maskImageBtn.Size = new Size(124, 32);
        maskImageBtn.Location = new Point(224, 6);
        maskImageBtn.Click += delegate { SetMaskStyle(1); };
        maskPanel.Controls.Add(maskImageBtn);

        // 纯色子行
        solidPanel = new Panel();
        solidPanel.BackColor = Theme.Card;
        solidPanel.Location = new Point(0, 44);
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
        overlayPanel.Location = new Point(0, 44);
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

        effectHint = new Label();
        effectHint.Font = Theme.F9;
        effectHint.ForeColor = Theme.SubText;
        effectHint.BackColor = Theme.Card;
        effectHint.AutoSize = false;
        effectHint.Size = new Size(394, 32);
        effectHint.Location = new Point(20, 214);
        cardB.Controls.Add(effectHint);
    }

    // ------------------------------------------------------------------
    //  右列
    // ------------------------------------------------------------------
    void BuildRightColumn()
    {
        int x = 482;

        Card cardC = new Card();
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

        Card cardD = new Card();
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

        Card cardE = new Card();
        cardE.Title = "启动";
        cardE.Subtitle = "";
        cardE.Location = new Point(x, 452);
        cardE.Size = new Size(434, 130);
        Controls.Add(cardE);

        AddLabel(cardE, "开机自动运行（最小化到托盘）", 20, 58, Theme.F95, Theme.Text);
        toggleAutoStart = new ToggleSwitch();
        toggleAutoStart.Location = new Point(434 - 20 - 46, 55);
        toggleAutoStart.CheckedChanged += delegate { cfg.AutoStart = toggleAutoStart.Checked; };
        cardE.Controls.Add(toggleAutoStart);

        AddLabel(cardE, "启动时最小化到托盘", 20, 94, Theme.F95, Theme.Text);
        toggleStartMin = new ToggleSwitch();
        toggleStartMin.Location = new Point(434 - 20 - 46, 91);
        toggleStartMin.CheckedChanged += delegate { cfg.StartMinimized = toggleStartMin.Checked; };
        cardE.Controls.Add(toggleStartMin);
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
        testBtn.Location = new Point(24, 592);
        testBtn.Click += delegate { ctx.RunTest(15); RefreshStatus(); };
        Controls.Add(testBtn);

        FlatButton saveBtn = new FlatButton();
        saveBtn.Text = "保存设置";
        saveBtn.Size = new Size(120, 40);
        saveBtn.Location = new Point(ClientSize.Width - 24 - 210 - 12 - 120, 592);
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
        primaryBtn.Location = new Point(ClientSize.Width - 24 - 210, 592);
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
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ApplyCardBLayout();
    }

    // 卡片子标题由 Card 自己绘制（y=38*k 处），内容行必须按实测文字高度从子标题下方
    // 排起，任何 DPI/字体渲染差异下都不会与子标题重叠。
    void ApplyCardBLayout()
    {
        float k = DeviceDpi / 96f;
        int subBottom = (int)(38 * k) + TextRenderer.MeasureText(cardB.Subtitle, Theme.F9).Height;
        int rowY = subBottom + (int)(10 * k);

        schemePhysBtn.Top = rowY;
        schemeMaskBtn.Top = rowY;
        schemeLabel.Location = new Point(schemeLabel.Left,
            rowY + (schemePhysBtn.Height - schemeLabel.PreferredHeight) / 2);

        int hintY = rowY + schemePhysBtn.Height + (int)(8 * k);
        schemeHint.Location = new Point(schemeHint.Left, hintY);

        int maskY = hintY + schemeHint.Height + (int)(2 * k);
        maskPanel.Location = new Point(maskPanel.Left, maskY);

        effectYPhys = hintY + schemeHint.Height + (int)(6 * k);
        effectYMask = maskY + maskPanel.Height + (int)(6 * k);
        UpdateEffectState();

        int height = effectYMask + effectHint.Height + (int)(6 * k);
        if (cardB.Height != height) cardB.Height = height;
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

    void SaveFromUi()
    {
        cfg.TopologyMode = schemeMaskBtn.Selected ? 1 : 0;
        cfg.OverlayMode = maskImageBtn.Selected ? 1 : 0;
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
        maskPanel.Visible = cfg.TopologyMode == 1;
        schemeHint.Text = cfg.TopologyMode == 1
            ? "只盖住本地屏幕；远端照常看到并操作遮罩下的桌面。"
            : "独占拓扑：物理屏完全断开，只保留虚拟屏。";

        // 遮罩方案不插虚拟屏，分辨率设置不适用
        bool mask = cfg.TopologyMode == 1;
        resCombo.Enabled = !mask;
        rateCombo.Enabled = !mask;
        addResBtn.Enabled = !mask;
        resCombo.Invalidate();
        rateCombo.Invalidate();
        addResBtn.Invalidate();
        cardA.Subtitle = mask
            ? "遮罩方案不改分辨率：远端看到的就是本机真实桌面"
            : "远端看到的显示器和分辨率（仅“断开物理屏”方案使用）";
        cardA.Invalidate();
        UpdateEffectState();
    }

    void SetMaskStyle(int style)
    {
        cfg.OverlayMode = style == 0 ? 0 : 1;
        maskColorBtn.Selected = cfg.OverlayMode == 0;
        maskImageBtn.Selected = cfg.OverlayMode == 1;
        maskColorBtn.Invalidate();
        maskImageBtn.Invalidate();
        solidPanel.Visible = cfg.OverlayMode == 0;
        overlayPanel.Visible = cfg.OverlayMode == 1;
        UpdateEffectState();
    }

    void UpdateEffectState()
    {
        colorSwatch.BackColor = ParseOverlayColor(cfg.OverlayColor);
        colorHex.Text = Config.NormalizeColor(cfg.OverlayColor);
        overlayImageName.Text = string.IsNullOrEmpty(cfg.OverlayImage) ? "未选择" : cfg.OverlayImage;
        bool mask = cfg.TopologyMode == 1;
        effectHint.Location = new Point(20, mask ? effectYMask : effectYPhys);
        if (!mask)
            effectHint.Text = "物理显示器完全断开（无信号待机），远端只看到虚拟屏。";
        else if (cfg.OverlayMode == 0)
            effectHint.Text = "纯色盖住本地屏幕；远端照常看到桌面，遮罩对屏幕捕获不可见。";
        else if (string.IsNullOrEmpty(cfg.OverlayImage))
            effectHint.Text = "尚未选择图片，开启时将回退为纯色遮罩。";
        else
            effectHint.Text = "图片盖住本地屏幕；远端仍看到并可操作遮罩下的桌面。";
    }

    Color ParseOverlayColor(string s)
    {
        try { return ColorTranslator.FromHtml(Config.NormalizeColor(s)); }
        catch { return Color.Black; }
    }

    string SchemeText()
    {
        if (cfg.TopologyMode == 0) return "断开物理屏";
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
                resCombo.Items.Add(new ResEntry(m.W, m.H));
            }
            foreach (string p in cfg.CustomPresets)
            {
                int w, h, hz;
                if (!Config.ParsePreset(p, out w, out h, out hz)) continue;
                string k = w + "x" + h;
                if (seen.Contains(k)) continue;
                seen.Add(k);
                resCombo.Items.Add(new ResEntry(w, h));
            }
            int idx = FindResIndex(cfg.ResWidth, cfg.ResHeight);
            if (idx < 0)
            {
                resCombo.Items.Add(new ResEntry(cfg.ResWidth, cfg.ResHeight));
                idx = resCombo.Items.Count - 1;
            }
            resCombo.SelectedIndex = idx;
        }
        finally { loading = false; }
        RefreshRateList();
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
    }

    void OnRateChanged(object sender, EventArgs e)
    {
        if (loading) return;
        string t = rateCombo.SelectedItem as string;
        if (t == null) return;
        int hz;
        if (int.TryParse(t.Replace(" Hz", ""), out hz)) cfg.Refresh = hz;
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
