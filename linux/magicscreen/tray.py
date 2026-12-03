"""托盘：优先 AyatanaAppIndicator3 / AppIndicator3，退化到 Gtk.StatusIcon。"""

import os

import gi

gi.require_version("Gtk", "3.0")
from gi.repository import Gtk

from . import presets as preset_mod

_ASSET_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets")


def _icon(name="magicscreen-48.png"):
    return os.path.join(_ASSET_DIR, name)


class Tray:
    def __init__(self, app):
        self.app = app
        self.indicator = None
        self.status_icon = None
        self.scene_items = {}
        self.status_item = Gtk.MenuItem(label="状态：未在防护")
        self.status_item.set_sensitive(False)
        self.toggle_item = Gtk.MenuItem(label="开启防护")
        self.toggle_item.connect("activate", lambda *_: app.toggle_remote())
        scene_menu = Gtk.Menu()
        away_item = Gtk.MenuItem(label="暂时离开")
        away_menu = Gtk.Menu()
        for mins in (15, 30, 60):
            it = Gtk.MenuItem(label="%d 分钟" % mins)
            it.connect("activate", self._on_scene, "away", mins)
            away_menu.append(it)
        custom = Gtk.MenuItem(label="自定义…")
        custom.connect("activate", self._on_scene_custom)
        away_menu.append(custom)
        away_item.set_submenu(away_menu)
        scene_menu.append(away_item)
        self.scene_away_item = away_item
        for p in preset_mod.PRESETS:
            if p["id"] == "away":
                continue
            it = Gtk.CheckMenuItem(label=p["name"])
            try:
                it.set_draw_as_radio(True)
            except Exception:
                pass
            it.connect("activate", self._on_scene, p["id"], 0)
            scene_menu.append(it)
            self.scene_items[p["id"]] = it
        self.scene_item = Gtk.MenuItem(label="遮罩场景")
        self.scene_item.set_submenu(scene_menu)
        settings_item = Gtk.MenuItem(label="打开设置")
        settings_item.connect("activate", lambda *_: app.show_window())
        quit_item = Gtk.MenuItem(label="退出")
        quit_item.connect("activate", lambda *_: app.request_quit())
        menu = Gtk.Menu()
        menu.append(self.status_item)
        menu.append(Gtk.SeparatorMenuItem())
        menu.append(self.toggle_item)
        menu.append(self.scene_item)
        menu.append(settings_item)
        menu.append(Gtk.SeparatorMenuItem())
        menu.append(quit_item)
        menu.show_all()
        self.menu = menu
        if not self._try_indicator():
            self._make_status_icon()

    def _on_scene(self, _item, preset_id, minutes):
        self.app.apply_overlay_preset(preset_id, minutes)

    def _on_scene_custom(self, *_):
        dlg = Gtk.Dialog(title="暂时离开 — 预计时长", modal=True)
        dlg.add_buttons("取消", Gtk.ResponseType.CANCEL, "确定", Gtk.ResponseType.OK)
        dlg.set_default_size(280, 110)
        box = dlg.get_content_area()
        box.set_border_width(16)
        box.set_spacing(8)
        box.pack_start(Gtk.Label(label="预计多少分钟后回来？", xalign=0.0),
                       False, False, 0)
        spin = Gtk.SpinButton.new_with_range(5, 720, 5)
        try:
            spin.set_value(int(getattr(self.app.cfg, "away_minutes", 30)))
        except Exception:
            spin.set_value(30)
        box.pack_start(spin, False, False, 0)
        dlg.show_all()
        try:
            if dlg.run() != Gtk.ResponseType.OK:
                return
            self.app.apply_overlay_preset("away", int(spin.get_value()))
        finally:
            dlg.destroy()

    def _sync_presets(self):
        cfg = getattr(self.app, "cfg", None)
        if cfg is None:
            return
        preset_mode = cfg.overlay_mode == 2
        for pid, item in self.scene_items.items():
            want = preset_mode and cfg.overlay_preset == pid
            if item.get_active() != want:
                item.set_active(want)
        away_on = preset_mode and cfg.overlay_preset == "away"
        self.scene_away_item.set_label("✓ 暂时离开" if away_on else "暂时离开")

    @property
    def available(self):
        return self.indicator is not None or self.status_icon is not None

    def _try_indicator(self):
        AI = None
        try:
            gi.require_version("AyatanaAppIndicator3", "0.1")
            from gi.repository import AyatanaAppIndicator3 as AI  # noqa: F811
        except Exception:
            try:
                gi.require_version("AppIndicator3", "0.1")
                from gi.repository import AppIndicator3 as AI  # noqa: F811
            except Exception:
                AI = None
        if AI is None:
            return False
        try:
            ind = AI.Indicator.new(
                "magicscreen", _icon(), AI.IndicatorCategory.APPLICATION_STATUS
            )
            ind.set_status(AI.IndicatorStatus.ACTIVE)
            ind.set_title("MagicScreen 魔屏")
            ind.set_menu(self.menu)
            try:
                ind.set_icon_full(_icon(), "MagicScreen")
            except Exception:
                pass
            self.indicator = ind
            return True
        except Exception:
            return False

    def _make_status_icon(self):
        try:
            icon = Gtk.StatusIcon()
            icon.set_from_file(_icon("magicscreen-32.png"))
            icon.set_tooltip_text("MagicScreen 魔屏")
            icon.set_visible(True)
            icon.connect("activate", lambda *_: self.app.show_window())
            icon.connect("popup-menu", self._popup)
            self.status_icon = icon
        except Exception:
            self.status_icon = None

    def _popup(self, icon, button, activate_time):
        try:
            self.menu.popup(
                None, None, Gtk.StatusIcon.position_menu, icon, button, activate_time
            )
        except Exception:
            try:
                self.menu.popup(None, None, None, None, button, activate_time)
            except Exception:
                pass

    def update(self, state, text):
        self.status_item.set_label("状态：" + text)
        self.toggle_item.set_label(
            "停止防护" if state in ("active", "starting") else "开启防护"
        )
        self._sync_presets()
        if self.status_icon is not None:
            self.status_icon.set_tooltip_text("MagicScreen 魔屏 — " + text)
