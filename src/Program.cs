// ============================================================================
//  程序入口：单实例、参数、崩溃兜底、托盘/热键/解锁键钩子、测试模式、自检
// ============================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    public static AppCtx Ctx;
    static Mutex mutex;

    [STAThread]
    static void Main(string[] args)
    {
        bool minimized = false;
        bool exitWhenDone = false;
        bool selftest = false;
        bool dumpTopo = false;
        int testSecs = 0;
        int previewSecs = 0;
        string applyPresets = null;
        foreach (string a in args)
        {
            if (a == "--minimized") minimized = true;
            else if (a == "--exit") exitWhenDone = true;
            else if (a == "--selftest") selftest = true;
            else if (a == "--dump-topology") dumpTopo = true;
            else if (a == "--test") testSecs = 15;
            else if (a.StartsWith("--test="))
            {
                int n;
                if (int.TryParse(a.Substring(7), out n) && n > 0 && n <= 3600) testSecs = n;
            }
            else if (a == "--overlay-preview") previewSecs = 5;
            else if (a.StartsWith("--overlay-preview="))
            {
                int n;
                if (int.TryParse(a.Substring("--overlay-preview=".Length), out n) && n > 0 && n <= 60)
                    previewSecs = n;
            }
            else if (a.StartsWith("--apply-presets="))
                applyPresets = a.Substring("--apply-presets=".Length).Trim('"');
        }

        if (applyPresets != null)
        {
            Environment.ExitCode = ParsecPresets.ApplyInElevatedProcess(applyPresets);
            return;
        }
        if (selftest)
        {
            Environment.ExitCode = SelfTest.Run();
            return;
        }
        if (dumpTopo)
        {
            Environment.ExitCode = SelfTest.DumpTopology();
            return;
        }
        if (previewSecs > 0)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            RunOverlayPreview(Config.Load(), previewSecs);
            return;
        }

        bool created = false;
        mutex = new Mutex(true, "Local\\MagicScreen.SingleInstance", out created);
        if (!created)
        {
            try
            {
                using (EventWaitHandle h = EventWaitHandle.OpenExisting("Local\\MagicScreen.ShowSettings"))
                    h.Set();
            }
            catch { }
            return;
        }

        Config cfg = Config.Load();

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
        {
            OnCrash(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            OnCrash(e.ExceptionObject as Exception);
        };

        Ctx = new AppCtx();
        Ctx.Init(cfg, minimized || cfg.StartMinimized, testSecs, exitWhenDone);
        Application.Run(Ctx);
    }

    static void OnCrash(Exception ex)
    {
        try { Log.Write("未处理异常：" + (ex == null ? "未知" : ex.ToString())); } catch { }
        try { if (Ctx != null) Ctx.BeginCrash(); } catch { }
        try { RemoteSession.EmergencyRestore(); } catch { }
        Environment.Exit(1);
    }

    // 遮罩预览：不碰显示拓扑，把遮罩铺满所有屏幕 N 秒（目测样式用）
    static void RunOverlayPreview(Config cfg, int seconds)
    {
        OverlayPreset pre = cfg.OverlayMode == 2 ? OverlayPresets.Find(cfg.OverlayPreset) : null;
        Log.Write("遮罩预览：" + seconds + " 秒，"
            + (pre != null ? "场景 " + pre.Name
                : cfg.OverlayMode == 1 ? "图片 " + cfg.OverlayImage : "纯色 " + cfg.OverlayColor));
        using (Form host = new Form())
        {
            host.ShowInTaskbar = false;
            host.FormBorderStyle = FormBorderStyle.None;
            host.StartPosition = FormStartPosition.Manual;
            host.Bounds = new Rectangle(-4000, -4000, 1, 1); // 屏幕外，仅提供封送句柄
            host.CreateControl();
            IntPtr h = host.Handle;
            ShieldOverlay.SetInvoker(host);
            ShieldOverlay.Show(cfg, new HashSet<string>());

            ApplicationContext ctx = new ApplicationContext();
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = seconds * 1000;
            timer.Tick += delegate
            {
                timer.Stop();
                ShieldOverlay.Hide();
                timer.Dispose();
                ctx.ExitThread();
            };
            timer.Start();
            Application.Run(ctx);
        }
    }
}

