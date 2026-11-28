"""Refresh the Windows publish icon fonts. Requires fonttools for asset preparation."""

import argparse
from io import BytesIO
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont


APP = Path(__file__).resolve().parents[1] / "src/InkCanvas.App"


def compact(source: Path) -> bytes:
    options = subset.Options()
    options.name_IDs = ["*"]
    options.name_languages = ["*"]
    options.layout_features = ["*"]
    options.recalc_timestamp = False

    with subset.load_font(source, options) as font:
        cmap = font.getBestCmap()
        character_codes = {code for table in font["cmap"].tables if table.isUnicode() for code in table.cmap}
        selector = subset.Subsetter(options=options)
        selector.populate(unicodes=character_codes)
        selector.subset(font)
        output = BytesIO()
        font.save(output)

    with TTFont(source) as original, TTFont(output) as result:
        mapping = result.getBestCmap()
        if set(mapping) != set(cmap) or original["name"].getBestFamilyName() != result["name"].getBestFamilyName():
            raise ValueError(f"Icon coverage or family changed in {source.name}")
        for code, glyph in cmap.items():
            packed = mapping[code]
            if (original["hmtx"][glyph] != result["hmtx"][packed]
                    or original["glyf"][glyph].getCoordinates(original["glyf"])
                    != result["glyf"][packed].getCoordinates(result["glyf"])):
                raise ValueError(f"Icon geometry changed at U+{code:X} in {source.name}")
    return output.getvalue()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="validate the generated files without writing them")
    args = parser.parse_args()
    destination = APP / "BuildAssets/CompactIconFonts"
    if not args.check:
        destination.mkdir(parents=True, exist_ok=True)
    for name in ("FluentSystemIcons.ttf", "FluentSystemIcons-Regular.ttf"):
        source = APP / "Assets" / name
        target = destination / name
        payload = compact(source)
        if args.check:
            if target.read_bytes() != payload:
                raise ValueError(f"Regenerate {target.name} with {Path(__file__).name}")
        else:
            target.write_bytes(payload)
        print(f"{name}: {source.stat().st_size:,} -> {len(payload):,} bytes")


if __name__ == "__main__":
    main()
