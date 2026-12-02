"""ddcutil 封装：枚举显示器、DDC 电源开关（VCP 0xD6）。"""

import os
import re
import shutil
import subprocess

_DISPLAY_RE = re.compile(r"^Display\s+(\d+)\s*$")
_BUS_RE = re.compile(r"I2C bus:\s*/dev/i2c-(\d+)")
_CONN_RE = re.compile(r"DRM connector:\s*(\S.*?)\s*$")


class Display:
    def __init__(self, index, bus, connector):
        self.index = index
        self.bus = bus
        self.connector = connector

    def __repr__(self):
        return "Display(%d, bus=%s, %s)" % (self.index, self.bus, self.connector)


def available():
    return shutil.which("ddcutil") is not None


def _run(args, timeout=25):
    env = dict(os.environ)
    env["LC_ALL"] = "C"
    try:
        p = subprocess.run(
            ["ddcutil"] + list(args),
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            timeout=timeout,
            env=env,
        )
        return p.returncode == 0, (p.stdout or "").strip()
    except FileNotFoundError:
        return False, "ddcutil 未安装"
    except subprocess.TimeoutExpired:
        return False, "ddcutil 执行超时"
    except OSError as e:
        return False, "ddcutil 无法执行：%s" % e


def parse_detect(text):
    displays = []
    cur = None
    for line in text.splitlines():
        m = _DISPLAY_RE.match(line.strip())
        if m:
            if cur is not None:
                displays.append(cur)
            cur = Display(int(m.group(1)), None, "")
            continue
        if cur is None:
            continue
        bm = _BUS_RE.search(line)
        if bm and cur.bus is None:
            cur.bus = int(bm.group(1))
            continue
        cm = _CONN_RE.search(line)
        if cm and not cur.connector:
            cur.connector = cm.group(1)
    if cur is not None:
        displays.append(cur)
    return [d for d in displays if d.bus is not None]


def detect():
    ok, out = _run(["detect", "--brief"], timeout=40)
    if not ok and "No displays found" in out:
        return []
    return parse_detect(out)


def set_power(display, value, timeout=25):
    """VCP 0xD6：1=开 4=软关闭 5=硬关闭。"""
    ok, out = _run(
        ["--bus", str(display.bus), "setvcp", "d6", str(value)], timeout=timeout
    )
    if ok:
        return True, "ok"
    low = out.lower()
    if "permission" in low or "i2c" in low and "denied" in low:
        return False, "权限不足（把用户加入 i2c 组后重新登录）"
    return False, out.splitlines()[-1] if out else "未知错误"


def power_off(displays, value=4):
    results = []
    for d in displays:
        ok, msg = set_power(d, value)
        results.append((d, ok, msg))
    return results


def power_on(displays):
    results = []
    for d in displays:
        ok, msg = set_power(d, 1)
        results.append((d, ok, msg))
    return results
