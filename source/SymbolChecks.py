"""Real local model + layout checks for mixed numbers, indices and powers.

The PDF embeds a subset of the machine's font for local tests only. Only
original examples, plain text, metrics and hashes belong in the evidence ZIP.
"""
import hashlib
import json
import os
from pathlib import Path
import re
import sys

src = Path(__file__).resolve().parent
cache = src/"lib"/"140"
cases = (
    ("mixed", "The gap was {} inches wide.", (
        "1¼","2½","3¾","4⅐","5⅑","6⅒","7⅓","8⅔","9⅕","10⅖","11⅗","12⅘","13⅙","14⅚","15⅛","16⅜","17⅝","18⅞")),
    ("index", "The label above the line reads {}.", (
        "5 cm²","3 m³","8 mm²","2 km²","7 cm³","10⁻³","10⁻⁵","2×10⁸","5×10⁻⁴",
        "x²","R²","y⁴","H₂O","CO₂","Na⁺","Ca²⁺","Fe³⁺","A₁","A₇","log₁₀","CH₄","SO₄²⁻")),
    ("other", "The panel displayed the value {}.", (
        "1/2","11/2","1/4","3/4","100","1.25","1⁄2","2/3")),
)
holdout = (
    ("mixed", "The second mark was at {} inches.", ("2⅞","14⅝","8⅜","3⅓","1½","7⅖","⅔","½")),
    ("index", "The diagram also uses the notation {}.", (
        "21 mm³","32 km³","16 dm²","10⁶","4×10⁻⁶","e⁻","Cl⁻","N₂","O₂","Li⁺","Cu²⁺","Zn²⁺",
        "v₀","B₁₂","log₂","sin²")),
)
replication = (
    ("mixed", "We read {} inches on the scale.", ("8¾","5⅛","12½","⅜","⅝","2⅙","1⅗","⅚")),
    ("index", "We used {} as a label in the diagram.", (
        "4 m²","20cm²","6.4 mm³","H⁺","K⁺","I⁻","Ag⁺","Na⁺","Mg²⁺","Al³⁺",
        "C₇","T₁","cos²","10⁻¹⁰","3×10⁹","xⁿ")),
)


def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def check(ok, description):
    if not ok:
        raise ValueError("PDF numeric symbols: "+description)


def group_items(group):
    selected = {"initial":cases, "extra":holdout, "replication":replication}[group]
    return [(name, frame.format(token),token) for name,frame,items in selected for token in items]


def prepare(folder, group="initial"):
    tests = group_items(group)
    from reportlab.pdfgen import canvas
    from reportlab.pdfbase.ttfonts import TTFont
    from reportlab.pdfbase import pdfmetrics
    font = Path(os.environ["WINDIR"])/"Fonts"/"times.ttf"
    body = TTFont("NumericBody",str(font))
    check(all(body.face.charToGlyph.get(ord(c)) for _,text,_ in tests for c in text), "font coverage")
    pdfmetrics.registerFont(body)
    path = folder/"numeric-symbols.pdf"
    check(not path.exists(), "use a fresh run folder")
    pdf = canvas.Canvas(str(path),pagesize=(515,640),invariant=True,pageCompression=0)
    for i,(_,text,_) in enumerate(tests):
        if i%8 == 0:
            pdf.setFont("NumericBody",15)
        pdf.drawString(38,580-(i%8)*72,text)
        if i%8 == 7:
            pdf.showPage()
    pdf.save()
    (folder/"inputs.json").write_text(json.dumps(dict(font=sha(font),pdf=sha(path),examples=tests),
                                              ensure_ascii=False,indent=2)+"\n",encoding="utf8")



