# SPDX-License-Identifier: AGPL-3.0-only
# Copyright 2026 PDF stdio bridge contributors
"""Offline tests of OCR stream ordering. No production page or phrase is used."""
import hashlib
import json
from pathlib import Path
import random
import sys
from types import SimpleNamespace

output = sys.stdout
import pdf_stdio as adapter


def check(condition, problem):
    if not condition:
        raise AssertionError(problem)


def synthetic(columns, seed):
    # Build a complete stream from independent rows, then interleave by character.
    rng = random.Random(seed + 137 * columns)
    size = rng.randrange(8, 12)
    count = int((480 if columns == 1 else 212) / size)
    page = []
    for col in range(columns):
        for row in range(rng.randrange(12, 22)):
            font = b"/SourceHanSansCN-Regular.ttf" if row % 2 else b"/SourceHanSerifCN-Regular.ttf"
            baseline = 718 - row * 20 - col * (seed % 2) * 0.5
            page.append([(font + b" %d Tf " % size,
                          b"1 0 0 1 %.2f %.2f Tm <%04X> Tj" %
                          (66 + 266 * col + pos * size, baseline, rng.randrange(1, 64000)))
                         for pos in range(count - rng.randrange(0, 4))])
    start = b"q 1 0 0 1 0 0 cm Q\nq 1 g 1 G\n10 10 505 690 re f\nQ\nq 0 Tr 0 g 0 G\nBT "
    end = b" ET\nQ\n"
    interleaved = [r[k] for k in range(count) for r in page if k < len(r)]
    rows = []
    for i, (style, cmd) in enumerate(interleaved):
        rows.append((style if not i or style != interleaved[i-1][0] or i % 3 else b"") + cmd)
    original = start + b"\n".join(rows) + end
    correct = []
    prev = None
    for paragraph in page:
        for style, cmd in paragraph:
            correct.append((style if style != prev else b"") + cmd)
            prev = style
    return original, start + b"\n".join(correct) + end


def syntax_checks():
    accepted = rejected = 0
    for n in (1, 2):
        for seed in range(32):
            raw, expected = synthetic(n, seed)
            actual = adapter.ordered_ocr(raw, 612, 792)
            check(actual == expected, ("order", n, seed))
            check(adapter.ordered_ocr(actual, 612, 792) is None, "a second pass should not change a page")
            accepted += 1
            for name, value in (
                ("rotate", raw.replace(b"Tf 1 0 0 1 ", b"Tf 0 1 -1 0 ", 1)),
                ("matrix", raw.replace(b" Tm ", b" Td ", 1)),
                ("font", raw.replace(b"SourceHan", b"Unknown", 1)),
                ("clip", raw.replace(b"0 Tr", b"7 Tr", 1)),
                ("image", raw.replace(b"\nq 1 g", b"\nBI\nq 1 g", 1)),
                ("outside", raw.replace(b"66.00 718.00", b"7777.00 718.00", 1)),
                ("truncated", raw[:-3]),
                ("extra", raw + b"Q\n"),
                ("oversized", raw + b" " * 2000001),
                ("operator", raw.replace(b" Tj\n", b" Tj q\n", 1)),
                ("more text", raw + raw),
                ("reversed", raw.replace(b"66.00 718.00", b"109.00 718.00", 1)),
                ("gap", raw.replace(b"66.00 718.00", b"11.00 718.00", 1)),
            ):
                check(value != raw and adapter.ordered_ocr(value, 612, 792) is None,
                      ("reject", name, n, seed))
                rejected += 1
    return accepted, rejected


class Document:
    """Deterministic stand-in for forced failures of the visual safeguard."""
    def __init__(self, case):
        self.raw, self.correct = synthetic(2, 5)
        self.data = self.raw
        self.case = case
        self.rect = SimpleNamespace(width=612, height=4000 if case == "size" else 792)
        self.rotation = 90 if case == "rotate" else 0
        self.writes = 0

    def __len__(self):
        return 1

    def __getitem__(self, k):
        check(k == 0, "only page")
        return self

    def get_contents(self):
        return [20, 21] if self.case == "many" else [20]

    def xref_stream(self, ref):
        return self.data

    def update_stream(self, ref, value):
        check(ref == 20, "unexpected stream")
        self.data = value
        self.writes += 1

    def reload_page(self, page):
        return self

    def get_pixmap(self, **kwargs):
        if self.case == "exception" and self.data != self.raw:
            raise RuntimeError("forced error")
        if self.case == "unreadable":
            raise ValueError("not renderable")
        diff = self.case == "mismatch" and self.data != self.raw
        return SimpleNamespace(samples_mv=b"changed" if diff else b"same")


def visual_guard():
    tests = []
    for k in ("untouched", "mismatch", "exception", "unreadable", "excluded", "rotate", "many", "size"):
        doc = Document(k)
        ok = adapter.order_scans(doc, False, {0} if k == "excluded" else set())
        check(ok == (k == "untouched"), k)
        check(doc.data == (doc.correct if ok else doc.raw), k)
        check(doc.writes == (1 if ok else 2 if k in ("mismatch", "exception") else 0), k)
        tests.append(k)
    return tests


if __name__ == "__main__":
    count, rejected = syntax_checks()
    checks = visual_guard()
    digest = hashlib.sha256(Path(adapter.__file__).read_bytes()).hexdigest()
    print(json.dumps(dict(ordered=count, rejected=rejected, guarded=checks, adapter=digest)), file=output)
