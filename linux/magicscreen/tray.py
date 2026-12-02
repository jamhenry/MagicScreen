"""托盘：优先 AyatanaAppIndicator3 / AppIndicator3，退化到 Gtk.StatusIcon。"""

import os

import gi

gi.require_version("Gtk", "3.0")
from gi.repository import Gtk

_ASSET_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets")


def _icon(name="magicscreen-48.png"):
    return os.path.join(_ASSET_DIR, name)


class Tray:
    def __init__(self, app):
        self.app = app
        self.indicator = None
        self.status_icon = None
        self.status_item = Gtk.MenuItem(label="状态：未在防护")
        self.status_item.set_sensitive(False)
        self.toggle_item = Gtk.MenuItem(label="开启防护")
        self.toggle_item.connect("activate", lambda *_: app.toggle_remote())
        settings_item = Gtk.MenuItem(label="打开设置")
        settings_item.connect("activate", lambda *_: app.show_window())
        quit_item = Gtk.MenuItem(label="退出")
        quit_item.connect("activate", lambda *_: app.request_quit())
        menu = Gtk.Menu()
        menu.append(self.status_item)
        menu.append(Gtk.SeparatorMenuItem())
        menu.append(self.toggle_item)
        menu.append(settings_item)
        menu.append(Gtk.SeparatorMenuItem())
        menu.append(quit_item)
        menu.show_all()
        self.menu = menu
        if not self._try_indicator():
            self._make_status_icon()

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
        if self.status_icon is not None:
            self.status_icon.set_tooltip_text("MagicScreen 魔屏 — " + text)
