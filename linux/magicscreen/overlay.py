"""物理屏遮罩层（Linux，X11 + GTK3）。

远程防护期间为每块物理显示器创建全屏置顶窗口（主屏通常是虚拟屏，跳过）：
- 纯色：OverlayColor 铺满
- 图片：OverlayImage（存放在配置目录），先铺底色再等比铺满（cover），
  图片透明区域被底色填住，不会透出桌面。
- 场景预设：内置底图（assets/overlays）+ 运行时绘制的文字层，
  时钟 / 预计返回倒计时 / 任务已运行时长每秒刷新（局部重绘）。

GTK 窗口只能在其主循环线程创建/销毁：会话在工作线程调用 show()/hide() 时，
经 GLib.idle_add 封送并等待完成。
"""

import datetime
import math
import os
import threading
import time

from . import presets
from .config import normalize_color, overlay_image_path
from .log import log

try:
    import gi

    gi.require_version("Gtk", "3.0")
    gi.require_version("Gdk", "3.0")
    gi.require_version("Pango", "1.0")
    gi.require_version("PangoCairo", "1.0")
    from gi.repository import Gtk, Gdk, GdkPixbuf, GLib, Pango, PangoCairo

    _HAVE_GTK = True
except Exception:  # 无 GTK 时模块仍可被导入（命令行模式）
    Gtk = Gdk = GdkPixbuf = GLib = Pango = PangoCairo = None
    _HAVE_GTK = False

_PRESET_PIXBUF_CACHE = {}

try:
    import cairo
except Exception:
    cairo = None

_FONT_CN = "Noto Sans CJK SC"
_FONT_NUM = "Noto Sans"
_WEEKDAYS = "一二三四五六日"


def _preset_pixbuf(pre):
    path = presets.image_path(pre)
    if path is None:
        return None
    cached = _PRESET_PIXBUF_CACHE.get(path)
    if cached is not None:
        return cached
    if not os.path.exists(path):
        log("预设底图缺失：%s（回退渐变）" % path)
        return None
    try:
        pb = GdkPixbuf.Pixbuf.new_from_file(path)
        _PRESET_PIXBUF_CACHE[path] = pb
        return pb
    except Exception as e:
        log("预设底图加载失败：%s（回退渐变）" % e)
        return None


