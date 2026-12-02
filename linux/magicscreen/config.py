"""配置：与 Windows 版 MagicScreen.ini 键名兼容的扁平 INI。

Linux 版额外支持 VirtualOutput / VirtualWidth / VirtualHeight /
VirtualRefresh / SustainIntervalSec 等键。
"""

import os
import re
from pathlib import Path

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


_COLOR_RE = re.compile(r"^#?([0-9a-fA-F]{6})$")


def normalize_color(s):
    """'#RRGGBB' 规范化（非法值回退纯黑）。"""
    m = _COLOR_RE.match((s or "").strip())
    return "#" + m.group(1).upper() if m else "#000000"


def normalize_image_name(s):
    """只保留文件名（防止 ini 里写绝对路径/穿越目录）。"""
    s = (s or "").strip().replace("\\", "/")
    return os.path.basename(s)


def overlay_image_path(name):
    name = normalize_image_name(name)
    return CONFIG_DIR / name if name else None


class Config:
    def __init__(self):
        # 0=独占虚拟屏（实验） 1=扩展+DDC（推荐，默认）
        self.topology_mode = 1
        self.ddc_off_physical = True
        self.ddc_off_value = 4          # VCP d6: 4=软关闭 5=硬关闭
        self.sustain_off_extend = True
        self.sustain_interval_sec = 30
        # 物理屏遮蔽（与 DDC 熄屏二选一，界面互斥）：遮罩层
        self.overlay_enabled = False
        self.overlay_mode = 0           # 0=纯色 1=图片
        self.overlay_color = "#000000"
        self.overlay_image = ""         # 文件名，存放在配置目录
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
        self.ddc_off_physical = _as_bool(v.get("ddcoffphysical"), self.ddc_off_physical)
        self.ddc_off_value = _as_int(v.get("ddcoffvalue"), self.ddc_off_value)
        self.sustain_off_extend = _as_bool(
            v.get("sustainoffextend"), self.sustain_off_extend
        )
        self.sustain_interval_sec = _as_int(
            v.get("sustainintervalsec"), self.sustain_interval_sec
        )
        self.overlay_enabled = _as_bool(
            v.get("overlayenabled"), self.overlay_enabled
        )
        self.overlay_mode = _as_int(v.get("overlaymode"), self.overlay_mode)
        self.overlay_color = v.get("overlaycolor", self.overlay_color)
        self.overlay_image = v.get("overlayimage", self.overlay_image)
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

    def clamp(self):
        self.topology_mode = 0 if self.topology_mode == 0 else 1
        # 遮罩层需要物理屏保持输出（扩展布局）；独占布局下物理输出已断开，遮罩无意义
        if self.overlay_enabled:
            self.topology_mode = 1
        self.ddc_off_value = 5 if self.ddc_off_value == 5 else 4
        if not (5 <= self.sustain_interval_sec <= 600):
            self.sustain_interval_sec = 30
        self.overlay_mode = 1 if self.overlay_mode == 1 else 0
        self.overlay_color = normalize_color(self.overlay_color)
        self.overlay_image = normalize_image_name(self.overlay_image)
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
            "TopologyMode=%d" % self.topology_mode,
            "DdcOffPhysical=%d" % (1 if self.ddc_off_physical else 0),
            "DdcOffValue=%d" % self.ddc_off_value,
            "SustainOffExtend=%d" % (1 if self.sustain_off_extend else 0),
            "SustainIntervalSec=%d" % self.sustain_interval_sec,
            "OverlayEnabled=%d" % (1 if self.overlay_enabled else 0),
            "OverlayMode=%d" % self.overlay_mode,
            "OverlayColor=%s" % self.overlay_color,
            "OverlayImage=%s" % self.overlay_image,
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
        ]
        tmp = path.with_suffix(path.suffix + ".tmp")
        tmp.write_text("\n".join(lines) + "\n", encoding="utf-8")
        os.replace(str(tmp), str(path))
        return path

    def virtual_size(self):
        return self.virtual_width, self.virtual_height, self.virtual_refresh
