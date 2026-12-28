# SPDX-License-Identifier: AGPL-3.0-only
# Copyright 2026 PDF stdio bridge contributors
"""Exercise navigation fallbacks on the four-page synthetic fixture only."""
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from unittest.mock import patch

import pymupdf as fitz

out = sys.stdout
import pdf_stdio as adapter


def check(ok, msg):
    if not ok:
        raise AssertionError(msg)


def digest(f):
    return hashlib.sha256(f.read_bytes()).hexdigest()


def check_wrapped_url():
    uri = "https://example.org/resources/guide.pdf"
    label, tail = uri.rsplit("/", 1)
    with fitz.open() as pdf:
        for source in (True, False):
            pg = pdf.new_page(width=420, height=320)
            pg.insert_text((52 if source else 104, 98), uri if source else label + "/", fontsize=10)
            if not source:
                pg.insert_text((50, 111), tail, fontsize=10)
        src, dest = pdf[0], pdf[1]
        original = adapter.page_text_regions(src, fitz, 0)
        target = adapter.page_text_regions(dest, fitz, 0)
        hit = src.search_for(uri)[0]

        def regions(text, active=uri, box=hit):
            return adapter.wrapped_web_regions(fitz, src.rect, box, original, text, active)

        result = regions(target)
        check(len(result) == 2 and result[0].y0 < result[1].y0, "two URL lines")
        check("".join(dest.get_textbox(b).strip() for b in result) == uri, "only the URL glyphs")
        check(not regions(target, uri.replace("example.org", "changed.org")), "different destination")
        check(not regions(target, box=fitz.Rect(hit.x0+24, hit.y0, hit.x1, hit.y1)), "partial link")
        check(not regions((uri.replace("guide", "other"), target[1], {})), "changed label")
        check(not regions((uri*2, target[1]*2, {})), "repeated label")
        x = target[1][-1].x1
        extra = fitz.Rect(target[1][-1])
        extra.x0, extra.x1 = x, x+5
        check(not regions((uri+"x", target[1]+[extra], {})), "longer URL")
        moved = [b + (170, 9, 170, 9) for b in original[1]]
        check(len(regions((uri, moved, {}))) == 1, "address reflowed to opposite margin")
        check(not regions((uri, [b + (0, 50, 0, 50) for b in moved], {})), "different passage")
        count = len(tail)
        separated = target[1][:-count] + [b + (0, 80, 0, 80) for b in target[1][-count:]]
        check(not regions((uri, separated, {})), "distant next line")
        check(not regions((uri+"x", target[1]+[target[1][-1]], {})), "overprinted character")
        check(not regions(original), "single line uses ordinary path")
        doi = "10.1234/" + "x" * (len(uri)-8)
        src_doi, dst_doi = (doi, original[1], {}), (doi, target[1], {})
        url = "https://doi.org/" + doi
        check(len(adapter.wrapped_web_regions(fitz, src.rect, hit, src_doi, dst_doi, url)) == 2, "DOI resolver")
        for bad in (url+"x", "https://example.org/" + doi, "https://doi.org.example.org/" + doi):
            check(not adapter.wrapped_web_regions(fitz, src.rect, hit, src_doi, dst_doi, bad), "unverified resolver")
        src.insert_link(dict(kind=fitz.LINK_URI, uri=uri, **{"from": hit}))
        with fitz.open("pdf", pdf.tobytes()) as view, fitz.open() as doc:
            doc.insert_pdf(view, from_page=1, to_page=1, links=False)
            check(adapter.transfer_links(fitz, view, doc, {0: 0}, False) == 2, "transferred both lines")
            with fitz.open("pdf", doc.tobytes()) as copied:
                links = copied[0].get_links()
                check(len(links) == 2 and all(v.get("uri") == uri for v in links), "same URL on both lines")


