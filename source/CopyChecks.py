"""Verify scan selection order, model-output identity and visual invariance.

Only aggregates and digests are exported. Original patents, translated PDFs and
the extracted text stay in local QA storage. The adapter tests run separately.
"""
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"


def check(ok,problem):
    if not ok:raise ValueError("OCR ordering: "+problem)


def sha(p):
    with p.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()


def controls():
    p=src/"bridge/check_order.py"
    r=subprocess.run([sys.executable,str(p)],stdout=subprocess.PIPE,stderr=subprocess.PIPE,
                     timeout=120,creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0),
                     env={**os.environ,"PYTHONPATH":str(cache/"test-babel")})
    check(r.returncode==0,"independent adapter test")
    v=json.loads(r.stdout)
    check(v["adapter"]==sha(p.with_name("pdf_stdio.py")) and v["ordered"]==64 and v["rejected"]==832 and
          len(v["guarded"])==len(set(v["guarded"]))==8,"incomplete adapter controls")
    return v


def records(folder,base):
    rows=[json.loads(l)for l in (folder/"positions.jsonl").read_text("utf-8-sig").split("\n") if l]
    return Counter((r["source"],r["answer"]) for r in rows if r["name"]==base)


def positions(page):
    # Compare original and translated halves. Keep the same glyph, font,
    # rendering mode, scale and origin within a hundredth of a PDF point.
    return Counter((c,g,t["font"],t["type"],round(t["size"],2),round(x,2),round(y,2))
                   for t in page.get_texttrace() for c,g,(x,y),_ in t["chars"])


def inspect(fitz,doc,dual,numbers,targets):
    clips=[]
    singles=lines=0
    found=set()
    for page in doc:
        area=page.rect
        if dual:area.x0=area.width/2
        extracted=page.get_text(clip=area,sort=False)
        text=page.get_textpage(clip=area,flags=fitz.TEXTFLAGS_SEARCH)
        for phrase in targets-found:
            if text.search(phrase):found.add(phrase)
        clips.append("".join(extracted.split()))
        if page.number+1 in numbers:
            rows=[t.strip()for t in extracted.splitlines()if t.strip()]
            lines+=len(rows)
            singles+=sum(len(t)==1 for t in rows)
    output="\n".join(clips)
    hits={t for t in targets if t in output}
    return dict(matched=len(hits),located=len(found),singletons=singles,lines=lines),hits,found


def rendering(fitz,page,dpi):
    pix=page.get_pixmap(dpi=dpi,colorspace=fitz.csRGB,alpha=False,annots=False)
    return hashlib.sha256(pix.samples_mv).hexdigest()


def compare(fitz,original,current,base,pages):
    prior=records(original,base)
    after=records(current,base)
    check(len(prior)>10 and prior==after,"inputs or translations changed in "+base)
    targets={v for _,answer in prior for v in re.findall(r"[\u3400-\u9fff]{8,}",answer)}
    check(len(targets)>100,"insufficient long spans")
    result=dict(targets=len(targets),measured_pages=pages,segments=sum(prior.values()),outputs={})
    for kind,ending in (("single","译文"),("dual","双语对照")):
        name=base+" · "+ending+".pdf"
        f=original/name
        g=current/name
        checks=[]
        with fitz.open(f)as a,fitz.open(g)as b:
            check(len(a)==len(b) and len(pages)==3,"page count")
            first,old,earlier=inspect(fitz,a,kind=="dual",pages,targets)
            last,new,now=inspect(fitz,b,kind=="dual",pages,targets)
            check(old<=new and new==targets and earlier<=now,"lost extracted text or search matches")
            for n in pages:
                left=a[n-1]
                right=b[n-1]
                marks=positions(left)
                check(left.rect==right.rect and marks and marks==positions(right),"changed glyph, style or origin")
                pixels={}
                for dpi in (72,144):
                    h=rendering(fitz,left,dpi)
                    check(h==rendering(fitz,right,dpi),f"changed pixels in {base} {kind} p{n} at {dpi} dpi")
                    pixels[str(dpi)]=h
                checks.append(dict(page=n,marks=sum(marks.values()),pixels=pixels))
            if first["singletons"]>300:
                check(last["singletons"]==0 and last["matched"]>first["matched"] and len(now)>len(earlier),"interleaved lines not recovered")
            else:
                check(first==last,"unaffected document changed")
        result["outputs"][kind]=dict(before=first,current=last,pages=checks,prior_hash=sha(f),hash=sha(g))
    return result


def previous(label):
    batch={"patentpdf":"patent-74","patenthy":"balanced-patents-74"}[label]
    path=cache/batch/(label+".log")
    ids=set(re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",path.read_text("utf-8-sig")))
    check(len(ids)==1,"missing previous PDF run")
    return cache/"results"/ids.pop()