// ---------------------------------------------------------------------------
//  应用上下文：托盘、热键、键盘钩子、进度浮层、会话事件
// ---------------------------------------------------------------------------
public class AppCtx : ApplicationContext
{
    public Config Cfg;
    public MainForm Form;
    TrayHost tray;
    HotkeyWindow hotkey;
    KeyboardHook hook;
    ProgressOverlay overlay;
    RemoteSession session;
    System.Windows.Forms.Timer testTimer;
    RegisteredWaitHandle showReg;
    EventWaitHandle showEvent;
    bool exiting;
    bool autoExit;
    Keys unlockKey = Keys.Z;
    string unlockKeyName = "Z";
    bool unlockDown;
    int unlockCount;
    DateTime unlockLast = DateTime.MinValue;

    public RemoteSession Session { get { return session; } }
    public bool HookAvailable { get { return hook != null && hook.Installed; } }
    public bool HotkeyAvailable { get { return hotkey != null && hotkey.IsRegistered; } }
    public bool Exiting { get { return exiting; } }

    public void Toast(string title, string text)
    {
        try { if (tray != null) tray.ShowBalloon(title, text); } catch { }
    }

    public void Init(Config cfg, bool minimized, int testSecs, bool exitWhenDone)
    {
        Cfg = cfg;
        autoExit = exitWhenDone;
        session = RemoteSession.Current;

        Form = new MainForm(this, cfg);
        Form.CreateControl();
        IntPtr dummy = Form.Handle; // 强制建句柄，后台线程才能 BeginInvoke
        ShieldOverlay.SetInvoker(Form);

        tray = new TrayHost(this);

        hook = new KeyboardHook();
        hook.KeyDown += OnHookKeyDown;
        hook.KeyUp += OnHookKeyUp;
        if (!hook.Install())
            Log.Write("键盘钩子安装失败（安全软件拦截？）备用热键仍可用");

        hotkey = new HotkeyWindow();
        hotkey.Hotkey += OnHotkey;
        if (!hotkey.Register(cfg.Hotkey))
            Log.Write("备用热键注册失败：" + cfg.Hotkey);

        ApplyUnlockKey();
        overlay = new ProgressOverlay();
        session.Changed += OnSessionChanged;

        try
        {
            bool createdNew;
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset,
                "Local\\MagicScreen.ShowSettings", out createdNew);
            showReg = ThreadPool.RegisterWaitForSingleObject(showEvent,
                delegate { try { Form.BeginInvoke(new Action(ShowSettings)); } catch { } },
                null, Timeout.Infinite, false);
        }
        catch { }

        // 上次异常退出留下的快照：启动时先还原，避免用户在错误拓扑上继续操作
        if (DisplayTopo.SnapshotExists())
        {
            try
            {
                string d;
                bool ok = DisplayTopo.RestoreSnapshot(out d);
                Log.Write("启动自愈：发现陈旧快照，还原" + (ok ? "成功" : "失败") + "：" + d);
                if (ok) DisplayTopo.DeleteSnapshot();
            }
            catch (Exception ex) { Log.Write("启动自愈异常：" + ex.Message); }
        }

        ApplyAutoStart(cfg.AutoStart);
        tray.Update();

        if (!minimized) ShowSettings();