def check_repeated_citation():
    with fitz.open() as doc:
        for label, x, y in (("Eq.", 217, 116), ("Eq.", 350, 116), ("Eq.", 350, 120), ("Rate", 350, 116)):
            p = doc.new_page(width=480, height=660)
            p.insert_text((x, 96), label+" (12)", fontsize=10)
            p.insert_text((439, y), "(12)", fontsize=10)
        a = doc[0]
        src = adapter.page_text_regions(a, fitz, 0)
        to = dict(kind=fitz.LINK_GOTO, page=0, to=fitz.Point(22, 91))
        box, fixed = a.search_for("12")
        for i in range(1, len(doc)):
            dest = adapter.page_text_regions(doc[i], fitz, 0)
            found = adapter.aligned_citation(a.rect, box, src, dest, [(box, to)], to)
            check((found is not None) == (i == 1), "unlinked right margin equation number stays in place")
            check(adapter.aligned_citation(a.rect, fixed, src, dest, [(box, to)], to) is None,
                  "a margin label cannot inherit the reference")
            check(adapter.aligned_citation(a.rect, box, src, dest, [(box, to), (fixed, dict(to, page=1))], to) is None,
                  "a different linked target prevents this recovery")
    with fitz.open() as doc:
        for x, y, size, mark in ((40, 130, 7, "."), (246, 108, 7, "."), (246, 108, 10, "."),
                                 (246, 108, 7, ","), (246, 86, 7, "."), (246, 108, 6.5, ".")):
            p = doc.new_page(width=480, height=660)
            p.insert_text((30, y), "a"*int((x-30)/5.56), fontsize=10)
            p.insert_text((x, y-4), "(7)", fontsize=size)
            p.insert_text((x+fitz.get_text_length("(7)", fontsize=size), y), mark+"b"*38, fontsize=10)
        a = doc[0]
        src = adapter.page_text_regions(a, fitz, 0)
        to = dict(kind=fitz.LINK_GOTO, page=0, to=fitz.Point(22, 43))
        box = a.search_for("7")[0]
        for i in range(1, len(doc)):
            dest = adapter.page_text_regions(doc[i], fitz, 0)
            found = adapter.aligned_citation(a.rect, box, src, dest, [(box, to)], to)
            check((found is not None) == (i == 1), "verify matching superscripts within one column")
    with fitz.open() as doc:
        for indent, dy, count in ((30, 0, 39), (30, 15, 50), (110, 15, 32), (30, 35, 50), (30, 15, 14)):
            p = doc.new_page(width=480, height=660)
            if dy:
                p.insert_text((indent, 152-dy), "c"*count, fontsize=10)
            run = "d"*(1 if dy else count)
            x = 30+fitz.get_text_length(run, fontsize=10)
            p.insert_text((30, 152), run, fontsize=10)
            p.insert_text((x, 148), "(14)", fontsize=7)
            p.insert_text((x+fitz.get_text_length("(14)", fontsize=7), 152), ".", fontsize=10)
        a = doc[0]
        src = adapter.page_text_regions(a, fitz, 0)
        box = a.search_for("14")[0]
        for i in range(1, len(doc)):
            dest = adapter.page_text_regions(doc[i], fitz, 0)
            found = adapter.aligned_citation(a.rect, box, src, dest, [(box, to)], to)
            check((found is not None) == (i == 1), "match a short line only with a continuous preceding line")
    for name, translated in (("Figure 12", "图12"), ("Table 5", "表5")):
        with fitz.open() as doc:
            for label, xs in ((name, (325, 146)), (translated, (184, 296))):
                p = doc.new_page(width=480, height=660)
                for x, y in zip(xs, (120, 194)):
                    p.insert_text((x, y), label+".", fontsize=10, fontname="china-s" if label == translated else "helv")
            a, b = doc[0], doc[1]
            src, dest = [adapter.page_text_regions(p, fitz, 0) for p in (a, b)]
            to = dict(kind=fitz.LINK_GOTO, page=0, to=fitz.Point(22, 43))
            boxes = a.search_for(name)
            links = [(r, dict(to)) for r in boxes]
            for j, box in enumerate(boxes):
                found = adapter.aligned_citation(a.rect, box, src, dest, links, to)
                check(found is not None and abs(found.tl-b.search_for(translated)[j].tl) < .2,
                      "preserve repeated figure or table links after a line break")
            for untrusted in (links[1:], links+links[1:], [(boxes[0], dict(to, to=fitz.Point(32, 23))), links[1]]):
                check(adapter.aligned_citation(a.rect, boxes[1], src, dest, untrusted, to) is None,
                      "reject missing or conflicting anchors for moved figures")
            p = doc.new_page(width=480, height=660)
            p.insert_text((255, 151), translated+".", fontsize=10, fontname="china-s")
            single = adapter.page_text_regions(p, fitz, 0)
            same = [adapter.aligned_citation(p.rect, r, src, single, links, to) for r in boxes]
            check(sum(hit is not None for hit in same) == 1 and
                  abs(same[0].tl-p.search_for(translated)[0].tl) < .2,
                  "one shared reference gets exactly one link to its verified target")
            for wrong in (links[:1], links + links[:1], [links[0], (boxes[1], dict(to, page=1))]):
                check(all(adapter.aligned_citation(p.rect, r, src, single, wrong, to) is None for r in boxes),
                      "never combine links with missing or inconsistent original targets")
    with fitz.open() as doc:
        for xs in ((30, 240), (174, 349)):
            p = doc.new_page(width=480, height=360)
            for x, y in zip(xs, (80, 134)):
                p.insert_text((x, y), "(17,42)", fontsize=10)
        a, b = doc[0], doc[1]
        src, dest = adapter.page_text_regions(a, fitz, 0), adapter.page_text_regions(b, fitz, 0)
        to = dict(kind=fitz.LINK_GOTO, page=0, to=fitz.Point(21, 22))
        boxes = a.search_for("17")
        hits = [(r, dict(to)) for r in boxes]
        missing = adapter.translated_region(fitz, a.rect, boxes[1], src, dest, None)
        check(missing is None, "asymmetric nearest positions")
        safe = adapter.aligned_citation(a.rect, boxes[1], src, dest, hits, to)
        check(safe is not None and abs(safe.tl-b.search_for("17")[1].tl) < .2, "same repeated destination")
        for bad in (hits[1:], hits+hits[:1], [(boxes[0], dict(to, page=1)), hits[1]],
                    [(boxes[0], dict(to, to=fitz.Point(15, 10))), hits[1]]):
            check(adapter.aligned_citation(a.rect, boxes[1], src, dest, bad, to) is None,
                  "unverified repeated citation")
        check(adapter.aligned_citation(a.rect, boxes[1], src, (dest[0], dest[1], {}), hits, to) is None,
              "changed number of repetitions")
    with fitz.open() as doc:
        for text, x in (("A"*40+"(18)"+"B"*4, 20),
                        ("A"*4+"(18)"+"B"*40, 20), ("(18)", 44)):
            doc.new_page(width=480, height=360).insert_text((x, 80), text, fontsize=10)
        a, b, c = (doc[k] for k in range(3))
        src, dest, cut = [adapter.page_text_regions(p, fitz, 0) for p in (a, b, c)]
        box, goal = a.search_for("18")[0], b.search_for("18")[0]
        to = dict(kind=fitz.LINK_GOTO, page=0, to=fitz.Point(5, 91))
        hits = [(box, to)]
        check(adapter.translated_region(fitz, a.rect, box, src, dest, None) is None, "wide column")
        found = adapter.aligned_citation(a.rect, box, src, dest, hits, to)
        check(found is not None and abs(found.tl-goal.tl) < .2, "single citation within both lines")
        check(adapter.aligned_citation(a.rect, box, src, cut, hits, to) is None, "different column")
        check(adapter.aligned_citation(a.rect, box, src, dest, hits+hits, to) is None, "ambiguous origin")


