"""Run real offline OCR on synthetic plain, marked, cropped and rotated pages.

python source/ScanChecks.py --round scans
No user profile, Internet connection, translation request or API key.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
from hashlib import sha256
import argparse,json,re,subprocess,sys,time

src=Path(__file__).resolve().parent
base=src/"lib"/"140"

def check(ok,msg):
    if not ok:raise ValueError(msg)
    print("PASS",msg,flush=True)

def render_mixed(pdf,app,source,tmp,text,scan):
    """Render real layout with deterministic stand-in strings, no translation model."""
    import numpy as np
    from threading import Timer
    doc=tmp/"mixed.pdf"
    directory=tmp/"mixed"
    directory.mkdir()
    with pdf.open() as mix,pdf.open(scan) as image,pdf.open(text) as paper:
        mix.insert_pdf(paper,from_page=0,to_page=0)
        mix.insert_pdf(image)
        mix.insert_pdf(paper,from_page=2,to_page=2)
        mix.save(doc,deflate=True)
    command=dict(cmd="analyze",file=str(doc),folder=str(directory),pages="",direction=1,ocr=str(src.parent/"Resources"/"Ocr"))
    args=[str(app/"python.exe"),"-I","-B","-u",str(source),"--debug"]
    with (tmp/"filter.log").open("wb") as log,subprocess.Popen(args,cwd=tmp,creationflags=subprocess.CREATE_NO_WINDOW,
            stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=log) as child:
        def send(data):
            child.stdin.write((json.dumps(data)+"\n").encode("ascii"))
            child.stdin.flush()
        watchdog=Timer(180,child.kill)
        watchdog.start()
        requests=0
        try:
            send(command)
            for line in child.stdout:
                message=json.loads(line)
                if message["event"]=="estimate":
                    check(message["scans"]==1 and message["pages"]==3,"scan between two digital pages")
                    send(dict(cmd="render",folder=str(directory),output="both"))
                elif message["event"]=="translate":
                    requests+=1
                    tags=re.findall(r"\{v\d+\}|</?b\d+>",message["text"])
                    send(dict(text="测试文字用于检查版面。"+"".join(tags)))
                elif message["event"]=="done":
                    send(dict(cmd="exit"))
                    break
                elif message["event"]=="error":
                    # The isolated build log is about to be removed. Keep
                    # the exception class and final frames for diagnosis.
                    trace=(tmp/"filter.log").read_bytes()[-1800:].decode("utf-8","replace")
                    raise RuntimeError(str(message)+"\n"+trace)
            check(child.wait(timeout=10)==0 and requests>2,"layout processed in isolated child")
        finally:
            watchdog.cancel()
            if child.poll() is None:child.kill()
    def gray(p):
        x=p.get_pixmap(colorspace=pdf.csGRAY,annots=False)
        return np.frombuffer(x.samples,np.uint8).reshape(x.height,x.width)
    with pdf.open(doc) as a,pdf.open(directory/"mono.pdf") as b,pdf.open(directory/"dual.pdf") as pair:
        check(len(a)==len(b)==len(pair)==3,"mixed output count and order")
        rows=[]
        for i in range(3):
            old,new,both=gray(a[i]),gray(b[i]),gray(pair[i])
            dark=old<170
            cleared=round(float((dark & (new>240)).sum()/max(1,dark.sum())),5)
            text=b[i].get_text().replace(" ","").replace("\n","")
            rows.append(dict(page=i+1,cleared=cleared,detected="测试" in text))
            print("Mixed",rows[-1],flush=True)
            check(rows[-1]["detected"] and cleared>0.15,"visible replacement page "+str(i+1))
            check(np.array_equal(old,both[:,:old.shape[1]]) and np.array_equal(new,both[:,old.shape[1]:]),"mixed left/right visual match page "+str(i+1))
        return dict(pages=rows,requests=requests)

def run(options):
    catalog=json.loads((src/"Catalog.json").read_text(encoding="utf-8"))
    model=next(d for d in catalog if d["Id"]=="babel")
    bridge=next(d for d in catalog if d["Id"]=="bridge")
    app=options.runtime or src/"lib/130/test/Models"/("BabelDOC-"+model["Hash"][:12])
    app=app.resolve()
    check((app/"ready").read_text("utf-8").strip()==model["Hash"],"matching local runtime")
    sys.path.insert(0,str(app))
    import pymupdf as pdf
    source=src/"bridge"/"pdf_stdio.py"
    check(sha256(source.read_bytes()).hexdigest()==bridge["ScriptHash"],"verified scan filter")
    sample=base/"pdf"/"Scanned.pdf"
    paper=base/"pdf"/"Layout study.pdf"
    payload=dict(runtime=model["Hash"],filter=bridge["ScriptHash"],pages=[])
    out=base/options.round
    out.mkdir(exist_ok=True)
    dest=out/"scans.json"
    if dest.exists():raise FileExistsError(str(dest))
    started=time.monotonic()
    with TemporaryDirectory(dir=out) as directory:
        tmp=Path(directory)
        input_file=tmp/"scans.pdf"
        with pdf.open() as fixture,pdf.open(sample) as scan,pdf.open(paper) as text:
            fixture.insert_pdf(text,from_page=0,to_page=0)
            for _ in range(4):fixture.insert_pdf(scan)
            fixture[2].draw_rect(pdf.Rect(30,43,430,87),color=None,fill=(0,0,0))
            fixture[3].set_cropbox(pdf.Rect(36,0,594,792))
            fixture[4].set_rotation(90)
            fixture.insert_pdf(text,from_page=2,to_page=2)
            # A full image with hidden OCR must not be treated like a digital
            # PDF with a visible caption over a photographic background.
            for mode in (3,0):
                fixture.insert_pdf(scan)
                sheet=fixture[-1]
                sheet.insert_text((54,83),"A journal drawing and numbered illustrations",render_mode=mode)
                sheet.insert_text((123,426),"XX 222",render_mode=mode)
            fixture.insert_pdf(scan)
            sheet=fixture[-1]
            sheet.insert_text((54,67),"HIDDEN SENTENCE BEHIND A COVER",render_mode=3)
            sheet.draw_rect(pdf.Rect(30,43,430,87),color=None,fill=(0,0,0))
            fixture.save(input_file,deflate=True)
        prior=sha256(input_file.read_bytes()).digest()
        command=dict(cmd="analyze",file=str(input_file),folder=directory,pages="",direction=1,ocr=str(src.parent/"Resources"/"Ocr"))
        stdin=json.dumps(command)+'\n'+json.dumps(dict(cmd="exit"))+'\n'
        result=subprocess.run([str(app/"python.exe"),"-I","-B",str(source),"--debug"],cwd=tmp,
            creationflags=subprocess.CREATE_NO_WINDOW,input=stdin.encode("ascii"),capture_output=True,timeout=150)
        if result.returncode:raise RuntimeError(result.stderr.decode("utf-8","replace")[-800:])
        data=[json.loads(s) for s in result.stdout.decode("ascii").splitlines()]
        if not data or data[-1]["event"]!="estimate":
            raise RuntimeError((data[-1].get("reason","no preflight") if data else "no output")+" "+result.stderr.decode("utf-8","replace")[-800:])
        check(data[-1]["scans"]==6 and data[-1]["pages"]==9,"six scanned pages detected in nine-page mixed file")
        check(data[-1]["sample"].count("A journal drawing")==2 and data[-1]["sample"].count("XX 222")==1,"sparse hidden OCR debris excluded only from searchable scan")
        check(not any(x["event"]=="translate" for x in data),"no translation during OCR or estimate")
        check(prior==sha256(input_file.read_bytes()).digest(),"input PDF unmodified")
        with pdf.open(input_file) as a,pdf.open(tmp/"selected.pdf") as b:
            check(len(a)==len(b)==9,"page order and count")
            original=a[1].get_image_info(hashes=True)[0]["digest"]
            for i,label in enumerate(["text","scan","mark","crop","rotate","text","searchable","caption","covered"]):
                left=a[i]
                right=b[i]
                x=left.get_pixmap()
                y=right.get_pixmap()
                same=x.samples_mv==y.samples_mv
                keep=any(image["digest"]==original for image in right.get_image_info(hashes=True))
                payload["pages"].append(dict(page=i+1,label=label,same=same,originalRaster=keep,chars=len(right.get_text().strip())))
                if label=="text":
                    check(same and right.get_text()==left.get_text(),"text and pixels of unscanned page "+str(i+1))
                if label in ("searchable","caption"):
                    check(same and keep and "A journal drawing" in right.get_text(),"original pixels and primary words on "+label)
                    check(("XX 222" in right.get_text())==(label=="caption"),"drawing label filter on "+label)
                if label=="scan":
                    check(keep and same and "72" in right.get_text(),"full scan kept with searchable OCR layer")
                if label in ("mark","crop","rotate"):
                    check(not keep,"guard against unflattened original on "+label)
                if label=="mark":
                    check(max(y.pixel(45,55))<12 and "clinical research report" not in right.get_text().lower(),"opaque mark stays in rendered image and OCR")
                if label=="covered":
                    check(not keep and "HIDDEN SENTENCE" not in right.get_text() and "HIDDEN SENTENCE" not in data[-1]["sample"]
                          and max(y.pixel(45,55))<12,"overlaid scan reprocessed from visible page only")
                if label=="crop":check(y.width==x.width==558,"cropped bounds retained")
                if label=="rotate":check(x.width==y.width==792 and y.height==612,"rotated sheet retains visual bounds")
        payload["render"]=render_mixed(pdf,app,source,tmp,paper,sample)
        if options.repeat_render>1:
            # Every pass starts the actual embedded runtime in a fresh directory.
            # Preserve the first result, even if a later attempt fails.
            results=[payload["render"]]
            proof=out/"repeats.jsonl"
            with proof.open("x",encoding="utf-8") as f:
                f.write(json.dumps(results[0])+"\n")
                f.flush()
                for i in range(1,options.repeat_render):
                    child=tmp/(("混合 页面 " if i%2 else "sample ")+str(i))
                    child.mkdir()
                    item=render_mixed(pdf,app,source,child,paper,sample)
                    f.write(json.dumps(item)+"\n")
                    f.flush()
                    results.append(item)
            payload["repeats"]=len(results)
            check(all(len(r["pages"])==3 and all(p["detected"] and p["cleared"]>0.15 for p in r["pages"])
                      for r in results),"all mixed documents and both output sides verified")
    payload["ms"]=round(1000*(time.monotonic()-started))
    dest.write_text(json.dumps(payload,indent=2)+"\n",encoding="utf-8")

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--round",required=True)
    ap.add_argument("--runtime",type=Path)
    ap.add_argument("--repeat-render",type=int,choices=range(1,51),default=1)
    opt=ap.parse_args()
    if not re.fullmatch("[a-zA-Z0-9-]+",opt.round):ap.error("invalid round")
    run(opt)