        if (testSecs > 0)
        {
            Log.Write("测试模式启动：" + testSecs + " 秒");
            StartSession();
            testTimer = new System.Windows.Forms.Timer();
            testTimer.Interval = testSecs * 1000;
            testTimer.Tick += delegate
            {
                testTimer.Stop();
                Log.Write("测试：时间到，停止远程模式");
                StopSession();
                ThreadPool.QueueUserWorkItem(delegate
                {
                    int waited = 0;
                    while (session.CurrentState != RemoteSession.State.Idle && waited < 30000)
                    {
                        Thread.Sleep(200);
                        waited += 200;
                    }
                    Log.Write("测试：停止完成，状态=" + session.CurrentState);
                    if (autoExit)
                    {
                        try { Form.BeginInvoke(new Action(ExitApp)); } catch { }
                    }
                });
            };
            testTimer.Start();
        }
    }

    // ------------------------------------------------------------------
    //  会话控制
    // ------------------------------------------------------------------
    public void StartSession()
    {
        if (session.CurrentState != RemoteSession.State.Idle) return;

        if (!HookAvailable && !HotkeyAvailable)
        {
            MessageBox.Show(Form,
                "键盘钩子和备用热键都无法注册。\n\n为避免黑屏后无法解除，已拒绝启动。\n请检查安全软件是否拦截了本程序。",
                "安全机制不可用", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // 自定义分辨率预设只对断开方案有意义；遮罩方案不插虚拟屏、不动拓扑
        List<string> presets = Cfg.TopologyMode == 1 ? new List<string>() : Cfg.PresetsToWrite();
        if (presets.Count > 0)
        {
            Cursor.Current = Cursors.WaitCursor;
            string err;
            bool ok;
            try { ok = ParsecPresets.Ensure(presets, out err); }
            finally { Cursor.Current = Cursors.Default; }
            if (!ok)
            {
                if (autoExit) { Log.Write("启动失败（预设）：" + err); ExitApp(); }
                else MessageBox.Show(Form, err, "无法应用自定义分辨率",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        hook.SwallowKey = unlockKey;
        session.StartAsync(Cfg, delegate(bool ok, string err)
        {
            try
            {
                Form.BeginInvoke(new Action(delegate
                {
                    Form.RefreshStatus();
                    tray.Update();
                    if (!ok)
                    {
                        hook.SwallowKey = Keys.None;
                        if (autoExit) { Log.Write("启动失败：" + err); ExitApp(); }
                        else MessageBox.Show(Form, err, "无法开启远程模式",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        tray.ShowBalloon("远程模式已开启", session.StatusText);
                    }
                }));
            }
            catch { }
        });
        Form.RefreshStatus();
        tray.Update();
    }

    public void StopSession()
    {
        if (session.CurrentState != RemoteSession.State.Active
            && session.CurrentState != RemoteSession.State.Starting) return;
        session.StopAsync();
        Form.RefreshStatus();
        tray.Update();
    }

    // ------------------------------------------------------------------
    //  遮罩场景（托盘快捷切换）
    // ------------------------------------------------------------------
    public void ApplyOverlayPreset(string id, int awayMinutes)
    {
        OverlayPreset pre = OverlayPresets.Find(id);
        if (pre == null) return;
        Cfg.OverlayMode = 2;
        Cfg.OverlayPreset = pre.Id;
        if (awayMinutes > 0) Cfg.AwayMinutes = awayMinutes;
        SaveConfig(Cfg);

        bool overlayActive = session.IsActive && Cfg.TopologyMode == 1;
        if (overlayActive)
        {
            int mins = awayMinutes > 0 ? awayMinutes : Cfg.AwayMinutes;
            ShieldOverlay.ChangePreset(pre, mins);
            string extra = pre.Id == "away" ? "（" + mins + " 分钟）" : "";
            Toast("遮罩场景已切换", pre.Name + extra);
        }
        else
        {
            Toast("遮罩场景已选择", pre.Name + "（开启远程模式·遮罩方案时生效）");
        }
        try { Form.ReloadFromConfig(); } catch { }
        tray.Update();
    }

    public void ApplyOverlayPresetAwayCustom()
    {
        using (PresetMinutesDialog dlg = new PresetMinutesDialog(Cfg.AwayMinutes))
        {
            if (dlg.ShowDialog(Form) != DialogResult.OK) return;
            ApplyOverlayPreset("away", dlg.Minutes);
        }
    }

    public void RunTest(int seconds)
    {
        if (session.CurrentState != RemoteSession.State.Idle) return;
        StartSession();
        if (testTimer != null) testTimer.Stop();
        testTimer = new System.Windows.Forms.Timer();
        testTimer.Interval = seconds * 1000;
        testTimer.Tick += delegate
        {
            testTimer.Stop();
            StopSession();
        };
        testTimer.Start();
    }

    // ------------------------------------------------------------------
    //  解锁键连按
    // ------------------------------------------------------------------
    void OnHookKeyDown(Keys key)
    {
        if (key != unlockKey) return;
        if (!session.IsActive) return;
        if (unlockDown) return; // 过滤操作系统按键重复
        unlockDown = true;

        DateTime now = DateTime.Now;
        if (unlockCount > 0 && (now - unlockLast).TotalMilliseconds > Cfg.MaxGapMs) unlockCount = 0;
        unlockLast = now;
        unlockCount++;

        if (unlockCount >= Cfg.RequiredPresses)
        {
            unlockCount = 0;
            overlay.CompleteAndHide();
            ShieldOverlay.ClearProgress();
            tray.ShowBalloon("正在解除…", "已连按 " + unlockKeyName + " 键，正在恢复显示");
            StopSession();
        }
        else
        {
            overlay.ShowProgress(unlockCount, Cfg.RequiredPresses, unlockKeyName);
            ShieldOverlay.SetProgress(unlockCount, Cfg.RequiredPresses, unlockKeyName);
        }
    }

    void OnHookKeyUp(Keys key)
    {
        if (key == unlockKey) unlockDown = false;
    }

    void OnHotkey()
    {
        Log.Write("备用热键触发");
        if (session.IsActive || session.CurrentState == RemoteSession.State.Starting)
        {
            ShieldOverlay.ClearProgress();
            tray.ShowBalloon("正在解除…", "备用热键已触发，正在恢复显示");
            StopSession();
        }
    }

    void OnSessionChanged()
    {
        bool active = session.IsActive || session.CurrentState == RemoteSession.State.Starting;
        if (!active) ShieldOverlay.ClearProgress();
        if (hook != null) hook.SwallowKey = active ? unlockKey : Keys.None;
        try
        {
            Form.BeginInvoke(new Action(delegate
            {
                Form.RefreshStatus();
                tray.Update();
                if (!session.IsActive && session.CurrentState != RemoteSession.State.Starting)
                    overlay.HideOverlay();
            }));
        }
        catch { }
    }

    // ------------------------------------------------------------------
    //  配置保存（热键重注册、开机自启）
    // ------------------------------------------------------------------
    public void SaveConfig(Config cfg)
    {
        Cfg = cfg;
        cfg.Save();
        ApplyAutoStart(cfg.AutoStart);
        if (hotkey != null)
        {
            hotkey.Unregister();
            if (!hotkey.Register(cfg.Hotkey))
            {
                Log.Write("保存后热键注册失败：" + cfg.Hotkey);
                MessageBox.Show(Form, "热键 " + cfg.Hotkey + " 注册失败（可能被其他程序占用），\n请换一个组合。",
                    "热键不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        ApplyUnlockKey();
        tray.Update();
    }

    void ApplyUnlockKey()
    {
        Keys k;
        if (!UnlockKeyDef.TryParse(Cfg.UnlockKey, out k)) k = Keys.Z;
        unlockKey = k;
        unlockKeyName = UnlockKeyDef.Name(k);
        bool active = session != null
            && (session.IsActive || session.CurrentState == RemoteSession.State.Starting);
        if (hook != null) hook.SwallowKey = active ? unlockKey : Keys.None;
    }

    public static void ApplyAutoStart(bool on)
    {
        try
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (k == null) return;
                if (on) k.SetValue("MagicScreen", "\"" + Application.ExecutablePath + "\" --minimized");
                else k.DeleteValue("MagicScreen", false);
            }
        }
        catch (Exception ex)
        {
            Log.Write("开机自启设置失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    //  界面
    // ------------------------------------------------------------------
    public void ShowSettings()
    {
        try
        {
            if (Form.WindowState == FormWindowState.Minimized)
                Form.WindowState = FormWindowState.Normal;
            Form.Show();
            Form.Activate();
            Form.BringToFront();
            Form.RefreshStatus();
            tray.Update();
        }
        catch { }
    }

    public void ExitRequested()
    {
        if (exiting) return;
        exiting = true;
        Log.Write("用户退出");
        try { if (hook != null) hook.Dispose(); } catch { }
        try { if (hotkey != null) hotkey.Dispose(); } catch { }
        try { if (overlay != null) overlay.HideOverlay(); } catch { }

        if (session != null && session.CurrentState != RemoteSession.State.Idle)
        {
            session.StopAsync();
            int waited = 0;
            while (session.CurrentState != RemoteSession.State.Idle && waited < 25000)
            {
                Application.DoEvents();
                Thread.Sleep(80);
                waited += 80;
            }
            // 兜底：停止流程卡死时至少还原拓扑
            if (session.CurrentState != RemoteSession.State.Idle)
                RemoteSession.EmergencyRestore();
        }

        try { if (tray != null) tray.Dispose(); } catch { }
        try { if (Form != null) Form.Dispose(); } catch { }
        ExitThread();
    }

    public void ExitApp()
    {
        ExitRequested();
    }

    public void BeginCrash()
    {
        try { if (tray != null) tray.Dispose(); } catch { }
    }
}

// ---------------------------------------------------------------------------
//  键盘全局钩子（WH_KEYBOARD_LL）
// ---------------------------------------------------------------------------
public class KeyboardHook : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);

    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;

    IntPtr hookId = IntPtr.Zero;
    LowLevelKeyboardProc proc;
    public Keys SwallowKey = Keys.None; // 远程模式期间吞掉的按键（None=不拦截）

    public bool Installed { get { return hookId != IntPtr.Zero; } }
    public event Action<Keys> KeyDown;
    public event Action<Keys> KeyUp;

    public bool Install()
    {
        if (hookId != IntPtr.Zero) return true;
        proc = HookProc;
        hookId = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
        if (hookId == IntPtr.Zero)
            Log.Write("SetWindowsHookEx 失败，错误码 " + Marshal.GetLastWin32Error());
        return hookId != IntPtr.Zero;
    }

    IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
            if (down || up)
            {
                KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                Keys key = (Keys)k.vkCode;
                try
                {
                    if (down)
                    {
                        Action<Keys> h = KeyDown;
                        if (h != null) h(key);
                    }
                    else
                    {
                        Action<Keys> h = KeyUp;
                        if (h != null) h(key);
                    }
                }
                catch { }
                // 远程模式中吞掉解锁键，避免按键漏进前台窗口
                if (SwallowKey != Keys.None && k.vkCode == (uint)SwallowKey) return (IntPtr)1;
            }
        }
        return CallNextHookEx(hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(hookId);
            hookId = IntPtr.Zero;
        }
    }
}

// ---------------------------------------------------------------------------
//  备用热键（RegisterHotKey，独立于钩子）
// ---------------------------------------------------------------------------
public class HotkeyWindow : NativeWindow, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    const int WM_HOTKEY = 0x0312;
    const uint MOD_NOREPEAT = 0x4000;
    const int HotkeyId = 0xB901;

    public bool IsRegistered { get; private set; }
    public event Action Hotkey;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
    }

    public bool Register(string text)
    {
        Unregister();
        HotkeyDef def;
        if (!HotkeyDef.TryParse(text, out def)) return false;
        if (RegisterHotKey(Handle, HotkeyId, def.Modifiers | MOD_NOREPEAT, def.Vk))
        {
            IsRegistered = true;
            Log.Write("备用热键已注册：" + def.Text);
            return true;
        }
        Log.Write("RegisterHotKey 失败，错误码 " + Marshal.GetLastWin32Error());
        return false;
    }

    public void Unregister()
    {
        if (IsRegistered)
        {
            UnregisterHotKey(Handle, HotkeyId);
            IsRegistered = false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            Action h = Hotkey;
            if (h != null) h();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}

// ---------------------------------------------------------------------------
//  连按进度浮层（不抢焦点）
// ---------------------------------------------------------------------------
public class ProgressOverlay : Form
{
    int count;
    int required = 5;
    string keyName = "Z";
    bool complete;
    System.Windows.Forms.Timer hideTimer;

    public ProgressOverlay()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(15, 17, 21);
        Size = new Size(460, 88);
        DoubleBuffered = true;
        hideTimer = new System.Windows.Forms.Timer();
        hideTimer.Interval = 1800;
        hideTimer.Tick += delegate { hideTimer.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return cp;
        }
    }

    // 连按进度会显示解锁键，不能出现在屏幕捕获里（远程端看不到）
    void EnsureCaptureExcluded()
    {
        ShieldOverlay.ExcludeFromCapture(Handle);
    }

    public void ShowProgress(int c, int req, string key)
    {
        count = c;
        required = Math.Max(1, req);
        keyName = string.IsNullOrEmpty(key) ? "Z" : key;
        complete = false;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - 96);
        if (!Visible) Show();
        EnsureCaptureExcluded();
        TopMost = true;
        Invalidate();
        hideTimer.Stop();
        hideTimer.Start();
    }

    public void CompleteAndHide()
    {
        complete = true;
        Invalidate();
        hideTimer.Stop();
        hideTimer.Start();
    }

    public void HideOverlay()
    {
        hideTimer.Stop();
        Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
        int radius = 18;
        using (System.Drawing.Drawing2D.GraphicsPath path = UiKit.RoundedPath(rect, radius))
        {
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(238, 16, 18, 23)))
                g.FillPath(bg, path);
            using (Pen pen = new Pen(Color.FromArgb(66, 72, 84), 1))
                g.DrawPath(pen, path);
        }

        using (Font f = new Font("Microsoft YaHei UI", 9.5f))
        using (SolidBrush sub = new SolidBrush(Color.FromArgb(156, 163, 175)))
        {
            string cap = complete ? "正在恢复显示…" : "连按 " + keyName + " 键解除防窥  " + count + " / " + required;
            SizeF sz = g.MeasureString(cap, f);
            g.DrawString(cap, f, sub, (Width - sz.Width) / 2, 14);
        }

        int dotCount = required;
        float spacing = Math.Min(28f, (Width - 120f) / Math.Max(1, dotCount));
        float radiusDot = Math.Min(8f, spacing / 2.6f);
        float totalWidth = spacing * (dotCount - 1);
        float startX = Width / 2f - totalWidth / 2f;
        float y = 56f;
        for (int i = 0; i < dotCount; i++)
        {
            Color c;
            if (complete) c = Theme.Green;
            else if (i < count) c = Theme.Accent;
            else c = Color.FromArgb(58, 64, 76);
            using (SolidBrush b = new SolidBrush(c))
                g.FillEllipse(b, startX + i * spacing - radiusDot, y - radiusDot, radiusDot * 2, radiusDot * 2);
        }
    }
}

// ---------------------------------------------------------------------------
//  托盘
// ---------------------------------------------------------------------------
public class TrayHost : IDisposable
{
    AppCtx ctx;
    NotifyIcon ni;
    MenuItem toggleItem;
    readonly List<MenuItem> sceneItems = new List<MenuItem>();
    Icon iconIdle, iconActive, iconBusy;

    public TrayHost(AppCtx c)
    {
        ctx = c;
        iconIdle = MakeIcon(Color.FromArgb(156, 163, 175));
        iconActive = MakeIcon(Color.FromArgb(34, 197, 94));
        iconBusy = MakeIcon(Color.FromArgb(245, 158, 11));

        ni = new NotifyIcon();
        ni.Icon = iconIdle;
        ni.Text = "MagicScreen";
        ni.Visible = true;
        ni.DoubleClick += delegate { ctx.ShowSettings(); };

        ContextMenu menu = new ContextMenu();
        toggleItem = new MenuItem("开启远程模式", delegate
        {
            if (RemoteSession.Current.CurrentState == RemoteSession.State.Idle) ctx.StartSession();
            else ctx.StopSession();
        });
        toggleItem.DefaultItem = true;
        menu.MenuItems.Add(toggleItem);
        menu.MenuItems.Add(new MenuItem("-"));

        // 遮罩场景快捷切换（选择即持久化，遮罩可见时立即生效）
        MenuItem sceneMenu = new MenuItem("遮罩场景");
        MenuItem awayItem = new MenuItem("暂时离开");
        awayItem.MenuItems.Add(SceneItem("15 分钟", "away", 15));
        awayItem.MenuItems.Add(SceneItem("30 分钟", "away", 30));
        awayItem.MenuItems.Add(SceneItem("60 分钟", "away", 60));
        MenuItem customItem = new MenuItem("自定义…",
            delegate { ctx.ApplyOverlayPresetAwayCustom(); });
        awayItem.MenuItems.Add(customItem);
        awayItem.Tag = "away";
        sceneItems.Add(awayItem);
        sceneMenu.MenuItems.Add(awayItem);
        foreach (OverlayPreset p in OverlayPresets.All)
        {
            if (p.Id == "away") continue;
            OverlayPreset captured = p;
            MenuItem item = new MenuItem(p.Name,
                delegate { ctx.ApplyOverlayPreset(captured.Id, 0); });
            item.Tag = p.Id;
            sceneItems.Add(item);
            sceneMenu.MenuItems.Add(item);
        }
        menu.MenuItems.Add(sceneMenu);

        menu.MenuItems.Add(new MenuItem("打开设置", delegate { ctx.ShowSettings(); }));
        menu.MenuItems.Add(new MenuItem("打开驱动下载页", delegate
        {
            try { System.Diagnostics.Process.Start(ParsecVdd.HomePage); } catch { }
        }));
        menu.MenuItems.Add(new MenuItem("-"));
        menu.MenuItems.Add(new MenuItem("退出", delegate { ctx.ExitRequested(); }));
        ni.ContextMenu = menu;
    }

    MenuItem SceneItem(string text, string presetId, int minutes)
    {
        string id = presetId;
        int mins = minutes;
        MenuItem item = new MenuItem(text, delegate { ctx.ApplyOverlayPreset(id, mins); });
        return item;
    }

    static Icon MakeIcon(Color color)
    {
        Bitmap bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 20, 24, 31)))
                g.FillEllipse(bg, 0, 0, 31, 31);
            using (SolidBrush fg = new SolidBrush(color))
                g.FillEllipse(fg, 8, 8, 15, 15);
            using (Pen pen = new Pen(Color.FromArgb(90, color), 2))
                g.DrawEllipse(pen, 3, 3, 25, 25);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Update()
    {
        RemoteSession s = RemoteSession.Current;
        bool active = s.IsActive;
        bool busy = s.CurrentState == RemoteSession.State.Starting || s.CurrentState == RemoteSession.State.Stopping;
        ni.Icon = busy ? iconBusy : (active ? iconActive : iconIdle);
        toggleItem.Text = active || busy ? "结束远程模式" : "开启远程模式";
        bool presetMode = ctx.Cfg != null && ctx.Cfg.OverlayMode == 2;
        foreach (MenuItem item in sceneItems)
        {
            string id = item.Tag as string;
            bool on = presetMode && ctx.Cfg != null && ctx.Cfg.OverlayPreset == id;
            if (item.MenuItems.Count > 0)
            {
                // 带子菜单的项不能设置 Checked，用文本勾号代替
                string baseText = "暂时离开";
                item.Text = on ? "✓ " + baseText : baseText;
            }
            else
            {
                item.Checked = on;
            }
        }
        string text = "MagicScreen · " + s.StatusText;
        if (text.Length > 63) text = text.Substring(0, 63);
        ni.Text = text;
    }

    public void ShowBalloon(string title, string text)
    {
        try
        {
            ni.BalloonTipTitle = title;
            ni.BalloonTipText = text;
            ni.BalloonTipIcon = ToolTipIcon.Info;
            ni.ShowBalloonTip(2500);
        }
        catch { }
    }

    public void Dispose()
    {
        try { ni.Visible = false; ni.Dispose(); } catch { }
        foreach (Icon ic in new Icon[] { iconIdle, iconActive, iconBusy })
            try { if (ic != null) ic.Dispose(); } catch { }
    }
}

