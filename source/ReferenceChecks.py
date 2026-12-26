"""Offline checks for the PDF reference detector on pinned public papers.

--prepare only obtains absent inputs. --round runs the current layout model
and adapter with no translation engine. Outputs contain counts and coordinates.
"""
from pathlib import Path
import argparse
import hashlib
import importlib.util
import json
import re
import subprocess
import tempfile
from types import SimpleNamespace

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
extra=cache/"bibliography"/"holdout"
papers=src/"lib"/"130"/"names5"
spec=json.loads((src/"ReferenceFixtures.json").read_bytes())
original=json.loads((src/"PaperFixtures.json").read_bytes())
main_papers=("compbiol","plosbio","frontiers","attention")
catalog=json.loads((src/"Catalog.json").read_bytes())
bridge=src/"bridge"/"pdf_stdio.py"
runtime=src/"lib"/"130"/"test"/"Models"/("BabelDOC-"+next(a["Hash"][:12] for a in catalog if a["Id"]=="babel"))

def digest(f):
    return hashlib.sha256(f.read_bytes()).hexdigest()

def inputs(prepare=False):
    if prepare:extra.mkdir(parents=True,exist_ok=True)
    for name,record in [*((name,original[name]) for name in main_papers),*spec.items()]:
        file=(papers if name in original else extra)/(name+".pdf")
        if not file.exists() and prepare:
            data=subprocess.check_output(["curl.exe","-q","-fsSL","--proto","=https","--proto-redir","=https",
                "--max-filesize","24000000","--max-time","90",record["url"]],creationflags=subprocess.CREATE_NO_WINDOW)
            if not data.startswith(b"%PDF-") or hashlib.sha256(data).hexdigest()!=record["sha256"]:
                raise ValueError("Changed public input "+name)
            file.parent.mkdir(parents=True,exist_ok=True)
            with file.open("xb") as dst:dst.write(data)
        if digest(file)!=record["sha256"]:raise ValueError("Input changed "+name)
        yield name,file

def synthetic(mod):
    """Page readings are (left, top, right, bottom, word)."""
    checks=[]
    def build(mark="{}.", count=5, x=2):
        words=[]
        for i in range(1,count+1):
            y=(i-1)*30+3
            words.extend([(x,y,x+7,y+7,mark.format(i)),
                          (18,y,105,y+7,"Rivera JW, Ellis H. A history of transit maps."),
                          (18,y+10,70,y+17,"Journal of Design. (2023) 3:5-10."),
                          (82,y+10,177,y+17,"doi:10.1234/maps."+str(i)),
                          (19,y+20,118,y+27,"PMID: "+str(8912120+i))])
        return words
    def test(name,items,hit=False):
        ok=mod.bibliography((0,0,205,212),items)
        if ok!=hit:raise ValueError("Reference fixture failed "+name)
        checks.append({"name":name,"protected":ok})
    normal=build()
    test("period",normal,True)
    test("parenthesis",build("{})"),True)
    test("bracket",build("[{}]"),True)
    test("reversed storage order",list(reversed(normal)),True)
    test("numbered but within a paragraph",build(x=17))
    test("two citations",build(count=2))
    test("heading in same box",[(1,-12,180,-5,"Research methods")]+normal)
    test("no ordinal",normal[1:5]+normal[6:10]+normal[11:15]+normal[16:20]+normal[21:])
    test("gap in sequence",normal[:10]+normal[15:])
    test("duplicate ordinal",normal[:10]+[(*normal[10][:4],"2.")]+normal[11:])
    test("mixed labels",normal[:10]+[(*normal[10][:4],"[3]")]+normal[11:])
    test("trailing prose",normal+[(18,180,176,190,"The next experiment starts here.")])
    test("trailing conflict notice",normal+[(18,180,178,190,"Conflict of Interest. Published 2020")])
    test("embedded section change",normal+[(18,67,193,74,"Data Availability")])
    test("layout overlaps",[(x,y%30,r,(y%30)+7,s) for x,y,r,b,s in normal])
    test("no year",[(*w[:4],w[4].replace("2023","in press")) for w in normal])
    test("no publication identifiers",[(*w[:4],w[4].replace("PMID","Page").replace("10.1234/","13.44")) for w in normal])
    test("numbered statements with citations",[(*w[:4],w[4].replace("Rivera JW, Ellis H.","We compared all regions.")) for w in normal])
    test("only one item has a stable ID",normal[:5]+[(*w[:4],w[4].replace("PMID","Page").replace("10.1234/","13.44")) for w in normal[5:]])
    test("year missing in middle",normal[:12]+[(*normal[12][:4],"Journal of Design. 3:5-10.")]+normal[13:])
    test("numbered table",[(x,y,r,b,"Region North") if "Rivera" in text else (x,y,r,b,text.replace("PMID","Total").replace("10.1234/","46.")) for x,y,r,b,text in normal])
    return checks

