import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from magicscreen import virtual
from magicscreen import xrandr as xr


def _out(name, connected=True, active=True):
    o = xr.Output(name, connected)
    if active:
        o.active = True
        o.width, o.height = 1920, 1080
    return o


class FindTests(unittest.TestCase):
    def test_auto_pick(self):
        outs = [_out("eDP-1"), _out("Virtual-1")]
        v = virtual.find(outs)
        self.assertIsNotNone(v)
        self.assertEqual(v.name, "Virtual-1")

    def test_preferred_output(self):
        outs = [_out("Virtual-1"), _out("DUMMY0")]
        v = virtual.find(outs, "DUMMY0")
        self.assertEqual(v.name, "DUMMY0")

    def test_none(self):
        outs = [_out("eDP-1"), _out("HDMI-1")]
        self.assertIsNone(virtual.find(outs))

    def test_disconnected_virtual_ignored(self):
        outs = [_out("Virtual-1", connected=False, active=False)]
        self.assertIsNone(virtual.find(outs))


class EnsureModeTests(unittest.TestCase):
    def test_existing_mode_60(self):
        o = _out("Virtual-1")
        o.modes = ["1920x1080", "1280x720"]
        mode, err = virtual.ensure_mode(o, 1920, 1080, 60)
        self.assertEqual(mode, "1920x1080")
        self.assertIsNone(err)

    def test_missing_mode_without_cvt(self):
        o = _out("Virtual-1")
        o.modes = ["1280x720"]
        saved = virtual.shutil.which
        virtual.shutil.which = lambda name: None
        try:
            mode, err = virtual.ensure_mode(o, 1920, 1080, 60)
        finally:
            virtual.shutil.which = saved
        self.assertIsNone(mode)
        self.assertIn("cvt", err)


if __name__ == "__main__":
    unittest.main()