def check_line_breaks():
    with fitz.open() as document:
        page = document.new_page()
        page.insert_text((55, 60), "从式1  由方程式2可知  模式3  形式4  证实了式5", fontname="china-s", fontsize=10)
        page.insert_text((55, 80), "见", fontname="china-s", fontsize=10)
        page.insert_text((66, 80), "eqs. 6 and 7, freq. 8", fontsize=10)
        groups = adapter.page_text_regions(page, fitz, 0)[2]
        check({k[2] for k in groups if k[0] == "equation"} == {"1", "2", "5", "6"},
              "abbreviated equation references require context")
    # The source caption and body citation refer to the same illustration.
    # If the body was translated in a different column, it must not give
    # the caption or a neighbour an unexpected link.
    with fitz.open() as document:
        src = document.new_page(width=400, height=360)
        src.insert_text((40, 54), "FIGURE 9", fontsize=10)
        src.insert_text((40, 72), "Example", fontsize=10)
        src.insert_text((110, 174), "See Figure 9 for the full set.", fontsize=10)
        dest = document.new_page(width=400, height=360)
        dest.insert_text((40, 54), "图9  示例", fontname="china-s", fontsize=10)
        dest.insert_text((58, 157), "见图9。", fontname="china-s", fontsize=10)
        src, dest = document[0], document[1]
        original = adapter.page_text_regions(src, fitz, 0)
        translated = adapter.page_text_regions(dest, fitz, 0, {}, src.rect)
        hit = src.search_for("Figure 9")[-1]
        bound = adapter.translated_region(fitz, src.rect, hit, original, translated, None)
        check(bound is not None and bound.y0 > 130 and dest.get_textbox(bound).strip() == "图9",
              "pair the body reference with its own label, not the caption")
        for caption in ("FIGURE 91", "FIGURE 9B", "SUPPLEMENTARY FIGURE 9", "USE FIGURE 9"):
            page = document.new_page(width=400, height=360)
            page.insert_text((40, 54), caption, fontsize=10)
            page.insert_text((110, 174), "See Figure 9 for full text.", fontsize=10)
            original = adapter.page_text_regions(page, fitz, 0)
            check(adapter.translated_region(fitz, page.rect, hit, original, translated, None) is None,
                  "reject nonmatching captions")
    uri = "https://example.org/data/collection.pdf"
    scheme = "https://"
    with fitz.open() as document:
        src = document.new_page(width=440, height=310)
        src.insert_text((198, 88), scheme, fontsize=10)
        src.insert_text((45, 102), uri[len(scheme):], fontsize=10)
        src.insert_text((150, 183), "Figure 4B", fontsize=10)
        target = document.new_page(width=440, height=310)
        target.insert_text((162, 88), uri[:17], fontsize=10)
        target.insert_text((45, 102), uri[17:], fontsize=10)
        target.insert_text((192, 182), "图", fontname="china-s", fontsize=11)
        target.insert_text((45, 196), "4B", fontsize=10)
        src, target = document[0], document[1]
        original = adapter.page_text_regions(src, fitz, 0)
        tails = {}
        dest = adapter.page_text_regions(target, fitz, 0, tails, src.rect)
        hit = src.search_for(uri[len(scheme):])[0]
        pair = adapter.wrapped_web_regions(fitz, src.rect, hit, original, dest, uri)
        check(len(pair) == 2 and "".join(target.get_textbox(b).strip() for b in pair)
              == uri[len(scheme):], "reflowed link after separate scheme")
        for malformed in (uri.replace("https", "http"), uri+"x", uri.replace("example", "examples")):
            check(not adapter.wrapped_web_regions(fitz, src.rect, hit, original, dest, malformed),
                  "changed address must not become clickable")
        wrong = (dest[0].replace("https:", "other:"), dest[1], {})
        check(not adapter.wrapped_web_regions(fitz, src.rect, hit, original, wrong, uri),
              "no transfer across different schemes")
        changed = [r + (0, -50, 0, -50) if i < len(scheme) else r for i, r in enumerate(original[1])]
        check(not adapter.wrapped_web_regions(fitz, src.rect, hit, (original[0], changed, {}), dest, uri),
              "unrelated scheme must not extend a partial address")
        m = src.search_for("Figure 4B")[0]
        head = adapter.translated_region(fitz, src.rect, m, original, dest, None)
        check(head is not None and len(tails) == 1 and tuple(head) in tails, "figure line break")
        check(target.get_textbox(head).strip() == "图"
              and target.get_textbox(tails[tuple(head)][0]).strip() == "4B",
              "two tight figure targets")
        text, boxes = dest[:2]
        for variant in (boxes[:-2]+[r+(0, 48, 0, 48) for r in boxes[-2:]],
                        boxes[:-2]+[r+(196, 0, 196, 0) for r in boxes[-2:]],
                        [boxes[-1]]+boxes):
            marks = {}
            stamp = "X"+text if len(variant) != len(boxes) else text
            list(adapter.figure_regions(stamp, variant, fitz, marks, src.rect))
            check(not marks, "reject large gaps, overprints and wrong columns")
        src.insert_link(dict(kind=fitz.LINK_GOTO, page=0, to=fitz.Point(32, 33), **{"from": m}))
        with fitz.open("pdf", document.tobytes()) as ref, fitz.open() as translated:
            translated.insert_pdf(ref, from_page=1, to_page=1, links=False)
            check(adapter.transfer_links(fitz, ref, translated, {0: 0}, False) == 2, "figure hits")
            with fitz.open("pdf", translated.tobytes()) as result:
                buttons = result[0].get_links()
                check(len(buttons) == 2 and all(v.get("page") == 0
                      and abs(v["to"]-fitz.Point(32, 33)) < .1 for v in buttons),
                      "both fragments have the original destination")


def check_heading_separation():
    from types import SimpleNamespace

    def render(sheet, heading_font="hebo", body_font="helv"):
        sheet.insert_text((48, 80), "Findings in context", fontname=heading_font, fontsize=10)
        sheet.insert_text((48, 91), "The next line must be kept together for translation.",
                          fontname=body_font, fontsize=9)
        top = sheet.search_for("The next")[0].y0
        heading = [48, 71, sheet.search_for("Findings in context")[0].x1, top+1]
        body = [48, top+1.4, 300, 140]
        return heading, body, top

    def trial(heading_font="hebo", body_font="helv", offset=0, duplicate=False):
        with fitz.open() as doc:
            page = doc.new_page()
            heading, body, top = render(page, heading_font, body_font)
            body[0] += offset
            boxes = [SimpleNamespace(xyxy=heading.copy(), cls=1), SimpleNamespace(xyxy=body.copy(), cls=2)]
            if duplicate:
                boxes.append(boxes[-1])
            pred = SimpleNamespace(boxes=boxes, names={1: "title", 2: "plain text"})
            adapter.adjust_heading_rows(page, pred)
            check(boxes[1].xyxy == body and boxes[0].xyxy[:3] == heading[:3], "fixed page coordinates")
            return heading[3], boxes[0].xyxy[3], top

    old, new, start = trial()
    check(80 < new < start <= old and old-new <= 3, "separate adjacent heading and paragraph")
    for old, new, _ in (trial("helv"), trial(body_font="hebo"), trial(offset=14), trial(duplicate=True)):
        check(new == old, "uncertain heading retains original box")


    def segmented(mixed=False, gap=False, complete=False):
        from types import SimpleNamespace as Item
        def word(content, x, y, bold):
            return dict(text=content, bbox=(x, y-6.6, x+26, y+2), origin=(x, y),
                        flags=fitz.TEXT_FONT_BOLD if bold else 0)
        h = dict(bbox=(42, 77, 170, 86), dir=(1.0, 0.0), spans=[
            word("New", 42, 84, True), word(" ", 69, 84, False),
            word("evidence", 72, 84, not mixed)])
        t = dict(bbox=(42, 88, 220, 96), dir=(1.0, 0.0), spans=[
            word("The", 42, 95, False), word("next", 78, 95, False),
            word("sample" if complete else "follow-up", 110, 95, False)])
        page = Item(rotation=0, get_fonts=lambda: [], get_text=lambda *a, **k: {"blocks": [{"lines": [h, t]}]})
        b = [42, 77, 170, 86.2]
        c = [42, 88.85 if gap else 88.1, 226, 120]
        boxes = [Item(xyxy=b.copy(), cls=0), Item(xyxy=c.copy(), cls=1)]
        adapter.adjust_heading_rows(page, Item(names={0: "title", 1: "plain text"}, boxes=boxes))
        check(boxes[1].xyxy == c and boxes[0].xyxy[:3] == b[:3], "only trim the heading")
        return boxes[0].xyxy[3]
    check(84 < segmented() < 86.2, "keep a hyphenated word on the first line")
    check(segmented(True) == segmented(gap=True) == segmented(complete=True) == 86.2,
          "skip mixed headings, unrelated text and large gaps")

    # Hidden bold metadata must not be inferred from a bare font change.
    def adjacent(kind=".B", duplicate=False, same=False):
        from types import SimpleNamespace as Shape
        def row(y, right, name, values):
            spans = [dict(text=t, bbox=(42+i*32, y-6.6, 72+i*32, y+2),
                          origin=(42+i*32, y), flags=0, font=name) for i, t in enumerate(values)]
            return dict(bbox=(42, y-6.6, right, y+2), dir=(1., 0.), spans=spans)
        h = row(62, 94, "Font"+kind, ["Analysis"])
        sub = row(73, 188, "Text" if same else "SmallBold", ["The sample response"])
        body = row(84, 236, "Text", ["First", "observation", "of", "the", "day"])
        data = {"blocks": [{"lines": [h, sub, body]}]}
        page = Shape(rotation=0, get_fonts=lambda: [[0, "", "", "Font"+kind]],
                     get_text=lambda *a, **k: data)
        boxes = [Shape(xyxy=[42, 54, 94, 64.2], cls=0, conf=.97),
                 Shape(xyxy=[42, 74.9, 236, 155], cls=1, conf=.98)]
        if duplicate:
            boxes.append(Shape(xyxy=[43, 66, 180, 74], cls=0, conf=.93))
        pred = Shape(names={0: "title", 1: "plain text"}, boxes=boxes)
        adapter.adjust_heading_rows(page, pred)
        return pred.boxes, boxes
    adjusted, original = adjacent()
    check(len(adjusted) == 3 and adjusted[0].cls == 0 and adjusted[0].xyxy[3] < original[1].xyxy[1],
          "recover a single line between the section title and paragraph")
    for corrected, original in (adjacent(kind=""), adjacent(same=True), adjacent(duplicate=True)):
        check(corrected == original and original[1].xyxy[1] == 74.9,
              "leave ambiguous title font changes alone")


