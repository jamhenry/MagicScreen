"""GTK3 设置窗口、按键录制对话框、连按进度浮层。"""

import os
import shutil
import threading
import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
from gi.repository import Gtk, Gdk, GLib, Pango

from . import autostart
from . import ddc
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

_CSS = b"""
window, .ms-root { background-color: #0f1117; }
.ms-title { color: #f3f4f6; font-weight: 700; font-size: 17pt; }
.ms-sub { color: #7c8698; font-size: 9pt; }
.ms-card { background-color: #161b26; border-radius: 12px; }
.ms-card-title { color: #e5e7eb; font-weight: 600; font-size: 11pt; }
.ms-desc { color: #8b93a1; font-size: 9pt; }
.ms-status { color: #9aa4b2; font-size: 9.5pt; }
.ms-accent { color: #34d399; }
.ms-bad { color: #f87171; }
.ms-pill { background-color: #1a2030; color: #9aa4b2; border-radius: 10px;
           padding: 4px 12px; font-size: 9pt; }
.ms-keycap { color: #34d399; font-size: 16pt; font-weight: 700; }
button.ms-primary { background-image: none; background-color: #10b981;
    color: #04150e; font-weight: 600; border: none; border-radius: 8px;
    padding: 8px 20px; }
button.ms-primary:hover { background-color: #34d399; }
button.ms-primary:disabled { background-color: #2b3a35; color: #6b7280; }
button.ms-ghost { background-image: none; background-color: #232a38;
    color: #e5e7eb; border: none; border-radius: 8px; padding: 7px 14px; }
button.ms-ghost:hover { background-color: #2c3547; }
button.ms-ghost:disabled { color: #566071; }
combobox button { background-image: none; background-color: #1d2534;
    color: #e5e7eb; border: none; border-radius: 6px; }
switch { background-color: #232a38; }
switch:checked { background-color: #10b981; }
.ms-overlay { background-color: #10131a; border: 1px solid #2a3244;
    border-radius: 14px; }
.ms-overlay-label { color: #e5e7eb; font-size: 13pt; font-weight: 600; }
"""


def _asset(name):
    return os.path.join(_ASSET_DIR, name)


