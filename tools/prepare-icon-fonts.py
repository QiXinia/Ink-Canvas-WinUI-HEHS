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


CATALOG = ROOT / "parity/icon-map.json"
ICON_GLYPH = ROOT / "harmony/controls/src/main/ets/IconGlyph.ets"
EXTRACTED_GLYPHS = ROOT / "parity/glyphs.json"


def check_mobile_glyphs(catalog, windows, filled, regular):
    """Check the IDs actually used by the two apps, including desktop aliases."""
    # Android reads both the original Segoe lookup and the Windows command names.
    # A valid cmap entry alone is insufficient (square_multiple is not select_object).
    extracted = json.loads(EXTRACTED_GLYPHS.read_text(encoding="utf-8"))["glyphs"]
    commands = {icon["name"]: icon for icon in extracted}
    by_id = {icon["segoeCodepoint"]: icon for icon in catalog["segoe"]}
    if len(commands) != len(extracted) or len(by_id) != len(catalog["segoe"]):
        raise ValueError("Duplicate mobile icon IDs")
    for name, code in windows.items():
        icon = commands.get(name)
        expected = f"U+{code:04X}"
        if not icon or icon["codepoint"] != expected or icon["char"] != chr(code):
            raise ValueError(f"Android {name} differs from Glyphs.cs. Run node tools/extract-glyphs.mjs.")
        source = by_id.get(icon.get("segoeCodepoint"))
        if source and source.get("fluentCodepoint") != expected:
            raise ValueError(f"{name} uses {expected} but {source['name']} maps to {source.get('fluentCodepoint')}")
        # Fluent-only commands don't have legacy Segoe aliases.
        outline = icon.get("fluentName")
        if name.startswith("Position") or name in {"Backspace", "MultiselectLtr"}:
            outline = re.sub(r"(?<!^)(?=[A-Z])", "_", name).lower()
        if outline and filled.get(code) != f"ic_fluent_{outline}_24_filled":
            raise ValueError(f"Incorrect Fluent icon name for {name}. Run node tools/extract-glyphs.mjs.")

    # Some ArkUI commands use a named catalog icon that Glyphs.cs doesn't expose.
    # Board-specific and Windows constants take precedence over legacy catalog names.
    mapped = {icon["name"]: int(icon["fluentCodepoint"][2:], 16)
              for icon in catalog["segoe"] if "fluentCodepoint" in icon}
    mapped.update(windows)
    board = (ROOT / "src/InkCanvas.App/Views/BoardWindow.cs").read_text(encoding="utf-8-sig")
    for name, constant in (("PageLeft", "GlyphPrev"), ("PageRight", "GlyphNext")):
        board_icon = re.search(rf'const string {constant} = (?:Glyphs\.(\w+)|"(.)");', board)
        if board_icon is None:
            raise ValueError(f"Windows board icon {constant} is missing")
        mapped[name] = windows[board_icon[1]] if board_icon[1] else ord(board_icon[2])
    aliases = {"Back": "arrow_left", "Formula": "math_formula"}
    harmony = (ROOT / "harmony/controls/src/main/ets/WindowsGlyphs.ts").read_text(encoding="utf-8")
    entries = re.findall(r'^\s*(\w+) = 0x([0-9A-Fa-f]+)', harmony, re.M)
    if not entries or len(set(name for name, _ in entries)) != len(entries):
        raise ValueError("Missing or duplicate ArkUI glyph names")
    for name, value in entries:
        code = int(value, 16)
        if name in mapped:
            if code != mapped[name]:
                raise ValueError(f"HarmonyOS glyph {name} must use U+{mapped[name]:04X}")
        else:
            slug = aliases.get(name, re.sub(r"(?<!^)(?=[A-Z])", "_", name).lower())
            if filled.get(code) != f"ic_fluent_{slug}_24_filled":
                raise ValueError(f"HarmonyOS glyph {name} is not the expected Fluent {slug} outline")
        if code not in regular or regular[code] != filled[code].removesuffix("_filled") + "_regular":
            raise ValueError(f"Missing Regular variant of {name}")
    print(f"Verified {len(windows)} desktop command IDs and {len(entries)} ArkUI icon IDs.")


