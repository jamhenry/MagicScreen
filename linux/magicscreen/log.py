"""极简日志：追加写入，超过 1MB 轮转为 .old。"""

import datetime
import os
import threading

from .config import LOG_PATH

_lock = threading.Lock()
_MAX_SIZE = 1024 * 1024


def log(msg):
    try:
        LOG_PATH.parent.mkdir(parents=True, exist_ok=True)
        with _lock:
            try:
                if LOG_PATH.stat().st_size > _MAX_SIZE:
                    os.replace(str(LOG_PATH), str(LOG_PATH) + ".old")
            except OSError:
                pass
            ts = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
            with open(LOG_PATH, "a", encoding="utf-8") as f:
                f.write("[%s] %s\n" % (ts, msg))
    except OSError:
        pass
