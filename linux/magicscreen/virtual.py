"""虚拟输出（VKMS / dummy）辅助：探测、创建显示模式、启用。

独占虚拟屏是实验性功能：依赖内核 vkms 或 Xorg dummy 驱动，
并非所有发行版/显卡组合都能用。扩展 + DDC 模式不依赖本模块。
"""

import re
import shutil

from . import xrandr as xr


def find(outs, preferred=""):
    if preferred:
        for o in outs:
            if o.name == preferred and o.connected:
                return o
    virt = xr.list_virtual(outs)
    return virt[0] if virt else None


def _cvt_modeline_tokens(w, h, hz):
    """调用 cvt -r 生成模型行，返回 (模式名, xrandr 参数列表) 或 (None, 错误)。"""
    if shutil.which("cvt") is None:
        return None, "系统缺少 cvt 工具（软件包 x11-xserver-utils）"
    ok, out = xr._run(["cvt", "-r", str(w), str(h), str(hz)], timeout=10)
    if not ok:
        return None, "cvt 执行失败：%s" % out
    m = re.search(r'Modeline\s+"([^"]+)"\s+(.+)$', out, re.MULTILINE)
    if not m:
        return None, "无法解析 cvt 输出"
    mode_name = m.group(1)
    tokens = m.group(2).split()
    if len(tokens) < 9:
        return None, "cvt 模式行不完整"
    return mode_name, tokens


def ensure_mode(output, w, h, hz):
    """确保输出存在 WxH（可选刷新率）模式；返回 (模式名, 错误)。"""
    base = "%dx%d" % (w, h)
    if (not hz or hz == 60) and base in output.modes:
        return base, None
    if hz and hz != 60:
        preferred_name = "%s_%d" % (base, hz)
        if preferred_name in output.modes:
            return preferred_name, None
    mode_name, tokens = _cvt_modeline_tokens(w, h, hz or 60)
    if mode_name is None:
        return None, tokens
    # 同名模式已存在时 --newmode 会报错，忽略并继续尝试 --addmode
    xr.run_xrandr(["--newmode", mode_name] + tokens)
    ok, msg = xr.run_xrandr(["--addmode", output.name, mode_name])
    if not ok and "already" not in msg.lower():
        return None, "添加显示模式失败：%s" % msg
    return mode_name, None


def enable(outs, output_name, w, h, hz, primary=True):
    """启用虚拟输出并定位到 (0,0)；返回 (模式名, 错误)。"""
    out = None
    for o in outs:
        if o.name == output_name:
            out = o
            break
    if out is None:
        return None, "输出 %s 不存在" % output_name
    mode, err = ensure_mode(out, w, h, hz)
    if err:
        return None, err
    args = [
        "--output", output_name,
        "--mode", mode,
        "--pos", "0x0",
        "--rotate", "normal",
    ]
    if primary:
        args.append("--primary")
    ok, msg = xr.run_xrandr(args)
    if not ok:
        return None, "启用虚拟屏失败：%s" % msg
    return mode, None
