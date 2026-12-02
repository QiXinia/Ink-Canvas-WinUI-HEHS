"""Align the bundled Regular font's cmap with the Filled icon IDs used by WinUI.

Run after replacing either upstream TTF. Requires fonttools for asset preparation
only. Glyph outlines and names stay upstream Fluent System Icons (MIT).
"""
import argparse
import json
import re
from pathlib import Path

from fontTools.ttLib import TTFont

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src/InkCanvas.App/Assets"
HARMONY_FONTS = ROOT / "harmony/entry/src/main/resources/rawfile/fonts"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    with TTFont(ASSETS / "FluentSystemIcons.ttf") as filled, TTFont(ASSETS / "FluentSystemIcons-Regular.ttf") as regular:
        names = set(regular.getGlyphOrder())
        mapping = {
            code: name.removesuffix("_filled") + "_regular"
            for code, name in filled.getBestCmap().items()
            if name.endswith("_filled") and name.removesuffix("_filled") + "_regular" in names
        }
        catalog = json.loads((ROOT / "parity/icon-map.json").read_text(encoding="utf-8"))
        required = {int(icon["fluentCodepoint"][2:], 16) for icon in catalog["segoe"] if "fluentCodepoint" in icon}
        required.add(0xF3E0)
        glyphs = (ROOT / "src/InkCanvas.Controls/Controls/Glyphs.cs").read_text(encoding="utf-8-sig")
        required.update(int(code, 16) for code in re.findall(r'public const string \w+ = "\\u([0-9A-Fa-f]{4})";', glyphs))
        missing = required - mapping.keys()
        if missing:
            raise ValueError(f"Regular variants missing for application icons: {sorted(missing)}")
        if args.check:
            actual = regular.getBestCmap()
            if any(actual.get(code) != name for code, name in mapping.items()):
                raise ValueError("Regular cmap differs from the WinUI icon IDs. Run this script without --check.")
        else:
            for table in regular["cmap"].tables:
                if table.isUnicode():
                    table.cmap = {code: name for code, name in mapping.items() if table.format not in (4, 6) or code <= 0xFFFF}
            regular.save(ASSETS / "FluentSystemIcons-Regular.ttf")
        print(f"Verified {len(mapping)} matching Filled/Regular icon IDs, including {len(required)} application icons.")

    for filename in ("FluentSystemIcons.ttf", "FluentSystemIcons-Regular.ttf"):
        windows_font = (ASSETS / filename).read_bytes()
        harmony_font = HARMONY_FONTS / filename
        if args.check:
            if harmony_font.read_bytes() != windows_font:
                raise ValueError(f"HarmonyOS {filename} differs from the Windows asset. Run this script without --check.")
        else:
            harmony_font.write_bytes(windows_font)

    windows_glyphs = {name: int(code, 16) for name, code in
                      re.findall(r'public const string (\w+) = "\\u([0-9A-Fa-f]{4})";', glyphs)}
    board = (ROOT / "src/InkCanvas.App/Views/BoardWindow.cs").read_text(encoding="utf-8-sig")
    for name, constant in (("PageLeft", "GlyphPrev"), ("PageRight", "GlyphNext")):
        board_icon = re.search(rf'const string {constant} = "(.)";', board)
        if board_icon is None:
            raise ValueError(f"Windows board icon {constant} is missing")
        windows_glyphs[name] = ord(board_icon[1])
    harmony_glyphs = (ROOT / "harmony/controls/src/main/ets/WindowsGlyphs.ts").read_text(encoding="utf-8")
    for name, code in re.findall(r'^\s*(\w+) = 0x([0-9A-Fa-f]+)', harmony_glyphs, re.M):
        if windows_glyphs.get(name) != int(code, 16):
            raise ValueError(f"HarmonyOS glyph {name} does not match Windows")


if __name__ == "__main__":
    main()
