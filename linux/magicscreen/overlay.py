"""物理屏遮罩层（Linux，X11 + GTK3）。

远程防护期间为每块物理显示器创建全屏置顶窗口（主屏通常是虚拟屏，跳过）：
- 纯色：OverlayColor 铺满
- 图片：OverlayImage（存放在配置目录），先铺底色再等比铺满（cover），
  图片透明区域被底色填住，不会透出桌面。

GTK 窗口只能在其主循环线程创建/销毁：会话在工作线程调用 show()/hide() 时，
经 GLib.idle_add 封送并等待完成。
"""

import threading

from .config import normalize_color, overlay_image_path
from .log import log

try:
    import gi

    gi.require_version("Gtk", "3.0")
    gi.require_version("Gdk", "3.0")
    from gi.repository import Gtk, Gdk, GdkPixbuf, GLib

    _HAVE_GTK = True
except Exception:  # 无 GTK 时模块仍可被导入（命令行模式）
    Gtk = Gdk = GdkPixbuf = GLib = None
    _HAVE_GTK = False


class ShieldOverlayHost:
    def __init__(self):
        self._wins = []
        self._visible = False
        self._pixbuf = None
        self._color = (0.0, 0.0, 0.0)
        self._cfg = None
        self._skip_primary = True
        self._key = ""

    @property
    def available(self):
        return _HAVE_GTK

    @property
    def visible(self):
        return self._visible

    # ---- 对外接口（任意线程） ----
    def show(self, cfg, skip_primary=True):
        if not _HAVE_GTK:
            return False, "未安装 GTK3，遮罩层不可用"
        if threading.current_thread() is threading.main_thread():
            return self._create(cfg, skip_primary)

        result = {}
        done = threading.Event()

        def run():
            try:
                result["out"] = self._create(cfg, skip_primary)
            except Exception as e:
                result["out"] = (False, "遮罩层创建失败：%s" % e)
            finally:
                done.set()
            return False

        GLib.idle_add(run)
        if not done.wait(3.0):
            return False, "遮罩层创建超时（图形主循环未响应）"
        return result.get("out", (False, "遮罩层创建失败"))

    def hide(self):
        if not _HAVE_GTK:
            return
        if threading.current_thread() is threading.main_thread():
            self._destroy()
            return
        done = threading.Event()
        GLib.idle_add(self._idle_destroy, done)
        done.wait(2.0)

    def reassert(self):
        if not _HAVE_GTK or not self._visible:
            return
        GLib.idle_add(self._idle_reassert)

    # ---- GTK 主线程内部 ----
    @staticmethod
    def _monitor_key():
        try:
            display = Gdk.Display.get_default()
            if display is None:
                return ""
            parts = []
            for i in range(display.get_n_monitors()):
                g = display.get_monitor(i).get_geometry()
                parts.append("%d:%dx%d+%d+%d" % (i, g.width, g.height, g.x, g.y))
            return ";".join(parts)
        except Exception:
            return ""

    @staticmethod
    def _parse_color(value):
        c = normalize_color(value)
        return (
            int(c[1:3], 16) / 255.0,
            int(c[3:5], 16) / 255.0,
            int(c[5:7], 16) / 255.0,
        )

    def _create(self, cfg, skip_primary=True):
        self._destroy()
        pixbuf = None
        image_name = cfg.overlay_image
        color_hex = normalize_color(cfg.overlay_color)
        if cfg.overlay_mode == 1 and image_name:
            path = overlay_image_path(image_name)
            if path is not None and path.exists():
                try:
                    pixbuf = GdkPixbuf.Pixbuf.new_from_file(str(path))
                except Exception as e:
                    log("遮罩图片加载失败：%s（回退纯色）" % e)
            else:
                log("遮罩图片不存在：%s（回退纯色）" % path)

        wins = []
        try:
            display = Gdk.Display.get_default()
            screen = Gdk.Screen.get_default()
            if display is None or screen is None:
                return False, "无法访问 X11 显示器"
            primary = display.get_primary_monitor()
            for i in range(display.get_n_monitors()):
                if skip_primary and i == primary:
                    continue  # 主屏 = 虚拟屏（远控画面），不能遮
                win = Gtk.Window(type=Gtk.WindowType.TOPLEVEL)
                win.set_decorated(False)
                win.set_resizable(False)
                win.set_keep_above(True)
                win.set_skip_taskbar_hint(True)
                win.set_skip_pager_hint(True)
                win.set_accept_focus(False)
                win.set_focus_on_map(False)
                try:
                    win.set_type_hint(Gdk.WindowTypeHint.NOTIFICATION)
                except Exception:
                    pass
                win.connect("delete-event", lambda *a: True)
                area = Gtk.DrawingArea()
                area.connect("draw", self._on_draw)
                win.add(area)
                win.fullscreen_on_monitor(screen, i)
                win.show_all()
                try:
                    win.stick()
                except Exception:
                    pass
                wins.append(win)
        except Exception as e:
            for w in wins:
                try:
                    w.destroy()
                except Exception:
                    pass
            return False, "遮罩层创建失败：%s" % e

        self._wins = wins
        self._pixbuf = pixbuf
        self._color = self._parse_color(color_hex)
        self._cfg = cfg
        self._skip_primary = skip_primary
        self._key = self._monitor_key()
        self._visible = True
        kind = "图片 %s" % image_name if pixbuf is not None else "纯色 %s" % color_hex
        log("遮罩层：%s（%d 块物理屏）" % (kind, len(wins)))
        return True, "遮罩层：%s（%d 块物理屏）" % (kind, len(wins))

    def _on_draw(self, area, cr):
        alloc = area.get_allocation()
        w, h = alloc.width, alloc.height
        cr.set_source_rgb(*self._color)
        cr.paint()
        pb = self._pixbuf
        if pb is None:
            return False
        pw, ph = pb.get_width(), pb.get_height()
        if pw <= 0 or ph <= 0:
            return False
        scale = max(w / float(pw), h / float(ph))
        ox = (w - pw * scale) / 2.0
        oy = (h - ph * scale) / 2.0
        cr.save()
        cr.translate(ox, oy)
        cr.scale(scale, scale)
        Gdk.cairo_set_source_pixbuf(cr, pb, 0, 0)
        cr.paint()
        cr.restore()
        return False

    def _destroy(self):
        wins = self._wins
        self._wins = []
        self._visible = False
        self._pixbuf = None
        self._color = (0.0, 0.0, 0.0)
        self._key = ""
        for w in wins:
            try:
                w.destroy()
            except Exception:
                pass

    def _idle_destroy(self, done):
        try:
            self._destroy()
        finally:
            done.set()
        return False

    def _idle_reassert(self):
        if not self._visible:
            return False
        # 显示器布局变了（会话中重新启用虚拟屏等）：按新布局重建
        if self._cfg is not None and self._monitor_key() != self._key:
            self._create(self._cfg, self._skip_primary)
            return False
        for w in self._wins:
            try:
                if not w.get_visible():
                    w.show_all()
                w.set_keep_above(True)
                gw = w.get_window()
                if gw is not None:
                    gw.raise_()
            except Exception:
                pass
        return False