def measure(folder,file):
    # Executed by the already installed, isolated runtime. Importing the
    # filter installs its standard socket audit hook before any PDF is read.
    handle=importlib.util.spec_from_file_location("reference_filter",file)
    mod=importlib.util.module_from_spec(handle)
    handle.loader.exec_module(mod)
    mod.emit=lambda *args,**kwargs: None  # Do not save document samples in the log.
    import pymupdf as pdf
    controls=synthetic(mod)
    output={"bridge":digest(file),"controls":controls,"papers":[]}
    model,_=mod.engine()
    class Capture(mod.ReferenceLayout):
        def protect(self,page,pred):
            first=self.protected
            super().protect(page,pred)
            amount=self.protected-first
            if amount:
                selected=[list(map(float,b.xyxy)) for b in pred.boxes[:amount]]
                assert all(pred.names[b.cls]=="isolate_formula" for b in pred.boxes[:amount])
                groups.append(dict(page=page.number+1,regions=selected))
    with tempfile.TemporaryDirectory(dir=folder) as temp:
        for name,path in inputs():
            with pdf.open(path) as doc:
                data=mod.inspect_pdf(dict(pages="",direction=1,file=str(path),
                     ocr=str(src.parent/"Resources"/"Ocr")),Path(temp),doc,pdf)
                candidates=data[-1]
                groups=[]
                runner=Capture(model,candidates)
                pages=[SimpleNamespace(page_number=n) for n in sorted(candidates)]
                config=SimpleNamespace(raise_if_cancelled=lambda:None)
                for page,pred in runner.handle_document(pages,doc,config,lambda *args:None):
                    pass
                output["papers"].append(dict(name=name,pages=len(doc),sample=name not in main_papers,
                    sha256=digest(path),candidates=[n+1 for n in sorted(candidates)],groups=groups))
    with (folder/"references.json").open("x",encoding="utf-8") as file_out:
        json.dump(output,file_out,indent=2)

def run(folder):
    if digest(bridge)!=next(r["ScriptHash"] for r in catalog if r["Id"]=="bridge"):
        raise ValueError("Unverified bridge")
    if (runtime/"ready").read_text("utf8").strip()!=next(r["Hash"] for r in catalog if r["Id"]=="babel"):
        raise ValueError("Unverified test installation")
    folder.mkdir(parents=True)
    with (folder/"reference-layout.log").open("xb") as out:
        subprocess.run([str(runtime/"python.exe"),"-I","-B","-u",str(Path(__file__).resolve()),
                        "--worker",str(folder)],cwd=folder,stdin=subprocess.DEVNULL,stdout=out,stderr=out,
                        timeout=600,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
    data=json.loads((folder/"references.json").read_bytes())
    print("PASS",len(data["controls"]),"geometry controls")
    for item in data["papers"]:
        print("PASS",item["name"],item["pages"],"pages",len(item["candidates"]),"candidates",
              sum(len(x["regions"]) for x in item["groups"]),"protected columns")

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    g=p.add_mutually_exclusive_group(required=True)
    g.add_argument("--prepare",action="store_true")
    g.add_argument("--round")
    g.add_argument("--worker",type=Path,help=argparse.SUPPRESS)
    opts=p.parse_args()
    if opts.prepare:print("Verified",len(list(inputs(True))),"inputs")
    elif opts.worker:measure(opts.worker,bridge)
    else:
        if not re.fullmatch("[A-Za-z0-9_-]+",opts.round):p.error("invalid round")
        run(cache/opts.round)
