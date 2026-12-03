"""GTK3 设置窗口、按键录制对话框、连按进度浮层。"""

import datetime
import os
import shutil
import subprocess
import threading
import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
gi.require_version("Pango", "1.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Gtk, Gdk, GdkPixbuf, GLib, Pango, PangoCairo

try:
    import cairo
except Exception:
    cairo = None

from . import autostart
from . import presets as preset_mod
from . import session as session_mod
from . import virtual
from . import xrandr as xr
from .config import (
    CONFIG_DIR,
    hotkey_name,
    normalize_color,
    normalize_unlock_key,
    overlay_image_path,
)
from .log import log

PRESETS = [
    (1280, 720), (1366, 768), (1600, 900), (1680, 1050), (1920, 1080),
    (1920, 1200), (2560, 1080), (2560, 1440), (2560, 1600), (2880, 1800),
    (3200, 1800), (3440, 1440), (3840, 1080), (3840, 1600), (3840, 2160),
    (4096, 2160),
]
REFRESH_CHOICES = [24, 30, 50, 60, 75, 120, 144, 240]
GAP_CHOICES = [(1000, "1 秒"), (2000, "2 秒（默认）"), (3000, "3 秒"), (5000, "5 秒")]

_ASSET_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets")

PROJECT_URL = "https://github.com/jamhenry/MagicScreen"

# 调色板：白天 / 夜间（与 Windows 版观感对齐）
_PALETTES = {
    True: {
        "bg": "#0f1117", "card": "#161b26", "title": "#f3f4f6", "text": "#e5e7eb",
        "sub": "#8b93a1", "status": "#9aa4b2", "accent": "#34d399", "bad": "#f87171",
        "pill_bg": "#1a2030", "pill_text": "#9aa4b2",
        "ghost_bg": "#232a38", "ghost_hover": "#2c3547", "disabled": "#566071",
        "combo_bg": "#1d2534", "switch_bg": "#232a38",
        "seg_on_bg": "#143529", "seg_on_text": "#34d399",
    },
    False: {
        "bg": "#f2f4f7", "card": "#ffffff", "title": "#111827", "text": "#1f2937",
        "sub": "#5a6371", "status": "#5a6371", "accent": "#059669", "bad": "#dc2626",
        "pill_bg": "#eef1f6", "pill_text": "#5a6371",
        "ghost_bg": "#f0f2f6", "ghost_hover": "#e4e8ef", "disabled": "#9ca3af",
        "combo_bg": "#f0f2f6", "switch_bg": "#cbd0d8",
        "seg_on_bg": "#e3f8ef", "seg_on_text": "#059669",
    },
}

_CSS_TEMPLATE = """
window, .ms-root { background-color: %(bg)s; }
scrolledwindow, viewport { background-color: transparent; }
label { color: %(text)s; }
.ms-title { color: %(title)s; font-weight: 700; font-size: 17pt; }
.ms-sub { color: %(sub)s; font-size: 9pt; }
.ms-card { background-color: %(card)s; border-radius: 12px; }
.ms-card-title { color: %(text)s; font-weight: 600; font-size: 11pt; }
.ms-author-name { color: %(text)s; font-weight: 600; font-size: 11pt; }
.ms-author-arrow { color: %(sub)s; font-size: 12pt; }
.ms-desc { color: %(sub)s; font-size: 9pt; }
.ms-status { color: %(status)s; font-size: 9.5pt; }
.ms-accent { color: %(accent)s; }
.ms-bad { color: %(bad)s; }
.ms-pill { background-color: %(pill_bg)s; color: %(pill_text)s; border-radius: 10px;
           padding: 4px 12px; font-size: 9pt; }
.ms-keycap { color: %(accent)s; font-size: 16pt; font-weight: 700; }
button.ms-primary { background-image: none; background-color: #10b981;
    color: #04150e; font-weight: 600; border: none; border-radius: 8px;
    padding: 8px 20px; }
button.ms-primary:hover { background-color: #34d399; }
button.ms-primary:disabled { background-color: %(ghost_bg)s; color: %(disabled)s; }
button.ms-ghost { background-image: none; background-color: %(ghost_bg)s;
    color: %(text)s; border: none; border-radius: 8px; padding: 7px 14px; }
button.ms-ghost:hover { background-color: %(ghost_hover)s; }
button.ms-ghost:disabled { color: %(disabled)s; }
button.ms-seg { background-image: none; background-color: %(ghost_bg)s;
    color: %(sub)s; border: none; border-radius: 6px; padding: 4px 10px;
    font-size: 9pt; }
button.ms-seg:hover { background-color: %(ghost_hover)s; }
button.ms-seg-on { background-image: none; background-color: %(seg_on_bg)s;
    color: %(seg_on_text)s; border: 1px solid #10b981; padding: 3px 9px; }
combobox button { background-image: none; background-color: %(combo_bg)s;
    color: %(text)s; border: none; border-radius: 6px; }
combobox menuitem { color: %(text)s; }
switch { background-color: %(switch_bg)s; }
switch:checked { background-color: #10b981; }
radiobutton { color: %(text)s; }
.ms-overlay { background-color: #10131a; border: 1px solid #2a3244;
    border-radius: 14px; }
.ms-overlay-label { color: #e5e7eb; font-size: 13pt; font-weight: 600; }
"""


def _theme_css(dark):
    return (_CSS_TEMPLATE % _PALETTES[bool(dark)]).encode("utf-8")


def system_prefers_dark():
    """读取系统配色偏好：优先 GNOME color-scheme，其次主题名猜暗色。"""
    try:
        out = subprocess.run(
            ["gsettings", "get", "org.gnome.desktop.interface", "color-scheme"],
            capture_output=True, text=True, timeout=3,
        )
        v = (out.stdout or "").strip().strip("'")
        if v == "prefer-dark":
            return True
        if v in ("prefer-light", "default"):
            return False
    except Exception:
        pass
    try:
        settings = Gtk.Settings.get_default()
        name = (settings.get_property("gtk-theme-name") or "") if settings else ""
        if name:
            return "dark" in name.lower()
    except Exception:
        pass
    return True


def resolve_dark(mode):
    if mode == 0:
        return False
    if mode == 1:
        return True
    return system_prefers_dark()


def _asset(name):
    return os.path.join(_ASSET_DIR, name)


def _rgb(value):
    c = normalize_color(value)
    return (int(c[1:3], 16) / 255.0, int(c[3:5], 16) / 255.0, int(c[5:7], 16) / 255.0)


class MainWindow(Gtk.Window):
    def __init__(self, app):
        Gtk.Window.__init__(self, title="MagicScreen 魔屏")
        self.app = app
        self.cfg = app.cfg
        self.set_default_size(820, 760)
        self.set_position(Gtk.WindowPosition.CENTER)
        self._toast_id = None
        self._gap_values = [c[0] for c in GAP_CHOICES]
        self._css_provider = None
        self._dark = resolve_dark(self.cfg.theme_mode)
        self._apply_theme()
        self._build()
        self._sync_from_config()
        self._refresh_env_labels_async()
        self.connect("delete-event", self._on_delete)
        self._wire_system_theme()
        self.refresh_status()

    def _apply_theme(self):
        try:
            settings = Gtk.Settings.get_default()
            if settings:
                settings.set_property("gtk-application-prefer-dark-theme", self._dark)
        except Exception:
            pass
        try:
            if self._css_provider is None:
                self._css_provider = Gtk.CssProvider()
                Gtk.StyleContext.add_provider_for_screen(
                    Gdk.Screen.get_default(),
                    self._css_provider,
                    Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION,
                )
            self._css_provider.load_from_data(_theme_css(self._dark))
        except Exception as e:
            log("加载样式失败：%s" % e)
        try:
            if os.path.exists(_asset("magicscreen-256.png")):
                self.set_icon_from_file(_asset("magicscreen-256.png"))
        except Exception:
            pass

    # ---- 界面主题：白天 / 夜间 / 跟随系统 ----
    def _wire_system_theme(self):
        try:
            settings = Gtk.Settings.get_default()
            if settings is not None:
                settings.connect("notify::gtk-theme-name", self._on_system_theme_notify)
        except Exception:
            pass
        # 兜底：部分桌面切换 color-scheme 不触发 gtk-theme-name，定时复查
        GLib.timeout_add_seconds(15, self._follow_system_tick)

    def _on_system_theme_notify(self, *_):
        if self.cfg.theme_mode == 2:
            self._apply_palette()

    def _follow_system_tick(self):
        if self.cfg.theme_mode == 2:
            self._apply_palette()
        return True

    def _set_theme_mode(self, mode):
        self.cfg.theme_mode = mode
        self._apply_palette(force=True)

    def _apply_palette(self, force=False):
        dark = resolve_dark(self.cfg.theme_mode)
        self._update_theme_buttons()
        if not force and dark == self._dark:
            return
        self._dark = dark
        self._apply_theme()
        for name in ("color_swatch", "mode_swatch", "overlay_preview"):
            w = getattr(self, name, None)
            if w is not None:
                w.queue_draw()

    def _update_theme_buttons(self):
        btns = getattr(self, "theme_btns", None)
        if not btns:
            return
        for m, b in enumerate(btns):
            ctx = b.get_style_context()
            if m == self.cfg.theme_mode:
                ctx.add_class("ms-seg-on")
            else:
                ctx.remove_class("ms-seg-on")

    # ---- 界面构建 ----
    def _label(self, text, cls=None, wrap=True):
        l = Gtk.Label(label=text)
        l.set_xalign(0.0)
        if wrap:
            l.set_line_wrap(True)
            l.set_line_wrap_mode(Pango.WrapMode.WORD_CHAR)
        if cls:
            l.get_style_context().add_class(cls)
        return l

    def _card(self, title):
        eb = Gtk.EventBox()
        eb.get_style_context().add_class("ms-card")
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        box.set_border_width(14)
        eb.add(box)
        box.pack_start(self._label(title, "ms-card-title", wrap=False), False, False, 0)
        return eb, box

    def _hbox(self, spacing=8):
        b = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=spacing)
        b.set_valign(Gtk.Align.CENTER)
        return b

    def _build(self):
        outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.add(outer)
        sw = Gtk.ScrolledWindow()
        sw.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sw.set_vexpand(True)
        outer.pack_start(sw, True, True, 0)
        content = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
        content.set_border_width(18)
        sw.add(content)

        header = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        tb = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        tb.pack_start(self._label("MagicScreen 魔屏", "ms-title", wrap=False), False, False, 0)
        tb.pack_start(
            self._label("远程隐私屏 · 断开物理屏或遮罩 · 仅支持 X11（Wayland 请改用 Xorg）", "ms-sub"),
            False, False, 0,
        )
        header.pack_start(tb, True, True, 0)
        self.status_pill = Gtk.Label(label="未防护")
        self.status_pill.get_style_context().add_class("ms-pill")
        self.status_pill.set_valign(Gtk.Align.CENTER)
        header.pack_end(self.status_pill, False, False, 0)

        seg = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=4)
        seg.set_valign(Gtk.Align.CENTER)
        self.theme_btns = []
        for mode, text in ((0, "白天"), (1, "夜间"), (2, "跟随系统")):
            b = Gtk.Button(label=text)
            b.get_style_context().add_class("ms-seg")
            b.connect("clicked", lambda _btn, m=mode: self._set_theme_mode(m))
            seg.pack_start(b, False, False, 0)
            self.theme_btns.append(b)
        header.pack_end(seg, False, False, 10)
        content.pack_start(header, False, False, 0)

        content.pack_start(self._build_local_card(), False, False, 0)
        content.pack_start(self._build_unlock_card(), False, False, 0)
        content.pack_start(self._build_startup_card(), False, False, 0)
        content.pack_start(self._build_author_card(), False, False, 0)

        outer.pack_start(
            Gtk.Separator(orientation=Gtk.Orientation.HORIZONTAL), False, False, 0
        )
        bottom = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        bottom.set_border_width(14)
        self.toast_label = self._label("", "ms-status")
        bottom.pack_start(self.toast_label, False, False, 0)
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        self.status_label = self._label("未在防护", "ms-status")
        self.status_label.set_ellipsize(Pango.EllipsizeMode.END)
        self.status_label.set_valign(Gtk.Align.CENTER)
        row.pack_start(self.status_label, True, True, 0)
        self.primary_btn = Gtk.Button(label="开启防护")
        self.primary_btn.get_style_context().add_class("ms-primary")
        self.primary_btn.connect("clicked", self._on_primary)
        row.pack_end(self.primary_btn, False, False, 0)
        self.save_btn = Gtk.Button(label="保存设置")
        self.save_btn.get_style_context().add_class("ms-ghost")
        self.save_btn.connect("clicked", lambda *_: self.save_from_ui())
        row.pack_end(self.save_btn, False, False, 0)
        self.test_btn = Gtk.Button(label="测试 15 秒")
        self.test_btn.get_style_context().add_class("ms-ghost")
        self.test_btn.connect("clicked", self._on_test)
        row.pack_end(self.test_btn, False, False, 0)
        bottom.pack_start(row, False, False, 0)
        mode_row = self._hbox(8)
        self.mode_swatch = Gtk.DrawingArea()
        self.mode_swatch.set_size_request(14, 14)
        self.mode_swatch.set_valign(Gtk.Align.CENTER)
        self.mode_swatch.set_no_show_all(True)
        self.mode_swatch.connect("draw", self._draw_color_swatch)
        mode_row.pack_start(self.mode_swatch, False, False, 0)
        self.mode_label = self._label("", "ms-status")
        self.mode_label.set_ellipsize(Pango.EllipsizeMode.END)
        self.mode_label.set_xalign(0.0)
        mode_row.pack_start(self.mode_label, True, True, 0)
        bottom.pack_start(mode_row, False, False, 0)
        outer.pack_start(bottom, False, False, 0)

    def _build_local_card(self):
        eb, box = self._card("本地屏幕")
        box.pack_start(
            self._label("物理显示器的处理方式，远程画面不受影响。", "ms-desc"),
            False, False, 0,
        )
        env_row = self._hbox()
        self.virt_label = self._label("虚拟输出：检测中…", "ms-desc")
        redetect = Gtk.Button(label="重新检测")
        redetect.get_style_context().add_class("ms-ghost")
        redetect.connect("clicked", self._refresh_env_labels_async)
        env_row.pack_start(self.virt_label, True, True, 0)
        env_row.pack_end(redetect, False, False, 0)
        box.pack_start(env_row, False, False, 0)

        scheme_row = self._hbox()
        scheme_row.pack_start(self._label("防护方案", "ms-desc", wrap=False), False, False, 0)
        self.phys_radio = Gtk.RadioButton.new_with_label(None, "断开物理屏")
        self.mask_radio = Gtk.RadioButton.new_with_label_from_widget(
            self.phys_radio, "遮罩层"
        )
        self.phys_radio.connect("toggled", self._on_topology_toggled)
        scheme_row.pack_start(self.phys_radio, False, False, 6)
        scheme_row.pack_start(self.mask_radio, False, False, 6)
        box.pack_start(scheme_row, False, False, 0)

        # 断开物理屏专属：远端看到的虚拟屏分辨率
        self.phys_panel = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        self.phys_panel.set_no_show_all(True)
        res_row = self._hbox()
        res_row.pack_start(self._label("虚拟分辨率", "ms-desc", wrap=False), False, False, 0)
        self.res_combo = Gtk.ComboBoxText()
        for w, h in PRESETS:
            self.res_combo.append_text("%dx%d" % (w, h))
        self.res_combo.connect("changed", self._on_res_changed)
        res_row.pack_start(self.res_combo, False, False, 0)
        self.refresh_combo = Gtk.ComboBoxText()
        for hz in REFRESH_CHOICES:
            self.refresh_combo.append_text(str(hz))
        self.refresh_combo.connect("changed", self._on_res_changed)
        res_row.pack_start(self.refresh_combo, False, False, 4)
        res_row.pack_start(self._label("Hz", "ms-desc", wrap=False), False, False, 0)
        self.phys_panel.pack_start(res_row, False, False, 0)
        self.phys_panel.pack_start(
            self._label("开启防护后远程软件连接的是这块虚拟屏。", "ms-desc"),
            False, False, 0,
        )
        box.pack_start(self.phys_panel, False, False, 0)

        # 遮罩层专属选项（仅遮罩方案显示）
        self.mask_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        self.mask_box.set_no_show_all(True)
        box.pack_start(self.mask_box, False, False, 0)

        style_row = self._hbox()
        style_row.pack_start(self._label("遮罩内容", "ms-desc", wrap=False), False, False, 0)
        self.solid_radio = Gtk.RadioButton.new_with_label(None, "纯色")
        self.preset_radio = Gtk.RadioButton.new_with_label_from_widget(
            self.solid_radio, "场景预设"
        )
        self.image_radio = Gtk.RadioButton.new_with_label_from_widget(
            self.solid_radio, "自定义图片"
        )
        self.solid_radio.connect("toggled", self._on_mask_style_toggled)
        self.preset_radio.connect("toggled", self._on_mask_style_toggled)
        style_row.pack_start(self.solid_radio, False, False, 6)
        style_row.pack_start(self.preset_radio, False, False, 6)
        style_row.pack_start(self.image_radio, False, False, 6)
        self.mask_box.pack_start(style_row, False, False, 0)

        self.solid_row = self._hbox()
        self.solid_row.set_no_show_all(True)
        self.color_swatch = Gtk.DrawingArea()
        self.color_swatch.set_size_request(24, 24)
        self.color_swatch.connect("draw", self._draw_color_swatch)
        self.solid_row.pack_start(self.color_swatch, False, False, 0)
        self.color_label = self._label("#000000", "ms-desc", wrap=False)
        self.solid_row.pack_start(self.color_label, False, False, 6)
        self.color_btn = Gtk.Button(label="选择颜色…")
        self.color_btn.get_style_context().add_class("ms-ghost")
        self.color_btn.connect("clicked", self._pick_overlay_color)
        self.solid_row.pack_start(self.color_btn, False, False, 0)
        self.mask_box.pack_start(self.solid_row, False, False, 0)

        self.image_row = self._hbox()
        self.image_row.set_no_show_all(True)
        self.pick_img_btn = Gtk.Button(label="选择图片…")
        self.pick_img_btn.get_style_context().add_class("ms-ghost")
        self.pick_img_btn.connect("clicked", self._pick_overlay_image)
        self.image_row.pack_start(self.pick_img_btn, False, False, 0)
        self.img_name_label = self._label("未选择", "ms-desc")
        self.img_name_label.set_ellipsize(Pango.EllipsizeMode.MIDDLE)
        self.image_row.pack_start(self.img_name_label, True, True, 0)
        self.clear_img_btn = Gtk.Button(label="清除")
        self.clear_img_btn.get_style_context().add_class("ms-ghost")
        self.clear_img_btn.connect("clicked", self._clear_overlay_image)
        self.image_row.pack_end(self.clear_img_btn, False, False, 0)
        self.mask_box.pack_start(self.image_row, False, False, 0)

        # 场景预设 chips（选择即用于保存后的遮罩；整行居中）
        self.preset_row = self._hbox(6)
        self.preset_row.set_no_show_all(True)
        self.preset_row.set_halign(Gtk.Align.CENTER)
        self.preset_btns = {}
        for p in preset_mod.PRESETS:
            btn = Gtk.Button(label=p["name"])
            btn.get_style_context().add_class("ms-seg")
            btn.connect("clicked", self._on_preset_clicked, p["id"])
            self.preset_row.pack_start(btn, False, False, 0)
            self.preset_btns[p["id"]] = btn
        self.mask_box.pack_start(self.preset_row, False, False, 0)

        # 遮罩预览：24px 色块之外再给一个放大预览框（对齐 Windows 设置窗）
        prev_row = self._hbox(12)
        prev_row.set_margin_top(8)
        self.overlay_preview = Gtk.DrawingArea()
        self.overlay_preview.set_size_request(196, 110)
        self.overlay_preview.connect("draw", self._draw_overlay_preview)
        prev_row.pack_start(self.overlay_preview, False, False, 0)
        prev_side = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        prev_side.set_valign(Gtk.Align.CENTER)
        self.preview_btn = Gtk.Button(label="预览 5 秒")
        self.preview_btn.get_style_context().add_class("ms-ghost")
        self.preview_btn.connect("clicked", self._preview_overlay)
        prev_side.pack_start(self.preview_btn, False, False, 0)
        prev_side.pack_start(
            self._label("本地全屏预览，5 秒后自动消失", "ms-desc"), False, False, 0
        )
        prev_row.pack_start(prev_side, False, False, 0)
        self.mask_box.pack_start(prev_row, False, False, 0)
        return eb

    def _build_author_card(self):
        eb, box = self._card("作者")
        inner = Gtk.EventBox()
        inner.set_visible_window(False)
        ibox = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        ibox.set_valign(Gtk.Align.CENTER)
        avatar_path = _asset("avatar.png")
        if os.path.exists(avatar_path):
            try:
                pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(avatar_path, 56, 56, True)
                ibox.pack_start(Gtk.Image.new_from_pixbuf(pb), False, False, 0)
            except Exception as e:
                log("加载头像失败：%s" % e)
        ibox.pack_start(self._label("jamhenry", "ms-author-name", wrap=False), False, False, 0)
        ibox.pack_start(Gtk.Box(), True, True, 0)
        ibox.pack_start(self._label("点击查看项目仓库", "ms-desc", wrap=False), False, False, 0)
        ibox.pack_start(self._label("↗", "ms-author-arrow", wrap=False), False, False, 0)
        inner.add(ibox)
        inner.connect("button-press-event", self._open_project_page)
        inner.connect("realize", self._set_hand_cursor)
        box.pack_start(inner, False, False, 0)
        return eb

    def _set_hand_cursor(self, widget):
        try:
            win = widget.get_window()
            if win is not None:
                win.set_cursor(Gdk.Cursor.new_for_display(
                    widget.get_display(), Gdk.CursorType.HAND2))
        except Exception:
            pass

    def _open_project_page(self, *_):
        try:
            Gtk.show_uri_on_window(self, PROJECT_URL, Gdk.CURRENT_TIME)
        except Exception:
            try:
                Gtk.show_uri(Gdk.Screen.get_default(), PROJECT_URL, Gdk.CURRENT_TIME)
            except Exception as e:
                log("打开项目主页失败：%s" % e)
        return True

    def _build_unlock_card(self):
        eb, box = self._card("解除方式")
        row = self._hbox()
        row.pack_start(self._label("解锁键", "ms-desc", wrap=False), False, False, 0)
        self.unlock_btn = Gtk.Button(label="Z")
        self.unlock_btn.get_style_context().add_class("ms-ghost")
        self.unlock_btn.set_size_request(64, -1)
        self.unlock_btn.connect("clicked", self._pick_unlock_key)
        row.pack_start(self.unlock_btn, False, False, 0)
        row.pack_start(
            self._label("远程期间连按该键解除（按键输入会被拦截）", "ms-desc"),
            True, True, 6,
        )
        box.pack_start(row, False, False, 0)

        row2 = self._hbox()
        row2.pack_start(self._label("连按次数", "ms-desc", wrap=False), False, False, 0)
        self.press_spin = Gtk.SpinButton.new_with_range(2, 20, 1)
        row2.pack_start(self.press_spin, False, False, 0)
        self.gap_combo = Gtk.ComboBoxText()
        for _, text in GAP_CHOICES:
            self.gap_combo.append_text(text)
        row2.pack_start(self.gap_combo, False, False, 10)
        row2.pack_start(
            self._label("为相邻两次按键的最大间隔", "ms-desc"), True, True, 6
        )
        box.pack_start(row2, False, False, 0)

        row3 = self._hbox()
        row3.pack_start(self._label("备用热键", "ms-desc", wrap=False), False, False, 0)
        self.hotkey_btn = Gtk.Button(label="Ctrl+Alt+Shift+F12")
        self.hotkey_btn.get_style_context().add_class("ms-ghost")
        self.hotkey_btn.connect("clicked", self._pick_hotkey)
        row3.pack_start(self.hotkey_btn, False, False, 0)
        row3.pack_start(
            self._label("任意时刻按下立即解除", "ms-desc"), True, True, 6
        )
        box.pack_start(row3, False, False, 0)
        return eb

    def _build_startup_card(self):
        eb, box = self._card("启动")
        row = self._hbox()
        row.pack_start(self._label("开机自动启动（登录后驻留托盘）"), True, True, 0)
        self.autostart_switch = Gtk.Switch()
        self.autostart_switch.set_valign(Gtk.Align.CENTER)
        row.pack_end(self.autostart_switch, False, False, 0)
        box.pack_start(row, False, False, 0)
        row2 = self._hbox()
        row2.pack_start(self._label("启动时最小化到托盘"), True, True, 0)
        self.min_switch = Gtk.Switch()
        self.min_switch.set_valign(Gtk.Align.CENTER)
        row2.pack_end(self.min_switch, False, False, 0)
        box.pack_start(row2, False, False, 0)
        return eb

    # ---- 配置同步 ----
    def _select_combo(self, combo, text):
        model = combo.get_model()
        idx = None
        for i, row in enumerate(model):
            if row[0] == text:
                idx = i
                break
        if idx is None:
            combo.append_text(text)
            idx = len(model) - 1
        combo.set_active(idx)

    def _gap_text_for(self, value):
        for v, text in GAP_CHOICES:
            if v == value:
                return text
        text = "%d 毫秒" % value
        if value not in self._gap_values:
            self._gap_values.append(value)
            self.gap_combo.append_text(text)
        return text

    def _sync_from_config(self):
        cfg = self.cfg
        self._select_combo(self.res_combo, "%dx%d" % (cfg.virtual_width, cfg.virtual_height))
        self._select_combo(self.refresh_combo, str(cfg.virtual_refresh))
        if cfg.topology_mode == 0:
            self.phys_radio.set_active(True)
        else:
            self.mask_radio.set_active(True)
        if cfg.overlay_mode == 2:
            self.preset_radio.set_active(True)
        elif cfg.overlay_mode == 1:
            self.image_radio.set_active(True)
        else:
            self.solid_radio.set_active(True)
        self.img_name_label.set_text(cfg.overlay_image or "未选择")
        self._update_overlay_panels()
        self.unlock_btn.set_label(cfg.unlock_key)
        self.press_spin.set_value(cfg.required_presses)
        self._select_combo(self.gap_combo, self._gap_text_for(cfg.max_gap_ms))
        self.hotkey_btn.set_label(cfg.hotkey)
        self.autostart_switch.set_active(cfg.autostart)
        self.min_switch.set_active(cfg.start_minimized)
        self._update_theme_buttons()

    def save_from_ui(self, toast=True):
        cfg = self.cfg
        try:
            w, h = self.res_combo.get_active_text().split("x")
            cfg.virtual_width, cfg.virtual_height = int(w), int(h)
        except Exception:
            pass
        try:
            cfg.virtual_refresh = int(self.refresh_combo.get_active_text())
        except Exception:
            pass
        cfg.topology_mode = 0 if self.phys_radio.get_active() else 1
        if self.preset_radio.get_active():
            cfg.overlay_mode = 2
        elif self.image_radio.get_active():
            cfg.overlay_mode = 1
        else:
            cfg.overlay_mode = 0
        cfg.required_presses = int(self.press_spin.get_value())
        gi = self.gap_combo.get_active()
        if 0 <= gi < len(self._gap_values):
            cfg.max_gap_ms = self._gap_values[gi]
        cfg.autostart = self.autostart_switch.get_active()
        cfg.start_minimized = self.min_switch.get_active()
        cfg.clamp()
        try:
            cfg.save()
        except OSError as e:
            self.show_toast("保存配置失败：%s" % e, bad=True)
            return False
        if not autostart.set_autostart(cfg.autostart):
            self.show_toast("配置已保存，但自启动文件写入失败", bad=True)
        self._sync_from_config()
        log("设置已保存")
        if toast:
            if cfg.topology_mode == 0:
                scheme = "断开物理屏"
            elif cfg.overlay_mode == 2:
                pre = preset_mod.find(cfg.overlay_preset)
                scheme = "遮罩场景 %s" % (pre["name"] if pre else cfg.overlay_preset)
            elif cfg.overlay_mode == 1:
                scheme = "遮罩图片"
            else:
                scheme = "遮罩纯色 %s" % cfg.overlay_color
            self.show_toast("设置已保存：%s（下次开启防护时生效）" % scheme)
        return True

    # ---- 交互 ----
    def _pick_unlock_key(self, *_):
        dlg = KeyCaptureDialog(self, self.cfg.unlock_key)
        resp = dlg.run()
        key = dlg.key
        dlg.destroy()
        if resp == Gtk.ResponseType.OK:
            self.cfg.unlock_key = key
            self.unlock_btn.set_label(key)

    def _pick_hotkey(self, *_):
        dlg = HotkeyCaptureDialog(self, self.cfg.hotkey)
        resp = dlg.run()
        value = dlg.result
        dlg.destroy()
        if resp == Gtk.ResponseType.OK and value:
            self.cfg.hotkey = value
            self.hotkey_btn.set_label(value)

    # ---- 遮罩层 ----
    def _on_topology_toggled(self, *_):
        self._update_overlay_panels()

    def _on_mask_style_toggled(self, *_):
        self._update_overlay_panels()

    def _update_overlay_panels(self):
        mask = self.mask_radio.get_active()
        image = self.image_radio.get_active()
        preset = self.preset_radio.get_active()
        self.color_label.set_text(normalize_color(self.cfg.overlay_color))
        self.color_swatch.queue_draw()
        for widget, vis in (
            (self.phys_panel, not mask),
            (self.mask_box, mask),
            (self.solid_row, mask and not image and not preset),
            (self.image_row, mask and image),
            (self.preset_row, mask and preset),
        ):
            if vis:
                widget.show_all()
            else:
                widget.hide()
        for pid, btn in self.preset_btns.items():
            ctx = btn.get_style_context()
            on = pid == self.cfg.overlay_preset
            if on:
                ctx.remove_class("ms-seg")
                ctx.add_class("ms-seg-on")
            else:
                ctx.remove_class("ms-seg-on")
                ctx.add_class("ms-seg")
        if mask:
            self.overlay_preview.queue_draw()
        self._update_mode_status()

    def _on_preset_clicked(self, _btn, preset_id):
        self.cfg.overlay_preset = preset_id
        self._update_overlay_panels()

    def reload_from_config(self):
        """托盘切换场景后，把配置变化同步回设置窗口（隐藏时跳过）。"""
        if not self.get_visible():
            return
        self._sync_from_config()

    def _on_res_changed(self, *_):
        self._update_mode_status()

    def _update_mode_status(self):
        c = self.cfg
        mask = self.mask_radio.get_active()
        image = self.image_radio.get_active()
        preset = self.preset_radio.get_active()
        swatch = False
        if not mask:
            w, h, hz = c.virtual_width, c.virtual_height, c.virtual_refresh
            try:
                w, h = (int(x) for x in self.res_combo.get_active_text().split("x"))
            except Exception:
                pass
            try:
                hz = int(self.refresh_combo.get_active_text())
            except Exception:
                pass
            text = ("当前工作模式：断开物理屏（无信号待机）· 远端虚拟屏 "
                    "%d × %d @ %dHz" % (w, h, hz))
        elif preset:
            pre = preset_mod.find(c.overlay_preset)
            text = "当前工作模式：遮罩层 · 场景 %s" % (
                pre["name"] if pre else c.overlay_preset)
        elif not image:
            text = "当前工作模式：遮罩层 · 纯色覆盖 %s" % normalize_color(c.overlay_color)
            swatch = True
        elif c.overlay_image:
            text = "当前工作模式：遮罩层 · 图片覆盖 · %s" % c.overlay_image
        else:
            text = "当前工作模式：遮罩层 · 图片未选择（开启时回退纯色覆盖）"
        self.mode_label.set_text(text)
        if swatch:
            self.mode_swatch.show_all()
            self.mode_swatch.queue_draw()
        else:
            self.mode_swatch.hide()

    def _draw_color_swatch(self, area, cr):
        r, g, b = _rgb(self.cfg.overlay_color)
        cr.set_source_rgb(r, g, b)
        cr.rectangle(0, 0, area.get_allocated_width(), area.get_allocated_height())
        cr.fill()
        edge = 1.0 if self._dark else 0.0
        cr.set_source_rgba(edge, edge, edge, 0.25)
        cr.set_line_width(1.0)
        cr.rectangle(
            0.5, 0.5,
            area.get_allocated_width() - 1.0, area.get_allocated_height() - 1.0,
        )
        cr.stroke()
        return False

    def _draw_overlay_preview(self, area, cr):
        w = max(1, area.get_allocated_width())
        h = max(1, area.get_allocated_height())
        r, g, b = _rgb(self.cfg.overlay_color)
        cr.set_source_rgb(r, g, b)
        cr.rectangle(0, 0, w, h)
        cr.fill()
        if self.preset_radio.get_active():
            pre = preset_mod.find(self.cfg.overlay_preset)
            path = preset_mod.image_path(pre) if pre else None
            if path is not None and os.path.exists(path):
                try:
                    pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(
                        str(path), w, h, True)
                    Gdk.cairo_set_source_pixbuf(
                        cr, pb,
                        (w - pb.get_width()) / 2.0,
                        (h - pb.get_height()) / 2.0,
                    )
                    cr.paint()
                except Exception:
                    pass
            elif cairo is not None:
                pat = cairo.LinearGradient(0, 0, 0, h)
                pat.add_color_stop_rgb(0, 12 / 255.0, 16 / 255.0, 23 / 255.0)
                pat.add_color_stop_rgb(1, 26 / 255.0, 37 / 255.0, 50 / 255.0)
                cr.set_source(pat)
                cr.rectangle(0, 0, w, h)
                cr.fill()
            if pre is not None:
                self._draw_preview_preset_text(cr, w, h, pre)
        elif self.image_radio.get_active():
            path = overlay_image_path(self.cfg.overlay_image)
            if path is not None and path.exists():
                try:
                    pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(
                        str(path), w, h, True)
                    Gdk.cairo_set_source_pixbuf(
                        cr, pb,
                        (w - pb.get_width()) / 2.0,
                        (h - pb.get_height()) / 2.0,
                    )
                    cr.paint()
                except Exception:
                    pass
        edge = 1.0 if self._dark else 0.0
        cr.set_source_rgba(edge, edge, edge, 0.2)
        cr.set_line_width(1.0)
        cr.rectangle(0.5, 0.5, w - 1.0, h - 1.0)
        cr.stroke()
        return False

    def _draw_preview_preset_text(self, cr, w, h, pre):
        if pre["layout"] == preset_mod.LAYOUT_STANDARD:
            self._pango_text(cr, pre["title"], h * 0.10, w / 2.0, h * 0.46, 0.96)
            self._pango_text(cr, pre["subtitle"], h * 0.062, w / 2.0, h * 0.66, 0.72)
        else:
            self._pango_text(cr, "10:24", h * 0.30, w / 2.0, h * 0.38, 0.96)
            self._pango_text(cr, pre["title"], h * 0.072,
                             w / 2.0, h * 0.58, 0.90)
            self._pango_text(cr, pre["subtitle"], h * 0.058,
                             w / 2.0, h * 0.72, 0.60)

    @staticmethod
    def _pango_text(cr, text, px, cx, cy, alpha=1.0):
        if not text:
            return
        lay = PangoCairo.create_layout(cr)
        desc = Pango.FontDescription()
        desc.set_family("Noto Sans CJK SC")
        desc.set_absolute_size(max(6.0, px) * Pango.SCALE)
        lay.set_font_description(desc)
        lay.set_text(text, -1)
        tw, th = lay.get_size()
        tw /= float(Pango.SCALE)
        th /= float(Pango.SCALE)
        cr.set_source_rgba(1, 1, 1, alpha)
        cr.move_to(cx - tw / 2.0, cy - th / 2.0)
        PangoCairo.show_layout(cr, lay)

    def _pick_overlay_color(self, *_):
        dlg = Gtk.ColorChooserDialog(title="选择遮罩颜色", transient_for=self)
        r, g, b = _rgb(self.cfg.overlay_color)
        dlg.set_rgba(Gdk.RGBA(red=r, green=g, blue=b, alpha=1.0))
        try:
            if dlg.run() != Gtk.ResponseType.OK:
                return
            rgba = dlg.get_rgba()
        finally:
            dlg.destroy()
        self.cfg.overlay_color = "#%02X%02X%02X" % (
            int(round(rgba.red * 255)),
            int(round(rgba.green * 255)),
            int(round(rgba.blue * 255)),
        )
        self._update_overlay_panels()
        self.show_toast("遮罩颜色已设置（保存后生效）")

    def _pick_overlay_image(self, *_):
        dlg = Gtk.FileChooserDialog(
            title="选择遮罩图片",
            transient_for=self,
            action=Gtk.FileChooserAction.OPEN,
        )
        dlg.add_buttons("取消", Gtk.ResponseType.CANCEL, "选择", Gtk.ResponseType.OK)
        f = Gtk.FileFilter()
        f.set_name("图片文件")
        for pat in ("*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"):
            f.add_pattern(pat)
        dlg.add_filter(f)
        try:
            if dlg.run() != Gtk.ResponseType.OK:
                return
            src = dlg.get_filename()
        finally:
            dlg.destroy()
        if not src:
            return
        try:
            CONFIG_DIR.mkdir(parents=True, exist_ok=True)
            dest = CONFIG_DIR / "overlay.ext"
            shutil.copyfile(src, str(dest))
        except OSError as e:
            self.show_toast("复制图片失败：%s" % e, bad=True)
            return
        old = overlay_image_path(self.cfg.overlay_image)
        if old is not None and old != dest and old.exists():
            try:
                old.unlink()
            except OSError:
                pass
        self.cfg.overlay_image = dest.name
        self.cfg.overlay_mode = 1
        self._sync_from_config()
        self.show_toast("遮罩图片已保存")

    def _clear_overlay_image(self, *_):
        self.cfg.overlay_image = ""
        self.img_name_label.set_text("未选择")
        self._update_overlay_panels()
        self.show_toast("已清除遮罩图片（文件保留在配置目录）")

    def _preview_overlay(self, *_):
        if session_mod.current.state != "idle":
            self.show_toast("防护进行中，无法预览遮罩", bad=True)
            return
        if not self.save_from_ui(toast=False):
            return
        host = getattr(self.app, "shield_overlay", None)
        if host is None:
            self.show_toast("遮罩层不可用", bad=True)
            return
        ok, msg = host.show(self.cfg, skip_primary=False)
        self.show_toast(msg, bad=not ok)
        if ok:
            GLib.timeout_add_seconds(5, self._end_overlay_preview)

    def _end_overlay_preview(self):
        host = getattr(self.app, "shield_overlay", None)
        if host is not None:
            host.hide()
        return False

    def _on_primary(self, *_):
        st = session_mod.current
        if st.state == "active":
            self.primary_btn.set_sensitive(False)
            self.app.stop_remote_async(cb=self._after_primary)
        elif st.state == "idle":
            if not self.save_from_ui(toast=False):
                return
            self.primary_btn.set_sensitive(False)
            self.app.start_remote_async(cb=self._after_primary)

    def _after_primary(self, ok, msg):
        self.refresh_status()
        if ok:
            self.show_toast(msg)
        else:
            self.show_toast("失败：" + msg, bad=True)
            try:
                dlg = Gtk.MessageDialog(
                    transient_for=self,
                    modal=True,
                    message_type=Gtk.MessageType.ERROR,
                    buttons=Gtk.ButtonsType.OK,
                    text="操作失败",
                )
                dlg.format_secondary_text(msg)
                dlg.run()
                dlg.destroy()
            except Exception:
                pass

    def _on_test(self, *_):
        st = session_mod.current
        if st.state != "idle":
            self.show_toast("已有防护会话在运行")
            return
        if not self.save_from_ui(toast=False):
            return
        self.test_btn.set_sensitive(False)

        def started(ok, msg):
            if ok:
                self.show_toast("测试模式：15 秒后自动解除")
                GLib.timeout_add_seconds(15, self._stop_test)
            else:
                self.test_btn.set_sensitive(True)
                self.show_toast("测试启动失败：" + msg, bad=True)

        self.app.start_remote_async(cb=started)

    def _stop_test(self):
        self.app.stop_remote_async(
            cb=lambda ok, msg: self.show_toast("测试结束：" + msg, bad=not ok)
        )
        return False

    def _on_delete(self, *_):
        if self.app.has_tray():
            self.hide()
            return True
        self.app.request_quit()
        return True

    # ---- 状态刷新 ----
    def refresh_status(self):
        st = session_mod.current
        self.status_label.set_text(st.status_text())
        busy = st.state in ("starting", "stopping")
        active = st.state == "active"
        self.status_pill.set_text("防护中" if active else ("处理中…" if busy else "未防护"))
        ctx = self.status_pill.get_style_context()
        ctx.remove_class("ms-accent")
        if active:
            ctx.add_class("ms-accent")
        self.primary_btn.set_label("停止防护" if active else "开启防护")
        self.primary_btn.set_sensitive(not busy)
        self.test_btn.set_sensitive(st.state == "idle")

    def show_toast(self, text, bad=False):
        self.toast_label.set_text(text)
        ctx = self.toast_label.get_style_context()
        ctx.remove_class("ms-bad")
        if bad:
            ctx.add_class("ms-bad")
        if self._toast_id is not None:
            try:
                GLib.source_remove(self._toast_id)
            except Exception:
                pass
        self._toast_id = GLib.timeout_add_seconds(8, self._clear_toast)

    def _clear_toast(self):
        self._toast_id = None
        self.toast_label.set_text("")
        return False

    def _refresh_env_labels_async(self, *_):
        self.virt_label.set_text("虚拟输出：检测中…")
        preferred = self.cfg.virtual_output

        def work():
            try:
                outs = xr.query()
            except Exception as e:
                GLib.idle_add(self._env_failed, str(e))
                return
            v = virtual.find(outs, preferred)
            GLib.idle_add(self._env_done, v)

        threading.Thread(target=work, daemon=True).start()

    def _env_failed(self, err):
        self.virt_label.set_text("无法读取显示输出：%s" % err)
        return False

    def _env_done(self, v):
        if v is not None:
            state = "已连接" if v.active else "已连接，未启用"
            self.virt_label.set_text("虚拟输出：%s（%s）" % (v.name, state))
        else:
            self.virt_label.set_text(
                "虚拟输出：未检测到（请加载 vkms 模块或配置 dummy 驱动）"
            )
        return False


