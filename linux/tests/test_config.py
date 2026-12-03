import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from magicscreen import config as cfgmod


class UnlockKeyTests(unittest.TestCase):
    def test_letters_normalized_upper(self):
        self.assertEqual(cfgmod.normalize_unlock_key("z"), "Z")
        self.assertEqual(cfgmod.normalize_unlock_key("Q"), "Q")

    def test_digits(self):
        self.assertEqual(cfgmod.normalize_unlock_key("5"), "5")

    def test_function_keys(self):
        self.assertEqual(cfgmod.normalize_unlock_key("f8"), "F8")
        self.assertEqual(cfgmod.normalize_unlock_key("F24"), "F24")
        self.assertIsNone(cfgmod.normalize_unlock_key("F25"))
        self.assertIsNone(cfgmod.normalize_unlock_key("F0"))

    def test_space(self):
        self.assertEqual(cfgmod.normalize_unlock_key("space"), "space")
        self.assertEqual(cfgmod.normalize_unlock_key("SPACE"), "space")

    def test_reject(self):
        self.assertIsNone(cfgmod.normalize_unlock_key("Escape"))
        self.assertIsNone(cfgmod.normalize_unlock_key("Return"))
        self.assertIsNone(cfgmod.normalize_unlock_key(""))
        self.assertIsNone(cfgmod.normalize_unlock_key("zz"))
        self.assertIsNone(cfgmod.normalize_unlock_key("\u4e2d"))


class HotkeyTests(unittest.TestCase):
    def test_parse_basic(self):
        mods, key = cfgmod.parse_hotkey("Ctrl+Alt+Shift+F12")
        self.assertEqual(mods, {"Ctrl", "Alt", "Shift"})
        self.assertEqual(key, "F12")

    def test_canonical_order(self):
        mods, key = cfgmod.parse_hotkey("shift+ctrl+alt+f12")
        self.assertEqual(cfgmod.hotkey_name(mods, key), "Ctrl+Alt+Shift+F12")

    def test_win_alias(self):
        mods, key = cfgmod.parse_hotkey("Super+Alt+Q")
        self.assertIn("Win", mods)
        self.assertEqual(key, "Q")

    def test_reject_no_modifier(self):
        self.assertIsNone(cfgmod.parse_hotkey("F12"))
        self.assertIsNone(cfgmod.parse_hotkey(""))

    def test_reject_two_keys(self):
        self.assertIsNone(cfgmod.parse_hotkey("Ctrl+Z+Q"))


class ConfigFileTests(unittest.TestCase):
    def test_defaults(self):
        c = cfgmod.Config()
        self.assertEqual(c.topology_mode, 1)
        self.assertEqual(c.overlay_mode, 0)
        self.assertEqual(c.overlay_color, "#000000")
        self.assertEqual(c.unlock_key, "Z")
        self.assertEqual(c.required_presses, 5)
        self.assertEqual(c.hotkey, "Ctrl+Alt+Shift+F12")
        self.assertEqual((c.virtual_width, c.virtual_height), (1920, 1080))

    def test_load_windows_style(self):
        text = "\n".join(
            [
                "# comment",
                "TopologyMode=0",
                "DdcOffPhysical=1",
                "DdcOffValue=5",
                "UnlockKey=f9",
                "RequiredPresses=3",
                "MaxGapMs=1500",
                "Hotkey=ctrl+alt+q",
                "UnknownKey=whatever",
            ]
        )
        with tempfile.NamedTemporaryFile(
            "w", suffix=".ini", delete=False, encoding="utf-8"
        ) as f:
            f.write(text)
            path = f.name
        try:
            c = cfgmod.Config().load(path)
            self.assertEqual(c.unlock_key, "F9")
            self.assertEqual(c.required_presses, 3)
            self.assertEqual(c.max_gap_ms, 1500)
            self.assertEqual(c.hotkey, "Ctrl+Alt+Q")
            self.assertEqual(c.topology_mode, 0)
            # 旧版 DDC 键已被忽略
            self.assertEqual(c.overlay_mode, 0)
        finally:
            os.unlink(path)

    def test_invalid_values_clamped(self):
        c = cfgmod.Config()
        c.unlock_key = "D5"
        c.required_presses = 99
        c.max_gap_ms = 50
        c.hotkey = "broken"
        c.virtual_width = 1
        c.virtual_refresh = 999
        c.topology_mode = 5
        c.overlay_color = "not-a-color"
        c.clamp()
        self.assertEqual(c.unlock_key, "Z")
        self.assertEqual(c.required_presses, 5)
        self.assertEqual(c.max_gap_ms, 2000)
        self.assertEqual(c.hotkey, cfgmod.DEFAULT_HOTKEY)
        self.assertEqual(c.virtual_width, 1920)
        self.assertEqual(c.virtual_refresh, 60)
        self.assertEqual(c.topology_mode, 1)
        self.assertEqual(c.overlay_color, "#000000")

    def test_save_load_roundtrip(self):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "magicscreen.ini")
            c = cfgmod.Config()
            c.topology_mode = 0
            c.overlay_mode = 1
            c.overlay_color = "#34d399"
            c.virtual_width, c.virtual_height = 2560, 1440
            c.unlock_key = "F8"
            c.required_presses = 4
            c.max_gap_ms = 3000
            c.save(path)
            c2 = cfgmod.Config().load(path)
            self.assertEqual(c2.topology_mode, 0)
            self.assertEqual(c2.overlay_mode, 1)
            self.assertEqual(c2.overlay_color, "#34D399")
            self.assertEqual((c2.virtual_width, c2.virtual_height), (2560, 1440))
            self.assertEqual(c2.unlock_key, "F8")
            self.assertEqual(c2.required_presses, 4)
            self.assertEqual(c2.max_gap_ms, 3000)


