"""入口：GUI、命令行（on/off/status）、自检（--selftest）、测试模式（--test N）。"""

import importlib.util
import os
import shutil
import sys
import threading

from . import __version__
from . import presets as preset_mod
from . import xrandr as xr
from .config import CONFIG_DIR, SELFTEST_PATH, SNAPSHOT_PATH, Config
from .log import log


def _print(msg=""):
    try:
        print(msg, flush=True)
    except Exception:
        pass


def _require(module):
    return importlib.util.find_spec(module) is not None


def run_selftest(cfg):
    lines = []
    fails = [0]

    def add(ok, label, extra=""):
        if not ok:
            fails[0] += 1
        line = ("[OK]   " if ok else "[FAIL] ") + label
        if extra:
            line += "  — " + extra
        lines.append(line)
        return ok

    add(True, "MagicScreen 版本", __version__)
    add(sys.version_info >= (3, 8), "Python", sys.version.split()[0])
    add(_require("gi"), "PyGObject（python3-gi）", "缺失时界面不可用")
    add(_require("Xlib"), "python-xlib（按键抓取）", "缺失时连按解锁不可用")
    display = os.environ.get("DISPLAY", "")
    add(bool(display), "DISPLAY", display or "未设置（需要 X11 会话）")
    if xr.is_wayland_session():
        lines.append("[WARN] 检测到 WAYLAND_DISPLAY：Wayland 会话不支持显示布局控制，请改用 Xorg")
    add(shutil.which("xrandr") is not None, "xrandr 已安装", "软件包 x11-xserver-utils")
    add(shutil.which("cvt") is not None, "cvt 已安装（虚拟屏自定义分辨率）")

    outs = []
    try:
        outs = xr.query()
        add(True, "xrandr 查询", "%d 个输出" % len(outs))
        for o in outs:
            if o.connected:
                lines.append(
                    "        %-14s %s%s"
                    % (
                        o.name,
                        o.geometry() if o.active else "未启用",
                        "  (primary)" if o.primary else "",
                    )
                )
    except Exception as e:
        add(False, "xrandr 查询", str(e))

    virt = xr.list_virtual(outs) if outs else []
    add(bool(virt), "虚拟输出（防护必需）",
        ", ".join(o.name for o in virt) if virt else "未检测到 VKMS/dummy 输出")

    from . import ddc

    have_ddc = ddc.available()
    add(have_ddc, "ddcutil 已安装（可选）", "停止防护时用于唤醒显示器")
    if have_ddc:
        try:
            displays = ddc.detect()
            add(bool(displays), "DDC 显示器探测",
                "%d 台：%s" % (
                    len(displays),
                    ", ".join((d.connector or ("bus %s" % d.bus)) for d in displays),
                ) if displays else "未检测到（检查 i2c 权限：sudo usermod -aG i2c $USER）")
        except Exception as e:
            add(False, "DDC 显示器探测", str(e))

    from .config import normalize_unlock_key, overlay_image_path, parse_hotkey

    add(normalize_unlock_key(cfg.unlock_key) is not None,
        "解锁键配置", cfg.unlock_key)
    add(parse_hotkey(cfg.hotkey) is not None, "备用热键配置", cfg.hotkey)
    if cfg.topology_mode == 0:
        lines.append("        本地屏方案：断开物理屏（独占，无信号）")
    elif cfg.overlay_mode == 2:
        pre = preset_mod.find(cfg.overlay_preset)
        lines.append("        本地屏方案：遮罩层 — 场景 %s"
                     % (pre["name"] if pre else cfg.overlay_preset))
        if pre is not None:
            p = preset_mod.image_path(pre)
            if p is not None:
                add(os.path.exists(p), "预设底图", p)
    else:
        lines.append(
            "        本地屏方案：遮罩层 — %s"
            % ("图片 %s" % cfg.overlay_image if cfg.overlay_mode == 1
               else "纯色 %s" % cfg.overlay_color)
        )
        if cfg.overlay_mode == 1:
            p = overlay_image_path(cfg.overlay_image)
            add(p is not None and p.exists(), "遮罩图片",
                str(p) if p is not None else "未配置")
    add(not os.path.exists(str(SNAPSHOT_PATH)), "当前无遗留会话快照",
        "存在快照：说明上次未正常结束，启动时会自动恢复"
        if os.path.exists(str(SNAPSHOT_PATH)) else "无")

    header = "MagicScreen 魔屏 %s — 自检" % __version__
    text = header + "\n" + "=" * len(header) + "\n" + "\n".join(lines) + "\n"
    try:
        CONFIG_DIR.mkdir(parents=True, exist_ok=True)
        SELFTEST_PATH.write_text(text, encoding="utf-8")
        text += "\n已写入：%s\n" % SELFTEST_PATH
    except OSError as e:
        text += "\n无法写入自检报告：%s\n" % e
    _print(text)
    return 0 if fails[0] == 0 else 1


