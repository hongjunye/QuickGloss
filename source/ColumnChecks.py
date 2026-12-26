"""Offline layout tests on pinned patent scans. No cloud provider or user files.

The isolated test adapter receives deterministic Han strings of different
lengths. This checks geometry and reading order, never translation quality.
Real translations are scored separately by the release report.
"""

import argparse
import copy
import hashlib
import importlib.util
import json
import re
import subprocess
import sys
import tempfile
import time
from collections import Counter, defaultdict
from pathlib import Path

src = Path(__file__).resolve().parent
cache = src / "lib" / "140"
app = src / "bridge" / "pdf_stdio.py"
catalog = json.loads((src / "Catalog.json").read_bytes())
model = next(x["Hash"] for x in catalog if x["Id"] == "babel")
runtime = src / "lib" / "130" / "test" / "Models" / ("BabelDOC-" + model[:12])
main = "US4869529"


def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def inputs():
    extra = json.loads((src / "FormFixtures.json").read_bytes())["items"]
    fixed = json.loads((src / "PaperFixtures.json").read_bytes())
    for name in [main, "US20190162215A1", *extra]:
        path = (cache / "patent-review" if name in extra else src / "lib" / "130" / "names5") / (name + ".pdf")
        spec = extra.get(name) or fixed[name]
        if digest(path) != spec["sha256"]:
            raise ValueError("Changed input " + name)
        yield name, path, spec


