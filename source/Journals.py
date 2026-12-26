"""Pinned, out-of-sample journal abstracts. Personal test use only.

1. --prepare obtains abstract text from Europe PMC's MED records.
2. Run CheckBuild.py --round journal-final journals for local translation.
3. --blind produces a masked review form. Edit only review.tsv. Assign 0
   (incorrect or absent), 1 (partly preserved) or 2 (clearly preserved)
   for each criterion in order. Example columns: 212 TAB 100 TAB notes.
4. --score validates the completed form before revealing engine identity.
Keep texts, outputs and order private. There is no human reference translation.
"""
from pathlib import Path
import argparse,csv,hashlib,json,random,re,subprocess
from urllib.parse import urlencode

src=Path(__file__).resolve().parent
base=src/"lib"/"140"/"journals"
engines=["mozilla","hy3"]
manifest=src/"JournalStudies.tsv"

def study_list():
    with manifest.open(encoding="utf-8-sig") as f:
        rows=list(csv.DictReader(f,delimiter="\t"))
    assert len(rows)==len({r["id"] for r in rows})==6
    assert all(re.fullmatch(r"\d{8}",r["id"]) and re.fullmatch("[a-f0-9]{64}",r["sha256"]) for r in rows)
    assert sum(int(r["words"]) for r in rows)==964
    return rows

def digest(s):
    return hashlib.sha256(s.encode("utf8")).hexdigest()

def write(path,data):
    with path.open("x",encoding="utf8",newline="\n") as f:f.write(data)

def read(path):
    return path.read_text(encoding="utf-8-sig")

def prepare():
    rows=study_list()
    base.mkdir(parents=True,exist_ok=True)
    todo=[r["id"] for r in rows if not (base/(r["id"]+".txt")).exists()]
    if todo:
        from lxml import html
        query="SRC:MED AND ("+" OR ".join("EXT_ID:"+p for p in todo)+")"
        url="https://www.ebi.ac.uk/europepmc/webservices/rest/search?"+urlencode(dict(query=query,resultType="core",format="json",pageSize=10))
        response=subprocess.check_output(["curl.exe","-q","-fsSL","--proto","=https","--proto-redir","=https",
            "--max-time","55","--max-filesize","1500000",url],creationflags=subprocess.CREATE_NO_WINDOW)
        items=json.loads(response)["resultList"]["result"]
        by_id={v["pmid"]:v for v in items if v["source"]=="MED"}
    for r in rows:
        pid=r["id"]
        path=base/(pid+".txt")
        if pid in todo:
            item=by_id[pid]
            if item["doi"]!=r["doi"] or item["journalInfo"]["journal"]["isoabbreviation"]!=r["journal"]:
                raise ValueError("Journal metadata mismatch")
            doc=html.fromstring("<p>"+item["abstractText"]+"</p>")
            # Preserve numeric citations without joining them to adjacent words.
            for node in doc.xpath(".//sup"):
                if re.fullmatch(r"[0-9,-]+",node.text or ""):node.text="["+node.text+"]"
            value=" ".join(doc.text_content().split())
        else:value=read(path)
        if len(value.split())!=int(r["words"]) or digest(value)!=r["sha256"]:
            raise ValueError("Review any upstream changes to "+pid)
        if pid in todo:write(path,value)
        print(r["journal"],pid,r["words"],"words verified")

def translations(run="journals"):
    rows=study_list()
    data=[json.loads(t) for t in read(base.parent/(run+".jsonl")).splitlines()]
    if [(r["id"],r["engine"]) for r in data]!=[(k,e) for e in engines for k in ["warm"]+[a["id"] for a in rows]]:
        raise ValueError("Incomplete or out-of-order translation run")
    pairs={}
    for i,r in enumerate(rows):
        pair=[data[i+1],data[i+8]]
        if not all(a["answer"] and a["model_outputs"] and digest(a["source"])==r["sha256"] and not a["cold"] for a in pair):
            raise ValueError("Translation missing or input changed")
        pairs[r["id"]]=pair
    return pairs

def masked(order):
    pairs=translations()
    if sorted(order)!=[0,0,0,1,1,1]:raise ValueError("Unbalanced key")
    result=[]
    for m,side in zip(study_list(),order):
        a,b=pairs[m["id"]][::1 if side==0 else -1]
        result.append(dict(id=m["id"],checks=[m["check"+i] for i in "123"],source=a["source"],a=a["answer"],b=b["answer"]))
    return "\n".join(json.dumps(row,ensure_ascii=False,separators=(",",":")) for row in result)+"\n"

