"""配置：与 Windows 版 MagicScreen.ini 键名兼容的扁平 INI。

防护方案：0=断开物理屏（独占） 1=遮罩层（扩展 + 覆盖）。
遮罩层样式：0=纯色（OverlayColor） 1=图片（OverlayImage） 2=场景预设（OverlayPreset）。
"""

import os
import re
from pathlib import Path

from . import presets as preset_mod

APP_ID = "magicscreen"

DEFAULT_UNLOCK_KEY = "Z"
DEFAULT_HOTKEY = "Ctrl+Alt+Shift+F12"


def _xdg_config_home():
    return os.environ.get("XDG_CONFIG_HOME") or os.path.join(
        os.path.expanduser("~"), ".config"
    )


CONFIG_DIR = Path(
    os.environ.get("MAGICSCREEN_CONFIG_DIR")
    or os.path.join(_xdg_config_home(), APP_ID)
)
CONFIG_PATH = CONFIG_DIR / "magicscreen.ini"
LOG_PATH = CONFIG_DIR / "magicscreen.log"
SNAPSHOT_PATH = CONFIG_DIR / "topology.snapshot"
SELFTEST_PATH = CONFIG_DIR / "magicscreen-selftest.txt"
AUTOSTART_PATH = Path(_xdg_config_home()) / "autostart" / "magicscreen.desktop"

_TRUE = {"1", "true", "yes", "on", "y", "t"}


def _as_bool(v, default):
    if v is None:
        return default
    return str(v).strip().lower() in _TRUE


def _as_int(v, default):
    try:
        return int(str(v).strip())
    except (TypeError, ValueError):
        return default


def normalize_unlock_key(s):
    """规范化解锁键名；非法返回 None。

    支持：字母（存为大写）、数字、F1-F24、space。
    """
    if not s:
        return None
    s = s.strip()
    if len(s) == 1:
        c = s.upper()
        if c.isascii() and (c.isalpha() or c.isdigit()):
            return c
        return None
    if s.lower() == "space":
        return "space"
    m = re.fullmatch(r"[Ff](\d{1,2})", s)
    if m:
        n = int(m.group(1))
        if 1 <= n <= 24:
            return "F%d" % n
    return None


_MODS = {
    "ctrl": "Ctrl",
    "control": "Ctrl",
    "alt": "Alt",
    "shift": "Shift",
    "win": "Win",
    "super": "Win",
    "meta": "Win",
}
_MOD_ORDER = ("Ctrl", "Alt", "Shift", "Win")


def parse_hotkey(s):
    """'Ctrl+Alt+Shift+F12' -> ({'Ctrl','Alt','Shift'}, 'F12')；非法返回 None。"""
    if not s:
        return None
    parts = [p.strip() for p in s.split("+") if p.strip()]
    if len(parts) < 2:
        return None
    mods, key = set(), None
    for p in parts:
        m = _MODS.get(p.lower())
        if m:
            mods.add(m)
        elif key is None:
            key = normalize_unlock_key(p)
            if key is None:
                return None
        else:
            return None
    if not mods or key is None:
        return None
    return mods, key


def hotkey_name(mods, key):
    return "+".join([m for m in _MOD_ORDER if m in mods] + [key])


def normalize_image_name(s):
    """只保留文件名（防止 ini 里写绝对路径/穿越目录）。"""
    s = (s or "").strip().replace("\\", "/")
    return os.path.basename(s)


def normalize_color(s):
    """'#RRGGBB' 规范化（接受 6 位/3 位十六进制，可省略 #）；非法返回 '#000000'。"""
    if not s:
        return "#000000"
    t = str(s).strip().lower()
    if not t.startswith("#"):
        t = "#" + t
    m = re.fullmatch(r"#([0-9a-f]{3})", t)
    if m:
        t = "#" + "".join(c * 2 for c in m.group(1))
    if re.fullmatch(r"#[0-9a-f]{6}", t):
        return "#" + t[1:].upper()
    return "#000000"


def overlay_image_path(name):
    name = normalize_image_name(name)
    return CONFIG_DIR / name if name else None