class KeyCaptureDialog(Gtk.Dialog):
    def __init__(self, parent, initial):
        Gtk.Dialog.__init__(
            self, title="录制解锁键", transient_for=parent, modal=True
        )
        self.set_default_size(400, 210)
        self.set_resizable(False)
        self.key = normalize_unlock_key(initial) or "Z"
        area = self.get_content_area()
        area.set_border_width(18)
        area.set_spacing(10)
        hint = Gtk.Label(
            label="请按下要作为解锁键的按键（字母 / 数字 / F1-F24 / 空格）"
        )
        hint.set_xalign(0.0)
        hint.set_line_wrap(True)
        area.pack_start(hint, False, False, 0)
        self.preview = Gtk.Label(label=self.key)
        self.preview.get_style_context().add_class("ms-keycap")
        area.pack_start(self.preview, False, False, 8)
        tip = Gtk.Label(label="Esc 取消 · Enter 确认 · 不支持 Esc/Enter 本身")
        tip.set_xalign(0.0)
        tip.get_style_context().add_class("ms-desc")
        area.pack_start(tip, False, False, 0)
        self.add_button("取消", Gtk.ResponseType.CANCEL)
        self.add_button("确定", Gtk.ResponseType.OK)
        self.connect("key-press-event", self._on_key)
        self.show_all()

    def _on_key(self, _w, ev):
        if ev.keyval == Gdk.KEY_Escape:
            self.response(Gtk.ResponseType.CANCEL)
            return True
        if ev.keyval in (Gdk.KEY_Return, Gdk.KEY_KP_Enter):
            self.response(Gtk.ResponseType.OK)
            return True
        name = Gdk.keyval_name(ev.keyval) or ""
        key = normalize_unlock_key(name)
        if key:
            self.key = key
            self.preview.set_text(key)
        return True


