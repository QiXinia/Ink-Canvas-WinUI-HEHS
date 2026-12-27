"""Compare Office TIFF preview RGBA bytes against Pillow, with no file extraction or browser."""
import base64
import hashlib
import io
import json
import subprocess
from zipfile import ZipFile

from PIL import Image, ImageOps

from reference import LOCK, checked_bytes
from screen import ROOT

# The browser suite checks actual PNGs. Capture the decoder's byte array here before any
# canvas color-space conversion, premultiplication, PNG compression or JPEG page encoding.
JS = """
const samples = JSON.parse(require('node:fs').readFileSync(0, 'utf8'));
const { createHash } = require('node:crypto');
global.window = global;
global.ImageData = class {
  constructor(width, height) { this.data = new Uint8ClampedArray(width * height * 4); }
};
global.document = {
  createElement() {
    return { getContext() { return { putImageData: pixels => {
      console.log(createHash('sha256').update(pixels.data).digest('hex'));
    } }; } };
  }
};
require('./harmony/entry/src/main/resources/rawfile/courseware/office-tiff.js');
(async () => {
  for (const row of samples) {
    const bytes = new Uint8Array(Buffer.from(row, 'base64'));
    await officeTiff.render(bytes, () => true, n => {
      if (n > 4194304) throw new Error('Image too large');
    });
  }
})();
"""


def cases():
    files = json.loads(LOCK.read_text(encoding="utf-8"))["files"]
    source, = [f for f in files if f["name"] == "spring518-7.pptx" and f["status"] == "selected"]
    raw = checked_bytes(source["name"], source["office"], 2_000_000)
    with ZipFile(io.BytesIO(raw)) as archive:
        names = [name for name in archive.namelist() if name.lower().endswith((".tif", ".tiff"))]
        if len(names) != 3:
            raise ValueError("Unexpected TIFF set")
        for name in names:
            if archive.getinfo(name).file_size > 6 * 1024 * 1024:
                raise ValueError("Unexpected TIFF size")
            yield name, archive.read(name)
    # Wide, non-uniform rows exercise the LZW dictionary, early code width changes and reset.
    for mode in ("RGB", "RGBA", "L", "1", "P"):
        size = (257, 83)
        length = len(Image.new(mode, size).tobytes())
        data = bytes((i * 39 + i // 17 + i // 251) % 256 for i in range(length))
        image = Image.frombytes(mode, size, data)
        if mode == "P":
            image.putpalette(bytes((n * 13) % 256 for n in range(768)))
        for compression in ("tiff_lzw", "packbits", "raw"):
            stream = io.BytesIO()
            image.save(stream, format="TIFF", compression=compression)
            yield f"{mode}-{compression}", stream.getvalue()


def main():
    inputs = list(cases())
    stdin = json.dumps([base64.b64encode(data).decode("ascii") for _, data in inputs])
    run = subprocess.run(["node", "-e", JS], cwd=ROOT, input=stdin.encode("ascii"),
                         stdout=subprocess.PIPE, check=True, timeout=30)
    for (name, data), reply in zip(inputs, run.stdout.decode("ascii").splitlines(), strict=True):
        with Image.open(io.BytesIO(data)) as image:
            expected = ImageOps.exif_transpose(image).convert("RGBA").tobytes()
        if hashlib.sha256(expected).hexdigest() != reply:
            raise ValueError(f"Unexpected decoded bytes for {name}")
    print(f"Verified {len(inputs)} TIFF RGBA buffers with Pillow")


if __name__ == "__main__":
    main()
