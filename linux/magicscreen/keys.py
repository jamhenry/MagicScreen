"""X11 全局按键：解锁键连按计数（XGrabKey 拦截）+ 备用热键。

- 仅在防护期间注册 grab，结束后释放，不影响平时输入。
- 连按判定与 Windows 版一致：相邻两次间隔不超过 MaxGapMs。
- 解锁键同时拦截 Shift+键（与 Windows 版低层钩子的 vkCode 匹配一致）。
"""

import ctypes
import ctypes.util
import time

from .config import hotkey_name, normalize_unlock_key, parse_hotkey
from .log import log

try:
    from Xlib import X, XK, display as _xdpy

    _HAVE_XLIB = True
except Exception:  # pragma: no cover - 依赖 python3-xlib
    X = None
    XK = None
    _xdpy = None
    _HAVE_XLIB = False

_MOD_MASKS = {"Ctrl": 1 << 2, "Alt": 1 << 3, "Shift": 1, "Win": 1 << 6}
_LOCK_VARIANTS = (0, 2, 16, 2 | 16)  # 无 / CapsLock / NumLock / 两者


def _keysym_for(name):
    return XK.string_to_keysym(name)


def _enable_detectable_autorepeat(dpy):
    """开启 XKB 可检测自动重复：长按只产生一次 KeyPress。"""
    try:
        lib = ctypes.CDLL(ctypes.util.find_library("X11") or "libX11.so.6")
        ptr = dpy.display
        if isinstance(ptr, ctypes.c_void_p):
            val = ctypes.c_void_p(ptr.value)
        else:
            val = ctypes.c_void_p(int(ptr))
        supported = ctypes.c_int(0)
        lib.XkbSetDetectableAutoRepeat(val, 1, ctypes.byref(supported))
        return bool(supported.value)
    except Exception:
        return False


