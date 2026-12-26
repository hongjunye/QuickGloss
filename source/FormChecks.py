"""Offline geometry and routing checks on additional public patent scans.

Only the pinned PDFs in FormFixtures.json are read. The isolated adapter gets
two test strings for the cover, never a key, access to a user's papers or a model.
"""
import argparse, hashlib, json, re, subprocess, sys, time
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Timer
from PageChecks import compare_pages, total

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
spec=json.loads((src/"FormFixtures.json").read_bytes())
inputs=cache/"patent-review"

def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def get_inputs():
    inputs.mkdir(exist_ok=True)
    for name,item in spec["items"].items():
        path=inputs/(name+".pdf")
        if not path.exists():
            data=subprocess.check_output(["curl.exe","-fsSL","--proto","=https","--max-time","90",
                                          "--max-filesize","9000000",item["url"]])
            if not data.startswith(b"%PDF-") or hashlib.sha256(data).hexdigest()!=item["sha256"]:
                raise ValueError("Unverified scan "+name)
            with path.open("xb") as f:f.write(data)
        if digest(path)!=item["sha256"]:raise ValueError("Changed scan "+name)
        print("Verified",name,flush=True)

def run(folder,app,source):
    manifest=json.loads((src/"Catalog.json").read_bytes())
    if digest(source)!=next(t["ScriptHash"] for t in manifest if t["Id"]=="bridge"):
        raise ValueError("Unverified bridge")
    sys.path.insert(0,str(app))
    import pymupdf as fitz
    target=folder/"forms.json"
    if target.exists():raise FileExistsError("Use a fresh round")
    folder.mkdir(exist_ok=True)
    args=[str(app/"python.exe"),"-I","-B","-u",str(source),"--debug"]
    data=[]
    with TemporaryDirectory(dir=folder) as tmp, (folder/"stdio.log").open("wb") as log, \
            subprocess.Popen(args,cwd=tmp,creationflags=subprocess.CREATE_NO_WINDOW,stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE,stderr=log) as child:
        def send(msg):
            child.stdin.write((json.dumps(msg)+"\n").encode("ascii"))
            child.stdin.flush()
        def receive():
            while True:
                event=json.loads(child.stdout.readline())
                if event["event"]=="error":raise RuntimeError(event)
                if event["event"]!="progress":return event
        def analyze(path,out,pages=""):
            out.mkdir()
            send(dict(cmd="analyze",folder=str(out),file=str(path),pages=pages,direction=1,
                      ocr=str(src.parent/"Resources"/"Ocr")))
            msg=receive()
            assert msg["event"]=="estimate" and msg["plates"]==len(msg["plate_pages"])
            if msg["form"]:
                assert msg.get("patent") is True
            return msg
        def render(out):
            send(dict(cmd="render",folder=str(out),output="both"))
            calls=0
            while True:
                event=receive()
                if event["event"]=="done":
                    assert calls==event["count"]
                    return calls
                assert event["event"]=="translate"
                calls+=1
                assert isinstance(event.get("rechecked"),bool)
                if calls>1:assert not event["rechecked"]
                body="跨栏摘要应用测试内容检查文字完整性和段落的先后顺序。"
                if calls>2:raise ValueError("unapproved field")
                send(dict(text="题名校验通过" if calls==1 else body*max(1,len(event["text"])//74)+"尾部核验"))
        timer=Timer(360,child.kill)
        timer.start()
        start=time.monotonic()
        try:
            for name,item in spec["items"].items():
                path=inputs/(name+".pdf")
                if digest(path)!=item["sha256"]:raise ValueError("Changed fixture "+name)
                root=Path(tmp)/name
                full=analyze(path,root)
                pages=full["plate_pages"]
                expected=list(range(item["start"],item["end"]+1))
                assert full["pages"]==item["pages"]
                assert set(pages)<=set(expected) and full["form"]<=item["cover"]
                case=dict(name=name,pages=item["pages"],cover=item["cover"],form=bool(full["form"]),
                          initial_cover=item.get("initial_cover"),initial_plates=item.get("initial_plates"),split=item["split"],
                          expected=expected,plates=pages)
                print(name,full["form"],pages,"of",len(expected),flush=True)
                if full["form"]:
                    out=root/"first"
                    first=analyze(path,out,"1")
                    assert first["form"]==1 and first["blocks"]==2 and render(out)==2
                    marks=compare_pages(fitz,path,out/"mono.pdf",out/"dual.pdf",[1])
                    case["single"]=total(marks)
                    with fitz.open(out/"mono.pdf") as translated,fitz.open(path) as original:
                        text=re.sub(r"\s+","",translated[0].get_text(sort=False))
                        assert all(x in text for x in ("题名校验通过","跨栏摘要应用测试内容","尾部核验"))
                        region=fitz.Rect(0,0,original[0].rect.width,original[0].rect.height*.115)
                        case["top_identical"]=translated[0].get_pixmap(clip=region).samples==original[0].get_pixmap(clip=region).samples
                        assert case["top_identical"]
                    assert marks[0]["left"]["mad"]<1 and marks[0]["right"]["mad"]<1
                if pages:
                    out=root/"illustrations"
                    only=analyze(path,out,",".join(map(str,pages)))
                    assert only["plates"]==only["pages"] and not only["sample"].strip()
                    assert only["english"]==only["chinese"]==only["blocks"]==0 and render(out)==0
                    marks=compare_pages(fitz,path,out/"mono.pdf",out/"dual.pdf",pages)
                    case["drawing_checks"]=total(marks)
                    unchanged=0
                    with fitz.open(out/"mono.pdf") as translated,fitz.open(path) as original:
                        for num,n in enumerate(pages):
                            a,b=original[n-1],translated[num]
                            assert marks[num]["left"]["mad"]<1 and marks[num]["right"]["mad"]<1
                            unchanged+=int(a.get_pixmap().samples==b.get_pixmap().samples)
                    case["original_match"]=unchanged
                    if unchanged!=len(pages):raise ValueError("Changed drawing pixels "+name)
                data.append(case)
            # Numbered headers alone must never suppress body text.
            controls=[
                "The report explains the differences between both systems.",
                "本页除了页眉还有需要翻译的正文，请不要跳过。",
                "This narrative belongs to the printed page, including its date.",
                "It is not allowed.",
                "Keep a copy.",
                "All of the values are in milligrams",
                "Do not use a second sheet",
            ]
            example=Path(tmp)/"mixed-header.pdf"
            with fitz.open(src/"lib/140/pdf/Scanned.pdf") as scan,fitz.open() as source_doc:
                for prose in controls:
                    source_doc.insert_pdf(scan)
                    sheet=source_doc[-1]
                    sheet.insert_text((54,62),"U.S. Patent Jan. 25, 2001 Sheet 1 of 4",render_mode=3)
                    sheet.insert_text((54,220),prose,fontsize=9,render_mode=3,fontname="helv" if prose.isascii() else "china-s")
                source_doc.save(example)
            test=analyze(example,Path(tmp)/"negative")
            assert test["pages"]==test["scans"]==len(controls) and not test["form"] and not test["plates"], test["plate_pages"]
            assert all(prose in test["sample"] for prose in controls),"masked a sentence below the masthead"
            send(dict(cmd="exit"))
            assert child.wait(timeout=20)==0
        finally:
            timer.cancel()
            if child.poll() is None:child.kill()
    report=dict(bridge=digest(source),initial=spec["initial"],secondary=spec["secondary"],controls=len(controls),files=data,ms=round(1000*(time.monotonic()-start)))
    with target.open("x",encoding="utf8") as out:json.dump(report,out,indent=2)
    print("Verified",sum(t["pages"] for t in data),"pages",sum(t["form"] for t in data),"forms",
          sum(len(t["plates"]) for t in data),"plates",flush=True)

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    options=parser.add_mutually_exclusive_group(required=True)
    options.add_argument("--prepare",action="store_true")
    options.add_argument("--round")
    parser.add_argument("--runtime",type=Path)
    args=parser.parse_args()
    if args.prepare:get_inputs()
    else:
        if not re.fullmatch("[A-Za-z0-9_-]+",args.round):parser.error("invalid round")
        expected=next(t["Hash"] for t in json.loads((src/"Catalog.json").read_bytes()) if t["Id"]=="babel")
        runtime=args.runtime or src/"lib/130/test/Models"/("BabelDOC-"+expected[:12])
        if (runtime/"ready").read_text("utf8").strip()!=expected:raise ValueError("unverified component")
        run(cache/args.round,runtime.resolve(),src/"bridge"/"pdf_stdio.py")