def blind():
    order=[0,1]*3
    random.SystemRandom().shuffle(order)
    masked_text=masked(order)
    folder=base/"review"
    folder.mkdir(exist_ok=False)
    write(folder/"order.json",json.dumps(order))
    write(folder/"abstracts.jsonl",masked_text)
    write(folder/"review.tsv","id\tA\tB\tnote\n"+"".join(m["id"]+"\t\t\t\n" for m in study_list()))
    print("Masked benchmark",digest(masked_text))

def score():
    folder=base/"review"
    with (folder/"review.tsv").open(encoding="utf-8-sig") as f:notes=list(csv.DictReader(f,delimiter="\t"))
    rows=study_list()
    if len(rows)!=len(notes):raise ValueError("All six assessments required")
    for meta,n in zip(rows,notes):
        if n["id"]!=meta["id"] or not n.get("note") or not all(re.fullmatch("[012]{3}",n[v]) for v in "AB"):
            raise ValueError("Missing rating or explanation")
    order=json.loads(read(folder/"order.json"))
    if masked(order)!=read(folder/"abstracts.jsonl"):raise ValueError("Review alignment changed")
    pairs=translations()
    for meta,n,side in zip(rows,notes,order):
        pair=pairs[meta["id"]]
        meta.update(url="https://pubmed.ncbi.nlm.nih.gov/"+meta["id"]+"/",note=n["note"],first=engines[side])
        meta["runs"]=[dict(engine=p["engine"],ms=p["ms"],first_ms=p["first_ms"],calls=len(p["model_outputs"]),
            hint=(p["review"] or "").split("·",1)[0].strip(),answer_sha=digest(p["answer"]),model_sha=digest(json.dumps(p["model_outputs"])),
            grades=n["AB"[index^side]]) for index,p in enumerate(pair)]
    return dict(masked_sha=digest(masked(order)),manifest_sha=hashlib.sha256(manifest.read_bytes()).hexdigest(),rows=rows)

def replay():
    """Unblinded rerun. Check glossary changes and exact strings, never rescore or infer meaning."""
    from DictionaryAudit import amendments,audit
    audit_data=audit()
    changes={x[2].casefold():x[3:5] for x in amendments()}
    before=translations()
    after=translations("journals-checked")
    records=[]
    for pid,old in before.items():
        for p,q in zip(old,after[pid]):
            assert p["source"]==q["source"] and p["engine"]==q["engine"]
            assert len(p["glossary"])==len(q["glossary"])
            changeset=[]
            for first,latest in zip(p["glossary"],q["glossary"]):
                if first.keys()!=latest.keys():raise ValueError("Glossary scope changed")
                for word,prev in first.items():
                    new=latest[word]
                    if prev==new:continue
                    assert changes[word.casefold()]==[prev,new]
                    changeset.append(dict(word=word,previous=prev,now=new,
                        prior_counts=[p["answer"].count(t) for t in (prev,new)],
                        final_counts=[q["answer"].count(t) for t in (prev,new)]))
            records.append(dict(id=pid,engine=p["engine"],changes=changeset,identical=p["answer"]==q["answer"],
                ms=q["ms"],first_ms=q["first_ms"],answer_sha=digest(q["answer"]),
                model_sha=digest(json.dumps(q["model_outputs"]))))
    if len(records)!=12 or sum(bool(r["changes"]) for r in records)!=4:raise ValueError("Expected exactly two terms in both engines")
    return dict(counts=audit_data["counts"],flagged=sum(map(len,audit_data["candidates"].values())),
        verified=audit_data["verified"],rows=records)

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    choice=ap.add_mutually_exclusive_group(required=True)
    for name in ("prepare","blind","score"):choice.add_argument("--"+name,action="store_true")
    opt=ap.parse_args()
    if opt.prepare:prepare()
    if opt.blind:blind()
    if opt.score:
        data=score()
        write(base/"scores.json",json.dumps(data,ensure_ascii=False,indent=2)+"\n")
        for engine in engines:
            grades="".join(r["grades"] for row in data["rows"] for r in row["runs"] if r["engine"]==engine)
            print(engine,"clearly preserved",grades.count("2"),"partial",grades.count("1"),"incorrect or missing",grades.count("0"))