class OverlayHelpersTests(unittest.TestCase):
    def test_normalize_image_name(self):
        self.assertEqual(cfgmod.normalize_image_name("overlay.png"), "overlay.png")
        self.assertEqual(cfgmod.normalize_image_name("..\\evil\\x.png"), "x.png")
        self.assertEqual(cfgmod.normalize_image_name("a/b/c.jpg"), "c.jpg")
        self.assertEqual(cfgmod.normalize_image_name(""), "")
        self.assertEqual(cfgmod.normalize_image_name(None), "")


class OverlayConfigTests(unittest.TestCase):
    def test_defaults(self):
        c = cfgmod.Config()
        self.assertEqual(c.topology_mode, 1)
        self.assertEqual(c.overlay_mode, 0)
        self.assertEqual(c.overlay_color, "#000000")
        self.assertEqual(c.overlay_image, "")

    def test_load_keys(self):
        text = "\n".join(
            [
                "TopologyMode=0",
                "OverlayEnabled=0",
                "OverlayMode=1",
                "OverlayColor=#34d399",
                "OverlayImage=overlay.png",
            ]
        )
        with tempfile.NamedTemporaryFile(
            "w", suffix=".ini", delete=False, encoding="utf-8"
        ) as f:
            f.write(text)
            path = f.name
        try:
            c = cfgmod.Config().load(path)
            self.assertEqual(c.topology_mode, 0)
            self.assertEqual(c.overlay_mode, 1)
            self.assertEqual(c.overlay_color, "#34D399")
            self.assertEqual(c.overlay_image, "overlay.png")
        finally:
            os.unlink(path)

    def test_normalize_color(self):
        self.assertEqual(cfgmod.normalize_color("#0f0"), "#00FF00")
        self.assertEqual(cfgmod.normalize_color("ABCDEF"), "#ABCDEF")
        self.assertEqual(cfgmod.normalize_color(" #010203 "), "#010203")
        self.assertEqual(cfgmod.normalize_color("red!"), "#000000")
        self.assertEqual(cfgmod.normalize_color(""), "#000000")
        self.assertEqual(cfgmod.normalize_color(None), "#000000")

    def test_clamp(self):
        c = cfgmod.Config()
        c.topology_mode = 5
        c.overlay_mode = 5
        c.overlay_color = "#0F0"
        c.overlay_image = "..\\evil\\x.png"
        c.clamp()
        self.assertEqual(c.topology_mode, 1)
        self.assertEqual(c.overlay_mode, 0)
        self.assertEqual(c.overlay_color, "#00FF00")
        self.assertEqual(c.overlay_image, "x.png")

    def test_roundtrip(self):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "magicscreen.ini")
            c = cfgmod.Config()
            c.topology_mode = 1
            c.overlay_mode = 1
            c.overlay_color = "#123456"
            c.overlay_image = "overlay.ext"
            c.save(path)
            text = open(path, encoding="utf-8").read()
            self.assertIn("TopologyMode=1", text)
            self.assertIn("OverlayColor=#123456", text)
            self.assertNotIn("DdcOff", text)
            c2 = cfgmod.Config().load(path)
            self.assertEqual(c2.topology_mode, 1)
            self.assertEqual(c2.overlay_mode, 1)
            self.assertEqual(c2.overlay_color, "#123456")
            self.assertEqual(c2.overlay_image, "overlay.ext")