class ShieldOverlayHost:
    def __init__(self):
        self._wins = []
        self._areas = []
        self._visible = False
        self._pixbuf = None
        self._color = (0.0, 0.0, 0.0)
        self._cfg = None
        self._skip_primary = True
        self._key = ""
        self._preset = None
        self._away_until = None
        self._task_start = None
        self._tick_id = None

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

    def change_preset(self, cfg):
        """遮罩可见期间切换场景（托盘快捷切换）。"""
        if not _HAVE_GTK:
            return
        if threading.current_thread() is threading.main_thread():
            if self._visible:
                self._create(cfg, self._skip_primary)
            return

        def run():
            if self._visible:
                self._create(cfg, self._skip_primary)
            return False

        GLib.idle_add(run)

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
        preset = None
        color_hex = normalize_color(cfg.overlay_color)
        if cfg.overlay_mode == 2:
            preset = presets.find(cfg.overlay_preset)
            if preset is not None:
                pixbuf = _preset_pixbuf(preset)
        elif cfg.overlay_mode == 1 and cfg.overlay_image:
            path = overlay_image_path(cfg.overlay_image)
            if path is not None and path.exists():
                try:
                    pixbuf = GdkPixbuf.Pixbuf.new_from_file(str(path))
                except Exception as e:
                    log("遮罩图片加载失败：%s（回退纯色）" % e)
            else:
                log("遮罩图片不存在：%s（回退纯色）" % path)

        away_until = task_start = None
        if preset is not None:
            if preset["id"] == "away":
                away_until = time.time() + max(1, cfg.away_minutes) * 60
            elif preset["id"] == "task":
                task_start = time.time()

        wins, areas = [], []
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
                areas.append(area)
        except Exception as e:
            for w in wins:
                try:
                    w.destroy()
                except Exception:
                    pass
            return False, "遮罩层创建失败：%s" % e

        self._wins = wins
        self._areas = areas
        self._pixbuf = pixbuf
        self._color = self._parse_color(color_hex)
        self._cfg = cfg
        self._skip_primary = skip_primary
        self._key = self._monitor_key()
        self._preset = preset
        self._away_until = away_until
        self._task_start = task_start
        self._visible = True
        self._ensure_tick()

        if preset is not None:
            kind = "场景 %s" % preset["name"]
        elif pixbuf is not None:
            kind = "图片 %s" % cfg.overlay_image
        else:
            kind = "纯色 %s" % color_hex
        log("遮罩层：%s（%d 块物理屏）" % (kind, len(wins)))
        return True, "遮罩层：%s（%d 块物理屏）" % (kind, len(wins))

    # ---- 每秒刷新（时钟 / 倒计时 / 任务时长） ----
    def _ensure_tick(self):
        need = (self._visible and self._preset is not None
                and self._preset["id"] != "remote")
        if need and self._tick_id is None:
            self._tick_id = GLib.timeout_add(1000, self._tick)
        elif not need and self._tick_id is not None:
            try:
                GLib.source_remove(self._tick_id)
            except Exception:
                pass
            self._tick_id = None

    def _tick(self):
        if not self._visible or self._preset is None:
            self._tick_id = None
            return False
        standard = self._preset["layout"] == presets.LAYOUT_STANDARD
        for area in self._areas:
            try:
                alloc = area.get_allocation()
                if standard:
                    top, bot = float(alloc.height) * 0.78, float(alloc.height) * 0.87
                else:
                    top, bot = float(alloc.height) * 0.25, float(alloc.height) * 0.64
                area.queue_draw_area(
                    0, max(0, int(top)), alloc.width, max(1, int(bot - top))
                )
            except Exception:
                pass
        return True

    # ---- 绘制 ----
    def _on_draw(self, area, cr):
        alloc = area.get_allocation()
        w, h = alloc.width, alloc.height
        cr.set_source_rgb(*self._color)
        cr.paint()
        pb = self._pixbuf
        if pb is not None:
            pw, ph = pb.get_width(), pb.get_height()
            if pw > 0 and ph > 0:
                scale = max(w / float(pw), h / float(ph))
                ox = (w - pw * scale) / 2.0
                oy = (h - ph * scale) / 2.0
                cr.save()
                cr.translate(ox, oy)
                cr.scale(scale, scale)
                Gdk.cairo_set_source_pixbuf(cr, pb, 0, 0)
                cr.paint()
                cr.restore()
        elif self._preset is not None:
            self._draw_gradient_backdrop(cr, w, h)

        if self._preset is not None:
            self._draw_preset(cr, w, h)
        return False

    @staticmethod
    def _draw_gradient_backdrop(cr, w, h):
        """底图缺失时的兜底：深色冷调对角渐变。"""
        try:
            pat = cairo.LinearGradient(0, 0, 0, max(1, h))
            pat.add_color_stop_rgb(0, 12 / 255.0, 16 / 255.0, 23 / 255.0)
            pat.add_color_stop_rgb(1, 26 / 255.0, 37 / 255.0, 50 / 255.0)
            cr.set_source(pat)
            cr.paint()
        except Exception:
            cr.set_source_rgb(12 / 255.0, 16 / 255.0, 23 / 255.0)
            cr.paint()

    def _draw_preset(self, cr, w, h):
        now = datetime.datetime.now()
        cx = w / 2.0
        if self._preset["layout"] == presets.LAYOUT_STANDARD:
            self._draw_standard(cr, w, h, cx, now)
        else:
            self._draw_clock(cr, w, h, cx, now)

    def _draw_standard(self, cr, w, h, cx, now):
        pre = self._preset
        title_px = h * 0.046
        self._draw_tracked(cr, pre["title"], title_px, cx, h * 0.285,
                           alpha=246 / 255.0, tracking=title_px * 0.1,
                           max_w=w * 0.9)

        cr.set_source_rgba(1, 1, 1, 200 / 255.0)
        cr.set_line_width(max(1.0, h * 0.0016))
        cr.move_to(cx - h * 0.045, h * 0.362)
        cr.line_to(cx + h * 0.045, h * 0.362)
        cr.stroke()

        sub_px = h * 0.0205
        self._draw_tracked(cr, pre["subtitle"], sub_px, cx, h * 0.418,
                           alpha=190 / 255.0, tracking=sub_px * 0.1,
                           max_w=w * 0.9)

        dyn = self._dynamic_text(now)
        if dyn:
            dyn_px = h * 0.0185
            if pre.get("dot"):
                tw = self._text_width(cr, dyn, dyn_px, _FONT_CN)
                dot_r = h * 0.0065
                gap = h * 0.014
                total = dot_r * 2 + gap + tw
                cr.set_source_rgba(59 / 255.0, 130 / 255.0, 246 / 255.0, 235 / 255.0)
                cr.arc(cx - total / 2 + dot_r, h * 0.825, dot_r, 0, 2 * math.pi)
                cr.fill()
                self._draw_tracked(cr, dyn, dyn_px,
                                   cx - total / 2 + dot_r * 2 + gap + tw / 2,
                                   h * 0.825, alpha=160 / 255.0,
                                   tracking=dyn_px * 0.1, max_w=w * 0.9)
            else:
                self._draw_tracked(cr, dyn, dyn_px, cx, h * 0.825,
                                   alpha=160 / 255.0, tracking=dyn_px * 0.1,
                                   max_w=w * 0.9)

        self._draw_caption(cr, w, h)

    def _draw_clock(self, cr, w, h, cx, now):
        pre = self._preset
        if pre["title"]:
            t_px = h * 0.026
            self._draw_tracked(cr, pre["title"], t_px, cx, h * 0.20,
                               alpha=230 / 255.0, tracking=t_px * 0.25,
                               max_w=w * 0.9)

        clock_px = h * 0.21
        self._draw_tracked(cr, now.strftime("%H:%M"), clock_px, cx, h * 0.385,
                           alpha=245 / 255.0, tracking=clock_px * 0.02,
                           family=_FONT_NUM, max_w=w * 0.62)

        date_px = h * 0.023
        date = "%d月%d日 星期%s" % (now.month, now.day,
                                    _WEEKDAYS[now.weekday()])
        self._draw_tracked(cr, date, date_px, cx, h * 0.548,
                           alpha=185 / 255.0, tracking=date_px * 0.08,
                           max_w=w * 0.9)

        sub_px = h * 0.0185
        self._draw_tracked(cr, pre["subtitle"], sub_px, cx, h * 0.782,
                           alpha=150 / 255.0, tracking=sub_px * 0.1,
                           max_w=w * 0.9)

        self._draw_caption(cr, w, h)

    def _dynamic_text(self, now):
        pre = self._preset
        if pre["id"] == "away":
            if self._away_until is None:
                return ""
            if time.time() >= self._away_until:
                return "预计返回时间已过，马上回来"
            secs = int(math.ceil(self._away_until - time.time()))
            mins, ss = divmod(secs, 60)
            eta = time.strftime("%H:%M", time.localtime(self._away_until))
            if mins > 0:
                return "预计 %s 回来 · 还有 %d 分 %02d 秒" % (eta, mins, ss)
            return "预计 %s 回来 · 还有 %d 秒" % (eta, ss)
        if pre["id"] == "task":
            if self._task_start is None:
                return ""
            secs = max(0, int(time.time() - self._task_start))
            hh, rem = divmod(secs, 3600)
            mm, ss = divmod(rem, 60)
            if hh > 0:
                return "已运行 %d 小时 %02d 分 %02d 秒" % (hh, mm, ss)
            return "已运行 %d 分 %02d 秒" % (mm, ss)
        if pre["id"] == "remote":
            return "远程会话进行中"
        return ""

    def _draw_caption(self, cr, w, h):
        cap_px = h * 0.0125
        self._draw_tracked(cr, "MAGICSCREEN", cap_px, w / 2.0, h * 0.94,
                           alpha=120 / 255.0, tracking=cap_px * 0.55,
                           family=_FONT_NUM, max_w=w * 0.9)

    # ---- Pango 文字助手 ----
    @staticmethod
    def _desc(px, family):
        d = Pango.FontDescription()
        d.set_family(family)
        d.set_absolute_size(px * Pango.SCALE)
        return d

    @staticmethod
    def _layout(cr, text, desc):
        lay = PangoCairo.create_layout(cr)
        lay.set_font_description(desc)
        lay.set_text(text, -1)
        return lay

    def _text_width(self, cr, text, px, family):
        lay = self._layout(cr, text, self._desc(px, family))
        return lay.get_size()[0] / float(Pango.SCALE)

    def _draw_tracked(self, cr, text, px, cx, cy, alpha=1.0,
                      tracking=0.0, family=_FONT_CN, max_w=0.0):
        if not text:
            return
        if max_w > 0:
            w = self._text_width(cr, text, px, family)
            if w > max_w:
                px = max(8.0, px * max_w / w)

        widths = []
        for ch in text:
            widths.append(self._text_width(cr, ch, px, family))
        total = sum(widths) + tracking * max(0, len(text) - 1)
        _, th = self._layout(cr, text, self._desc(px, family)).get_size()
        th = th / float(Pango.SCALE)

        cr.set_source_rgba(1, 1, 1, alpha)
        x = cx - total / 2.0
        y = cy - th / 2.0
        for ch, cw in zip(text, widths):
            lay = self._layout(cr, ch, self._desc(px, family))
            cr.move_to(x, y)
            PangoCairo.show_layout(cr, lay)
            x += cw + tracking

    def _destroy(self):
        wins = self._wins
        self._wins = []
        self._areas = []
        self._visible = False
        self._pixbuf = None
        self._color = (0.0, 0.0, 0.0)
        self._key = ""
        self._preset = None
        self._away_until = None
        self._task_start = None
        if self._tick_id is not None:
            try:
                GLib.source_remove(self._tick_id)
            except Exception:
                pass
            self._tick_id = None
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
