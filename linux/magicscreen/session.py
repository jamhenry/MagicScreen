"""防护会话状态机：开启、停止、看门狗、崩溃恢复。

防护方案（TopologyMode）：
- 0 = 断开物理屏：独占拓扑，物理输出全部关闭（无信号待机），只保留虚拟屏
- 1 = 遮罩层：虚拟屏主屏 + 物理屏扩展，再盖纯色/图片遮罩

Wi-Fi 断连/应用崩溃后，只要 topology.snapshot 还在，
下次启动（或执行 `magicscreen off`）会先恢复显示布局。
"""

import os
import threading
import time

from . import ddc
from . import virtual
from . import xrandr as xr
from .config import SNAPSHOT_PATH
from .log import log


def _wake_ddc():
    # 历史遗留保险：极少数环境下曾用 DDC 熄屏，停止时顺手唤醒
    if not ddc.available():
        return
    try:
        for d in ddc.detect():
            ddc.set_power(d, 1)
    except Exception:
        pass


def recover_if_needed():
    """启动时调用：若存在遗留快照，恢复布局并唤醒显示器。返回提示文本或 None。"""
    if not os.path.exists(str(SNAPSHOT_PATH)):
        return None
    try:
        snap = xr.load_snapshot()
    except Exception as e:
        try:
            os.remove(str(SNAPSHOT_PATH))
        except OSError:
            pass
        log("恢复失败：快照损坏 %s" % e)
        return "发现残留的布局快照但无法读取，已忽略。"
    ok, msg = xr.restore(snap)
    _wake_ddc()
    if ok:
        try:
            os.remove(str(SNAPSHOT_PATH))
        except OSError:
            pass
        log("已恢复上次未正常结束的会话布局")
        return "上次会话未正常结束，已恢复显示布局。"
    log("恢复上次布局部分失败：%s" % msg)
    return "上次会话恢复部分失败：%s（可执行 magicscreen off 重试）" % msg