// ---------------------------------------------------------------------------
//  驱动下载安装
// ---------------------------------------------------------------------------
public static class DriverInstaller
{
    public static string DownloadAndInstall()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "parsec-vdd-setup.exe");
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "MagicScreen/1.0");
                wc.DownloadFile(ParsecVdd.DownloadUrl, tmp);
            }
        }
        catch (Exception ex)
        {
            return "驱动下载失败（需要联网）：" + ex.Message;
        }

        try
        {
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo();
            psi.FileName = tmp;
            psi.Arguments = "/S"; // NSIS 静默安装
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
            {
                if (p == null) return "无法启动驱动安装程序";
                if (!p.WaitForExit(180000)) return "驱动安装超时，请手动完成";
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "已取消管理员授权，驱动未安装";
        }
        catch (Exception ex)
        {
            return "驱动安装失败：" + ex.Message;
        }

        Thread.Sleep(2500);
        VddStatus st = ParsecVdd.QueryStatus();
        if (st == VddStatus.Ok) return "";
        return RemoteSession.VddStatusText(st) + "。如刚装完驱动，请重启电脑后再试。";
    }
}

// ---------------------------------------------------------------------------
//  「暂时离开」自定义时长（托盘入口）
// ---------------------------------------------------------------------------
public class PresetMinutesDialog : Form
{
    NumericUpDown num;
    public int Minutes { get { return (int)num.Value; } }

