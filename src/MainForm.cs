// ============================================================================
//  MainForm —— 设置窗口（无边框暗色 + 两列卡片）
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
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
    DarkCombo ddcCombo;
    DarkCombo pressCombo;
    FlatButton exclusiveBtn;
    FlatButton extendBtn;
    FlatButton unlockKeyBtn;
    FlatButton hotkeyBtn;
    ToggleSwitch toggleDdc;
    ToggleSwitch toggleSustain;
    ToggleSwitch toggleStartMin;
    ToggleSwitch toggleAutoStart;

    FlatButton primaryBtn;
    FlatButton testBtn;

    public MainForm(AppCtx context, Config config)
    {
        ctx = context;
        cfg = config;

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
        sub.Text = "远程隐私屏 · 本地熄屏 / 远端虚拟显示器";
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
        Card cardA = new Card();
        cardA.Title = "虚拟屏";
        cardA.Subtitle = "远端看到的显示器和分辨率（Parsec VDD 驱动）";
        cardA.Location = new Point(24, 64);
        cardA.Size = new Size(434, 312);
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

        FlatButton addRes = new FlatButton();
        addRes.Text = "添加自定义分辨率…";
        addRes.Ghost = true;
        addRes.Size = new Size(180, 32);
        addRes.Location = new Point(20, 158);
        addRes.Font = Theme.F9;
        addRes.Click += delegate { OnAddCustomResolution(); };
        cardA.Controls.Add(addRes);

        AddLabel(cardA, "屏幕布局", 20, 210, Theme.F9, Theme.SubText);
        exclusiveBtn = new FlatButton();
        exclusiveBtn.Text = "独占（推荐）";
        exclusiveBtn.Size = new Size(130, 36);
        exclusiveBtn.Location = new Point(118, 202);
        exclusiveBtn.Click += delegate { SetTopology(0); };
        cardA.Controls.Add(exclusiveBtn);

        extendBtn = new FlatButton();
        extendBtn.Text = "扩展 + 熄屏";
        extendBtn.Size = new Size(130, 36);
        extendBtn.Location = new Point(256, 202);
        extendBtn.Click += delegate { SetTopology(1); };
        cardA.Controls.Add(extendBtn);

        Label hint = new Label();
        hint.Text = "独占：物理输出断开，显示器无信号进入待机，最隐蔽。\n扩展：物理屏保留为副屏并用 DDC 指令熄屏（需显示器支持）。";
        hint.Font = Theme.F9;
        hint.ForeColor = Theme.SubText;
        hint.BackColor = Theme.Card;
        hint.AutoSize = false;
        hint.Size = new Size(394, 40);
        hint.Location = new Point(20, 252);
        cardA.Controls.Add(hint);

        Card cardB = new Card();
        cardB.Title = "屏幕效果";
        cardB.Subtitle = "";
        cardB.ContentTop = 50;
        cardB.Location = new Point(24, 392);
        cardB.Size = new Size(434, 174);
        Controls.Add(cardB);

        AddLabel(cardB, "同时用 DDC 关闭物理屏", 20, 58, Theme.F95, Theme.Text);
        toggleDdc = new ToggleSwitch();
        toggleDdc.Location = new Point(434 - 20 - 46, 55);
        toggleDdc.CheckedChanged += delegate { cfg.DdcOffPhysical = toggleDdc.Checked; };
        cardB.Controls.Add(toggleDdc);

        AddLabel(cardB, "扩展模式持续重申熄屏", 20, 98, Theme.F95, Theme.Text);
        toggleSustain = new ToggleSwitch();
        toggleSustain.Location = new Point(434 - 20 - 46, 95);
        toggleSustain.CheckedChanged += delegate { cfg.SustainOffExtend = toggleSustain.Checked; };
        cardB.Controls.Add(toggleSustain);

        AddLabel(cardB, "熄屏强度", 20, 140, Theme.F9, Theme.SubText);
        ddcCombo = UiKit.MakeCombo(210);
        ddcCombo.Items.Add("软关闭（可被唤醒）");
        ddcCombo.Items.Add("硬断电（部分屏失联）");
        ddcCombo.Location = new Point(118, 134);
        ddcCombo.SelectedIndexChanged += delegate
        {
            if (loading) return;
            cfg.DdcOffValue = ddcCombo.SelectedIndex == 1 ? 5 : 4;
        };
        cardB.Controls.Add(ddcCombo);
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
            ctx.Toast("设置已保存", cfg.ResWidth + "x" + cfg.ResHeight + "@" + cfg.Refresh
                + " · " + (cfg.TopologyMode == 0 ? "独占" : "扩展"));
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
            ctx.StartSession();
            RefreshStatus();
        };
        Controls.Add(primaryBtn);
    }

    // ------------------------------------------------------------------
    //  配置 <-> 界面
    // ------------------------------------------------------------------
    void SyncFromConfig()
    {
        loading = true;
        try
        {
            toggleDdc.Checked = cfg.DdcOffPhysical;
            toggleSustain.Checked = cfg.SustainOffExtend;
            ddcCombo.SelectedIndex = cfg.DdcOffValue == 5 ? 1 : 0;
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
            SetTopology(cfg.TopologyMode);
        }
        finally { loading = false; }
    }

    void SaveFromUi()
    {
        cfg.TopologyMode = exclusiveBtn.Selected ? 0 : 1;
        cfg.StartMinimized = toggleStartMin.Checked;
        cfg.AutoStart = toggleAutoStart.Checked;
        cfg.DdcOffPhysical = toggleDdc.Checked;
        cfg.SustainOffExtend = toggleSustain.Checked;
        cfg.RequiredPresses = pressCombo.SelectedIndex >= 0 ? pressCombo.SelectedIndex + 2 : cfg.RequiredPresses;
        ctx.SaveConfig(cfg);
    }

    void SetTopology(int mode)
    {
        cfg.TopologyMode = mode;
        exclusiveBtn.Selected = mode == 0;
        extendBtn.Selected = mode == 1;
        exclusiveBtn.Invalidate();
        extendBtn.Invalidate();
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
