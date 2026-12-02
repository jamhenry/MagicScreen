import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from magicscreen import xrandr as xr

QUERY = """Screen 0: minimum 320 x 200, current 5760 x 1080, maximum 16384 x 16384
eDP-1 connected primary 1920x1080+0+0 (normal left inverted right x axis y axis) 344mm x 194mm
   1920x1080     60.00*+  59.97    50.00
   1680x1050     59.95
HDMI-1 connected 1920x1080+3840+0 left (normal left inverted right x axis y axis) 527mm x 296mm
   1920x1080     60.00*+
   1280x720      60.00
DP-1 disconnected (normal left inverted right x axis y axis)
Virtual-1 connected 1920x1080+0+0 (normal left inverted right x axis y axis) 0mm x 0mm
   1920x1080     60.00*+
"""


class ParseTests(unittest.TestCase):
    def setUp(self):
        self.outs = xr.parse_query(QUERY)
        self.by_name = {o.name: o for o in self.outs}

    def test_count(self):
        self.assertEqual(len(self.outs), 4)

    def test_primary_geometry(self):
        o = self.by_name["eDP-1"]
        self.assertTrue(o.connected)
        self.assertTrue(o.primary)
        self.assertTrue(o.active)
        self.assertEqual((o.width, o.height, o.x, o.y), (1920, 1080, 0, 0))
        self.assertEqual(o.rotation, "normal")

    def test_rotation(self):
        o = self.by_name["HDMI-1"]
        self.assertEqual(o.rotation, "left")
        self.assertEqual(o.x, 3840)

    def test_disconnected(self):
        o = self.by_name["DP-1"]
        self.assertFalse(o.connected)
        self.assertFalse(o.active)

    def test_modes_dedup(self):
        self.assertEqual(self.by_name["eDP-1"].modes, ["1920x1080", "1680x1050"])

    def test_virtual(self):
        virt = xr.list_virtual(self.outs)
        self.assertEqual([o.name for o in virt], ["Virtual-1"])
        self.assertTrue(xr.is_virtual_name("DUMMY0"))
        self.assertTrue(xr.is_virtual_name("Virtual-2"))
        self.assertTrue(xr.is_virtual_name("vkms-1"))
        self.assertFalse(xr.is_virtual_name("HDMI-1"))


class SnapshotTests(unittest.TestCase):
    def test_restore_commands_actives_and_off(self):
        snap = {
            "outputs": [
                {
                    "name": "eDP-1", "connected": True, "active": True,
                    "primary": True, "width": 1920, "height": 1080,
                    "x": 0, "y": 0, "rotation": "normal",
                },
                {
                    "name": "HDMI-1", "connected": True, "active": True,
                    "primary": False, "width": 2560, "height": 1440,
                    "x": 1920, "y": 0, "rotation": "normal",
                },
                {
                    "name": "DP-2", "connected": True, "active": False,
                    "primary": False, "width": 0, "height": 0,
                    "x": 0, "y": 0, "rotation": "normal",
                },
            ]
        }
        cmds = xr.build_restore_commands(snap)
        self.assertEqual(len(cmds), 3)
        self.assertIn("--primary", cmds[0])
        self.assertIn("2560x1440", cmds[1])
        self.assertEqual(cmds[2], ["--output", "DP-2", "--off"])

    def test_restore_commands_fallback_primary(self):
        snap = {
            "outputs": [
                {
                    "name": "A", "connected": True, "active": True,
                    "primary": False, "width": 800, "height": 600,
                    "x": 0, "y": 0, "rotation": "normal",
                }
            ]
        }
        cmds = xr.build_restore_commands(snap)
        self.assertIn("--primary", cmds[0])

    def test_restore_commands_all_off(self):
        snap = {
            "outputs": [
                {
                    "name": "A", "connected": True, "active": False,
                    "primary": False, "width": 0, "height": 0,
                    "x": 0, "y": 0, "rotation": "normal",
                }
            ]
        }
        self.assertEqual(xr.build_restore_commands(snap), [["--auto"]])

    def test_make_snapshot_filters_disconnected(self):
        outs = xr.parse_query(QUERY)
        snap = xr.make_snapshot(outs)
        names = [o["name"] for o in snap["outputs"]]
        self.assertNotIn("DP-1", names)
        self.assertIn("Virtual-1", names)


if __name__ == "__main__":
    unittest.main()