class HotkeyCaptureDialog(Gtk.Dialog):
    def __init__(self, parent, initial):
        Gtk.Dialog.__init__(
            self, title="录制备用热键", transient_for=parent, modal=True
        )
        self.set_default_size(440, 230)
        self.set_resizable(False)
        self.result = None
        area = self.get_content_area()
        area.set_border_width(18)
        area.set_spacing(10)
        self.hint = Gtk.Label(
            label="请按下组合键：至少一个修饰键（Ctrl/Alt/Shift/Win）+ 一个按键"
        )
        self.hint.set_xalign(0.0)
        self.hint.set_line_wrap(True)
        area.pack_start(self.hint, False, False, 0)
        self.preview = Gtk.Label(label=initial or "—")
        self.preview.get_style_context().add_class("ms-keycap")
        area.pack_start(self.preview, False, False, 8)
        tip = Gtk.Label(label="Esc 取消 · Enter 确认")
        tip.set_xalign(0.0)
        tip.get_style_context().add_class("ms-desc")
        area.pack_start(tip, False, False, 0)
        self.add_button("取消", Gtk.ResponseType.CANCEL)
        ok_btn = self.add_button("确定", Gtk.ResponseType.NONE)
        ok_btn.connect("clicked", self._on_ok)
        self.connect("key-press-event", self._on_key)
        self.show_all()

    def _on_ok(self, *_):
        if self.result:
            self.response(Gtk.ResponseType.OK)
        else:
            self.hint.set_text("请先按下组合键（至少一个修饰键 + 一个按键）")

    def _on_key(self, _w, ev):
        if ev.keyval == Gdk.KEY_Escape:
            self.response(Gtk.ResponseType.CANCEL)
            return True
        if ev.keyval in (Gdk.KEY_Return, Gdk.KEY_KP_Enter):
            if self.result:
                self.response(Gtk.ResponseType.OK)
            return True
        state = ev.state
        mods = set()
        if state & Gdk.ModifierType.CONTROL_MASK:
            mods.add("Ctrl")
        if state & Gdk.ModifierType.MOD1_MASK:
            mods.add("Alt")
        if state & Gdk.ModifierType.SHIFT_MASK:
            mods.add("Shift")
        if state & Gdk.ModifierType.SUPER_MASK:
            mods.add("Win")
        name = Gdk.keyval_name(ev.keyval) or ""
        key = normalize_unlock_key(name)
        if key is None:
            return True
        if not mods:
            self.hint.set_text("需要至少一个修饰键（Ctrl/Alt/Shift/Win）")
            return True
        self.result = hotkey_name(mods, key)
        self.preview.set_text(self.result)
        self.hint.set_text("Enter 确认，Esc 取消")
        return True