class MainWindow(Gtk.Window):
    def __init__(self, app):
        Gtk.Window.__init__(self, title="MagicScreen 魔屏")
        self.app = app
        self.cfg = app.cfg
        self.set_default_size(820, 760)
        self.set_position(Gtk.WindowPosition.CENTER)
        self._toast_id = None
        self._gap_values = [c[0] for c in GAP_CHOICES]
        self._apply_theme()
        self._build()
        self._sync_from_config()
        self._refresh_env_labels_async()
        self.connect("delete-event", self._on_delete)
        self.refresh_status()

    def _apply_theme(self):
        try:
            settings = Gtk.Settings.get_default()
            if settings:
                settings.set_property("gtk-application-prefer-dark-theme", True)
        except Exception:
            pass
        try:
            provider = Gtk.CssProvider()
            provider.load_from_data(_CSS)
            Gtk.StyleContext.add_provider_for_screen(
                Gdk.Screen.get_default(),
                provider,
                Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION,
            )
        except Exception as e:
            log("加载样式失败：%s" % e)
        try:
            if os.path.exists(_asset("magicscreen-256.png")):
                self.set_icon_from_file(_asset("magicscreen-256.png"))
        except Exception:
            pass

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
            self._label("Linux 实验版 · 仅支持 X11 会话（Wayland 请改用 Xorg）", "ms-sub"),
            False, False, 0,
        )
        header.pack_start(tb, True, True, 0)
        self.status_pill = Gtk.Label(label="未防护")
        self.status_pill.get_style_context().add_class("ms-pill")
        self.status_pill.set_valign(Gtk.Align.CENTER)
        header.pack_end(self.status_pill, False, False, 0)
        content.pack_start(header, False, False, 0)

        content.pack_start(self._build_layout_card(), False, False, 0)
        content.pack_start(self._build_display_card(), False, False, 0)
        content.pack_start(self._build_unlock_card(), False, False, 0)
        content.pack_start(self._build_startup_card(), False, False, 0)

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
        outer.pack_start(bottom, False, False, 0)

    def _build_layout_card(self):
        eb, box = self._card("显示方案")
        self.radio_extend = Gtk.RadioButton.new_with_label(None, "扩展 + 物理屏遮蔽（推荐）")
        self.radio_exclusive = Gtk.RadioButton.new_with_label_from_widget(
            self.radio_extend, "独占虚拟屏（实验）"
        )
        self.radio_exclusive.connect("clicked", self._on_exclusive_clicked)
        box.pack_start(self.radio_extend, False, False, 0)
        box.pack_start(
            self._label(
                "启用虚拟输出作为远程画面主屏，物理屏用 DDC 熄屏或遮罩层遮蔽；"
                "未检测到虚拟输出时退化为仅 DDC 熄屏。",
                "ms-desc",
            ),
            False, False, 0,
        )
        box.pack_start(self.radio_exclusive, False, False, 0)
        box.pack_start(
            self._label(
                "关闭所有物理输出，仅虚拟屏工作（需要 VKMS/dummy 虚拟输出，"
                "部分发行版/硬件不可用）。",
                "ms-desc",
            ),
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

        res_row = self._hbox()
        res_row.pack_start(self._label("虚拟分辨率", "ms-desc", wrap=False), False, False, 0)
        self.res_combo = Gtk.ComboBoxText()
        for w, h in PRESETS:
            self.res_combo.append_text("%dx%d" % (w, h))
        res_row.pack_start(self.res_combo, False, False, 0)
        self.refresh_combo = Gtk.ComboBoxText()
        for hz in REFRESH_CHOICES:
            self.refresh_combo.append_text(str(hz))
        res_row.pack_start(self.refresh_combo, False, False, 4)
        res_row.pack_start(self._label("Hz", "ms-desc", wrap=False), False, False, 0)
        box.pack_start(res_row, False, False, 0)
        return eb

    def _build_display_card(self):
        eb, box = self._card("屏显")
        row = self._hbox()
        row.pack_start(self._label("物理屏遮蔽", "ms-desc", wrap=False), False, False, 0)
        self.hide_ddc_radio = Gtk.RadioButton.new_with_label(None, "熄屏（DDC）")
        self.hide_overlay_radio = Gtk.RadioButton.new_with_label_from_widget(
            self.hide_ddc_radio, "遮罩层"
        )
        self.hide_ddc_radio.connect("toggled", self._on_hide_method_toggled)
        self.hide_overlay_radio.connect("clicked", self._on_hide_overlay_clicked)
        row.pack_start(self.hide_ddc_radio, False, False, 6)
        row.pack_start(self.hide_overlay_radio, False, False, 6)
        box.pack_start(row, False, False, 0)
        box.pack_start(
            self._label(
                "熄屏：显示器进入待机，最隐蔽。"
                "遮罩层：物理屏显示纯色/图片（需图形界面会话，失败时自动回退熄屏）。",
                "ms-desc",
            ),
            False, False, 0,
        )

        # ---- DDC 参数 ----
        self.ddc_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        self.ddc_box.set_no_show_all(True)
        cmd_row = self._hbox()
        cmd_row.pack_start(self._label("关屏指令", "ms-desc", wrap=False), False, False, 0)
        self.ddc_cmd_combo = Gtk.ComboBoxText()
        self.ddc_cmd_combo.append_text("软关闭（D6=4，推荐）")
        self.ddc_cmd_combo.append_text("硬关闭（D6=5）")
        cmd_row.pack_start(self.ddc_cmd_combo, False, False, 0)
        self.ddc_box.pack_start(cmd_row, False, False, 0)

        sustain_row = self._hbox()
        sustain_row.pack_start(
            self._label("每隔 30 秒重申熄屏（防止显示器自行唤醒）"), True, True, 0
        )
        self.sustain_switch = Gtk.Switch()
        self.sustain_switch.set_valign(Gtk.Align.CENTER)
        sustain_row.pack_end(self.sustain_switch, False, False, 0)
        self.ddc_box.pack_start(sustain_row, False, False, 0)

        self.ddc_label = self._label("DDC 显示器：检测中…", "ms-desc")
        self.ddc_box.pack_start(self.ddc_label, False, False, 0)
        box.pack_start(self.ddc_box, False, False, 0)

        # ---- 遮罩层参数 ----
        self.overlay_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        self.overlay_box.set_no_show_all(True)
        style_row = self._hbox()
        style_row.pack_start(self._label("遮罩样式", "ms-desc", wrap=False), False, False, 0)
        self.ov_solid_radio = Gtk.RadioButton.new_with_label(None, "纯色")
        self.ov_image_radio = Gtk.RadioButton.new_with_label_from_widget(
            self.ov_solid_radio, "图片"
        )
        self.ov_solid_radio.connect("toggled", self._on_overlay_style_toggled)
        style_row.pack_start(self.ov_solid_radio, False, False, 6)
        style_row.pack_start(self.ov_image_radio, False, False, 6)
        self.overlay_box.pack_start(style_row, False, False, 0)

        self.solid_row = self._hbox()
        self.solid_row.set_no_show_all(True)
        self.color_btn = Gtk.ColorButton()
        self.color_btn.set_use_alpha(False)
        self.solid_row.pack_start(self.color_btn, False, False, 0)
        self.solid_row.pack_start(
            self._label("本地屏幕显示该颜色", "ms-desc"), True, True, 0
        )
        self.overlay_box.pack_start(self.solid_row, False, False, 0)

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
        self.overlay_box.pack_start(self.image_row, False, False, 0)

        prev_row = self._hbox()
        self.preview_btn = Gtk.Button(label="预览遮罩 5 秒")
        self.preview_btn.get_style_context().add_class("ms-ghost")
        self.preview_btn.connect("clicked", self._preview_overlay)
        prev_row.pack_start(self.preview_btn, False, False, 0)
        prev_row.pack_start(
            self._label("本地全屏预览，5 秒后自动消失", "ms-desc"), True, True, 0
        )
        self.overlay_box.pack_start(prev_row, False, False, 0)
        box.pack_start(self.overlay_box, False, False, 0)
        return eb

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
        if cfg.topology_mode == 0:
            self.radio_exclusive.set_active(True)
        else:
            self.radio_extend.set_active(True)
        self._select_combo(self.res_combo, "%dx%d" % (cfg.virtual_width, cfg.virtual_height))
        self._select_combo(self.refresh_combo, str(cfg.virtual_refresh))
        if cfg.overlay_enabled:
            self.hide_overlay_radio.set_active(True)
        else:
            self.hide_ddc_radio.set_active(True)
        if cfg.overlay_mode == 1:
            self.ov_image_radio.set_active(True)
        else:
            self.ov_solid_radio.set_active(True)
        self.color_btn.set_rgba(self._rgba_from_hex(cfg.overlay_color))
        self.img_name_label.set_text(cfg.overlay_image or "未选择")
        self._update_hide_panels()
        self._update_overlay_panels()
        self.ddc_cmd_combo.set_active(1 if cfg.ddc_off_value == 5 else 0)
        self.sustain_switch.set_active(cfg.sustain_off_extend)
        self.unlock_btn.set_label(cfg.unlock_key)
        self.press_spin.set_value(cfg.required_presses)
        self._select_combo(self.gap_combo, self._gap_text_for(cfg.max_gap_ms))
        self.hotkey_btn.set_label(cfg.hotkey)
        self.autostart_switch.set_active(cfg.autostart)
        self.min_switch.set_active(cfg.start_minimized)

    def save_from_ui(self, toast=True):
        cfg = self.cfg
        cfg.topology_mode = 0 if self.radio_exclusive.get_active() else 1
        try:
            w, h = self.res_combo.get_active_text().split("x")
            cfg.virtual_width, cfg.virtual_height = int(w), int(h)
        except Exception:
            pass
        try:
            cfg.virtual_refresh = int(self.refresh_combo.get_active_text())
        except Exception:
            pass
        cfg.overlay_enabled = self.hide_overlay_radio.get_active()
        cfg.ddc_off_physical = not cfg.overlay_enabled
        cfg.overlay_mode = 1 if self.ov_image_radio.get_active() else 0
        c = self.color_btn.get_rgba()
        cfg.overlay_color = "#%02X%02X%02X" % (
            int(round(c.red * 255)),
            int(round(c.green * 255)),
            int(round(c.blue * 255)),
        )
        cfg.ddc_off_value = 5 if self.ddc_cmd_combo.get_active() == 1 else 4
        cfg.sustain_off_extend = self.sustain_switch.get_active()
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
            self.show_toast("设置已保存（修改在下次开启防护时生效）")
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
    def _on_exclusive_clicked(self, *_):
        if self.hide_overlay_radio.get_active():
            self.hide_ddc_radio.set_active(True)
            self.show_toast("独占布局会断开物理屏，遮蔽方式已改为 DDC 熄屏")

    def _on_hide_overlay_clicked(self, *_):
        if self.radio_exclusive.get_active():
            self.radio_extend.set_active(True)
            self.show_toast("遮罩层需要物理屏保持输出，已切换为扩展布局")

    def _on_hide_method_toggled(self, *_):
        self._update_hide_panels()

    def _update_hide_panels(self):
        overlay = self.hide_overlay_radio.get_active()
        self.ddc_box.set_visible(not overlay)
        self.overlay_box.set_visible(overlay)

    def _on_overlay_style_toggled(self, *_):
        self._update_overlay_panels()

    def _update_overlay_panels(self):
        image = self.ov_image_radio.get_active()
        self.solid_row.set_visible(not image)
        self.image_row.set_visible(image)

    def _rgba_from_hex(self, hexstr):
        s = normalize_color(hexstr)
        rgba = Gdk.RGBA()
        rgba.red = int(s[1:3], 16) / 255.0
        rgba.green = int(s[3:5], 16) / 255.0
        rgba.blue = int(s[5:7], 16) / 255.0
        rgba.alpha = 1.0
        return rgba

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
        self._sync_from_config()
        self.show_toast("遮罩图片已保存")

    def _clear_overlay_image(self, *_):
        self.cfg.overlay_image = ""
        self.img_name_label.set_text("未选择")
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
        self.ddc_label.set_text("DDC 显示器：检测中…")
        preferred = self.cfg.virtual_output

        def work():
            try:
                outs = xr.query()
            except Exception as e:
                GLib.idle_add(self._env_failed, str(e))
                return
            v = virtual.find(outs, preferred)
            have_ddc = ddc.available()
            displays = []
            if have_ddc:
                try:
                    displays = ddc.detect()
                except Exception:
                    displays = []
            GLib.idle_add(self._env_done, v, have_ddc, displays)

        threading.Thread(target=work, daemon=True).start()

    def _env_failed(self, err):
        self.virt_label.set_text("无法读取显示输出：%s" % err)
        self.ddc_label.set_text("DDC 显示器：未知")
        return False

    def _env_done(self, v, have_ddc, displays):
        if v is not None:
            state = "已连接" if v.active else "已连接，未启用"
            self.virt_label.set_text("虚拟输出：%s（%s）" % (v.name, state))
        else:
            self.virt_label.set_text(
                "虚拟输出：未检测到（可加载 vkms 模块，或保持仅 DDC 熄屏）"
            )
        if not have_ddc:
            self.ddc_label.set_text("DDC 显示器：ddcutil 未安装")
        elif displays:
            conns = ", ".join(
                (d.connector or ("bus %s" % d.bus)) for d in displays
            )
            self.ddc_label.set_text(
                "DDC 显示器：%d 台（%s）" % (len(displays), conns)
            )
        else:
            self.ddc_label.set_text(
                "DDC 显示器：未检测到（检查 i2c 权限：sudo usermod -aG i2c $USER）"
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