def glyphs(page):
    """An indicator for text-only scans. Clipping paths on other pages can
    make overlaps invisible. Exclude invisible OCR, annotations and glyphs
    outside the Han range. Floating point positions are in PDF points.
    """
    points = defaultdict(list)
    bad = Counter()
    sizes = []
    for span in page.get_texttrace():
        size = span.get("size") or 0
        if not size or span.get("type") not in (0, 1) or span["opacity"] <= 0.01:
            continue
        for code, gid, _, (l, t, r, b) in span["chars"]:
            if not 0x3400 <= code <= 0x9FFF:
                continue
            if min(l, t, page.rect.width - r, page.rect.height - b) < -0.5:
                bad["off"] += 1
            if gid <= 0:
                bad["absent"] += 1
            if size < 5:
                bad["tiny"] += 1
            x, y = (l + r) * 0.5, (t + b) * 0.5
            for i in range(int((x - 0.55 * size) // 8), int((x + 0.55 * size) // 8) + 1):
                for j in range(int((y - 0.55 * size) // 8), int((y + 0.55 * size) // 8) + 1):
                    for u, v, m, c in points.get((i, j), ()):
                        if abs(x - u) < min(m, size) * 0.55 and abs(y - v) < min(m, size) * 0.55:
                            bad["repeat" if code == c else "collision"] += 1
            points[int(x // 8), int(y // 8)].append((x, y, size, code))
            sizes.append(size)
    return sizes, bad


def stats(pdf, numbers):
    sizes = []
    data = Counter()
    for n in numbers:
        sz, bad = glyphs(pdf[n - 1])
        if not sz:
            raise ValueError("No printed Han glyphs on sheet " + str(n))
        sizes.extend(sz)
        data.update(bad)
    sizes.sort()
    return dict(
        han=len(sizes),
        minimum=round(sizes[0], 3),
        p05=round(sizes[len(sizes) // 20], 3),
        median=round(sizes[len(sizes) // 2], 3),
        **{k: data[k] for k in ("off", "absent", "tiny", "repeat", "collision")},
    )


def region_ink(fitz, source, target, fields):
    """Compare unchanged margins, headers and gutter outside all translated
    column rectangles. Ignore one pixel of antialiasing on every box edge.
    """
    import numpy as np

    def gray(page):
        pix = page.get_pixmap(matrix=fitz.Matrix(2, 2), colorspace=fitz.csGRAY, alpha=False)
        return np.frombuffer(pix.samples, dtype=np.uint8).reshape(pix.height, pix.width)

    a, b = gray(source), gray(target)
    mask = np.ones_like(a, dtype=np.bool_)
    for (x, y, r, d), _, _ in fields:
        mask[int(2 * y) - 1 : int(2 * d) + 2, int(2 * x) - 1 : int(2 * r) + 2] = False
    return int(np.count_nonzero(a[mask] != b[mask]))


class Responses:
    def __init__(self, ratio):
        self.sent = []
        self.received = []
        self.ratio = ratio

    def translate(self, text):
        n = len(self.sent)
        reply = (
            "字"
            + chr(0x4E00 + n)
            + "测量回填范围核对标点与正文间距。"
            + "示例文字用于测试文档中译文是否完整且顺序正确。" * max(1, len(text) // 9)
        )
        reply = reply[: max(1, int(self.ratio * len(text)))]
        self.sent.append(text)
        self.received.append(reply)
        return reply


def controls(mod, fitz, page):
    ref = page.get_text("dict", flags=0)

    class Altered:
        def __init__(self):
            self.rows = copy.deepcopy(ref)
            self.lines = sorted(
                [line for b in self.rows["blocks"] for line in b.get("lines", [])],
                key=lambda l: l["spans"][0]["origin"][1],
            )

        def __getattr__(self, name):
            return getattr(page, name)

        def get_text(self, *args, **kwargs):
            return self.rows

        def change(self, i, text):
            line = self.lines[i]
            line["spans"] = [dict(line["spans"][0], text=text)]

    checks = []

    def verify(name, ok):
        if not ok:
            raise ValueError("Failed geometry control " + name)
        checks.append(name)

    for i, (before, after, expected) in enumerate([
        ("CORDLESSHAND TOOL", "CORDLESS HAND TOOL", True),
        ("LIGHT EMITING PANEL", "LIGHT EMITTING PANEL", True),
        ("TRANSMITER ANDCONTROL UNIT", "TRANSMITTER AND CONTROL UNIT", True),
        ("MOTOR MOUNT", "MOTOR MOUNT", False),
        ("Nozzle Battery", "Nozzle Battery A", False),
        ("FILTER123CAP", "FILTER 123 CAP", False),
        ("DRIVER-CIRCUIT", "DRIVER CIRCUIT", False),
        ("CONTROL SIDE", "CONTROL SLIDE", False),
        ("TORQUE WRENCH", "TORQUE AND WRENCH", False),
        ("TRANSMISSION DEVICE", "TRANSMISSION DEVICES", False),
        ("CONTROLLED MOTOR", "CONTROLLER MOTOR", False),
        ("PULSE GENERATOR", "PULSE GENERATOR II", False),
        ("NOTCONNECTED PLUG", "NOT CONNECTED PLUG", False),
        ("ABCD EFGHIJK", "ABC DEF GHIJK", False),
        ("UNIFIED DISPLAYDEVICE", "UNIFIED DISPLAY DEVICE |", False),
    ]):
        verify("title-" + str(i), mod.plausible_title(before, after) is expected)

    class NoOCR:
        def get_pixmap(self, **kwargs):
            raise RuntimeError("no OCR available")

    original = "HANDHELDREADER"
    verify("ocr-fallback", mod.reread_title(fitz, NoOCR(), (0, 0, 180, 40), original, "mock") == original)

    verify("unmodified", bool(mod.numbered_text(Altered(), fitz)))
    for field in ("rotation", "first_annot", "first_widget"):
        p = Altered()
        setattr(p, field, 90 if field == "rotation" else True)
        verify(field, not mod.numbered_text(p, fitz))
    for k, i, s in [
        ("no_number", 0, "1"),
        ("not_consecutive", 1, "8"),
        ("narrative_header", 0, "Report"),
        ("display_math", 11, "y = a+b"),
        ("wide", 12, "a" * 192),
        ("non_latin", 13, "不可识别"),
    ]:
        p = Altered()
        p.change(i, s)
        verify(k, not mod.numbered_text(p, fitz))
    for k in ("missing_gutter", "unreliable_spacing", "crowded", "rotated", "no_clearance"):
        p = Altered()
        if k in ("missing_gutter", "unreliable_spacing"):
            for i, line in enumerate(p.lines[3:], 3):
                x, _, r, _ = line["bbox"]
                if abs((x + r) / 2 - page.rect.width / 2) < 0.045 * page.rect.width:
                    p.change(i, "O" if k == "missing_gutter" else "25")
        elif k == "crowded":
            line = p.lines[6]
            line["spans"][0]["origin"] = p.lines[4]["spans"][0]["origin"]
        elif k == "rotated":
            p.lines[15]["dir"] = (0.0, 1.0)
        else:

            class Filled:
                width = round(page.rect.width * 3)
                height = round(page.rect.height * 3)
                samples = bytes(width * height)

            p.get_pixmap = lambda **kwargs: Filled()
        verify(k, not mod.numbered_text(p, fitz))

    for i, s in enumerate(
        ("甲", "5.06", "98.6%", "USB3-C", "（甲）一，二。", "订购2.73箱，交付期为两周。", "第一项和21.5%结果")
    ):
        for pct in (0.10, 0.25, 0.52, 0.73, 0.90):
            left, right = mod.split_answer(s, pct)
            verify(
                "break_%d_%d" % (i, pct * 100),
                left + right == s
                and not (re.search(r"[a-zA-Z0-9.-]$", left) and re.match(r"[a-zA-Z0-9.%\-]", right)),
            )
    pair = [((0, 2, 55, 32), "This example is", False)]
    tail = [((0, 3, 55, 15), "a single paragraph.", False)]
    for tag, key, n, count in [
        ("adjacent", ("A", 3), 1, 1),
        ("gap", ("A", 5), 1, 2),
        ("different", ("B", 3), 1, 2),
        ("unprotected", ("A", 3), 2, 2),
    ]:
        fake = Responses(0.54)
        segments = list(mod.column_answers({0: (("A", 1), pair), n: (key, tail)}, fake, lambda: None))
        verify(
            tag,
            len(fake.sent) == count
            and "".join(t for _, rows in segments for _, t, _ in rows) == "".join(fake.received),
        )
    return checks


def title_checks(mod, fitz, page, box, raw, role):
    value = mod.reread_title(fitz, page, box, raw, str(src.parent / "Resources" / "Ocr"))
    changed = value != raw
    if changed:
        assert isinstance(value, mod.CheckedTitle) and mod.plausible_title(raw, value)
    return dict(role=role, page=page.number + 1, changed=changed,
                before=hashlib.sha256(raw.encode()).hexdigest(), after=hashlib.sha256(value.encode()).hexdigest(),
                spaces=value.count(" ") - raw.count(" "), letters=len(value.replace(" ", "")) - len(raw.replace(" ", "")))


def measure(folder, script):
    sys.path.insert(0, str(src))
    handle = importlib.util.spec_from_file_location("layout", script)
    mod = importlib.util.module_from_spec(handle)
    handle.loader.exec_module(mod)
    mod.emit = lambda *args, **kwargs: None
    import pymupdf as fitz

    layout, _ = mod.engine()
    from PageChecks import images

    overall = dict(bridge=digest(script), model=model, files=[])
    start = time.monotonic()
    for name, path, spec in inputs():
        data = dict(name=name, sha256=spec["sha256"], candidates=[], used=[], tests=[])
        batches = {}
        with fitz.open(path) as doc, tempfile.TemporaryDirectory(dir=folder) as temp:
            data["pages"] = len(doc)
            data["titles"] = []
            cover = mod.patent_cover(doc[0]) if mod.scan_layer(doc[0], fitz) else None
            if cover:
                data["titles"].append(title_checks(mod, fitz, doc[0], *cover[0], "cover"))
            if name == main:
                overall["controls"] = controls(mod, fitz, doc[5])
                # Noncontiguous displayed pages and forced reverse direction.
                for direction, pages in [(1, [0, 1]), (2, [])]:
                    sub = Path(temp) / ("subset" + str(direction))
                    sub.mkdir()
                    result = mod.preflight(
                        dict(
                            file=str(path),
                            pages="6,8",
                            direction=direction,
                            ocr=str(src.parent / "Resources" / "Ocr"),
                        ),
                        sub,
                    )
                    assert list(result[7]) == pages and result[5] == 2
                    if pages:
                        assert [v[0][1] for v in result[7].values()] == [1, 5]
                        title = result[7][0][1][0][1]
                        assert isinstance(title, mod.CheckedTitle)
                        assert data["titles"][0]["after"] == hashlib.sha256(title.encode()).hexdigest()
                overall["controls"].extend(["subset", "reverse"])
            for page in doc:
                if not mod.scan_layer(page, fitz) or len(page.get_images()) != 1:
                    continue
                candidate = mod.numbered_text(page, fitz)
                if candidate:
                    key, cols = candidate
                    fields = mod.column_fields(cols)
                    if fields:
                        # Check line order across columns, including punctuation.
                        def compact(s):
                            return re.sub(r"\s+", "", s)

                        assert compact("".join(t for _, t, _ in fields)) == compact(
                            "".join(row[3] for col in cols for row in col[5])
                        )
                        if name in (main, "US20190162215A1"):
                            assert name == main and page.number >= 5
                        else:
                            assert page.number + 1 > max(1, spec["end"])
                        if key[1] == 1 and fields[0][2]:
                            box, raw, _ = fields[0]
                            data["titles"].append(title_checks(mod, fitz, page, box, raw, "grant"))
                        batches[page.number] = (key, fields)
                        data["candidates"].append(page.number + 1)
            for fraction in [0.44, 0.58] if batches else []:
                fake = Responses(fraction)
                output = Path(temp) / str(fraction)
                output.mkdir()
                use = mod.render_numbered(path, output, layout, batches, fake, len(doc))
                if name == main:
                    assert use == {5, 6, 7}
                numbers = sorted(i + 1 for i in use)
                if data["tests"]:
                    assert numbers == data["used"]
                data["used"] = numbers
                accepted = [entry for n in sorted(use) for entry in batches[n][1]]
                # Visible order and counts must survive fitting, including a
                # paragraph continued in the following column or sheet.
                assert " ".join(t for _, t, _ in accepted).split() == " ".join(fake.sent).split()
                visible = []
                outside = 0
                with fitz.open() as joined:
                    for i in sorted(use):
                        with fitz.open(output / ("column-" + str(i) + ".pdf")) as result:
                            sheet = result[0]
                            assert len(result) == 1 and images(doc[i]) == images(sheet)
                            outside += region_ink(fitz, doc[i], sheet, batches[i][1])
                            text = "".join(
                                chr(ch[0])
                                for span in sheet.get_texttrace()
                                if span.get("type") in (0, 1)
                                for ch in span["chars"]
                            )
                            visible.append(text)
                            joined.insert_pdf(result)
                    fields = stats(joined, range(1, len(joined) + 1)) if use else None
                expected = "".join(fake.received)
                if "".join(visible) != expected:
                    raise ValueError(("Missing text", name, fraction, len(expected), len("".join(visible))))
                if outside:
                    raise ValueError(("Unexpected ink outside translation", name, fraction, outside))
                if fields:
                    if any(fields[k] for k in ("off", "absent", "tiny", "repeat", "collision")):
                        raise ValueError(("Geometry", name, fraction, fields))
                data["tests"].append(
                    dict(
                        ratio=fraction,
                        glyphs=fields,
                        outer_changes=outside,
                        chars=len(expected),
                        calls=len(fake.sent),
                        segments=len(accepted),
                    )
                )
            print("PASS", name, data["pages"], data["candidates"], data["used"], flush=True)
        overall["files"].append(data)
    overall["ms"] = round((time.monotonic() - start) * 1000)
    with (folder / "columns.json").open("x", encoding="utf8") as out:
        json.dump(overall, out, indent=2)


def run(folder):
    if digest(app) != next(a["ScriptHash"] for a in catalog if a["Id"] == "bridge"):
        raise ValueError("Unverified bridge")
    if (runtime / "ready").read_text("utf8").strip() != model:
        raise ValueError("Unverified runtime")
    folder.mkdir(parents=True)
    with (folder / "columns.log").open("xb") as log:
        subprocess.run(
            [
                str(runtime / "python.exe"),
                "-I",
                "-B",
                "-u",
                str(Path(__file__).resolve()),
                "--worker",
                str(folder),
            ],
            cwd=folder,
            stdin=subprocess.DEVNULL,
            stdout=log,
            stderr=log,
            timeout=600,
            check=True,
            creationflags=subprocess.CREATE_NO_WINDOW,
        )
    out = json.loads((folder / "columns.json").read_bytes())
    print(
        "PASS",
        len(out["controls"]),
        "controls",
        sum(f["pages"] for f in out["files"]),
        "pages",
        sum(len(f["used"]) for f in out["files"]),
        "accepted",
        out["ms"],
        "ms",
    )


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    g = p.add_mutually_exclusive_group(required=True)
    g.add_argument("--round")
    g.add_argument("--worker", type=Path, help=argparse.SUPPRESS)
    args = p.parse_args()
    if args.worker:
        measure(args.worker, app)
    else:
        if not re.fullmatch("[A-Za-z0-9_-]+", args.round):
            p.error("Use a round identifier")
        run(cache / args.round)
