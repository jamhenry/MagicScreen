// ============================================================================
//  RemoteSession —— 远程模式状态机
//  方案一（TopologyMode=0）：断开物理屏——只保留虚拟屏活动路径，物理输出断开
//  方案二（TopologyMode=1）：遮罩层——不改显示拓扑、不插虚拟屏；本地全屏遮盖
//    （遮罩对屏幕捕获不可见），远程看到并操作遮罩下面的真实桌面
//  启动：快照自愈 → 按方案应用 → 看门狗
//  方案一停止：拔虚拟屏 → 还原快照；方案二停止：直接撤掉遮罩
//  崩溃：EmergencyRestore（还原快照 + 唤醒）与下次启动的陈旧快照自愈
// ============================================================================

using System;
using System.Collections.Generic;
using System.Threading;

public class RemoteSession
{
    public enum State { Idle, Starting, Active, Stopping }

    static readonly RemoteSession instance = new RemoteSession();
    public static RemoteSession Current { get { return instance; } }

    public State CurrentState { get; private set; }
    public string StatusText = "未运行";
    public string LastError = "";
    public string VirtualGdi = "";
    public event Action Changed;

    Config cfg;
    IntPtr vdd = IntPtr.Zero;
    int vddIndex = -1;
    Thread pingThread;
    volatile bool pingRunning;
    volatile bool stopRequested;
    int pingFailures;
    Timer watchdog;
    bool topologyApplied;
    int tickCounter;
    int reassertFailures;
    int modeFixAttempts;
    object gate = new object();

    RemoteSession() { CurrentState = State.Idle; }

    public bool IsActive { get { return CurrentState == State.Active; } }

    void RaiseChanged()
    {
        Action h = Changed;
        if (h != null)
        {
            try { h(); } catch { }
        }
    }

    void SetIdle(string status)
    {
        lock (gate)
        {
            CurrentState = State.Idle;
            StatusText = status;
        }
        RaiseChanged();
    }

    // ------------------------------------------------------------------
    //  启动
    // ------------------------------------------------------------------
    public void StartAsync(Config c, Action<bool, string> done)
    {
        lock (gate)
        {
            if (CurrentState != State.Idle)
            {
                done(false, "远程模式已在运行");
                return;
            }
            CurrentState = State.Starting;
            StatusText = "正在启动…";
            LastError = "";
        }
        stopRequested = false;
        RaiseChanged();
        Thread t = new Thread(delegate()
        {
            string err;
            bool ok = StartCore(c, out err);
            if (!ok) LastError = err;
            done(ok, err);
        });
        t.IsBackground = true;
        t.Name = "MagicScreen.Start";
        t.Start();
    }