def check_table_note():
    def note(title="Note: Responses are grouped by study", last="period and year.", indent=0):
        def row(x,y,r,value):
            return {"dir":(1.,0.),"bbox":(x,y,r,y+9),
                    "spans":[{"text":value, "font":"Serif", "size":8.}]}
        lines = [row(5,y,210,"Example") for y in (4,22,40,65)]
        lines.extend([row(5,95,223,title),row(5+indent,105,115,last)])
        return adapter.continued_table_note(lines, (0,1,230,119))
    check(note() == 93, "continued note")
    check(note(indent=31) is None and note(last="New item.") is None, "unrelated row")
    check(note("Note: Each item has a separate score.") is None, "complete note")


def check_nested_text():
    from types import SimpleNamespace as Shape
    def align(n=7, right=269.6, extra=False):
        outer = Shape(cls=1, xyxy=[39.4, 44., 270., 325.])
        inner = Shape(cls=1, xyxy=[39., 151., 269.5, 325.4])
        pred = Shape(boxes=[outer, inner], names={1: "plain text", 2: "table"})
        if extra:
            pred.boxes.append(Shape(cls=2, xyxy=[270., 121., 435., 361.]))
        page = Shape(rotation=0, get_text=lambda k: [(247., 165.+i*11., right, 174.+i*11., "text") for i in range(n)])
        adapter.align_nested_text(page, pred)
        return inner.xyxy[2]
    check(align(right=270.) == 271., "enclose clipped letters on repeated rows")
    check(align() == align(3,270.) == align(7,270.,True) == 269.5, "no incidental widening")


def check_caption_bounds():
    from types import SimpleNamespace as Row

    def run(label="Table 2. Distribution by age and occupation", extra=None, rotation=0):
        rows = [dict(bbox=(40., 12., 287., 20.), dir=(1., 0.), spans=[{"text": label}])]
        cap = Row(cls=1, xyxy=[87., 11., 283., 21.])
        pred = Row(names={1:"table_caption", 2:"table"}, boxes=[cap])
        if extra == "adjacent":
            rows.append(dict(bbox=(6., 12., 35., 20.), dir=(1., 0.), spans=[{"text":"TABLE 2"}]))
        if extra in ("border", "collision"):
            top = 20.2 if extra == "border" else 19.5
            pred.boxes.append(Row(cls=2, xyxy=[38., top, 300., 88.]))
        if extra == "column":
            pred.boxes.append(Row(cls=2, xyxy=[25., 9., 74., 19.]))
        if extra == "row":
            rows.append(dict(bbox=(46., 13., 69., 19.), dir=(1., 0.), spans=[{"text":"N=32"}]))
        if extra == "continued":
            rows.append(dict(bbox=(40., 23., 202., 31.), dir=(1., 0.), spans=[{"text":"in the final report."}]))
            cap.xyxy[3] = 32.
        if extra == "rotated":
            rows[0]["dir"] = (0., 1.)
        page = Row(rotation=rotation, rect=fitz.Rect(0,0,320,320),
                   get_text=lambda *a, **k: {"blocks":[{"lines":rows}]})
        guide = {}
        adapter.extend_table_captions(page, pred, guide)
        if extra == "border":
            check(adapter.restore_cell_spaces(guide, label.replace("by age", "byage")) == label,
                  "preserve printed word boundaries after rejoining a caption")
        return cap.xyxy[::2]

    full, old = [39.5, 287.5], [87., 283.]
    check(run() == full and run(extra="continued") == full, "whole table label")
    check(run("Count by month and instrument", "adjacent") == full, "separate table label")
    check(run("A line without an explicit label") == old, "unlabelled row")
    check(all(run(extra=k) == old for k in ("column","row","rotated")), "overlapping table cell")
    check(run(extra="border") == full and run(extra="collision") == old,
          "permit overlap in empty caption padding only")
    check(run(rotation=90) == old, "rotated table caption")