class Session:
    def __init__(self):
        self.state = "idle"          # idle / starting / active / stopping
        self.detail = "未在防护"
        self.started_at = None
        self.on_change = None        # callable(state, status_text)
        self.virtual_applied = False
        self.virtual_name = ""
        self.physical_count = 0
        self.overlay = None          # ShieldOverlayHost（GUI 模式由 app 注入）
        self._lock = threading.RLock()
        self._watchdog = None
        self._stop_evt = threading.Event()
        self._virt_fail = 0
        self._mode_fix = 0           # 分辨率被外部改动后的自动恢复次数（上限 10）

    # ---- 对外 ----
    def start(self, cfg):
        with self._lock:
            if self.state != "idle":
                return False, "防护已在运行"
            if xr.is_wayland_session():
                return False, (
                    "检测到 Wayland 会话：xrandr 布局控制不可用。"
                    "请在登录界面选择“Xorg”会话后再试。"
                )
            if not xr.have_x11():
                return False, "无法连接 X11（DISPLAY 不可用）或缺少 xrandr"
            self.state = "starting"
            self._notify()
            log("开始开启防护")

            # 遗留快照 = 上次异常退出，先恢复再继续
            if os.path.exists(str(SNAPSHOT_PATH)):
                snap = None
                try:
                    snap = xr.load_snapshot()
                except Exception:
                    pass
                if snap:
                    xr.restore(snap)
                try:
                    os.remove(str(SNAPSHOT_PATH))
                except OSError:
                    pass

            try:
                outs = xr.query()
            except RuntimeError as e:
                self._reset()
                return False, str(e)

            if xr.looks_like_xwayland(outs):
                self._reset()
                return False, (
                    "检测到 XWayland（Wayland 会话中的 X 兼容层），"
                    "无法控制显示输出。请改用 Xorg 会话。"
                )

            virt = virtual.find(outs, cfg.virtual_output)
            if virt is None:
                self._reset()
                return False, (
                    "未找到虚拟输出（Virtual-*/DUMMY*/vkms）。"
                    "请先启用 VKMS 或 dummy 虚拟显示："
                    "sudo modprobe vkms"
                )

            snap = xr.make_snapshot(outs, raw=xr.query_raw())
            try:
                xr.save_snapshot(snap)
            except OSError as e:
                self._reset()
                return False, "无法保存布局快照：%s" % e

            notes = []
            mode, err = virtual.enable(
                outs, virt.name,
                cfg.virtual_width, cfg.virtual_height, cfg.virtual_refresh,
            )
            if err:
                try:
                    os.remove(str(SNAPSHOT_PATH))
                except OSError:
                    pass
                self._reset()
                return False, "虚拟屏启用失败：%s" % err
            self.virtual_applied = True
            self.virtual_name = virt.name
            self._virt_fail = 0
            self._mode_fix = 0
            notes.append("虚拟屏 %s（%s）" % (virt.name, mode))

            if cfg.topology_mode == 0:
                # 方案一：断开物理屏——虚拟屏独占，物理输出全部关闭
                if self.overlay is not None:
                    self.overlay.hide()  # 清掉可能残留的预览遮罩
                self.physical_count = self._disconnect_physical(outs, virt.name)
                if self.physical_count > 0:
                    notes.append("物理屏已断开（%d 台）" % self.physical_count)
                else:
                    notes.append("无物理屏需要断开")
            else:
                # 方案二：遮罩层——物理屏保持点亮并右移，供遮罩层覆盖
                self.physical_count = self._place_physical(outs, virt.name, cfg.virtual_width)
                if self.physical_count == 0:
                    notes.append("物理屏未点亮（检查显示器电源/信号线）")

                # 本地遮罩：纯色 / 图片
                if self.overlay is None:
                    notes.append("命令行模式无法显示遮罩（请用图形界面开启）")
                elif self.physical_count > 0:
                    ov_ok, ov_msg = self.overlay.show(cfg)
                    notes.append(ov_msg)
                    if not ov_ok:
                        notes.append("遮罩层失败：物理屏将显示桌面内容")
                else:
                    notes.append("无物理屏需要遮罩")

            self.started_at = time.time()
            self.state = "active"
            self.detail = "；".join(notes) if notes else "已开启（无附加操作）"
            self._start_watchdog(cfg)
            log("防护已开启：%s" % self.detail)
            self._notify()
            return True, self.detail

    def stop(self):
        with self._lock:
            if self.state != "active":
                return False, "当前未在防护"
            self.state = "stopping"
            self._stop_evt.set()
            self._notify()

            # 先摘遮罩，再恢复显示布局
            if self.overlay is not None:
                try:
                    self.overlay.hide()
                except Exception as e:
                    log("隐藏遮罩层失败：%s" % e)

            notes = []
            ok_all = True
            restored = False
            if os.path.exists(str(SNAPSHOT_PATH)):
                try:
                    snap = xr.load_snapshot()
                    ok, msg = xr.restore(snap)
                    restored = True
                    if ok:
                        try:
                            os.remove(str(SNAPSHOT_PATH))
                        except OSError:
                            pass
                        notes.append("已恢复显示布局")
                    else:
                        ok_all = False
                        notes.append("恢复布局失败：%s（快照已保留，可重试）" % msg)
                except Exception as e:
                    ok_all = False
                    notes.append("恢复布局失败：%s" % e)
            else:
                notes.append("未找到布局快照，未恢复")

            _wake_ddc()

            self._join_watchdog()
            self._reset()
            self.detail = "；".join(notes) if notes else "已停止"
            if restored:
                log("防护已停止：%s" % self.detail)
            self._notify()
            return ok_all, self.detail

    def status_text(self):
        if self.state == "active":
            dur = int(time.time() - (self.started_at or time.time()))
            return "防护中 %02d:%02d — %s" % (dur // 60, dur % 60, self.detail)
        if self.state == "starting":
            return "正在开启…"
        if self.state == "stopping":
            return "正在停止…"
        return self.detail

    # ---- 内部 ----
    def _place_physical(self, outs, virt_name, right_x):
        """点亮已连接的物理屏并依次排到虚拟屏右侧；返回物理屏数量。"""
        count = 0
        x = right_x
        for o in outs:
            if not o.connected or o.name == virt_name:
                continue
            if xr.is_virtual_name(o.name):
                continue
            if o.active:
                xr.run_xrandr(["--output", o.name, "--pos", "%dx0" % x])
                count += 1
            else:
                # 已连接但未点亮：先点亮（对齐 Windows 的 ForceExtend）
                ok, _ = xr.run_xrandr(
                    ["--output", o.name, "--auto", "--pos", "%dx0" % x]
                )
                if ok:
                    count += 1
            x += o.width or 1920
        return count

    def _disconnect_physical(self, outs, virt_name):
        """关闭全部物理输出（虚拟屏保持点亮）；返回已断开的物理屏数量。"""
        count = 0
        for o in outs:
            if not o.connected or o.name == virt_name:
                continue
            if xr.is_virtual_name(o.name):
                continue
            if o.active:
                ok, msg = xr.run_xrandr(["--output", o.name, "--off"])
                if ok:
                    count += 1
                else:
                    log("断开物理输出失败：%s（%s）" % (o.name, msg))
            else:
                count += 1
        return count

    def _reset(self):
        self.state = "idle"
        self.started_at = None
        self.virtual_applied = False
        self.virtual_name = ""
        self.physical_count = 0
        self.detail = "未在防护"

    def _notify(self):
        cb = self.on_change
        if cb is not None:
            try:
                cb(self.state, self.status_text())
            except Exception:
                pass

    def _start_watchdog(self, cfg):
        self._stop_evt.clear()
        self._watchdog = threading.Thread(
            target=self._watchdog_loop, args=(cfg,), daemon=True
        )
        self._watchdog.start()

    def _join_watchdog(self):
        t = self._watchdog
        self._watchdog = None
        if t is not None and t is not threading.current_thread():
            t.join(timeout=2)

    def _watchdog_loop(self, cfg):
        while not self._stop_evt.wait(5):
            try:
                self._tick(cfg)
            except Exception as e:
                log("看门狗异常：%s" % e)

    def _tick(self, cfg):
        if self.state != "active":
            return

        # 遮罩层：重申置顶（全屏应用/切工作区可能把它压下去）
        if self.overlay is not None and self.overlay.visible:
            self.overlay.reassert()

        if not self.virtual_applied:
            return

        try:
            outs = xr.query()
        except RuntimeError:
            return
        v = None
        for o in outs:
            if o.name == self.virtual_name:
                v = o
                break
        if v is None or not v.active:
            self._virt_fail += 1
            if self._virt_fail >= 2:
                log("虚拟屏丢失，自动停止防护")
                self.stop()
                return
            mode, err = virtual.enable(
                outs, self.virtual_name,
                cfg.virtual_width, cfg.virtual_height, cfg.virtual_refresh,
            )
            if err:
                log("尝试恢复虚拟屏失败：%s" % err)
            else:
                self.virtual_applied = True
                self._virt_fail = 0
                if cfg.topology_mode == 0:
                    self.physical_count = self._disconnect_physical(
                        outs, self.virtual_name
                    )
                else:
                    self.physical_count = self._place_physical(
                        outs, self.virtual_name, cfg.virtual_width
                    )
            return

        # 虚拟屏分辨率被远控软件等外部改动时，自动恢复配置的模式
        if (v.width, v.height) != (cfg.virtual_width, cfg.virtual_height):
            if self._mode_fix < 10:
                self._mode_fix += 1
                log("看门狗：虚拟屏分辨率被改动（%dx%d → 目标 %dx%d），自动恢复（%d/10）"
                    % (v.width, v.height, cfg.virtual_width, cfg.virtual_height,
                       self._mode_fix))
                mode, err = virtual.enable(
                    outs, self.virtual_name,
                    cfg.virtual_width, cfg.virtual_height, cfg.virtual_refresh,
                )
                if err:
                    log("恢复虚拟屏分辨率失败：%s" % err)
                elif cfg.topology_mode == 0:
                    self.physical_count = self._disconnect_physical(
                        outs, self.virtual_name
                    )
                else:
                    self.physical_count = self._place_physical(
                        outs, self.virtual_name, cfg.virtual_width
                    )
            return

        # 方案一：物理输出被系统/其他软件重新点亮时，再次断开
        if cfg.topology_mode == 0:
            phys_on = False
            for o in outs:
                if not o.connected or o.name == self.virtual_name:
                    continue
                if xr.is_virtual_name(o.name):
                    continue
                if o.active:
                    phys_on = True
                    break
            if phys_on:
                log("看门狗：检测到物理输出重新点亮，重新断开")
                self.physical_count = self._disconnect_physical(
                    outs, self.virtual_name
                )


current = Session()
