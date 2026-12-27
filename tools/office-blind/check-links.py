"""Recheck the passive-link exception with in-memory edits only, without any browser or network."""
import io
import sys
import unittest
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE.parent / "office-paired"))
import offline
import passive
import reference
import screen


class PassiveLinks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import json

        sys.addaudithook(offline.deny_network)
        screen.OUT = offline.OUT
        name = "vic-letter-zh-hans.docx"
        files = json.loads((HERE / "files.json").read_text(encoding="utf-8"))["files"]
        cls.pin, = (item for item in files if item["name"] == name and item["status"] == "selected")
        cls.source = reference.checked_bytes(name, cls.pin["office"], 2_000_000)
        cls.pdf = reference.checked_bytes(name + ".pdf", cls.pin["pdf"], 5_000_000)

    def test_original(self):
        projected, info = passive.projected_package(self.source, self.pin["catalog"])
        self.assertEqual(passive.check_pdf(self.pdf, info), 2)
        self.assertEqual(info, self.pin["hyperlinks"])
        self.assertNotEqual(self.source, projected)

    def test_address_allowlist(self):
        for url in ("file:///document", "http://127.0.0.1", "https://www.vic.gov.au:8000/test",
                    "https://user@www.vic.gov.au/test", "https://www.vic.gov.au/../test",
                    "https://www.vic.gov.au/?target=test", "//www.vic.gov.au/", "https://unknown.invalid/"):
            with self.subTest(url=url), self.assertRaises(reference.Skip):
                passive.host(url, passive.ALLOWED["vic"])

    def test_relationships(self):
        for before, after in [
            (b"/relationships/hyperlink", b"/relationships/image"),
            (b"www.education.vic.gov.au", b"unknown.invalid"),
            (b"<w:hyperlink ", b'<w:hyperlink action="test" '),
            (b"<w:hyperlink ", b'<w:hyperlink onclick="test" '),
            (b"<w:document ", b"<!DOCTYPE doc><w:document "),
        ]:
            with self.subTest(replaced=before):
                output = io.BytesIO()
                hits = 0
                with zipfile.ZipFile(io.BytesIO(self.source)) as src, zipfile.ZipFile(output, "w") as dst:
                    for key in src.namelist():
                        data = src.read(key)
                        if key.endswith(("document.xml", "document.xml.rels")):
                            hits += data.count(before)
                            data = data.replace(before, after)
                        dst.writestr(key, data)
                self.assertGreater(hits, 0)
                with self.assertRaises(reference.Skip):
                    passive.projected_package(output.getvalue(), "vic")

    def test_printed_link_must_match_original_host(self):
        with self.assertRaises(reference.Skip):
            passive.check_pdf(self.pdf, {"hosts": ["www.vic.gov.au"]})


if __name__ == "__main__":
    unittest.main()