def check_references():
    from types import SimpleNamespace as Item

    def adjust(number="1.   J. Miller, K. Smith", label="References", bold=True, top=85):
        head = dict(bbox=(42, 76, 102, 86), dir=(1.0, 0.0), spans=[
            dict(text=label, origin=(42, 84), flags=fitz.TEXT_FONT_BOLD if bold else 0)])
        row = dict(bbox=(42, top, 180, top+8), dir=(1.0, 0.0), spans=[
            dict(text=number, origin=(42, top+7), flags=0)])
        page = Item(get_text=lambda *a, **k: {"blocks": [{"lines": [head, row]}]})
        title = [42, 76, 102, 86]
        body = [42, 80, 220, 322]
        boxes = [Item(xyxy=title.copy(), cls=0), Item(xyxy=body.copy(), cls=1)]
        adapter.adjust_reference_heading(page, Item(names={0: "title", 1: "plain text"}, boxes=boxes))
        check(boxes[0].xyxy[:3] == title[:3] and boxes[1].xyxy == body,
              "keep the original positions of the text and first entry")
        return boxes[0].xyxy[3]

    check(83 < adjust() < 84 and 84 < adjust(label="REFERENCES AND NOTES", top=87) < 85,
          "do not collect the first author into the reference heading")
    check(adjust("1.") < 84 and adjust("1.2 Results") == 86 and adjust("2. A. Lee") == 86 and
          adjust(label="Reference values") == 86 and adjust(bold=False) == 86 and adjust(top=91) == 86,
          "only trim a bold heading adjacent to the first numbered reference")


def check_fraction_runs():
    lines = ["Survey: The participants (N=100) were assigned to 3 groups: low (group 1, 12/100,",
             "12.0%), medium (group 2, 25/100, 25%), and high (group 3, 63/100, 63.0%).",
             "Our next finding was also checked by independent reviewers and repeated again."]
    tail = " " + lines[2] + " Scores are shown in {v2}."
    original = " ".join(lines[:2]) + tail
    damaged = ("Survey: The participants (N{v1}) were assigned to groups: low (group 1, 12/ . %), "
               "medium (group / %), and high (group / . %).") + tail
    with fitz.open() as doc:
        page = doc.new_page()
        for i, row in enumerate(lines):
            page.insert_text((42, 54+14*i), row, fontsize=10)
        guide = {}
        adapter.record_decimal_blocks(guide, page)
        check(adapter.restore_fraction_run(guide, damaged) == original,
              "restore printed counts with percentages, keep later formulas untouched")
        for other in (original, damaged.replace("12/", "42/"), damaged.replace("low", "low{v3}"),
                      damaged.replace("finding", "result"), damaged.replace("{v1}", "{v4}"),
                      damaged.replace("medium", "mild"), damaged.replace("{v2}", "{v1}")):
            check(adapter.restore_fraction_run(guide, other) == other,
                  "never infer values, erase other formulas or repair without both anchors")
        adapter.record_decimal_blocks(guide, page)
        check(adapter.restore_fraction_run(guide, damaged) == damaged,
              "reject ambiguous sample-size paragraphs")


def check_decimal_text():
    rows = ["The two sets of estimates were checked against the initial",
            "observations. The order of the measurements is important.",
            "In particular, the observed values were",
            "0.256, 0.031, 0.912, 0.143, and 0.020 in the original series.",
            "The later measurements were kept separate from these data.",
            "These values were each checked by a second reviewer."]
    original = " ".join(rows)
    values = "0.256, 0.031, 0.912, 0.143, and 0.020"
    reordered = "0 031, 0 256, 0 912, 0 143, 0 020 . . . . and ."
    damaged = original.replace(values, reordered)
    with fitz.open() as document:
        page = document.new_page()
        for i, row in enumerate(rows):
            page.insert_text((42, 54+14*i), row, fontsize=10)
        guide = {}
        adapter.record_decimal_blocks(guide, page)
        check(adapter.restore_decimal_order(guide, damaged) == original,
              "restore decimals and their original ordering from the single PDF block")
        for other in (damaged.replace("031", "030"), damaged.replace("143", "143{v1}"),
                      damaged.replace("0 256,", "0 256"), damaged.replace("later", "earlier")):
            check(adapter.restore_decimal_order(guide, other) == other,
                  "do not infer or replace missing text or move a protected marker")
        incomplete = dict(guide)
        incomplete.update((i, None) for i in range(255))
        check(adapter.restore_decimal_order(incomplete, damaged) == damaged,
              "do not use an incomplete decimal index")
        other_page = document.new_page()
        for i, row in enumerate(rows):
            other_page.insert_text((42, 54+14*i), row.replace("0.256", "0.265"), fontsize=10)
        adapter.record_decimal_blocks(guide, other_page)
        check(adapter.restore_decimal_order(guide, damaged) == damaged,
              "ambiguous blocks are never substituted")


def check_definitions():
    from types import SimpleNamespace
    rect = 30, 60, 326, 168

    def trial(change=""):
        lines = []

        def put(text, a, y, r):
            span = {"text": text, "alpha": 255, "flags": 0, "char_flags": 16,
                    "font": "Book", "size": 9.0}
            lines.append({"dir": (1.0, 0.0), "wmode": 0, "bbox": (a, y, r, y + 8),
                          "spans": [span]})

        for i in range(3):
            y = 75 + i * 25
            if i or change != "label":
                put("Method", 32, y, 85)
            put("The authors used an additional bench" + ("-" if change == "hard" else "\xad"),
                122, y, 317)
            put("mark to test this effect" + ("" if change == "open" and not i else "."),
                145 if change == "offset" and not i else 130, y + 10, 228)
        if change == "overlap":
            put("Other", 237, 84, 262)
        page = SimpleNamespace(rotation=90 if change == "turn" else 0,
                               get_text=lambda *args, **kw: {"blocks": [{"lines": [v]} for v in lines]})
        return adapter.definition_rows(page, rect)

    good = trial()
    check(len(good) == 3 and all("bench\xad mark" in s for _, s in good), "definitions retain source")
    for why in ("label", "hard", "open", "offset", "overlap", "turn"):
        check(not trial(why), "ambiguous definition row " + why)