def extract(fitz, file, n, half=None):
    with fitz.open(file) as doc:
        check(len(doc)==n//8, "fixture page count")
        rows = [""]*n
        for i,page in enumerate(doc):
            flags = fitz.TEXTFLAGS_RAWDICT & ~fitz.TEXT_PRESERVE_IMAGES
            for block in page.get_text("rawdict",flags=flags)["blocks"]:
                for line in block.get("lines",[]):
                    for run in line["spans"]:
                        for glyph in run["chars"]:
                            left, top, right, bottom = glyph["bbox"]
                            if half and (half=='left') != ((left+right)/2 < page.rect.width/2):
                                continue
                            band = round(((top+bottom)/2-55)/72)
                            check(0 <= band < 8, "text outside expected row")
                            rows[8*i+band] += glyph["c"]
        return rows


def quick(text):
    return re.sub(r"\s+", "", text)


def exact(text, symbol):
    # Never credit e.g. 1¼ as a match inside 11¼ or 1⁄2 in 11⁄2.
    digits = r"[\d¼-¾⅐-⅟⁰⁴-⁹₀-₉²³¹]"
    matches = re.findall(r"(?<!"+digits+")"+re.escape(quick(symbol))+"(?!"+digits+")",quick(text))
    return len(matches)==1


def inspect(fitz, folder, engine, tests):
    group = folder/engine
    def path(postfix):
        return group/("numeric-symbols · "+postfix+".pdf")

    reference = extract(fitz, folder/"numeric-symbols.pdf", len(tests))
    mono = extract(fitz, path("译文"), len(tests))
    dual = extract(fitz, path("双语对照"), len(tests), "right")
    left = extract(fitz, path("双语对照"), len(tests), "left")
    result = []
    for i, ((category, source, token), a, b, c) in enumerate(zip(tests,reference,mono,dual,strict=True)):
        check(quick(source) == quick(a) == quick(left[i]), "fixture content "+str(i+1))
        check(quick(b) == quick(c) and b.strip(), "different translated halves "+str(i+1))
        check("3.75" not in quick(b) and not re.search(r"\{v\d+\}", b), "temporary value printed")
        result.append(dict(group=category,n=i+1,token=token,source=source,translated=b.strip(),exact=exact(b,token)))
    return result



measure_terms = ("英寸","英里","英尺","公里|千米","米|公尺","厘米|公分","英寸","米|公尺","个月","分钟","秒","年","周|星期","小时","天|日","天|日","公斤|千克","瓦","%|％","克")


def marker_unit(n, answer):
    return bool(re.search(r"\{v\d+\}\s*(?:"+measure_terms[n-1]+")",answer))



# Each group contains different sentences and identifiers. The extra group
# revealed four more changes, so report it separately from replication.
experiments = (
    ("initial","old","symbols-old99"),
    ("initial","first","symbols-trial99"),
    ("extra","first","symbols-extra99"),
    ("replication","first","indexed-confirm100"),
    ("initial","current","symbols-primary101"),
    ("extra","current","symbols-extra101"),
    ("replication","current","symbols-replication101"),
)
engines = ("mozilla","hy3")
root = "checks/symbols/"
unit_baseline = "scope-measure-split.jsonl"
unit_current = "scope-measure.jsonl"


def values(blob):
    # Unicode paragraph separators inside a string are not record breaks.
    return [json.loads(line) for line in blob.decode("utf-8-sig").split("\n") if line]


def marks(text):
    return re.findall(r"\{v[0-9]+\}",text)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def normalize_fraction(text):
    """Older extraction flattened a glyph next to its original formula."""
    folded = re.sub(r"(\{v\d+\})1⁄[24]\b",r"\1",text)
    return re.sub(r" 1⁄[24](?= \{v\d+\})","",folded)


def subscript_geometry(fitz, page, clip):
    """Measure the size and baseline offset of a digit relative to its operator."""
    flags = fitz.TEXTFLAGS_RAWDICT & ~fitz.TEXT_PRESERVE_IMAGES
    letters = [(glyph["c"],glyph["origin"][1],run["size"])
               for block in page.get_text("rawdict",clip=clip,flags=flags)["blocks"]
               for line in block.get("lines",[]) for run in line["spans"]
               for glyph in run["chars"] if not glyph["c"].isspace()]
    text = "".join(t[0] for t in letters)
    matches = list(re.finditer(r"log2|日志2",text))
    check(len(matches)==1,"ambiguous operator")
    i = matches[0].end()-1
    _,base_y,base_size = letters[i-1]
    _,index_y,index_size = letters[i]
    check(base_size>index_size>0 and index_y>base_y,"subscript flattened or raised")
    return dict(size=round(index_size/base_size,4),drop=round((index_y-base_y)/base_size,4))


def verify_geometry(proof):
    baseline = proof["source"]["geometry"]
    check(len(baseline)==3 and all(0<r["size"]<1 and 0<r["drop"]<1 for r in baseline),"source subscript")
    for stage in ("before","current"):
        for mode in ("single","dual","left"):
            for a,b in zip(baseline,proof[stage][mode]["geometry"],strict=True):
                check(all(abs(a[k]-b[k])<=.01 for k in ("size","drop")),"different subscript proportions")


def paper_symbols(fitz, label, current):
    """Keep aggregate counts, never attach the papers or model traces."""
    from NavigationChecks import runs, original, papers
    old = runs(label,"acceptance-95" if label=="articlepdf" else "longdoc-95")
    previous = values((old/"positions.jsonl").read_bytes())
    recent = values((current/"positions.jsonl").read_bytes())
    check(len(previous)==len(recent)==511,"paper input count")
    normalized = [(x["name"],normalize_fraction(x["source"])) for x in previous]
    check(sorted(normalized)==sorted((x["name"],x["source"]) for x in recent),"unrelated input changes")
    changes = [x["name"] for x,(_,text) in zip(previous,normalized,strict=True) if text!=x["source"]]
    check(changes==["plosbio"]*6 and all("3.75" not in quick(r["answer"]) for r in recent),"changed paper slots")
    proofs = []
    for name,pages,keys in (("plosbio",[3,4,5,6],("½","¼","1⁄2","1⁄4")),("frontiers",[2,4,6],("log2","日志2"))):
        source = papers/(name+".pdf")
        check(sha(source)==original[name]["sha256"],"different source PDF")
        group = {}
        def read_pages(path,side=""):
            counts = []
            geometry = []
            with fitz.open(path) as document:
                for n in pages:
                    page = document[n-1]
                    clip = page.rect
                    if side=="right":
                        clip.x0 += clip.width/2
                    if side=="left":
                        clip.x1 -= clip.width/2
                    text = quick(page.get_text(clip=clip))
                    counts.append([text.count(k) for k in keys])
                    if name=="frontiers":
                        geometry.append(subscript_geometry(fitz,page,clip))
            return dict(sha=sha(path),counts=counts,geometry=geometry)
        for step,base in (("before",old),("current",current)):
            pair = base/(name+" · 双语对照.pdf")
            group[step] = dict(single=read_pages(base/(name+" · 译文.pdf")),dual=read_pages(pair,"right"),
                               left=read_pages(pair,"left"))
        proofs.append(dict(name=name,pages=pages,keys=list(keys),source=read_pages(source),**group))
    return dict(changed=len(changes),records=len(recent),proofs=proofs,
                sha=[sha(d/"positions.jsonl") for d in (old,current)])


def verify_papers(documents):
    for label in ("articlepdf","articlehyfull"):
        job = next(r for r in documents if r["label"]==label)
        info = job["symbols"]
        check(info["changed"]==6 and info["records"]==511 and info["sha"][1]==job["neighbours"]["current_sha"],
              "paper symbol source changed")
        for record,(paper,pages,expected,before) in zip(info["proofs"],(
                ("plosbio",[3,4,5,6],[[2,0,0,0],[1,2,0,0],[3,0,0,0],[0,1,0,0]],[[0,0,2,0],[0,0,1,2],[0,0,3,0],[0,0,0,1]]),
                ("frontiers",[2,4,6],[[1,0]]*3,[[0,1]]*3)),strict=True):
            file = next(t for t in job["documents"] if t["name"]==paper)
            check(record["name"]==paper and record["pages"]==pages and record["source"]["counts"]==expected,"paper fixtures")
            if paper=="frontiers":
                verify_geometry(record)
            for mode in ("single","dual"):
                current = record["current"][mode]
                check(current["sha"]==file[mode]["sha"] and current["counts"]==expected and
                      record["before"][mode]["counts"]==before,"verify the displayed paper symbols in "+paper)
            for part in ("before","current"):
                version = record[part]
                check(version["left"]["counts"]==expected and version["left"]["sha"]==version["dual"]["sha"],
                      "original paper side changed")


def unit_results(fetch):
    fixture = fetch("SymbolUnits.tsv")
    plan = json.loads(fetch("unit-plan.json"))
    check(fixture==(src/"SymbolUnits.tsv").read_bytes() and digest(fixture)==plan["sha256"],"unit fixture differs")
    samples = [line.split("\t") for line in fixture.decode("utf-8-sig").splitlines()[1:]]
    check(len(samples)==24 and [x[0] for x in samples]==["w%02d"%i for i in range(1,25)],"unit count")
    tests = {row[0]:row[3] for row in samples}
    sets = []
    for name in (unit_baseline,"unit-first.jsonl",unit_current):
        rows = values(fetch(name))
        results = {(r["engine"],r["id"]):r for r in rows}
        check(len(results)==len(rows)==48,"duplicate or missing unit result")
        for (engine,key),r in results.items():
            check(engine in engines and r["source"]==tests[key] and r["utc"]>plan["utc"] and
                  r["split"]=="unseen" and r["group"]=="measure" and not r["error"] and r["answer"] and
                  r["ms"]>=0 and marks(r["source"])==marks(r["answer"]) and
                  "3.75" not in quick(r["answer"]),"unit trace "+key)
            check(r["calls"] and all(c["payload"] and isinstance(c["actual"],str) for c in r["calls"]),"raw unit reply")
        sets.append(results)
    result = []
    for engine in engines:
        rows = []
        for index,(key,source) in enumerate(tests.items(),1):
            old,first,current = [s[engine,key] for s in sets]
            control = index>len(measure_terms)
            check(first["answer"]==current["answer"],"changed unit confirmation "+key)
            if control:
                check(old["answer"]==current["answer"] and old["calls"]==current["calls"],"control changed "+key)
            else:
                check(marker_unit(index,current["answer"]),"quantity and unit separated "+key)
            rows.append(dict(key=key,source=source,old=old["answer"],current=current["answer"],control=control,
                previous=None if control else marker_unit(index,old["answer"]),calls=[len(old["calls"]),len(current["calls"])]))
        result.append(dict(engine=engine,rows=rows))
    return result


def verify(fetch,adapter):
    """Rebuild every count from the evidence archive, without generating PDFs."""
    def get(name):
        return fetch(root+name)
    runs = []
    fixtures = {}
    plans = {}
    for group,name in (("extra","validation"),("replication","replication")):
        plan = json.loads(get(name+".json"))
        check(plan["rows"]==[list(r) for r in group_items(group)],"changed validation examples")
        plans[group] = plan
    for group,phase,run in experiments:
        caseset = group_items(group)
        fixture = json.loads(get(run+"/inputs.json"))
        check(fixture["examples"]==[list(r) for r in caseset],"input set differs")
        check(fixtures.setdefault(group,fixture)==fixture,"PDF A/B input mismatch")
        for engine in engines:
            path = run+"/"+engine+"/"
            meta = json.loads(get(path+"info.json"))
            trace = get(path+"layout.jsonl")
            raw = get(path+"raw.jsonl")
            layout = values(trace)
            calls = values(raw)
            rendered = json.loads(get(path+"rendered.json"))
            check(meta["id"]==engine and meta["requests"]==0 and meta["ms"]>0 and meta["warnings"]>=0,"offline mode")
            if phase=="current":
                check(meta["adapter"]==adapter,"different production adapter")
            if group in plans:
                check(meta["utc"]>plans[group]["utc"],"missing prior validation plan")
                if phase=="first":
                    check(meta["adapter"]==plans[group]["adapter"],"changed trial adapter")
            check(len(layout)==len(rendered["rows"])==len(caseset) and calls,"row count")
            check(all(isinstance(x["actual"],str) and x["payload"] for x in calls),"missing raw reply")
            for x in layout:
                check(x["answer"] and marks(x["source"])==marks(x["answer"]) and "3.75" not in quick(x["answer"]),
                      "lost layout mark or printed temporary number")
            check(all(re.fullmatch("[0-9a-f]{64}",rendered[k]) for k in ("mono","dual")),"missing PDF digest")
            rows = []
            for i,((kind,text,symbol),output) in enumerate(zip(caseset,rendered["rows"],strict=True),1):
                check(output.strip() and "3.75" not in quick(output) and not marks(output),"empty or unexpanded output")
                rows.append(dict(n=i,group=kind,source=text,token=symbol,translated=output,exact=exact(output,symbol)))
            runs.append(dict(group=group,phase=phase,engine=engine,run=run,exact=sum(x["exact"] for x in rows),
                             rows=rows,meta=meta,calls=len(calls),pdf=fixture["pdf"],mono=rendered["mono"],dual=rendered["dual"],
                             trace=digest(trace),raw=digest(raw)))
    return dict(adapter=adapter,runs=runs,units=unit_results(get))


def collect(archive):
    """Reopen all outputs and retain only self-authored plain text in the ZIP."""
    sys.path.insert(0,str(cache/"test-babel"))
    import pymupdf as fitz
    data = {}
    def save(key,raw):
        check(root+key not in data,"duplicate evidence entry")
        data[root+key] = raw
        archive.put(root+key,raw)

    save("SymbolUnits.tsv",(src/"SymbolUnits.tsv").read_bytes())
    save("unit-plan.json",(cache/"metric100"/"plan.json").read_bytes())
    save("unit-first.jsonl",(cache/"metric100"/"unit-verify"/"actual.jsonl").read_bytes())
    for name in (unit_baseline,unit_current):
        save(name,(cache/"measures-101"/name).read_bytes())
    for name in ("validation.json","replication.json"):
        save(name,(cache/"test-frac99"/name).read_bytes())
    for group,_,run in experiments:
        base = cache/run
        tests = group_items(group)
        inputs = (base/"inputs.json").read_bytes()
        check(sha(base/"numeric-symbols.pdf")==json.loads(inputs)["pdf"],"source PDF changed")
        save(run+"/inputs.json",inputs)
        for engine in engines:
            folder = base/engine
            sub = run+"/"+engine+"/"
            for name in ("layout.jsonl","info.json","raw.jsonl"):
                save(sub+name,(folder/name).read_bytes())
            rows = inspect(fitz,base,engine,tests)
            result = dict(mono=sha(folder/"numeric-symbols · 译文.pdf"),dual=sha(folder/"numeric-symbols · 双语对照.pdf"),
                          rows=[r["translated"] for r in rows])
            save(sub+"rendered.json",(json.dumps(result,ensure_ascii=False,indent=2)+"\n").encode("utf8"))
    return verify(data.__getitem__,sha(src/"bridge"/"pdf_stdio.py"))


if __name__=="__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder",type=Path)
    parser.add_argument("group",choices=("initial","extra","replication"))
    args = parser.parse_args()
    sys.path.insert(0,str(cache/"test-babel"))
    import pymupdf
    for model in engines:
        samples = inspect(pymupdf,args.folder,model,group_items(args.group))
        print(model,sum(r["exact"] for r in samples),"/",len(samples),"exact after removing whitespace")
        for row in samples:
            if not row["exact"]:
                print("Mismatch",row["n"],row["token"],row["translated"])
