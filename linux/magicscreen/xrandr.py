"""xrandr 封装：解析输出状态、保存/恢复显示布局快照。"""

import datetime
import json
import os
import re
import shutil
import subprocess

from .config import SNAPSHOT_PATH

_HEAD_RE = re.compile(r"^(\S+)\s+(connected|disconnected)\b(.*)$")
_GEOM_RE = re.compile(r"(\d+)x(\d+)\+(-?\d+)\+(-?\d+)")
_MODE_RE = re.compile(r"^\s+(\d+)x(\d+)(?:i)?\s+")
_ROTATIONS = ("normal", "left", "inverted", "right")


class Output:
    def __init__(self, name, connected):
        self.name = name
        self.connected = connected
        self.primary = False
        self.active = False
        self.width = 0
        self.height = 0
        self.x = 0
        self.y = 0
        self.rotation = "normal"
        self.modes = []

    def geometry(self):
        return "%dx%d+%d+%d" % (self.width, self.height, self.x, self.y)

    def to_dict(self):
        return {
            "name": self.name,
            "connected": self.connected,
            "primary": self.primary,
            "active": self.active,
            "width": self.width,
            "height": self.height,
            "x": self.x,
            "y": self.y,
            "rotation": self.rotation,
        }

    def __repr__(self):
        return "Output(%s, connected=%s, active=%s, %s)" % (
            self.name,
            self.connected,
            self.active,
            self.geometry() if self.active else "-",
        )


def parse_query(text):
    outs = []
    cur = None
    for line in text.splitlines():
        if not line.strip():
            continue
        if not line.startswith((" ", "\t")):
            m = _HEAD_RE.match(line)
            if not m:
                cur = None
                continue
            cur = Output(m.group(1), m.group(2) == "connected")
            rest = m.group(3)
            cur.primary = " primary" in (" " + rest)
            gm = _GEOM_RE.search(rest)
            if gm:
                cur.active = True
                cur.width = int(gm.group(1))
                cur.height = int(gm.group(2))
                cur.x = int(gm.group(3))
                cur.y = int(gm.group(4))
                # 真实格式：几何信息后面紧跟旋转角（如 "1920x1080+0+0 left (...)"）
                tail = rest[gm.end():].strip()
                if tail:
                    token = tail.split()[0]
                    if token in _ROTATIONS:
                        cur.rotation = token
            outs.append(cur)
        else:
            if cur is None:
                continue
            mm = _MODE_RE.match(line)
            if mm:
                name = "%sx%s" % (mm.group(1), mm.group(2))
                if name not in cur.modes:
                    cur.modes.append(name)
    return outs


def _run(argv, timeout=20):
    try:
        p = subprocess.run(
            argv,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            timeout=timeout,
        )
        return p.returncode == 0, (p.stdout or "").strip()
    except FileNotFoundError:
        return False, "%s 未安装" % argv[0]
    except subprocess.TimeoutExpired:
        return False, "%s 执行超时" % argv[0]
    except OSError as e:
        return False, "%s 无法执行：%s" % (argv[0], e)


def run_xrandr(args, timeout=25):
    return _run(["xrandr"] + list(args), timeout=timeout)


def query():
    ok, out = _run(["xrandr", "--query"], timeout=10)
    if not ok:
        raise RuntimeError(out or "xrandr --query 失败")
    return parse_query(out)


def query_raw():
    ok, out = _run(["xrandr", "--query"], timeout=10)
    return out if ok else ""


def have_x11():
    if not os.environ.get("DISPLAY"):
        return False
    if shutil.which("xrandr") is None:
        return False
    try:
        query()
        return True
    except RuntimeError:
        return False


def is_wayland_session():
    return bool(os.environ.get("WAYLAND_DISPLAY"))


def looks_like_xwayland(outs):
    return any(o.name.upper().startswith("XWAYLAND") for o in outs)


def is_virtual_name(name):
    n = (name or "").lower()
    return n.startswith("virtual") or n.startswith("dummy") or n.startswith("vkms")


def list_virtual(outs):
    return [o for o in outs if o.connected and is_virtual_name(o.name)]


# ---- 快照 ----

def make_snapshot(outs, raw=""):
    return {
        "created": datetime.datetime.now().isoformat(timespec="seconds"),
        "outputs": [o.to_dict() for o in outs if o.connected],
        "raw": raw,
    }


def save_snapshot(snap, path=None):
    path = path or SNAPSHOT_PATH
    tmp = str(path) + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(snap, f, ensure_ascii=False, indent=1)
    os.replace(tmp, str(path))
    return path


def load_snapshot(path=None):
    path = path or SNAPSHOT_PATH
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def build_restore_commands(snap):
    """根据快照生成 xrandr 恢复命令（不含 "xrandr" 前缀的 argv 列表）。"""
    outputs = snap.get("outputs", [])
    actives = [dict(o) for o in outputs if o.get("active")]
    offs = [o for o in outputs if not o.get("active")]
    if not actives:
        return [["--auto"]]
    if not any(o.get("primary") for o in actives):
        actives[0]["primary"] = True
    cmds = []
    for o in actives:
        args = [
            "--output", o["name"],
            "--mode", "%dx%d" % (o["width"], o["height"]),
            "--pos", "%dx%d" % (o["x"], o["y"]),
            "--rotate", o.get("rotation") or "normal",
        ]
        if o.get("primary"):
            args.append("--primary")
        cmds.append(args)
    for o in offs:
        cmds.append(["--output", o["name"], "--off"])
    return cmds


def restore(snap):
    errors = []
    for args in build_restore_commands(snap):
        ok, out = run_xrandr(args)
        if not ok:
            errors.append("%s: %s" % (args[1] if len(args) > 1 else "xrandr", out))
    if errors:
        return False, "; ".join(errors)
    return True, "ok"
