// ============================================================================
//  RemoteSession —— 远程模式状态机
//  启动：快照 → 插虚拟屏 → 等激活 → 应用拓扑 → DDC 熄物理屏 → 看门狗
//  停止：拔虚拟屏 → 还原快照 → 唤醒物理屏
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
    int reassertFailures;
    Timer watchdog;
    List<PhysicalMonitor> ddcHandles = new List<PhysicalMonitor>();
    bool topologyApplied;
    bool currentExclusive;
    int tickCounter;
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
            VddStatus st = ParsecVdd.QueryStatus();
            if (st != VddStatus.Ok)
            {
                error = VddStatusText(st);
                SetIdle("驱动不可用");
                return false;
            }

            // 上次异常退出遗留的快照：先还原，防止在错误拓扑上叠加
            if (DisplayTopo.SnapshotExists())
            {
                string sd;
                DisplayTopo.RestoreSnapshot(out sd);
                DisplayTopo.DeleteSnapshot();
                Thread.Sleep(300);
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

            bool exclusive = c.TopologyMode == 0 && !c.OverlayEnabled;

            if (c.DdcOffPhysical && exclusive && ddcHandles.Count == 0)
            {
                ddcHandles = Ddc.Collect(VirtualGdiSet(vd.GdiName));
                int n = Ddc.PowerOffAll(ddcHandles, c.DdcOffValue);
                Log.Write("DDC 熄屏（独占前）：" + n + "/" + ddcHandles.Count);
            }

            bool ok;
            if (exclusive)
            {
                ok = DisplayTopo.ApplyVirtualOnly(vd, c.ResWidth, c.ResHeight, c.Refresh, out d);
                if (!ok)
                {
                    Log.Write("独占拓扑失败，降级为扩展+DDC：" + d);
                    ok = DisplayTopo.ApplyExtend(vd, c.ResWidth, c.ResHeight, c.Refresh, out d);
                    if (ok) exclusive = false;
                }
            }
            else
            {
                ok = DisplayTopo.ApplyExtend(vd, c.ResWidth, c.ResHeight, c.Refresh, out d);
            }
            if (!ok)
            {
                error = "配置显示拓扑失败：" + d;
                CleanupFailed();
                SetIdle("启动失败");
                return false;
            }
            topologyApplied = true;
            currentExclusive = exclusive;
            Log.Write("拓扑已应用（" + (exclusive ? "独占" : "扩展") + "）：" + d);

            // 扩展模式：拓扑变化后 GDI 名可能已变，重新收集 DDC 句柄并熄屏
            // 独占模式：物理输出已断开，DDC 不可达，沿用拓扑前的熄屏结果
            if (c.DdcOffPhysical && (!exclusive || ddcHandles.Count == 0))
            {
                Ddc.DestroyAll(ddcHandles);
                Thread.Sleep(600);
                ddcHandles = Ddc.Collect(CurrentVirtualGdiSet());
                int n = Ddc.PowerOffAll(ddcHandles, c.DdcOffValue);
                Log.Write("DDC 熄屏（拓扑后）：" + n + "/" + ddcHandles.Count);
                if (ddcHandles.Count == 0)
                    Log.Write("警告：未找到物理显示器 DDC 句柄（不支持 DDC/CI，或切换期间暂时无法通讯）");
            }

            DisplayInfo now = DisplayTopo.FindVirtualDisplay(3000);
            VirtualGdi = now != null ? now.GdiName : vd.GdiName;

            // 遮罩层：盖住所有物理屏（虚拟屏除外），本地只能看到纯色/图片
            if (c.OverlayEnabled)
                ShieldOverlay.Show(c, CurrentVirtualGdiSet());

            tickCounter = 0;
            watchdog = new Timer(WatchdogTick, null, 500, 500);

            lock (gate)
            {
                CurrentState = State.Active;
                StatusText = "虚拟屏 " + c.ResWidth + "x" + c.ResHeight + "@" + c.Refresh
                    + " · " + (exclusive ? "物理屏已断开"
                        : (c.OverlayEnabled ? "物理屏已遮蔽" : "物理屏已扩展并熄屏"));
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
            Ddc.DestroyAll(ddcHandles);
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
            Ddc.DestroyAll(ddcHandles);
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

                if (currentExclusive)
                {
                    // 独占模式下不应存在其他活动输出；被系统/其他软件拉回时重新独占
                    bool extra = false;
                    foreach (DisplayInfo di in DisplayTopo.GetActiveDisplays())
                        if (!di.IsVirtual) { extra = true; break; }
                    if (extra)
                    {
                        Log.Write("看门狗：检测到物理输出重新出现，恢复独占拓扑");
                        string d;
                        if (DisplayTopo.ApplyVirtualOnly(vd, cfg.ResWidth, cfg.ResHeight, cfg.Refresh, out d))
                            reassertFailures = 0;
                        else if (++reassertFailures >= 3)
                        {
                            Log.Write("看门狗：独占拓扑恢复失败，自动停止：" + d);
                            StopAsync();
                            return;
                        }
                    }
                    else reassertFailures = 0;
                }
                else if (vd.X != 0 || vd.Y != 0)
                {
                    // 扩展模式：虚拟屏必须保持主屏 (0,0)
                    Log.Write("看门狗：虚拟屏不再是主屏，重新设置扩展");
                    string d;
                    DisplayTopo.ApplyExtend(vd, cfg.ResWidth, cfg.ResHeight, cfg.Refresh, out d);
                }
            }

            // 遮罩层：定期重申覆盖范围与置顶层（Win+D 等可能把它压下）
            if (cfg != null && cfg.OverlayEnabled && tickCounter % 4 == 0)
                ShieldOverlay.Reassert();

            // 扩展模式 + DDC：物理屏仍是活动输出，定期重申熄屏
            if (cfg != null && cfg.DdcOffPhysical && !currentExclusive && ddcHandles.Count > 0
                && cfg.SustainOffExtend && tickCounter % 6 == 0)
            {
                int n = Ddc.PowerOffAll(ddcHandles, cfg.DdcOffValue);
                if (n == 0)
                {
                    // 句柄可能随显示变化失效，重新收集一次
                    Ddc.DestroyAll(ddcHandles);
                    ddcHandles = Ddc.Collect(CurrentVirtualGdiSet());
                    Ddc.PowerOffAll(ddcHandles, cfg.DdcOffValue);
                }
            }
            // 扩展模式下启动时 DDC 句柄没收齐（拓扑切换期间通讯间歇不可用）：
            // 每 ~30 秒重试一次，一旦恢复立即熄屏
            else if (cfg != null && cfg.DdcOffPhysical && !currentExclusive
                && ddcHandles.Count == 0 && tickCounter % 60 == 0)
            {
                ddcHandles = Ddc.Collect(CurrentVirtualGdiSet());
                if (ddcHandles.Count > 0)
                {
                    int n = Ddc.PowerOffAll(ddcHandles, cfg.DdcOffValue);
                    Log.Write("DDC 补熄屏：" + n + "/" + ddcHandles.Count);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("看门狗异常：" + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    //  集合辅助
    // ------------------------------------------------------------------
    static HashSet<string> VirtualGdiSet(string gdi)
    {
        HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(gdi)) set.Add(gdi);
        return set;
    }

    HashSet<string> CurrentVirtualGdiSet()
    {
        HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DisplayInfo d in DisplayTopo.GetActiveDisplays())
            if (d.IsVirtual && d.GdiName.Length > 0) set.Add(d.GdiName);
        return set;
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