class KeyGrabber:
    def __init__(self):
        self.available = _HAVE_XLIB
        self.active = False
        self.unlock_name = "Z"
        self.required = 5
        self.max_gap = 2.0
        self.on_unlock = None       # callable()
        self.on_progress = None     # callable(count, required, key_name)
        self.on_hotkey = None       # callable()
        self._dpy = None
        self._root = None
        self._pump_id = None
        self._unlock_codes = []
        self._unlock_masks = []
        self._hotkey_codes = []
        self._hotkey_masks = []
        self._hotkey_state = 0
        self._count = 0
        self._last = 0.0
        self._last_press = 0.0
        self._detectable = False

    # ---- 生命周期 ----
    def activate(self, unlock_key, hotkey, required_presses, max_gap_ms):
        """注册按键抓取；返回 (unlock_ok, hotkey_ok, err)。"""
        if not _HAVE_XLIB:
            return False, False, "缺少 python3-xlib"
        self.deactivate()
        try:
            if self._dpy is None:
                self._dpy = _xdpy.Display()
                self._root = self._dpy.screen().root
                self._detectable = _enable_detectable_autorepeat(self._dpy)
        except Exception as e:
            return False, False, "无法连接 X11：%s" % e

        uk = normalize_unlock_key(unlock_key)
        hk = parse_hotkey(hotkey)
        if not uk:
            return False, False, "解锁键无效"
        if not hk:
            return False, False, "备用热键无效"

        self.unlock_name = uk
        self.required = max(2, int(required_presses))
        self.max_gap = max(0.3, int(max_gap_ms) / 1000.0)
        self._count = 0
        self._last = 0.0

        unlock_ok, unlock_err = self._grab_unlock(uk)
        hotkey_ok, hotkey_err = self._grab_hotkey(hk)
        errs = [e for e in (unlock_err, hotkey_err) if e]

        if unlock_ok or hotkey_ok:
            self.active = True
            self._start_pump()
        log(
            "按键抓取：解锁键=%s(%s) 热键=%s(%s)"
            % (uk, "ok" if unlock_ok else "fail",
               hotkey_name(*hk), "ok" if hotkey_ok else "fail")
        )
        return unlock_ok, hotkey_ok, "；".join(errs)

    def deactivate(self):
        try:
            if self._pump_id is not None:
                from gi.repository import GLib

                GLib.source_remove(self._pump_id)
        except Exception:
            pass
        self._pump_id = None
        if self._dpy is not None and self._root is not None:
            for code in self._unlock_codes:
                for mask in self._unlock_masks:
                    try:
                        self._root.ungrab_key(code, mask)
                    except Exception:
                        pass
            for code in self._hotkey_codes:
                for mask in self._hotkey_masks:
                    try:
                        self._root.ungrab_key(code, mask)
                    except Exception:
                        pass
            try:
                self._dpy.sync()
            except Exception:
                pass
        self._unlock_codes = []
        self._unlock_masks = []
        self._hotkey_codes = []
        self._hotkey_masks = []
        self.active = False
        self._count = 0

    # ---- 抓取 ----
    def _grab_unlock(self, name):
        try:
            keysym = _keysym_for(name)
            if not keysym:
                return False, "无法识别按键 %s" % name
            code = self._dpy.keysym_to_keycode(keysym)
            if not code:
                return False, "按键 %s 没有对应键码" % name
            masks = []
            for base in (0, 1):  # 0 和 Shift（ShiftMask=1）
                for lock in _LOCK_VARIANTS:
                    masks.append(base | lock)
            try:
                for mask in masks:
                    self._root.grab_key(
                        code, mask, True, X.GrabModeAsync, X.GrabModeAsync
                    )
                self._dpy.sync()
            except Exception as e:
                for mask in masks:
                    try:
                        self._root.ungrab_key(code, mask)
                    except Exception:
                        pass
                return False, "解锁键 %s 注册被占用：%s" % (name, e)
            self._unlock_codes = [code]
            self._unlock_masks = masks
            return True, None
        except Exception as e:
            return False, "解锁键注册失败：%s" % e

    def _grab_hotkey(self, hk):
        mods, key = hk
        try:
            base = 0
            for m in mods:
                base |= _MOD_MASKS[m]
            keysym = _keysym_for(key)
            if not keysym:
                return False, "无法识别热键 %s" % key
            code = self._dpy.keysym_to_keycode(keysym)
            if not code:
                return False, "热键 %s 没有对应键码" % key
            masks = [base | lock for lock in _LOCK_VARIANTS]
            try:
                for mask in masks:
                    self._root.grab_key(
                        code, mask, True, X.GrabModeAsync, X.GrabModeAsync
                    )
                self._dpy.sync()
            except Exception as e:
                for mask in masks:
                    try:
                        self._root.ungrab_key(code, mask)
                    except Exception:
                        pass
                return False, "热键 %s 注册被占用：%s" % (hotkey_name(*hk), e)
            self._hotkey_codes = [code]
            self._hotkey_masks = masks
            self._hotkey_state = base
            return True, None
        except Exception as e:
            return False, "热键注册失败：%s" % e

    # ---- 事件泵 ----
    def _start_pump(self):
        try:
            from gi.repository import GLib

            self._pump_id = GLib.timeout_add(25, self._pump)
        except Exception:
            self._pump_id = None

    def _pump(self):
        if self._dpy is None:
            return False
        try:
            while self._dpy.pending_events():
                ev = self._dpy.next_event()
                if ev.type == X.KeyPress:
                    try:
                        self._on_press(ev)
                    except Exception as e:
                        log("按键处理异常：%s" % e)
        except Exception:
            pass
        return True

    def _on_press(self, ev):
        now = time.monotonic()
        if now - self._last_press < 0.02:
            return
        self._last_press = now
        code = ev.detail
        state = ev.state & ~(2 | 16)  # 去掉 CapsLock / NumLock

        if code in self._hotkey_codes and state == self._hotkey_state:
            self._count = 0
            log("备用热键触发解除")
            if self.on_hotkey:
                self.on_hotkey()
            return

        if code in self._unlock_codes and state in (0, 1):
            if now - self._last > self.max_gap:
                self._count = 0
            self._count += 1
            self._last = now
            if self.on_progress:
                try:
                    self.on_progress(self._count, self.required, self.unlock_name)
                except Exception:
                    pass
            if self._count >= self.required:
                self._count = 0
                log("解锁键连按完成，解除防护")
                if self.on_unlock:
                    self.on_unlock()