def sync_catalog(catalog, filled, mapping, check):
    """The bundled faces share IDs. Never copy the upstream Regular charmap into a mobile host."""
    entries = catalog["segoe"] + catalog["symbols"]
    for entry in entries:
        if "fluentName" not in entry:
            if "fluentCodepoint" in entry or "fluentRegularCodepoint" in entry:
                raise ValueError(f"Missing Fluent glyph name for {entry['symbol']}")
            continue
        name = entry["fluentName"]
        code = int(entry["fluentCodepoint"][2:], 16)
        expected = f"ic_fluent_{name}_24"
        if filled.get(code) != expected + "_filled" or mapping.get(code) != expected + "_regular":
            raise ValueError(f"Icon {name} at U+{code:04X} maps to {filled.get(code)} / {mapping.get(code)}")
        if check and entry.get("fluentRegularCodepoint") != entry["fluentCodepoint"]:
            raise ValueError(f"Stale Regular code for {name}. Run prepare-icon-fonts.py --sync-map.")
        entry["fluentRegularCodepoint"] = entry["fluentCodepoint"]

    if not check:
        CATALOG.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # Preserve hand-written ArkUI fallback and drawing code outside these two tables.
    text = ICON_GLYPH.read_text(encoding="utf-8")
    for table, key in (("GLYPH_SYMBOLS", "segoe"), ("SYMBOL_FLUENT", "symbols")):
        rows = []
        for entry in catalog[key]:
            if "fluentCodepoint" not in entry or entry["symbol"].startswith("custom:"):
                continue
            if not re.fullmatch(r"\w+", entry["symbol"]):
                raise ValueError(f"Invalid symbol name {entry['symbol']}")
            cp = "0x" + entry["fluentCodepoint"][2:]
            row = "  { "
            if key == "segoe":
                row += f"codepoint: '{entry['segoeCodepoint']}', "
            row += f"symbol: '{entry['symbol']}', fluentCp: {cp} }},"
            if key == "segoe":
                row += "  // " + entry["name"] + ("（近似）" if entry.get("approx") else "")
            rows.append(row)
        start = text.index("\n", text.index(f"export const {table}:")) + 1
        end = text.index("];", start)
        generated = "\n".join(rows) + "\n"
        if check and text[start:end] != generated:
            raise ValueError(f"Stale {table}. Run prepare-icon-fonts.py --sync-map.")
        text = text[:start] + generated + text[end:]
    if not check:
        ICON_GLYPH.write_text(text, encoding="utf-8")
    print(f"Matched {len(entries)} cross-platform entries by glyph name, including aliases.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true")
    mode.add_argument("--sync-map", action="store_true", help="update JSON and ArkUI tables only, keeping both fonts")
    args = parser.parse_args()
    with TTFont(ASSETS / "FluentSystemIcons.ttf") as filled, TTFont(ASSETS / "FluentSystemIcons-Regular.ttf") as regular:
        names = set(regular.getGlyphOrder())
        mapping = {
            code: name.removesuffix("_filled") + "_regular"
            for code, name in filled.getBestCmap().items()
            if name.endswith("_filled") and name.removesuffix("_filled") + "_regular" in names
        }
        catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
        required = {int(icon["fluentCodepoint"][2:], 16) for icon in catalog["segoe"] if "fluentCodepoint" in icon}
        required.add(0xF3E0)
        glyphs = (ROOT / "src/InkCanvas.Controls/Controls/Glyphs.cs").read_text(encoding="utf-8-sig")
        required.update(int(code, 16) for code in re.findall(r'public const string \w+ = "\\u([0-9A-Fa-f]{4})";', glyphs))
        missing = required - mapping.keys()
        if missing:
            raise ValueError(f"Regular variants missing for application icons: {sorted(missing)}")
        if args.check or args.sync_map:
            actual = regular.getBestCmap()
            if any(actual.get(code) != name for code, name in mapping.items()):
                raise ValueError("Regular cmap differs from the WinUI icon IDs. Run this script without --check.")
        else:
            for table in regular["cmap"].tables:
                if table.isUnicode():
                    table.cmap = {code: name for code, name in mapping.items() if table.format not in (4, 6) or code <= 0xFFFF}
            regular.save(ASSETS / "FluentSystemIcons-Regular.ttf")
        filled_cmap = filled.getBestCmap()
        sync_catalog(catalog, filled_cmap, mapping, args.check)
        print(f"Verified {len(mapping)} matching Filled/Regular icon IDs, including {len(required)} application icons.")

    for filename in ("FluentSystemIcons.ttf", "FluentSystemIcons-Regular.ttf"):
        windows_font = (ASSETS / filename).read_bytes()
        harmony_font = HARMONY_FONTS / filename
        if args.check or args.sync_map:
            if harmony_font.read_bytes() != windows_font:
                raise ValueError(f"HarmonyOS {filename} differs from the Windows asset. Run this script without --check.")
        else:
            harmony_font.write_bytes(windows_font)

    windows_glyphs = {name: int(code, 16) for name, code in
                      re.findall(r'public const string (\w+) = "\\u([0-9A-Fa-f]{4})";', glyphs)}
    if args.check:
        check_mobile_glyphs(catalog, windows_glyphs, filled_cmap, mapping)


if __name__ == "__main__":
    main()