class CountOverlay:
    """连按解锁进度浮层（底部居中，不抢焦点）。"""

    def __init__(self):
        self.win = Gtk.Window(type=Gtk.WindowType.TOPLEVEL)
        self.win.set_decorated(False)
        self.win.set_resizable(False)
        self.win.set_keep_above(True)
        self.win.set_skip_taskbar_hint(True)
        self.win.set_skip_pager_hint(True)
        self.win.set_accept_focus(False)
        self.win.set_focus_on_map(False)
        try:
            self.win.set_type_hint(Gdk.WindowTypeHint.NOTIFICATION)
        except Exception:
            pass
        eb = Gtk.EventBox()
        eb.get_style_context().add_class("ms-overlay")
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        box.set_border_width(16)
        self.label = Gtk.Label(label="")
        self.label.get_style_context().add_class("ms-overlay-label")
        box.pack_start(self.label, False, False, 0)
        eb.add(box)
        self.win.add(eb)
        self._hide_id = None

    def flash(self, count, required, key_name):
        import html

        self.label.set_markup(
            "连按 %s 键解除防窥  <b>%d / %d</b>"
            % (html.escape(key_name), count, required)
        )
        self.win.show_all()
        try:
            self.win.stick()
        except Exception:
            pass
        self._reposition()
        if self._hide_id is not None:
            try:
                GLib.source_remove(self._hide_id)
            except Exception:
                pass
        self._hide_id = GLib.timeout_add(1300, self._hide)

    def _reposition(self):
        try:
            display = Gdk.Display.get_default()
            monitor = display.get_primary_monitor() or display.get_monitor(0)
            geo = monitor.get_workarea()
            w, h = self.win.get_size()
            self.win.move(
                geo.x + (geo.width - w) // 2,
                geo.y + geo.height - h - 100,
            )
        except Exception:
            pass

    def _hide(self):
        self._hide_id = None
        self.win.hide()
        return False