def check_wrapped_labels():
    from types import SimpleNamespace as Row

    def trial(change=""):
        def line(s, a, y, r):
            return {"dir": (1., 0.), "wmode": 0, "bbox": (a, y, r, y+8),
                    "spans": [{"text": s, "font": "Book", "size": 8, "flags": 4,
                               "alpha": 255, "char_flags": 8}]}

        blocks = []
        for top in [80, 155]:
            text = ["Workers with fewer than three years of",
                    "experience selected the ‘occa\xad",
                    "sional use’ option and other workers",
                    "selected ‘every day’ for most items."]
            if change == "hard":
                text[1] = text[1].replace("\xad", "-")
            if change == "label":
                text[1] = text[1].replace("‘", "")
            if change == "break":
                text[2] = "Several workers selected"
            if change == "end":
                text[-1] = text[-1][:-1]
            lines = [line(s, 238, top+i*10, 390) for i, s in enumerate(text)]
            if top == 80 and change == "mixed":
                lines[2]["spans"][0]["font"] = "Bold"
            if change == "offset":
                lines[2]["bbox"] = (232, top+20, 390, top+28)
            if change == "overlap":
                blocks.append({"lines": [line("overlap", 122, top+6, 243)]})
            if change == "split":
                blocks.extend([{"lines": lines[:2]}, {"lines": lines[2:]}])
            else:
                blocks.append({"lines": lines})
        page = Row(rotation=90 if change == "rotate" else 0, get_text=lambda *args, **kw: {"blocks": blocks})
        rect = (40, 55, 402, 250)
        pred = Row(names={1: "table", 3: "plain text"}, boxes=[Row(cls=1, xyxy=rect, conf=.85)])
        if change == "second":
            pred.boxes.append(Row(cls=3, xyxy=(259, 82, 311, 104)))
        guide = {}
        adapter.separate_narratives(page, pred, guide)
        if change:
            check(not guide and pred.boxes[0].xyxy == rect, "ambiguous cell retained " + change)
        else:
            joined = [z for z in pred.boxes if z.cls == 3]
            check(len(joined) == 2 and all(z.xyxy[0] > 236 for z in joined), "label stays in its column")
            check(joined[0].xyxy[3] < joined[1].xyxy[1], "label blocks remain separate")
            check(any("‘occa- sional use’" in t for t in guide.values() if t), "whole label in text template")
            area = sum((p.xyxy[2]-p.xyxy[0])*(p.xyxy[3]-p.xyxy[1]) for p in pred.boxes)
            check(abs(area-362*195) < .2, "whole table accounted for")

    for problem in ("", "hard", "label", "break", "offset", "mixed", "split",
                    "overlap", "rotate", "end", "second"):
        trial(problem)


def check_duplicate_edges():
    from types import SimpleNamespace as Row

    def trial(change=""):
        words = [(209, 68+i*11, 252.54, 76+i*11, "boundary") for i in range(7)]
        boxes = [Row(cls=0, xyxy=[65, 61, 251.97, 151]), Row(cls=0, xyxy=[65, 61, 252.22, 151])]
        if change == "another":
            boxes.append(Row(cls=0, xyxy=[252, 80, 307, 116]))
        if change == "column":
            words.append((252.7, 84, 290, 92, "value"))
        if change == "one":
            boxes.pop()
        if change == "short":
            words = words[:3]
        if change == "outlier":
            words[4] = (209, 112, 259, 120, "boundary")
        if change == "nest":
            boxes[0].xyxy[1] -= 10
        page = Row(rotation=90 if change == "rotate" else 0, rect=Row(width=510),
                   get_text=lambda k: words)
        pred = Row(names={0: "plain text"}, boxes=boxes)
        snapshot = [q.xyxy[:] for q in boxes]
        adapter.align_duplicate_edges(page, pred)
        if change:
            check(snapshot == [q.xyxy for q in boxes], "ambiguous duplicate retained " + change)
        else:
            check([q.xyxy[2] for q in boxes] == [253.22]*2, "matching justified edges")
            check(all(q.xyxy[:2]+q.xyxy[3:] == a[:2]+a[3:] for q, a in zip(boxes, snapshot)),
                  "duplicate box only changes right edge")
            adapter.align_duplicate_edges(page, pred)
            check([q.xyxy[2] for q in boxes] == [253.22]*2, "duplicate correction is idempotent")

    for why in ("", "one", "another", "rotate", "column", "short", "outlier", "nest"):
        trial(why)


def check_question_rows():
    from types import SimpleNamespace as Row

    def trial(change=""):
        def line(value, left, top, right):
            bbox = (left, top, right, top + 8)
            span = {"text": value, "font": "Book", "size": 8, "bbox": bbox,
                    "flags": 4, "alpha": 255, "char_flags": 16}
            return {"dir": (1., 0.), "wmode": 0, "bbox": bbox, "spans": [span]}

        blocks, paths = [], []
        for i in range(4):
            y = 65 + 30 * i
            if i == 3:
                a, b = "Please describe any hobbies that you have", "taken up recently."
            else:
                a, b = "How often have you participated in a", "community project?"
            if i == 0:
                if change == "two":
                    b = "What project?"
                if change == "end":
                    a += "?"
                if change == "fragment":
                    b = b[:-1]
                if change == "rule":
                    paths.append({"rect": (56, y + 8.5, 416, y + 9)})
                if change == "dot":
                    paths.append({"rect": (242, y + 8.5, 242.3, y + 8.8)})
                if change == "busy":
                    paths = [{"rect": (56, 20, 400, 21)}] * 12001
                if change == "nearby":
                    blocks.append({"lines": [line("some other text", 70, y + 4, 250)]})
            start = 246 if i == 0 and change == "column" else 225
            u = line(a, start, y, 406)
            v = line(b, start, y + 10, 310)
            lines = [line("Topic", 130, y, 180), u, v]
            if i == 0:
                if change == "bold":
                    v["spans"][0]["font"] = "Bold"
                if change == "hidden":
                    v["spans"][0]["alpha"] = 0
                if change == "split":
                    blocks.extend([{"lines": [u]}, {"lines": [v]}])
                    continue
                if change == "longer":
                    lines.insert(1, line("in the same cell", start, y - 10, 340))
                if change == "gap":
                    v["spans"] = [line("community ", start, y + 10, 268)["spans"][0],
                                  line("project?", 285, y + 10, 310)["spans"][0]]
            blocks.append({"lines": lines})
        page = Row(rotation=90 if change == "rotated" else 0,
                   get_text=lambda *args, **kw: {"blocks": blocks}, get_cdrawings=lambda: paths)
        rect = (40, 50, 416, 190)
        pred = Row(names={1: "table", 3: "plain text"}, boxes=[Row(cls=1, xyxy=rect, conf=.86)])
        if change == "collision":
            pred.boxes.append(Row(cls=3, xyxy=(240, 65, 311, 80)))
        guide = {}
        adapter.separate_narratives(page, pred, guide)
        if change:
            check(not guide and pred.boxes[0].xyxy == rect, "ambiguous question retained " + change)
        else:
            joined = [z.xyxy for z in pred.boxes if z.cls == 3]
            check(len(joined) == 4 and all(a == 224 and c == 416 for a, _, c, _ in joined),
                  "wrapped questions stay in right column")
            check(all(u[3] < v[1] for u, v in zip(joined, joined[1:])), "survey rows remain separate")
            check(any("in a community project?" in t for t in guide.values()), "whole question restored")
            check(any("have taken up recently." in t for t in guide.values()), "imperative in survey")
            area = sum((z.xyxy[2] - z.xyxy[0]) * (z.xyxy[3] - z.xyxy[1]) for z in pred.boxes)
            check(abs(area - 376 * 140) < .2, "question table area retained")

    for problem in ("", "two", "end", "fragment", "rule", "dot", "busy", "nearby", "column",
                    "bold", "hidden", "split", "longer", "gap", "rotated", "collision"):
        trial(problem)


