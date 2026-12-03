"""内置遮罩场景预设：与 Windows 版 OverlayPresets 对齐的一份定义。

配置校验 / 遮罩渲染 / 设置界面 / 托盘菜单共用。
底图为随包分发的无文字素材（assets/overlays/*.jpg），文字在运行时绘制。
"""

import os

_ASSET_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets", "overlays")

LAYOUT_STANDARD = "standard"   # 标题 + 分割线 + 副标题 + 动态行
LAYOUT_STANDBY = "standby"     # 小标题 + 大时钟 + 日期 + 副标题

PRESETS = [
    {
        "id": "away",
        "name": "暂时离开",
        "title": "暂时离开，稍后回来",
        "subtitle": "远程会话仍在进行，请勿操作本机",
        "image": "away.jpg",
        "layout": LAYOUT_STANDARD,
        "dot": False,
    },
    {
        "id": "remote",
        "name": "远程协作",
        "title": "远程协作中，请勿触碰或关机",
        "subtitle": "屏幕可能被远程操作，请保持电源与网络连接",
        "image": "remote.jpg",
        "layout": LAYOUT_STANDARD,
        "dot": True,
    },
    {
        "id": "task",
        "name": "本地任务运行",
        "title": "本地任务运行中，请勿关机或断电",
        "subtitle": "长时间任务可能持续数小时",
        "image": "task.jpg",
        "layout": LAYOUT_STANDARD,
        "dot": False,
    },
    {
        "id": "standby",
        "name": "待机中",
        "title": "待机中",
        "subtitle": "如遇紧急情况请联系机主",
        "image": "standby.jpg",
        "layout": LAYOUT_STANDBY,
        "dot": False,
    },
]


def find(preset_id):
    if not preset_id:
        return None
    t = str(preset_id).strip().lower()
    for p in PRESETS:
        if p["id"] == t:
            return p
    return None


def is_valid(preset_id):
    return find(preset_id) is not None


def image_path(preset):
    """预设底图绝对路径；无底图时返回 None。"""
    if not preset or not preset.get("image"):
        return None
    return os.path.join(_ASSET_DIR, preset["image"])
