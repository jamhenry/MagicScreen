import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from magicscreen import ddc as ddcmod

DETECT = """Display 1
   I2C bus:  /dev/i2c-7
   DRM connector:           card0-DP-1
   Monitor:                 DEL:1234
Display 2
   I2C bus:  /dev/i2c-6
   DRM connector:           card0-HDMI-A-1
   Monitor:                 SAM:5678
"""


class ParseTests(unittest.TestCase):
    def test_two_displays(self):
        ds = ddcmod.parse_detect(DETECT)
        self.assertEqual(len(ds), 2)
        self.assertEqual(ds[0].bus, 7)
        self.assertEqual(ds[0].connector, "card0-DP-1")
        self.assertEqual(ds[1].bus, 6)
        self.assertEqual(ds[1].connector, "card0-HDMI-A-1")

    def test_no_displays(self):
        self.assertEqual(ddcmod.parse_detect("No displays found!"), [])

    def test_entry_without_bus_filtered(self):
        text = "Display 1\n   DRM connector: card0-DP-1\n"
        self.assertEqual(ddcmod.parse_detect(text), [])


if __name__ == "__main__":
    unittest.main()