def check_table_quotes():
    check_question_rows()
    check_duplicate_edges()
    check_wrapped_labels()
    check_definitions()
    from types import SimpleNamespace as Row
    left = 126
    rect = (30, 48, 417, 300)
    first = '"We walked through the park under tall trees to watch the children'
    second = 'play a new game together after school."'
    template = first + " " + second

    def bullets(indent=10, marker="•", intruder=False):
        boxes = []
        for j in range(3):
            y = 65 + 30*j
            def line(left, y, right, text):
                return dict(bbox=(left, y, right, y+9), spans=[dict(text=text)], dir=(1., 0.), wmode=0)
            boxes.append(line(32, y, 408, marker+"  "+first))
            boxes.append(line(32+indent, y+10, 192, second))
            if intruder:
                boxes.append(line(202, y+10, 300, "other cell"))
        page = Row(rotation=0, get_text=lambda *a, **k: {"blocks": [{"lines": boxes}]})
        return adapter.narrative_rows(page, rect)
    check(len(bullets()) == 3 and not bullets(0) and not bullets(35)
          and not bullets(marker="") and not bullets(intruder=True),
          "combine a hanging quotation only within a clear single-column list")

    def adjacent_quote(indent=0, gap=0, code="1P30", suffix="\u00ad", last="2P31"):
        rows = [
            (65, 402, "“We were interested in the new plans for the regional network"),
            (75, 280, "that would help the researchers during their work” "+code+"“"),
            (85+gap, 401, "...how will we plan the next meeting with the research grou"+suffix),
            (95+gap, 251, "ps in other countries during the following year...” "+last),
            (119, 409, "“We reviewed all the changes to the project at our last meeting"),
            (129, 225, "and discussed another plan for the summer.” 3P04"),
        ]
        boxes = [dict(bbox=(left+(indent if j in (2,3) else 0), y, right, y+9),
                      spans=[dict(text=t)], dir=(1., 0.), wmode=0) for j,(y,right,t) in enumerate(rows)]
        page = Row(rotation=0, get_text=lambda *a, **k: {"blocks": [{"lines": boxes}]})
        return [text for _, text in adapter.narrative_rows(page, rect)]
    cells = adjacent_quote()
    check(len(cells)==3 and cells[0].endswith("1P30“") and cells[1].startswith("...how")
          and cells[1].endswith("2P31") and "1P30" not in cells[1]
          and "grou\u00ad ps in other countries" in cells[1],
          "preserve distinct attributions even with a hanging quote and soft hyphen")
    check(not adjacent_quote(indent=4) and not adjacent_quote(gap=5)
          and not adjacent_quote(code="12") and not adjacent_quote(last="")
          and not adjacent_quote(suffix="-"), "never join unverified adjacent responses")

    def trial(change=None, size=3):
        with fitz.open() as doc:
            page = doc.new_page()
            for n in range(size):
                y = 80 + n * 47
                page.insert_text((40, y), "Other column", fontsize=9)
                a = first if change != "formula" or n else first.replace("under", "a=b")
                b = second.rstrip('"') if change == "short" and not n else second
                page.insert_text((left, y), a + "\n" + b, fontsize=10, lineheight=1.42)
            if change == "overprint":
                page.insert_text((208, 80), "Do not join", fontsize=7)
            if change == "rotated":
                page.set_rotation(90)
            spans = adapter.narrative_rows(page, rect)
            pred = Row(boxes=[Row(cls=3, xyxy=rect, conf=.9)], names={3: "table", 5: "plain text"})
            if change == "overlap":
                pred.boxes.append(Row(cls=5, xyxy=(125, 69, 245, 82)))
            guide = {}
            adapter.separate_narratives(page, pred, guide)
            if not change and size == 3:
                check([s for _, s in spans] == [template]*3, "whole quoted cells")
                check(len([b for b in pred.boxes if b.cls == 5]) == 3, "separate quotation regions")
                check(all(b.xyxy[0] >= left-1 for b in pred.boxes if b.cls == 5), "other columns unchanged")
                area = sum((b.xyxy[2]-b.xyxy[0]) * (b.xyxy[3]-b.xyxy[1]) for b in pred.boxes)
                check(abs(area - (rect[2]-rect[0])*(rect[3]-rect[1])) < .2, "full table retained")
                check(adapter.restore_cell_spaces(guide, template.replace(" ", "")) == template, "cell spaces")
            else:
                check(not guide and pred.boxes[0].xyxy == rect, "ambiguous table unchanged")

    with fitz.open() as doc:
        page = doc.new_page()
        text = "\n".join(first + "\n" + second + " 1P" + str(i+1) for i in range(3))
        page.insert_text((left, 80), text, fontsize=10, lineheight=1.42)
        check([s for _, s in adapter.narrative_rows(page, rect)] ==
              [template + " 1P" + str(i+1) for i in range(3)], "adjacent speakers stay in separate cells")

    trial()
    trial(size=2)
    for test in ("formula", "short", "overprint", "rotated", "overlap"):
        trial(test)
    guide = {}
    adapter.record_cell_spaces(guide, template.replace("children", "[children]"))
    marked = template.replace("children", "{v9}children{v12}")
    compact = marked.replace(" ", "")
    check(adapter.restore_cell_spaces(guide, compact) == marked, "layout marker identity")
    for other in (compact+"!", compact.replace("v9", "a9"), compact.replace("children", "people")):
        check(adapter.restore_cell_spaces(guide, other) == other, "unknown template unchanged")
    adapter.record_cell_spaces(guide, template.replace("children", "[children]").replace("We ", "We"))
    check(adapter.restore_cell_spaces(guide, compact) == compact, "ambiguous spacing unchanged")


