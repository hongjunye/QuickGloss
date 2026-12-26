"""Verify the fixed local terminology and instruction trials, without contacting any service.

From a source checkout: python source/SpecialtyAudit.py [unpacked-TestData]
Both modes validate the frozen inputs, raw records, comparisons and controls.
"""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
from datetime import datetime

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
batches={"scope-terms":"dev","scope-check":"test","scope-counts":"count","scope-hy3":"zh"}
pref={"dev":"D","test":"T","count":"C","zh":"Z"}
skip={"control","daily","report","instruction"}
numeric_list=re.compile(r"\bunits?\b.{0,35}\bstatistical (?:symbols?|signs?|notation)\b.{0,28}\babbreviations?\b",re.I)

def echo(text):
    return bool(numeric_list.search(text[:230]))

def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def require(ok,reason):
    if not ok:raise ValueError("Terminology check: "+reason)

def normalize(t):
    return re.sub("[‐‑–]","-",t)

def score(case,value,canonical=False):
    if case["category"] in skip:return None
    adjust=normalize if canonical else lambda t:t
    return any(adjust(key) in adjust(value)for key in case["target"].split("|"))

def load(p):
    return json.loads(p.read_text("utf-8-sig"))

def collect(directory=None,archive=None):
    cases=directory/"cases" if directory else src
    manifest=cases/"SpecialtyRuns.json"
    plan=load(manifest)
    if archive:archive.add("cases/"+manifest.name,manifest)
    if not directory:
        for name,h in plan["current"].items():
            require(Path(name).name==name and digest(src/name)==h,"release source "+name)
    groups={}
    for filename in ["SpecialtyCases.tsv","SpecialtyCounts.tsv"]:
        file=cases/filename
        require(digest(file)==plan["fixtures"][filename],"inputs changed "+filename)
        if archive:archive.add("cases/"+filename,file)
        with file.open(encoding="utf-8-sig",newline="") as f:
            for row in csv.DictReader(f,delimiter="\t"):groups.setdefault(row["split"],[]).append(row)
    require(set(groups)==set(pref) and len({r["source"]for g in groups.values()for r in g})==192,"input shape")
    require(datetime.fromisoformat(plan["timeline"]["counts"])<
            datetime.fromisoformat(plan["timeline"]["new_cases"]),"count examples must follow the rule")
    result=dict(entries=[],groups=[],history=plan["timeline"])
    for test,group in batches.items():
        caseset=groups[group]
        require([r["id"]for r in caseset]==[pref[group]+f"{n:02d}"for n in range(1,49)],"missing sentence")
        series=[]
        for item in plan["trials"][test]:
            folder=item["round"]
            require(re.fullmatch(r"[a-z0-9-]+",folder),"unknown run")
            key="raw/terminology/"+folder+"/"+test+".jsonl"
            raw=directory/key if directory else cache/folder/(test+".jsonl")
            require(digest(raw)==item["sha256"],"log changed "+folder)
            records=[json.loads(line)for line in raw.read_text("utf-8-sig").splitlines()]
            if archive:archive.add(key,raw)
            require(len(records)==48,"wrong number of responses")
            for r,c in zip(records,caseset,strict=True):
                require(r["source"]==c["source"] and r["id"]==c["id"] and
                    r["engine"]==("hy3" if group=="zh" else "mozilla") and
                    len(r["model_outputs"])==len(r["prompts"]) and (r["answer"] or r["error"]) and
                    r["ms"]>=0 and r["first_ms"]<=r["ms"],"unpaired response "+c["id"])
            series.append(records)
        require(len(series)==(3 if group=="zh" else 5),"trial history")
        if group=="test":
            require(datetime.fromisoformat(plan["timeline"]["primary"])<datetime.fromisoformat(series[0][0]["utc"]),"second run order")
        for index,case in enumerate(caseset):
            values=[s[index]for s in series]
            old,new=values[0],values[-1]
            require(not new["error"] and new["answer"] and new["prompts"],"missing final output "+case["id"])
            if case["category"]=="control":
                require(all(r["answer"]==old["answer"] for r in values),"ordinary control changed "+case["id"])
            if case["category"]!="instruction" and group=="zh":
                require(not echo(new["answer"]),"unexpected template in English output "+case["id"])
            # Verify that the published binary's source and the final candidate
            # give the same answer on every one of these fixed cases.
            require(all(new[k]==values[-2][k] for k in ("answer","prompts","model_outputs","error","review")),"candidate mismatch "+case["id"])
            result["entries"].append(dict(case,answers=[v["answer"]for v in values],
                errors=[v["error"] for v in values],replies=new["model_outputs"],first=round(new["first_ms"],2),
                ms=round(new["ms"],2),review=new["review"],hit=score(case,new["answer"]),normalized=score(case,new["answer"],True)))
        for cat in dict.fromkeys(c["category"]for c in caseset):
            these=[c for c in caseset if c["category"]==cat]
            indexes=[i for i,c in enumerate(caseset)if c["category"]==cat]
            stats=[]
            for batch in series:
                seq=[batch[i]for i in indexes]
                stats.append(dict(
                    hits=sum(bool(score(c,r["answer"]))for c,r in zip(these,seq,strict=True)),
                    normalized=sum(bool(score(c,r["answer"],True))for c,r in zip(these,seq,strict=True)),
                    changed=sum(batch[i]["answer"]!=series[0][i]["answer"] for i in indexes),
                    errors=sum(bool(r["error"])for r in seq),
                    echoed=sum(echo(r["answer"])for r in seq),
                    raw_echo=sum(any(echo(v)for v in r["model_outputs"])for r in seq),
                    repeated=sum(len(r["model_outputs"])>1 for r in seq)))
            result["groups"].append(dict(group=group,category=cat,n=len(indexes),stats=stats))
    if archive:archive.write("checks/terminology.json",json.dumps(result,ensure_ascii=False,separators=(",",":")))
    if directory:require(load(directory/"checks/terminology.json")==result,"summary changed")
    return result

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("directory",nargs="?",type=Path)
    data=collect(p.parse_args().directory)
    print("Verified",len(data["entries"]),"fixed terminology and instruction examples.")
    for r in data["groups"]:
        print(r["group"],r["category"],r["n"],r["stats"][-1])