    bool StartCore(Config c, out string error)
    {
        error = "";
        cfg = c;
        try
        {
            // 上次异常退出遗留的快照：先还原，防止在错误拓扑上继续
            if (DisplayTopo.SnapshotExists())
            {
                string sd;
                DisplayTopo.RestoreSnapshot(out sd);
                DisplayTopo.DeleteSnapshot();
                Thread.Sleep(300);
            }

            if (c.TopologyMode == 1)
                return StartOverlayOnly(c, out error);

            VddStatus st = ParsecVdd.QueryStatus();
            if (st != VddStatus.Ok)
            {
                error = VddStatusText(st);
                SetIdle("驱动不可用");
                return false;
            }

            vdd = ParsecVdd.Open();
            if (vdd == IntPtr.Zero)
            {
                error = "无法打开虚拟显示器驱动（请尝试重新安装驱动）";
                SetIdle("驱动不可用");
                return false;
            }
            int ver = ParsecVdd.GetVersion(vdd);
            Log.Write("VDD 已打开，版本 minor=" + ver);

            string d;
            if (!DisplayTopo.SaveSnapshot(out d))
                Log.Write("警告：拓扑快照保存失败：" + d);

            vddIndex = ParsecVdd.AddDisplay(vdd);
            if (vddIndex < 0)
            {
                error = "驱动拒绝添加虚拟显示器（服务可能未启动）";
                CleanupFailed();
                SetIdle("启动失败");
                return false;
            }
            Log.Write("虚拟显示器已插入，索引 " + vddIndex);

            pingFailures = 0;
            pingRunning = true;
            pingThread = new Thread(PingLoop);
            pingThread.IsBackground = true;
            pingThread.Name = "MagicScreen.Ping";
            pingThread.Start();

            DisplayInfo vd = DisplayTopo.FindVirtualDisplay(12000);
            if (vd == null && !stopRequested)
            {
                // 有些场景 Windows 不自动激活新显示器，强制扩展一次
                DisplayTopo.ForceExtend(out d);
                vd = DisplayTopo.FindVirtualDisplay(6000);
            }
            if (vd == null)
            {
                error = stopRequested ? "已取消" : "虚拟显示器未激活（驱动异常），已回滚";
                CleanupFailed();
                SetIdle("启动失败");
                return false;
            }

            if (stopRequested)
            {
                error = "已取消";
                CleanupFailed();
                SetIdle("已取消");
                return false;
            }

            bool ok = DisplayTopo.ApplyVirtualOnly(vd, c.ResWidth, c.ResHeight, c.Refresh, out d);
            if (!ok)
            {
                error = "配置显示拓扑失败：" + d;
                CleanupFailed();
                SetIdle("启动失败");
                return false;
            }
            topologyApplied = true;
            Log.Write("拓扑已应用（断开物理屏）：" + d);

            DisplayInfo now = DisplayTopo.FindVirtualDisplay(3000);
            VirtualGdi = now != null ? now.GdiName : vd.GdiName;

            int aw = c.ResWidth, ah = c.ResHeight, ahz = c.Refresh;
            if (DisplayTopo.GetCurrentMode(VirtualGdi, out aw, out ah, out ahz))
                Log.Write("虚拟屏实际分辨率：" + aw + "x" + ah + "@" + ahz
                    + "（目标 " + c.ResWidth + "x" + c.ResHeight + "@" + c.Refresh + "）");

            ShieldOverlay.Hide(); // 断开方案不需要遮罩

            tickCounter = 0;
            reassertFailures = 0;
            modeFixAttempts = 0;
            watchdog = new Timer(WatchdogTick, null, 500, 500);

            lock (gate)
            {
                CurrentState = State.Active;
                StatusText = "虚拟屏 " + aw + "x" + ah + "@" + ahz
                    + " · 物理屏已断开";
            }
            RaiseChanged();
            Log.Write("远程模式已启动");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("StartCore 异常：" + ex);
            error = "启动异常：" + ex.Message;
            CleanupFailed();
            SetIdle("启动失败");
            return false;
        }
    }