def check_outline_text():
    titles = ["Study in\u00a0June", "Cross-\u00adsection", "Line\x06break",
              "Section (2) \\ [a] %", "术语与符号 𝜷"]
    with fitz.open() as book:
        book.new_page()
        book.new_page()
        book.set_toc([[1, "First", 1]] + [[1, str(i), 2] for i in range(len(titles))])
        for xref, title in zip(book.get_outline_xrefs()[1:], titles):
            book.xref_set_key(xref, "Title", "<FEFF" + title.encode("utf-16-be").hex() + ">")
        stream = book.tobytes()
    with fitz.open("pdf", stream) as src, fitz.open() as dst:
        check([r[1] for r in src.get_toc()[1:]] == titles, "source outline strings")
        dst.new_page(width=src[1].rect.width * 2)
        check(adapter.chapter_links(src, dst, fitz, {1: 0}) == len(titles), "selected outline")
        with fitz.open("pdf", dst.tobytes()) as result:
            check(result.get_toc() == [[1, t, 1] for t in titles], "round trip of Unicode titles")
            check(all(x[3]["kind"] == fitz.LINK_GOTO for x in result.get_toc(False)), "local bookmarks only")
        check([r[1] for r in src.get_toc()[1:]] == titles, "source outline unchanged")
        with fitz.open() as copied:
            copied.new_page()
            copied.new_page()
            copied.set_toc(src.get_toc())
            before = [row[3]["to"] for row in copied.get_toc(False)]
            adapter.chapter_links(src, copied, fitz, {0: 0, 1: 1})
            with fitz.open("pdf", copied.tobytes()) as result:
                check(result.get_toc() == src.get_toc(), "existing Unicode outline")
                check([r[3]["to"] for r in result.get_toc(False)] == before, "outline destinations intact")
            modified = src.get_toc()
            modified[0][1] = "Changed by the author"
            copied.set_toc(modified)
            saved = copied.get_toc()
            check(not adapter.chapter_links(src, copied, fitz, {0: 0, 1: 1})
                  and copied.get_toc() == saved, "unrelated edits are not replaced")


def run(path, alternate):
    source_hash = digest(path)
    check_wrapped_url()
    check_line_breaks()
    check_repeated_citation()
    check_heading_separation()
    check_table_quotes()
    check_decimal_text()
    check_fraction_runs()
    check_references()
    check_caption_bounds()
    check_nested_text()
    check_table_note()
    check_outline_text()
    guards = ["repeated-citation", "wrapped-url", "wrapped-label", "heading", "table-quotes", "outline-text"]
    for scheme in ("http://", "https://", "HTTPS://"):
        check(adapter.web_address(scheme + "example.org/a.pdf?x=1&y=2#p=4"), "ordinary web address")
    rejected = ["", None, "#page=2", "file:///local.pdf", "mailto:qg@example.org",
                "https://reader@example.org", "http://example.org:0/a", "http://example.org:65536/",
                "http://example.org/a b", "http://example.org/\na", "https://example.org/" + "x"*2048]
    check(not any(adapter.web_address(u) for u in rejected), "unexpected URI")
    guards.append("uri")
    with fitz.open(path) as pdf:
        seq = {i:i for i in range(len(pdf))}
        for bad in ({"kind":fitz.LINK_LAUNCH}, {"kind":fitz.LINK_GOTOR}, {"kind":fitz.LINK_NAMED},
                    {"kind":fitz.LINK_GOTO,"page":4}, {"kind":fitz.LINK_GOTO,"page":1,"to":None},
                    {"kind":fitz.LINK_GOTO,"page":1,"to":fitz.Point(-20,63)},
                    {"kind":fitz.LINK_GOTO,"page":2,"to":fitz.Point(20,345)},
                    {"kind":fitz.LINK_GOTO,"page":1,"to":fitz.Point(20,float("nan"))}):
            check(adapter.link_target(pdf,fitz,bad,seq) is None, "unusable destination")
        guards.append("destination")
        with fitz.open(alternate) as test:
            first = pdf[0]
            text = adapter.page_text_regions(first,fitz,0)
            box = first.get_links()[0]["from"]
            for n, condition in enumerate(("changed","duplicate","ungrouped","far")):
                layout = adapter.page_text_regions(test[n],fitz,0)
                rect = adapter.translated_region(fitz,first.rect,box,text,layout,None)
                check(rect is None,condition+" should not get a link")
                guards.append(condition)
    with TemporaryDirectory(dir=path.parent) as tmp:
        folder = Path(tmp).resolve()
        target = folder / "mono.pdf"
        def reset(size=4, rotate=None, zoom=None):
            with fitz.open(path) as pdf, fitz.open() as doc:
                doc.insert_pdf(pdf,from_page=0,to_page=size-1,links=False)
                if rotate is not None:
                    doc[rotate].set_rotation(90)
                if zoom is not None:
                    doc[zoom].set_cropbox(fitz.Rect(0,0,300,300))
                doc.save(target)
            return digest(target)

        def restore(source=path, stamp=None):
            adapter.restore_navigation(source,stamp or adapter.source_stamp(source),"",folder,"mono")

        original = reset()
        restore(stamp=(0,0,0,0))
        check(original == digest(target), "changed source must skip the pass")
        guards.append("source")
        with patch.object(fitz.Document,"save",side_effect=RuntimeError("simulated write failure")) as op:
            restore()
            check(op.called and original == digest(target), "failed save must preserve the target")
        guards.append("write")
        fewer = reset(size=3)
        restore()
        check(fewer == digest(target), "different page counts")
        guards.append("length")
        for which in ("rotate", "zoom"):
            reset(**{which:2})
            restore()
            with fitz.open(target) as verified:
                check(not verified[2].get_links(), "changed frame")
                for pg in (verified[0],verified[1],verified[3]):
                    links = pg.get_links()
                    check(len(links)==2 and all(link.get("page") != 2 for link in links), "invalid frame destination")
                check([v[2] for v in verified.get_toc()] == [1,2,4], "invalid chapter")
            guards.append(which)
        for flag in (1,2,32):
            reset()
            hidden = folder / f"hidden-{flag}.pdf"
            with fitz.open(path) as pdf:
                link = pdf[0].get_links()[0]
                pdf.xref_set_key(link["xref"],"F",str(flag))
                pdf.save(hidden)
            restore(hidden)
            with fitz.open(target) as pdf:
                check(len(pdf[0].get_links())==2 and len(pdf[1].get_links())==3, "hidden annotation")
            guards.append(f"hidden-{flag}")
        reset()
        for _ in range(2):
            restore()
            with fitz.open(target) as pdf:
                check([len(pg.get_links()) for pg in pdf] == [3]*4 and len(pdf.get_toc())==4,"duplicate pass")
        guards.append("existing")
    check(source_hash==digest(path), "synthetic source changed")
    return dict(guarded=guards, rejected_uri=len(rejected), adapter=digest(Path(adapter.__file__)),
                test=digest(Path(__file__)))


if __name__ == "__main__":
    print(json.dumps(run(Path(sys.argv[1]),Path(sys.argv[2]))),file=out)
