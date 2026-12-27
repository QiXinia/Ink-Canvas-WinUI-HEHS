"""Shared independent checks for the Android and Harmony Office PDF probes."""
import hashlib

from PIL import Image, ImageChops
import pymupdf


def verify_page(page, expected_sha=None) -> tuple[bytes, bytes, str]:
    """Return bare RGB bytes, annotated RGB bytes (72 dpi), and the background JPEG digest."""
    def require(condition, message):
        if not condition:
            raise ValueError(f"Page {page.number + 1} {message}")

    images = page.get_images()
    require(len(images) == 1 and page.get_image_rects(images[0]) == [page.rect], "background placement")
    image = page.parent.extract_image(images[0][0])
    require(image["ext"] == "jpeg", "background encoding")
    sha = hashlib.sha256(image["image"]).hexdigest()
    require(expected_sha is None or expected_sha == sha, "changed background")
    require([a.type[1] for a in page.annots()] == ["Stamp"], "stamp count")
    size = (page.rect.irect.width, page.rect.irect.height)
    require(0 < min(size) and max(size) <= 8192, "dimensions")

    def rgb(annotations):
        pix = page.get_pixmap(colorspace=pymupdf.csRGB, alpha=False, annots=annotations)
        require((pix.width, pix.height) == size, "render dimensions")
        return pix.samples

    bare, marked = rgb(False), rgb(True)
    changed = ImageChops.difference(Image.frombytes("RGB", size, bare), Image.frombytes("RGB", size, marked))
    bounds = changed.getbbox()
    require(bounds, "invisible stamp")
    # Both production probes use a 1000-unit page width for the X and Y axes.
    y = 74 + page.number * 9
    expected = (160, y, 371, y + 8)
    require(all(abs(coord * 1000 / size[0] - value) < 10 for coord, value in zip(bounds, expected)),
            "misplaced stamp")
    return bare, marked, sha