def _cli(cmd, cfg):
    from . import session as session_mod

    if cmd == "status":
        st = session_mod.current
        _print("状态：%s" % st.status_text())
        if os.path.exists(str(SNAPSHOT_PATH)):
            _print("布局快照：存在（%s）" % SNAPSHOT_PATH)
        if xr.is_wayland_session():
            _print("会话类型：Wayland（不支持，请改用 Xorg）")
        try:
            outs = xr.query()
            for o in outs:
                if o.connected:
                    _print(
                        "  %-14s %s%s"
                        % (
                            o.name,
                            o.geometry() if o.active else "未启用",
                            "  *" if o.primary else "",
                        )
                    )
        except Exception as e:
            _print("xrandr 不可用：%s" % e)
        return 0

    if cmd == "on":
        ok, msg = session_mod.current.start(cfg)
        _print(("已开启：" if ok else "开启失败：") + msg)
        if ok:
            _print("提示：命令行开启没有常驻进程监听解锁键；")
            _print("      建议使用托盘/界面开启以启用连按解除。解除命令：magicscreen off")
        return 0 if ok else 1

    if cmd == "off":
        if os.path.exists(str(SNAPSHOT_PATH)):
            msg = session_mod.recover_if_needed()
            _print(msg or "已恢复显示布局")
            return 0
        st = session_mod.current
        if st.state == "active":
            ok, msg = st.stop()
            _print(msg)
            return 0 if ok else 1
        _print("当前未在防护。")
        return 0
    return 2