class Config:
    def __init__(self):
        # 防护方案：0=断开物理屏（独占） 1=遮罩层（扩展+覆盖）
        self.topology_mode = 1
        # 遮罩层样式：0=纯色 1=遮罩图片 2=场景预设
        self.overlay_mode = 0
        self.overlay_color = "#000000"
        self.overlay_image = ""         # 文件名，存放在配置目录
        self.overlay_preset = "away"    # 场景预设：away/remote/task/standby
        self.away_minutes = 30          # 「暂时离开」默认时长（分钟）
        self.virtual_output = ""        # 为空时自动探测（Virtual-* / DUMMY* / vkms*）
        self.virtual_width = 1920
        self.virtual_height = 1080
        self.virtual_refresh = 60
        self.unlock_key = DEFAULT_UNLOCK_KEY
        self.required_presses = 5
        self.max_gap_ms = 2000
        self.hotkey = DEFAULT_HOTKEY
        self.start_minimized = False
        self.autostart = False
        # 界面主题：0=白天 1=夜间 2=跟随系统
        self.theme_mode = 1

    # ---- IO ----
    def load(self, path=None):
        path = Path(path or CONFIG_PATH)
        if not path.exists():
            return self
        try:
            text = path.read_text(encoding="utf-8-sig", errors="replace")
        except OSError:
            return self
        values = {}
        for line in text.splitlines():
            line = line.strip()
            if not line or line.startswith("#") or line.startswith(";"):
                continue
            if "=" not in line:
                continue
            k, v = line.split("=", 1)
            values[k.strip().lower()] = v.strip()
        self._apply(values)
        self.clamp()
        return self

    def _apply(self, v):
        self.topology_mode = _as_int(v.get("topologymode"), self.topology_mode)
        self.overlay_mode = _as_int(v.get("overlaymode"), self.overlay_mode)
        self.overlay_color = v.get("overlaycolor", self.overlay_color)
        self.overlay_image = v.get("overlayimage", self.overlay_image)
        self.overlay_preset = v.get("overlaypreset", self.overlay_preset)
        self.away_minutes = _as_int(v.get("awayminutes"), self.away_minutes)
        self.virtual_output = v.get("virtualoutput", self.virtual_output).strip()
        self.virtual_width = _as_int(v.get("virtualwidth"), self.virtual_width)
        self.virtual_height = _as_int(v.get("virtualheight"), self.virtual_height)
        self.virtual_refresh = _as_int(v.get("virtualrefresh"), self.virtual_refresh)
        self.unlock_key = v.get("unlockkey", self.unlock_key).strip() or self.unlock_key
        self.required_presses = _as_int(
            v.get("requiredpresses"), self.required_presses
        )
        self.max_gap_ms = _as_int(v.get("maxgapms"), self.max_gap_ms)
        self.hotkey = v.get("hotkey", self.hotkey).strip() or self.hotkey
        self.start_minimized = _as_bool(
            v.get("startminimized"), self.start_minimized
        )
        self.autostart = _as_bool(v.get("autostart"), self.autostart)
        self.theme_mode = _as_int(v.get("thememode"), self.theme_mode)

    def clamp(self):
        if self.topology_mode not in (0, 1):
            self.topology_mode = 1
        if self.theme_mode not in (0, 1, 2):
            self.theme_mode = 1
        self.overlay_mode = 1 if self.overlay_mode == 1 else (
            2 if self.overlay_mode == 2 else 0
        )
        self.overlay_color = normalize_color(self.overlay_color)
        self.overlay_image = normalize_image_name(self.overlay_image)
        # 旧配置的 idle（待机钟面）已并入 standby（待机中）
        if str(self.overlay_preset).strip().lower() == "idle":
            self.overlay_preset = "standby"
        if not preset_mod.is_valid(self.overlay_preset):
            self.overlay_preset = "away"
        else:
            self.overlay_preset = preset_mod.find(self.overlay_preset)["id"]
        if not (5 <= self.away_minutes <= 720):
            self.away_minutes = min(720, max(5, self.away_minutes or 30))
        self.unlock_key = (
            normalize_unlock_key(self.unlock_key) or DEFAULT_UNLOCK_KEY
        )
        if not (2 <= self.required_presses <= 20):
            self.required_presses = 5
        if not (300 <= self.max_gap_ms <= 10000):
            self.max_gap_ms = 2000
        hk = parse_hotkey(self.hotkey)
        self.hotkey = hotkey_name(*hk) if hk else DEFAULT_HOTKEY
        if not (320 <= self.virtual_width <= 7680):
            self.virtual_width = 1920
        if not (200 <= self.virtual_height <= 4320):
            self.virtual_height = 1080
        if not (24 <= self.virtual_refresh <= 360):
            self.virtual_refresh = 60

    def save(self, path=None):
        path = Path(path or CONFIG_PATH)
        path.parent.mkdir(parents=True, exist_ok=True)
        lines = [
            "# MagicScreen 魔屏 (Linux) 配置文件",
            "# 防护方案：0=断开物理屏（独占，无信号） 1=遮罩层（扩展+覆盖）",
            "TopologyMode=%d" % self.topology_mode,
            "# 遮罩样式：0=纯色 1=图片（图片放在配置目录） 2=场景预设",
            "OverlayMode=%d" % self.overlay_mode,
            "OverlayColor=%s" % self.overlay_color,
            "OverlayImage=%s" % self.overlay_image,
            "# 场景预设：away=暂时离开 remote=远程协作 task=本地任务运行 standby=待机中",
            "OverlayPreset=%s" % self.overlay_preset,
            "# 「暂时离开」默认时长（分钟，5-720）",
            "AwayMinutes=%d" % self.away_minutes,
            "VirtualOutput=%s" % self.virtual_output,
            "VirtualWidth=%d" % self.virtual_width,
            "VirtualHeight=%d" % self.virtual_height,
            "VirtualRefresh=%d" % self.virtual_refresh,
            "UnlockKey=%s" % self.unlock_key,
            "RequiredPresses=%d" % self.required_presses,
            "MaxGapMs=%d" % self.max_gap_ms,
            "Hotkey=%s" % self.hotkey,
            "StartMinimized=%d" % (1 if self.start_minimized else 0),
            "AutoStart=%d" % (1 if self.autostart else 0),
            "# 界面主题：0=白天 1=夜间 2=跟随系统",
            "ThemeMode=%d" % self.theme_mode,
        ]
        tmp = path.with_suffix(path.suffix + ".tmp")
        tmp.write_text("\n".join(lines) + "\n", encoding="utf-8")
        os.replace(str(tmp), str(path))
        return path