    public PresetMinutesDialog(int initial)
    {
        Text = "暂时离开 — 预计时长";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(300, 128);
        Font = new Font("Microsoft YaHei UI", 9f);

        Label l = new Label();
        l.Text = "预计多少分钟后回来？";
        l.AutoSize = true;
        l.Location = new Point(20, 16);
        Controls.Add(l);

        num = new NumericUpDown();
        num.Minimum = 5;
        num.Maximum = 720;
        num.Value = Math.Max(5, Math.Min(720, initial));
        num.Location = new Point(20, 44);
        num.Size = new Size(84, 26);
        Controls.Add(num);

        Label unit = new Label();
        unit.Text = "分钟（5–720）";
        unit.AutoSize = true;
        unit.Location = new Point(112, 48);
        Controls.Add(unit);

        Button ok = new Button();
        ok.Text = "确定";
        ok.DialogResult = DialogResult.OK;
        ok.Location = new Point(104, 88);
        ok.Size = new Size(80, 28);
        Controls.Add(ok);

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Location = new Point(196, 88);
        cancel.Size = new Size(80, 28);
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}

// ---------------------------------------------------------------------------
//  自检（--selftest，不改变显示配置）
// ---------------------------------------------------------------------------
public static class SelfTest
{
    public static int Run()
    {
        List<string> lines = new List<string>();
        bool allOk = true;
        try
        {
            Config cfg = Config.Load();
            string scheme;
            if (cfg.TopologyMode == 0) scheme = "断开物理屏";
            else if (cfg.OverlayMode == 2)
            {
                OverlayPreset pre = OverlayPresets.Find(cfg.OverlayPreset);
                scheme = "遮罩层（场景 " + (pre != null ? pre.Name : cfg.OverlayPreset) + "）";
            }
            else if (cfg.OverlayMode == 1) scheme = "遮罩层（图片 " + cfg.OverlayImage + "）";
            else scheme = "遮罩层（纯色 " + cfg.OverlayColor + "）";
            lines.Add("MagicScreen 自检 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            lines.Add("程序目录：" + Config.DirPath);
            lines.Add("配置：分辨率 " + cfg.ResWidth + "x" + cfg.ResHeight + "@" + cfg.Refresh
                + "，方案=" + scheme
                + "，热键=" + cfg.Hotkey
                + "，解锁键=" + cfg.UnlockKey + "×" + cfg.RequiredPresses);

            HotkeyDef hk;
            bool hkOk = HotkeyDef.TryParse(cfg.Hotkey, out hk);
            lines.Add("热键解析：" + (hkOk ? "OK (" + hk.Text + ")" : "失败"));
            if (!hkOk) allOk = false;

            Keys uk;
            bool ukOk = UnlockKeyDef.TryParse(cfg.UnlockKey, out uk);
            lines.Add("解锁键解析：" + (ukOk ? "OK (" + UnlockKeyDef.Name(uk) + " × " + cfg.RequiredPresses + " 次)"
                : "失败，将回退为 Z"));
            if (!ukOk) allOk = false;

            VddStatus st = ParsecVdd.QueryStatus();
            lines.Add("驱动状态：" + st + "（" + RemoteSession.VddStatusText(st) + "）");
            if (st != VddStatus.Ok) allOk = false;

            if (st == VddStatus.Ok)
            {
                IntPtr h = ParsecVdd.Open();
                if (h == IntPtr.Zero)
                {
                    lines.Add("设备句柄：打开失败");
                    allOk = false;
                }
                else
                {
                    int ver = ParsecVdd.GetVersion(h);
                    lines.Add("设备句柄：OK，VDD 版本 minor=" + ver);
                    ParsecVdd.Close(h);
                }
            }

            lines.Add("活动显示器：");
            lines.Add(DisplayTopo.DescribeDisplays());
            lines.Add("全部路径：");
            lines.Add(DisplayTopo.DumpAllPaths());

            string d;
            bool rt = DisplayTopo.SnapshotRoundtrip(out d);
            lines.Add("快照往返：" + d);
            if (!rt) allOk = false;
            List<PhysicalMonitor> pm = Ddc.Collect(null);
            lines.Add("DDC 物理显示器：" + pm.Count + " 台");
            Ddc.DestroyAll(pm);
            lines.Add("DDC 诊断：");
            lines.Add(Ddc.Diagnose());
        }
        catch (Exception ex)
        {
            lines.Add("自检异常：" + ex);
            allOk = false;
        }

        lines.Add(allOk ? "结果：通过" : "结果：存在失败项");
        try
        {
            File.WriteAllLines(Path.Combine(Config.DirPath, "MagicScreen.selftest.txt"), lines.ToArray(),
                new System.Text.UTF8Encoding(false));
            Log.Write("自检完成：" + (allOk ? "通过" : "失败"));
        }
        catch { }
        return allOk ? 0 : 1;
    }

    // 显示拓扑诊断：写 MagicScreen.topology.txt（含未激活路径）
    public static int DumpTopology()
    {
        try
        {
            List<string> lines = new List<string>();
            lines.Add("MagicScreen 显示拓扑 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            lines.Add("活动显示器：");
            lines.Add(DisplayTopo.DescribeDisplays());
            lines.Add("全部路径：");
            lines.Add(DisplayTopo.DumpAllPaths());
            File.WriteAllLines(Path.Combine(Config.DirPath, "MagicScreen.topology.txt"),
                lines.ToArray(), new System.Text.UTF8Encoding(false));
            Log.Write("拓扑诊断已写入 MagicScreen.topology.txt");
            return 0;
        }
        catch (Exception ex)
        {
            try { Log.Write("拓扑诊断失败：" + ex.Message); } catch { }
            return 1;
        }
    }
}