    // 遮罩层方案：不动显示拓扑、不插虚拟屏。遮罩窗口对屏幕捕获不可见
    // （WDA_EXCLUDEFROMCAPTURE）且鼠标穿透，远程看到并操作遮罩下面的真实桌面。
    bool StartOverlayOnly(Config c, out string error)
    {
        error = "";
        ShieldOverlay.Show(c, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        tickCounter = 0;
        reassertFailures = 0;
        watchdog = new Timer(WatchdogTick, null, 500, 500);

        string style;
        if (c.OverlayMode == 2)
        {
            OverlayPreset pre = OverlayPresets.Find(c.OverlayPreset);
            style = "场景 " + (pre != null ? pre.Name : "预设");
        }
        else if (c.OverlayMode == 1 && !string.IsNullOrEmpty(c.OverlayImage))
            style = "图片 " + c.OverlayImage;
        else
            style = "纯色 " + Config.NormalizeColor(c.OverlayColor);
        lock (gate)
        {
            CurrentState = State.Active;
            StatusText = "本地已遮罩（" + style + "）· 远程可正常操作";
        }
        RaiseChanged();
        Log.Write("远程模式已启动（遮罩层：仅本地遮盖，远程透出真实桌面）");
        return true;
    }

    // ------------------------------------------------------------------
    //  停止
    // ------------------------------------------------------------------
    public void StopAsync()
    {
        lock (gate)
        {
            if (CurrentState != State.Active && CurrentState != State.Starting) return;
            CurrentState = State.Stopping;
            StatusText = "正在停止…";
        }
        stopRequested = true;
        RaiseChanged();
        Thread t = new Thread(StopCore);
        t.IsBackground = true;
        t.Name = "MagicScreen.Stop";
        t.Start();
    }

    void StopCore()
    {
        try
        {
            Timer wd = watchdog;
            watchdog = null;
            if (wd != null) wd.Dispose();

            ShieldOverlay.Hide();
            StopPingAndRemoveDisplay();
            Thread.Sleep(800);

            if (topologyApplied && DisplayTopo.SnapshotExists())
            {
                string d;
                bool ok = DisplayTopo.RestoreSnapshot(out d);
                Log.Write("停止：还原拓扑 " + (ok ? "成功" : "失败") + " " + d);
                DisplayTopo.DeleteSnapshot();
            }
            topologyApplied = false;

            Thread.Sleep(400);
            // 断开方案可能因老版本 DDC 关过显示器电源，顺手唤醒一次；
            // 遮罩方案没动过显示器电源，不需要
            if (cfg == null || cfg.TopologyMode == 0)
                Ddc.WakePhysicalMonitors(3);
            Log.Write("远程模式已停止");
        }
        catch (Exception ex)
        {
            Log.Write("StopCore 异常：" + ex);
        }
        finally
        {
            SetIdle("未运行");
        }
    }

    void StopPingAndRemoveDisplay()
    {
        pingRunning = false;
        Thread pt = pingThread;
        pingThread = null;
        if (pt != null) pt.Join(800);

        if (vdd != IntPtr.Zero)
        {
            if (vddIndex >= 0)
            {
                try { ParsecVdd.RemoveDisplay(vdd, vddIndex); }
                catch (Exception ex) { Log.Write("移除虚拟屏异常：" + ex.Message); }
                vddIndex = -1;
            }
            ParsecVdd.Close(vdd);
            vdd = IntPtr.Zero;
        }
    }

    void CleanupFailed()
    {
        try
        {
            timerCleanup();
            ShieldOverlay.Hide();
            StopPingAndRemoveDisplay();
            Thread.Sleep(700);
            if (DisplayTopo.SnapshotExists())
            {
                string d;
                DisplayTopo.RestoreSnapshot(out d);
                Log.Write("失败清理：还原拓扑 " + d);
                DisplayTopo.DeleteSnapshot();
            }
            topologyApplied = false;
            Ddc.WakePhysicalMonitors(2);
        }
        catch (Exception ex)
        {
            Log.Write("CleanupFailed 异常：" + ex.Message);
        }
    }

    void timerCleanup()
    {
        Timer wd = watchdog;
        watchdog = null;
        if (wd != null) wd.Dispose();
    }

    // ------------------------------------------------------------------
    //  Ping / 看门狗
    // ------------------------------------------------------------------
    void PingLoop()
    {
        // 实测：虚拟屏出现之前发送 UPDATE 会让驱动永远不激活显示器（45s+），
        // 必须先等它出现在活动拓扑里，再开始 50ms 保活（约 2-3s 不 ping 驱动就会拔掉它）
        while (pingRunning)
        {
            if (DisplayTopo.FindVirtualDisplay(0) != null) break;
            Thread.Sleep(100);
        }
        while (pingRunning)
        {
            IntPtr h = vdd;
            if (h != IntPtr.Zero)
            {
                int rc = ParsecVdd.Update(h);
                if (rc < 0) Interlocked.Increment(ref pingFailures);
                else Interlocked.Exchange(ref pingFailures, 0);
            }
            Thread.Sleep(50);
        }
    }

    void WatchdogTick(object state)
    {
        if (CurrentState != State.Active) return;
        try
        {
            if (cfg != null && cfg.TopologyMode == 1)
            {
                // 遮罩方案：没有虚拟屏可看护，只需定期重申遮罩覆盖范围与置顶层
                tickCounter++;
                if (tickCounter % 4 == 0) ShieldOverlay.Reassert();
                return;
            }

            if (Interlocked.CompareExchange(ref pingFailures, 0, 0) > 20)
            {
                Log.Write("看门狗：驱动通讯失败，自动停止");
                StatusText = "驱动通讯失败，正在恢复…";
                StopAsync();
                return;
            }

            tickCounter++;

            // 每 ~2 秒校验虚拟屏与拓扑
            if (tickCounter % 4 == 0)
            {
                DisplayInfo vd = DisplayTopo.FindVirtualDisplay();
                if (vd == null)
                {
                    Log.Write("看门狗：虚拟屏消失，自动停止");
                    StatusText = "虚拟屏丢失，正在恢复…";
                    StopAsync();
                    return;
                }
                VirtualGdi = vd.GdiName;

                bool phys = false;
                foreach (DisplayInfo di in DisplayTopo.GetActiveDisplays())
                    if (!di.IsVirtual) { phys = true; break; }

                // 断开方案：物理屏被系统/其他软件重新激活时，再次断开
                if (phys)
                {
                    Log.Write("看门狗：检测到物理输出重新出现，重新断开");
                    string d;
                    if (DisplayTopo.ApplyVirtualOnly(vd, cfg.ResWidth, cfg.ResHeight, cfg.Refresh, out d))
                        reassertFailures = 0;
                    else if (++reassertFailures >= 3)
                    {
                        Log.Write("看门狗：断开物理屏失败，自动停止：" + d);
                        StopAsync();
                        return;
                    }
                }
                else reassertFailures = 0;

                // 分辨率守望：部分远控软件的"自适应/跟随窗口"会改虚拟屏分辨率
                int aw, ah, ahz;
                if (DisplayTopo.GetCurrentMode(VirtualGdi, out aw, out ah, out ahz)
                    && (aw != cfg.ResWidth || ah != cfg.ResHeight))
                {
                    if (modeFixAttempts < 10)
                    {
                        modeFixAttempts++;
                        Log.Write("看门狗：虚拟屏分辨率被改为 " + aw + "x" + ah + "@" + ahz
                            + "（目标 " + cfg.ResWidth + "x" + cfg.ResHeight
                            + "），正在恢复（第 " + modeFixAttempts + " 次）");
                        string md;
                        if (!DisplayTopo.SetMode(VirtualGdi, cfg.ResWidth, cfg.ResHeight, cfg.Refresh, false, out md))
                            Log.Write("看门狗：恢复分辨率失败：" + md);
                    }
                    else if (modeFixAttempts == 10)
                    {
                        modeFixAttempts++;
                        Log.Write("看门狗：分辨率反复被修改，已停止自动恢复");
                    }
                }
                else modeFixAttempts = 0;
            }
        }
        catch (Exception ex)
        {
            Log.Write("看门狗异常：" + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    //  崩溃兜底（静态）
    // ------------------------------------------------------------------
    public static void EmergencyRestore()
    {
        try
        {
            RemoteSession s = instance;
            s.pingRunning = false;
            // 驱动在停止 ping 约 1 秒后会自动拔出虚拟屏，等它完成
            Thread.Sleep(1300);
            Log.Write("崩溃兜底：开始还原");
            if (DisplayTopo.SnapshotExists())
            {
                string d;
                DisplayTopo.RestoreSnapshot(out d);
                Log.Write("崩溃兜底还原：" + d);
                DisplayTopo.DeleteSnapshot();
            }
            Thread.Sleep(300);
            Ddc.WakePhysicalMonitors(3);
        }
        catch (Exception ex)
        {
            Log.Write("EmergencyRestore 异常：" + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    //  状态文案
    // ------------------------------------------------------------------
    public static string VddStatusText(VddStatus st)
    {
        switch (st)
        {
            case VddStatus.Ok: return "驱动正常";
            case VddStatus.NotInstalled: return "未安装 Parsec 虚拟显示器驱动";
            case VddStatus.Disabled: return "虚拟显示器适配器已被禁用（设备管理器里启用）";
            case VddStatus.DisabledService: return "驱动服务已禁用";
            case VddStatus.DriverError: return "驱动加载失败（设备管理器显示为叹号）";
            case VddStatus.RestartRequired: return "需要重启电脑后才能使用虚拟显示器";
            case VddStatus.UnknownProblem: return "驱动状态异常（设备管理器查看）";
            case VddStatus.Inaccessible: return "无法访问虚拟显示器适配器";
            default: return "驱动状态未知";
        }
    }
}