def main(argv=None):
    argv = list(sys.argv[1:] if argv is None else argv)
    cfg = Config().load()

    if "--version" in argv:
        _print("MagicScreen 魔屏 %s (Linux)" % __version__)
        return 0
    if "--selftest" in argv:
        return run_selftest(cfg)
    if argv and argv[0] in ("on", "off", "status"):
        return _cli(argv[0], cfg)

    start_minimized = "--minimized" in argv or cfg.start_minimized
    exit_flag = "--exit" in argv
    test_seconds = 0
    if "--test" in argv:
        test_seconds = 15
        try:
            idx = argv.index("--test")
            test_seconds = int(argv[idx + 1])
        except (ValueError, IndexError):
            pass
        test_seconds = max(1, min(test_seconds, 3600))

    try:
        import gi

        gi.require_version("Gtk", "3.0")
        from gi.repository import Gio, GLib, Gtk
    except Exception as e:
        _print("无法加载 GTK3（请安装 python3-gi 与 gir1.2-gtk-3.0）：%s" % e)
        return 1

    from . import session as session_mod
    from .keys import KeyGrabber
    from .overlay import ShieldOverlayHost
    from .tray import Tray
    from .ui import CountOverlay, MainWindow

    class MagicApp(Gtk.Application):
        def __init__(self):
            Gtk.Application.__init__(
                self, application_id="com.github.jamhenry.MagicScreen"
            )
            self.cfg = cfg
            self.window = None
            self.tray = None
            self.grabber = KeyGrabber()
            self.overlay = None
            self.shield_overlay = None
            self._start_min = start_minimized
            self._test_seconds = test_seconds
            self._test_exit = exit_flag
            self._test_armed = False
            self._presented = False
            self._quitting = False

        def do_startup(self):
            Gtk.Application.do_startup(self)
            GLib.set_application_name("MagicScreen 魔屏")
            quit_action = Gio.SimpleAction.new("quit", None)
            quit_action.connect("activate", lambda *_: self.request_quit())
            self.add_action(quit_action)
            self.grabber.on_unlock = lambda: GLib.idle_add(self._unlock_pressed)
            self.grabber.on_hotkey = lambda: GLib.idle_add(self._unlock_pressed)
            self.grabber.on_progress = self._on_progress
            self.shield_overlay = ShieldOverlayHost()
            session_mod.current.overlay = self.shield_overlay

        def do_activate(self):
            if self.window is None:
                self.overlay = CountOverlay()
                self.window = MainWindow(self)
                self.tray = Tray(self)
                threading.Thread(target=self._startup_worker, daemon=True).start()
                GLib.timeout_add_seconds(1, self._tick)
                if self._test_seconds and not self._test_armed:
                    self._test_armed = True
                    GLib.timeout_add(600, self._begin_test)
            if self._start_min and not self._presented:
                log("以最小化模式启动")
            else:
                self.window.show_all()
                self.window.present()
            self._presented = True

        def _startup_worker(self):
            msg = session_mod.recover_if_needed()
            if msg:
                GLib.idle_add(self._show_info, msg)

        def _show_info(self, msg):
            if self.window is not None:
                self.window.show_toast(msg)
            return False

        # ---- 测试模式 ----
        def _begin_test(self):
            self.start_remote_async(cb=self._test_started)
            return False

        def _test_started(self, ok, msg):
            if not ok:
                if self.window:
                    self.window.show_toast("测试启动失败：" + msg, bad=True)
                if self._test_exit:
                    self.quit()
                return
            GLib.timeout_add_seconds(self._test_seconds, self._finish_test)

        def _finish_test(self):
            self.stop_remote_async(cb=self._test_stopped)
            return False

        def _test_stopped(self, ok, msg):
            if self.window:
                self.window.show_toast(
                    ("测试结束：" if ok else "测试结束（有错误）：") + msg,
                    bad=not ok,
                )
            if self._test_exit:
                self.quit()

        # ---- 周期刷新 ----
        def _tick(self):
            st = session_mod.current
            if self.window is not None:
                self.window.refresh_status()
            if self.tray is not None:
                self.tray.update(st.state, st.status_text())
            return True

        # ---- 防护开关 ----
        def start_remote_async(self, cb=None):
            threading.Thread(target=self._start_worker, args=(cb,), daemon=True).start()

        def _start_worker(self, cb):
            ok, msg = self.start_remote()
            if cb is not None:
                GLib.idle_add(cb, ok, msg)

        def start_remote(self):
            u_ok, h_ok, err = self.grabber.activate(
                self.cfg.unlock_key,
                self.cfg.hotkey,
                self.cfg.required_presses,
                self.cfg.max_gap_ms,
            )
            if not (u_ok or h_ok):
                return False, (
                    "解锁键与备用热键都无法注册，出于安全考虑已取消开启。"
                    + (("（%s）" % err) if err else "")
                )
            try:
                ok, msg = session_mod.current.start(self.cfg)
            except Exception as e:
                ok, msg = False, "开启失败：%s" % e
            if not ok:
                self.grabber.deactivate()
                return False, msg
            if not u_ok:
                msg = "警告：解锁键注册失败，请使用备用热键解除。；" + msg
            return True, msg

        def stop_remote_async(self, cb=None, notify=None):
            threading.Thread(
                target=self._stop_worker, args=(cb, notify), daemon=True
            ).start()

        def _stop_worker(self, cb, notify):
            ok, msg = self.stop_remote()
            if notify:
                msg = notify + "；" + msg
            if cb is not None:
                GLib.idle_add(cb, ok, msg)

        def stop_remote(self):
            try:
                ok, msg = session_mod.current.stop()
            except Exception as e:
                ok, msg = False, "停止失败：%s" % e
            self.grabber.deactivate()
            return ok, msg

        def toggle_remote(self):
            st = session_mod.current
            if st.state == "active":
                self.stop_remote_async(cb=self._notify_result)
            elif st.state == "idle":
                self.start_remote_async(cb=self._notify_result)

        # ---- 遮罩场景快捷切换（托盘 / 设置页） ----
        def apply_overlay_preset(self, preset_id, minutes=0):
            pre = preset_mod.find(preset_id)
            if pre is None:
                return
            cfg = self.cfg
            cfg.overlay_mode = 2
            cfg.overlay_preset = pre["id"]
            if minutes and minutes > 0:
                cfg.away_minutes = max(5, min(720, int(minutes)))
            try:
                cfg.save()
            except OSError as e:
                log("保存配置失败：%s" % e)
            st = session_mod.current
            overlay_active = st.state == "active" and cfg.topology_mode == 1
            if overlay_active:
                if self.shield_overlay is not None:
                    self.shield_overlay.change_preset(cfg)
                msg = "遮罩场景已切换：%s" % pre["name"]
                if pre["id"] == "away":
                    msg += "（%d 分钟）" % cfg.away_minutes
            else:
                msg = "遮罩场景已选择：%s（开启遮罩方案时生效）" % pre["name"]
            log(msg)
            if self.window is not None:
                self.window.show_toast(msg)
                self.window.reload_from_config()
            if self.tray is not None:
                self.tray.update(st.state, st.status_text())

        def _notify_result(self, ok, msg):
            if self.window is not None:
                self.window.show_toast(msg if ok else "失败：" + msg, bad=not ok)
            else:
                log(msg if ok else ("失败：" + msg))

        def _on_progress(self, count, required, key_name):
            if self.overlay is not None:
                self.overlay.flash(count, required, key_name)

        def _unlock_pressed(self):
            self.stop_remote_async(
                cb=self._notify_result, notify="已通过按键解除防护"
            )
            return False

        # ---- 窗口/托盘 ----
        def has_tray(self):
            return self.tray is not None and self.tray.available

        def show_window(self):
            if self.window is None:
                return
            self.window.show_all()
            self.window.deiconify()
            self.window.present()

        def request_quit(self):
            if self._quitting:
                return
            st = session_mod.current
            if st.state == "active":
                self._quitting = True
                self.stop_remote_async(
                    cb=self._after_quit_stop, notify="退出前解除防护"
                )
            else:
                self.grabber.deactivate()
                self.quit()

        def _after_quit_stop(self, ok, msg):
            self.quit()

        def do_shutdown(self):
            try:
                self.grabber.deactivate()
            except Exception:
                pass
            if self.shield_overlay is not None:
                try:
                    self.shield_overlay.hide()
                except Exception:
                    pass
            Gtk.Application.do_shutdown(self)

    GLib.set_prgname("magicscreen")
    app = MagicApp()
    return app.run([sys.argv[0]])
