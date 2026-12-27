"""Offline assertions for the classroom preselection rules. No publisher files are needed."""
import sys
import unittest

sys.dont_write_bytecode = True
from verify import duplicate, measure, profile


def pages(*chunks):
    return {"pages": [{"text": t} for t in chunks]}


class TemplateTests(unittest.TestCase):
    def test_exact_boundary(self):
        original = "abcdefghijklmn"
        left = profile(original)
        self.assertEqual(measure(left, profile("abcdefghijklmz")), (9, 10))
        self.assertEqual(measure(left, profile("abcdefghijklzz")), (8, 10))
        kept = []
        self.assertIsNone(duplicate("original", pages(original), kept))
        self.assertEqual(duplicate("one", pages("abcdefghijklmz"), kept), {
            "name": "original", "mode": "literal", "common": 9, "total": 10})
        self.assertIsNone(duplicate("two", pages("abcdefghijklzz"), kept))
        self.assertEqual([name for name, _ in kept], ["original", "two"])

    def test_unicode(self):
        self.assertEqual(profile("ＡＢＣＤＥ 中文一二三。"), profile("abcde中文 一二三"))
        kept = []
        self.assertIsNone(duplicate("a", pages("作业标题与任务", "日期 １２ 月３日练习"), kept))
        duplicate_info = duplicate("b", pages("作业 标题与任务 日期9月٢٨日 练习"), kept)
        self.assertEqual(duplicate_info["mode"], "numbers")
        self.assertEqual(duplicate_info["common"], duplicate_info["total"])

    def test_occurrences_and_denominator(self):
        self.assertEqual(profile("a" * 12)["aaaaa"], 8)
        self.assertEqual(measure(profile("a" * 13), profile("a" * 14)), (9, 10))
        kept = []
        self.assertIsNone(duplicate("short", pages("Classroom exercise"), kept))
        self.assertIsNone(duplicate("long", pages("Classroom exercise plus an independent example"), kept))
        self.assertIsNone(duplicate("tiny", pages("12"), kept))
        self.assertIsNone(duplicate("other", pages("34"), kept))


if __name__ == "__main__":
    unittest.main()
