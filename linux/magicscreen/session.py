"""防护会话状态机：开启、停止、看门狗、崩溃恢复。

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
        self.ddc_displays = []
        self.virtual_applied = False
        self.virtual_name = ""
        self.overlay = None          # ShieldOverlayHost（GUI 模式由 app 注入）
        self._lock = threading.RLock()
        self._watchdog = None
        self._stop_evt = threading.Event()
        self._ddc_timer = 0
        self._ddc_retry = 0
        self._virt_fail = 0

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
            log("开始开启防护：TopologyMode=%d" % cfg.topology_mode)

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

            snap = xr.make_snapshot(outs, raw=xr.query_raw())
            try:
                xr.save_snapshot(snap)
            except OSError as e:
                self._reset()
                return False, "无法保存布局快照：%s" % e

            notes = []
            self.virtual_applied = False
            self.virtual_name = ""
            virt = virtual.find(outs, cfg.virtual_output)
            physical = [
                o for o in outs
                if o.connected and not xr.is_virtual_name(o.name)
            ]

            if cfg.topology_mode == 0:
                # 独占虚拟屏（实验）：虚拟输出开为主屏，其余物理输出全部关闭
                if virt is None:
                    notes.append("未找到虚拟输出（Virtual-*/DUMMY*），已降级为扩展 + DDC 方案")
                else:
                    mode, err = virtual.enable(
                        outs, virt.name,
                        cfg.virtual_width, cfg.virtual_height, cfg.virtual_refresh,
                    )
                    if err:
                        notes.append("独占模式启用虚拟屏失败：%s，已降级" % err)
                    else:
                        self.virtual_applied = True
                        self.virtual_name = virt.name
                        for o in physical:
                            xr.run_xrandr(["--output", o.name, "--off"])
                        notes.append("独占虚拟屏 %s（%s）" % (virt.name, mode))

            if cfg.topology_mode == 1 or not self.virtual_applied:
                if virt is not None and not self.virtual_applied:
                    mode, err = virtual.enable(
                        outs, virt.name,
                        cfg.virtual_width, cfg.virtual_height, cfg.virtual_refresh,
                    )
                    if err:
                        notes.append("虚拟屏启用失败：%s" % err)
                    else:
                        self.virtual_applied = True
                        self.virtual_name = virt.name
                        for o in physical:
                            if o.active:
                                xr.run_xrandr(
                                    ["--output", o.name, "--pos",
                                     "%dx0" % cfg.virtual_width]
                                )
                        notes.append("扩展虚拟屏 %s（%s）" % (virt.name, mode))
                elif virt is None:
                    notes.append("未检测到虚拟输出，仅执行 DDC 熄屏")

            # 物理屏遮罩层（遮罩模式下替代 DDC 熄屏；需要图形界面会话）
            ddc_fallback = False
            if cfg.overlay_enabled:
                if not self.virtual_applied:
                    notes.append("未启用虚拟屏，遮罩层无效，已改用 DDC 熄屏")
                    ddc_fallback = True
                elif self.overlay is None:
                    notes.append("遮罩层需要图形界面会话，命令行模式已改用 DDC 熄屏")
                    ddc_fallback = True
                else:
                    ov_ok, ov_msg = self.overlay.show(cfg)
                    notes.append(ov_msg)
                    if not ov_ok:
                        notes.append("遮罩层失败，已回退 DDC 熄屏")
                        ddc_fallback = True

            # DDC 熄屏
            self.ddc_displays = []
            self._ddc_timer = 0
            self._ddc_retry = 0
            if cfg.ddc_off_physical or ddc_fallback:
                if not ddc.available():
                    notes.append("未安装 ddcutil，跳过 DDC 熄屏")
                else:
                    displays = ddc.detect()
                    if not displays:
                        notes.append(
                            "未检测到 DDC 显示器（检查 i2c 权限："
                            "sudo usermod -aG i2c $USER 后重新登录）"
                        )
                    else:
                        self.ddc_displays = displays
                        for d, ok, msg in ddc.power_off(displays, cfg.ddc_off_value):
                            name = d.connector or ("bus %s" % d.bus)
                            notes.append("%s %s" % (name, "已熄屏" if ok else "熄屏失败：" + msg))

            self.started_at = time.time()
            self.state = "active"
            self.detail = "；".join(notes) if notes else "已开启（无附加操作）"
            self._virt_fail = 0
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

            # 恢复后再唤醒显示器
            if ddc.available():
                displays = self.ddc_displays or ddc.detect()
                for d in displays:
                    ddc.set_power(d, 1)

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
    def _reset(self):
        self.state = "idle"
        self.started_at = None
        self.virtual_applied = False
        self.virtual_name = ""
        self.ddc_displays = []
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
        if cfg.overlay_enabled and self.overlay is not None and self.overlay.visible:
            self.overlay.reassert()

        # DDC 周期重申（部分显示器会自行唤醒）
        self._ddc_timer += 5
        if (
            cfg.ddc_off_physical
            and cfg.sustain_off_extend
            and self._ddc_timer >= cfg.sustain_interval_sec
        ):
            self._ddc_timer = 0
            displays = self.ddc_displays
            if not displays and ddc.available():
                self._ddc_retry += 1
                if self._ddc_retry >= 6:  # 约 30 秒重试一次
                    self._ddc_retry = 0
                    displays = ddc.detect()
                    self.ddc_displays = displays
            if displays:
                for d in displays:
                    ddc.set_power(d, cfg.ddc_off_value)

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
            return

        if cfg.topology_mode == 0:
            for o in outs:
                if o.connected and o.active and not xr.is_virtual_name(o.name):
                    xr.run_xrandr(["--output", o.name, "--off"])


current = Session()
