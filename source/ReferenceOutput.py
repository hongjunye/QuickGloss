"""Check actual protected-column renderings, separately from translation quality.
Only public pinned papers are eligible. A test response changes two headings
and returns the other text unchanged. No app credentials or language models.
"""
import argparse
from collections import Counter
import json
import re
import subprocess
import sys
from threading import Timer
import unicodedata
from ReferenceChecks import cache,src,runtime,catalog,bridge,digest,inputs
from PageChecks import compare,publication_score,glyph_check

def render(where,batch):
    if digest(bridge)!=next(d["ScriptHash"] for d in catalog if d["Id"]=="bridge"):
        raise ValueError("run BridgeAssets.py before testing")
    if (runtime/"ready").read_text("utf8").strip()!=next(d["Hash"] for d in catalog if d["Id"]=="babel"):
        raise ValueError("missing test component")
    sys.path.insert(0,str(runtime))
    import pymupdf as pdf
    paths=dict(inputs())
    control_file=batch/"references.json"
    base=json.loads(control_file.read_bytes())
    if digest(bridge)!=base["bridge"]:raise ValueError("run the matching reference check")
    papers={item["name"]:item for item in base["papers"]}
    where.mkdir(parents=True)
    results=[]
    def heading(x):
        return re.sub(r"\s+","",unicodedata.normalize("NFKC",x))
    with (where/"bridge.log").open("xb") as log,subprocess.Popen(
            [str(runtime/"python.exe"),"-I","-B","-u",str(bridge),"--debug"],cwd=where,
            stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=log,creationflags=subprocess.CREATE_NO_WINDOW) as child:
        def send(msg):
            child.stdin.write((json.dumps(msg,ensure_ascii=True)+"\n").encode("ascii"))
            child.stdin.flush()
        def get():
            while True:
                raw=child.stdout.readline()
                if not raw:raise RuntimeError("Unexpected adapter shutdown")
                msg=json.loads(raw)
                if msg["event"]=="error":raise RuntimeError("PDF adapter failed "+msg["reason"])
                if msg["event"]!="progress":return msg
        timer=Timer(480,child.kill)
        timer.start()
        try:
            for name,selected in [("prisma20",[12,13,14,15]),("meals",[16,17,18]),("attention",[11])]:
                folder=where/name
                folder.mkdir()
                pages={x["page"]:x["regions"] for x in papers[name]["groups"]}
                if set(selected)-pages.keys():raise ValueError("expected additional bibliography regions")
                send(dict(cmd="analyze",file=str(paths[name]),folder=str(folder),direction=1,
                          pages=",".join(map(str,selected)),ocr=str(src.parent/"Resources"/"Ocr")))
                estimate=get()
                if estimate["event"]!="estimate" or estimate["pages"]!=len(selected):raise ValueError("selected pages")
                send(dict(cmd="render",folder=str(folder),output="both"))
                calls=renamed=pmid_requests=0
                while True:
                    event=get()
                    if event["event"]=="done":break
                    if event["event"]!="translate":raise ValueError("unexpected adapter message")
                    value=event["text"]
                    pmid_requests+=int(bool(re.search(r"\bPMID\b",value,re.I)))
                    output=re.sub(r"\bAuthor Contributions\b","作者贡献",value,flags=re.I)
                    output=re.sub(r"\bReferences\b","参考文献",output,flags=re.I)
                    calls+=1
                    renamed+=int(output!=value)
                    send(dict(text=output))
                if event["count"]!=calls:raise ValueError("call count")
                edges=[]
                with pdf.open(paths[name]) as doc,pdf.open(folder/"mono.pdf") as mono,pdf.open(folder/"dual.pdf") as dual:
                    if len(mono)!=len(dual) or len(mono)!=len(selected):raise ValueError("wrong result length")
                    for n,p in enumerate(selected):
                        a,b=doc[p-1],mono[n]
                        labels=heading(b.get_text())
                        regions=[]
                        for coords in pages[p]:
                            def image(page):
                                pix=page.get_pixmap(colorspace=pdf.csRGB,clip=pdf.Rect(coords),annots=False)
                                return pix.width,pix.height,pix.samples
                            diff=compare(image(a),image(b))
                            diff.update(chars=glyph_check(pdf,a,b,pdf.Rect(coords)),review=diff["mad"]>1)
                            regions.append(diff)
                        text=unicodedata.normalize("NFKC",a.get_text(clip=pdf.Rect(pages[p][0])))
                        numbers=[int(t) for t in re.findall(r"(?m)^\s*(?:\[)?(\d{1,3})(?:\]|\.)\s",text)]
                        if not numbers or numbers!=list(range(numbers[0],numbers[-1]+1)):raise ValueError("not consecutive")
                        edges.append(dict(page=p,geometry=regions,identifiers=publication_score(a,b),first=numbers[0],last=numbers[-1],
                            headers=int("参考文献" in labels)+int("作者贡献" in labels)))
                if name=="attention":
                    if calls:raise ValueError("reference-only page sent for translation")
                elif not calls or not renamed or not edges[0]["headers"] or pmid_requests:
                    raise ValueError("check adjacent text transfer")
                for row in edges:
                    for r in row["geometry"]:
                        if r["review"]:
                            print("REVIEW",name,row["page"],"RGB difference",r["mad"],r["chars"],flush=True)
                        if not r["chars"]["exact"] or r["chars"]["max_pt"]>=.5:
                            raise ValueError("reference text or origin changed")
                total=Counter()
                for row in edges:total.update(row["identifiers"])
                results.append(dict(name=name,pages=edges,calls=calls,renamed=renamed,pmid_requests=pmid_requests,
                                    mono=digest(folder/"mono.pdf"),dual=digest(folder/"dual.pdf")))
                print("PASS",name,calls,renamed,edges[0]["headers"],dict(total),flush=True)
            send(dict(cmd="exit"))
            if child.wait(30):raise ValueError("adapter exit code")
        finally:
            timer.cancel()
            if child.poll() is None:child.kill()
    with (where/"render.json").open("x",encoding="utf8") as f:
        json.dump(dict(bridge=digest(bridge),inputs=digest(control_file),results=results),f,indent=2)

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--round",required=True)
    parser.add_argument("--inputs",required=True)
    args=parser.parse_args()
    if not all(re.fullmatch("[A-Za-z0-9_-]+",n) for n in (args.round,args.inputs)):
        parser.error("use a round identifier")
    render(cache/args.round,cache/args.inputs)

