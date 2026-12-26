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


def run(path, alternate):
    source_hash = digest(path)
    guards = []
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
