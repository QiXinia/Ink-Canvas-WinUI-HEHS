"""Measure the impact of PDF handout borders on the classroom slide comparison."""
import hashlib
import io
import json
from pathlib import Path

import numpy as np
from PIL import Image
import pymupdf

ROOT = Path(__file__).resolve().parents[2]
CACHE = ROOT / 'artifacts' / 'current-office-classroom'


def read(name):
    return (CACHE / name).read_bytes()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def density(data, margin=0):
    with Image.open(io.BytesIO(data)) as image:
        rgb = np.asarray(image.convert('RGB').resize((288, 288), Image.Resampling.BILINEAR))
    dark = 255.0 - rgb.min(axis=2)
    if margin:
        dark[:margin] = dark[-margin:] = 0
        dark[:, :margin] = dark[:, -margin:] = 0
    return np.where(dark > 18, dark, 0).reshape(36, 8, 36, 8).sum(axis=(1, 3)) / (255 * 64)


def neighbors(cells):
    padded = np.pad(cells, 1)
    return np.maximum.reduce([padded[y:y + 36, x:x + 36] for y in range(3) for x in range(3)])


def score(reference, actual):
    recall = np.minimum(reference, neighbors(actual)).sum() / max(1e-6, reference.sum())
    precision = np.minimum(actual, neighbors(reference)).sum() / max(1e-6, actual.sum())
    return 2 * recall * precision / max(1e-6, recall + precision)


def border_trim(page, source):
    """Return the width needed to ignore a verified print rectangle, in 288-pixel space."""
    for drawing in page.get_drawings():
        if drawing['type'] != 's' or drawing['color'] != (0, 0, 0):
            continue
        width = drawing['width']
        if not (0 < width <= 2 and len(drawing['items']) == 1 and drawing['items'][0][0] == 're'):
            continue
        frame = drawing['rect']
        edges = [abs(a - b) + width / 2 for a, b in zip(frame, source)]
        offset = max(edges[0] / source.width, edges[2] / source.width,
                     edges[1] / source.height, edges[3] / source.height)
        if offset <= 0.012:
            # One pixel of resampling bleed on the 288-pixel raster.
            return min(5, int(np.ceil(288 * offset)) + 1)
    return 0


def main():
    pins_path = Path(__file__).with_name('files.json')
    pin_bytes = pins_path.read_bytes()
    pins = {r['name']: r for r in json.loads(pin_bytes)['files'] if r['status'] == 'selected'}
    report = json.loads(read('browser-report.json'))
    manifest = read('manifest.json')
    assert (digest(pin_bytes), digest(manifest)) == (report['lock'], report['manifest'])
    rows = {r['name']: r for r in report['rows']}
    for record in json.loads(manifest):
        name = record['name']
        if not (name.endswith(('.ppt', '.pptx')) and pins[name].get('sheets')):
            continue
        data = read(name + '.pdf')
        assert digest(data) == pins[name]['pdf']['sha256']
        original, corrected, affected, remaining = [], [], [], []
        with pymupdf.open(stream=data, filetype='pdf') as pdf:
            for i, (page, measured) in enumerate(zip(record['pages'], rows[name]['pages'], strict=True)):
                trim = border_trim(pdf[page['sheet'] - 1], pymupdf.Rect(page['box']))
                ref = read(page['image'])
                actual = read(f'{name}-{i}.jpg')
                assert digest(ref) == page['sha256'] and digest(actual) == measured['jpeg']
                untrimmed = score(density(ref), density(actual))
                interior = score(density(ref, trim), density(actual, trim))
                original.append(untrimmed)
                corrected.append(interior)
                if trim:
                    affected.append(i + 1)
                if interior < .65 or measured['textRecall'] < .90 or measured['aspectError'] > .05:
                    remaining.append(i + 1)
        print(f'{name}  border {len(affected)}/{len(original)}  '
              f'layout min {min(original):.3f} -> {min(corrected):.3f}  remaining {remaining}')


if __name__ == '__main__':
    main()