class OverlayPresetTests(unittest.TestCase):
    def test_defaults(self):
        c = cfgmod.Config()
        self.assertEqual(c.overlay_preset, "away")
        self.assertEqual(c.away_minutes, 30)

    def test_load_keys(self):
        text = "\n".join(
            [
                "OverlayMode=2",
                "OverlayPreset=task",
                "AwayMinutes=45",
            ]
        )
        with tempfile.NamedTemporaryFile(
            "w", suffix=".ini", delete=False, encoding="utf-8"
        ) as f:
            f.write(text)
            path = f.name
        try:
            c = cfgmod.Config().load(path)
            self.assertEqual(c.overlay_mode, 2)
            self.assertEqual(c.overlay_preset, "task")
            self.assertEqual(c.away_minutes, 45)
        finally:
            os.unlink(path)

    def test_clamp(self):
        c = cfgmod.Config()
        c.overlay_mode = 9
        c.overlay_preset = "bogus"
        c.away_minutes = 1
        c.clamp()
        self.assertEqual(c.overlay_mode, 0)
        self.assertEqual(c.overlay_preset, "away")
        self.assertEqual(c.away_minutes, 5)
        c.away_minutes = 9999
        c.clamp()
        self.assertEqual(c.away_minutes, 720)

    def test_legacy_idle_migrates_to_standby(self):
        with tempfile.NamedTemporaryFile(
            "w", suffix=".ini", delete=False, encoding="utf-8"
        ) as f:
            f.write("OverlayMode=2\nOverlayPreset=idle\n")
            path = f.name
        try:
            c = cfgmod.Config().load(path)
            self.assertEqual(c.overlay_mode, 2)
            self.assertEqual(c.overlay_preset, "standby")
        finally:
            os.unlink(path)

    def test_roundtrip(self):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "magicscreen.ini")
            c = cfgmod.Config()
            c.overlay_mode = 2
            c.overlay_preset = "standby"
            c.away_minutes = 60
            c.save(path)
            text = open(path, encoding="utf-8").read()
            self.assertIn("OverlayPreset=standby", text)
            self.assertIn("AwayMinutes=60", text)
            c2 = cfgmod.Config().load(path)
            self.assertEqual(c2.overlay_mode, 2)
            self.assertEqual(c2.overlay_preset, "standby")
            self.assertEqual(c2.away_minutes, 60)


class ThemeModeTests(unittest.TestCase):
    def test_default_night(self):
        self.assertEqual(cfgmod.Config().theme_mode, 1)

    def test_load_and_clamp(self):
        with tempfile.NamedTemporaryFile(
            "w", suffix=".ini", delete=False, encoding="utf-8"
        ) as f:
            f.write("ThemeMode=0\n")
            path = f.name
        try:
            self.assertEqual(cfgmod.Config().load(path).theme_mode, 0)
        finally:
            os.unlink(path)
        c = cfgmod.Config()
        c.theme_mode = 9
        c.clamp()
        self.assertEqual(c.theme_mode, 1)

    def test_save_persists(self):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "magicscreen.ini")
            c = cfgmod.Config()
            c.theme_mode = 2
            c.save(path)
            text = open(path, encoding="utf-8").read()
            self.assertIn("ThemeMode=2", text)
            self.assertEqual(cfgmod.Config().load(path).theme_mode, 2)


if __name__ == "__main__":
    unittest.main()
