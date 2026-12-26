"""Check the frozen English citation and figure-call trials on Windows or from TestData.zip."""
import argparse
from collections import Counter
import csv
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
import re

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
rounds={"R":("R0","R3","R8"),"Y":("Y0","Y1","Y6")}
parts=("InlineNotes.tsv","InlineTransfer.tsv","InlinePlan.json","InlineRuns.tsv")


def ensure(ok,msg):
    if not ok:
        raise ValueError(msg)


def text(path):
    return path.read_text("utf-8-sig")


def table(path):
    return list(csv.DictReader(text(path).splitlines(),delimiter="\t"))


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def files(root):
    plan=json.loads(text(root/parts[2]))
    ensure(datetime.fromisoformat(plan["frozen"])<datetime.fromisoformat(plan["created"])<
           datetime.fromisoformat(plan["adopted"]),"inconsistent experiment order")
    ensure(all(re.fullmatch(r"[a-f0-9]{64}",v) for name in ("baseline","candidate","release")
               for v in plan[name].values()),"missing revision")
    items={}
    for name,key,letter in zip(parts[:2],("devSha","holdoutSha"),rounds,strict=True):
        path=root/name
        ensure(digest(path)==plan[key],"input changed "+name)
        rows=table(path)
        ensure(len(rows)==48 and Counter(row["category"] for row in rows)==
               Counter(bracket=12,caption=10 if letter=="R" else 8,linked=6 if letter=="R" else 8,body=8,control=12),
               "unexpected group sizes")
        for i,row in enumerate(rows):
            ensure(row["id"]==letter+f"{i+1:02d}" and row["split"]=="format" and
                   (row["expected"]=="=")==(row["category"]=="control"),"unexpected case")
            items[row["id"]]=row
    ensure(len({a["source"] for a in items.values()})==96,"duplicated sources")
    return plan,items


def present(answer,token):
    """Count exactly one intact token. Do not score 图1 for 图10 or 图1A."""
    if token.startswith("https://"):
        return len(re.findall(re.escape(token)+r"(?=[)）\s]|$)",answer))==1
    compact=re.sub(r"[ \t]","",answer).replace("，",",")
    literal=re.escape(token.replace(" ",""))
    return len(re.findall(literal+r"(?![0-9a-zA-Z]|\.\d)",compact))==1


def assess(items,rows,previous):
    details=[]
    for i,row in enumerate(rows):
        cid=row["id"]
        sample=items[cid]
        ensure(row["source"]==sample["source"] and row["category"]==sample["category"] and
               row["engine"]=="mozilla" and not row["required"] and not row["forbidden"] and
               row["ms"]>=0 and len(row["prompts"])==len(row["model_outputs"]) and
               row["model_outputs"] and row["answer"].strip(),"incomplete raw case "+cid)
        value=row["answer"]
        wanted=[] if sample["expected"]=="=" else sample["expected"].split("|")
        issues=[t for t in wanted if not present(value,t)]
        bad=value.count("(")+value.count("（")!=value.count(")")+value.count("）")
        diff=value!=previous[i]["answer"]
        details.append(dict(id=cid,items=wanted,missing=issues,unbalanced=bad,changed=diff))
    return dict(n=len(rows),ok=sum(bool(r["items"]) and not r["missing"] for r in details),
                kept=sum(not r["items"] and not r["changed"] for r in details),
                changed=sum(r["changed"] for r in details),
                unbalanced=sum(r["unbalanced"] for r in details),details=details)


def collect(directory=None,archive=None):
    root=directory/"cases" if directory else src
    plan,items=files(root)
    if archive:
        for name in parts:
            archive.add("cases/"+name,root/name)
    logs=table(root/parts[-1])
    ensure({v["round"] for v in logs}=={letter+str(i) for letter,amount in (("R",9),("Y",7)) for i in range(amount)}
           and len({v["file"] for v in logs})==len(logs)==16,"missing citation trial")
    summary={}
    raw={}
    for meta in logs:
        key=meta["round"]
        letter=key[0]
        name=meta["file"]
        ensure(re.fullmatch(r"punctuation-[0-9]{8}-[0-9]{6}\.jsonl",name) and
               re.fullmatch(r"inline-[a-z0-9-]+",meta["batch"]),"unsupported file")
        path=(directory/"raw" if directory else cache)/name
        ensure(digest(path)==meta["sha256"],"modified trial "+key)
        if not directory:
            log=text(cache/meta["batch"]/"punctuation.log")
            ensure("Record "+name in log and "PASS both local modes isolated from API transport" in log and
                   "PASS one fast result per punctuation case" in log,
                   "missing benchmark checks")
        if archive:
            archive.add("raw/"+name,path)
        rows=[json.loads(line) for line in text(path).splitlines()]
        ensure([r["id"] for r in rows]==[cid for cid in items if cid.startswith(letter)],"wrong sample order")
        if letter=="Y":
            ensure(datetime.fromisoformat(rows[0]["utc"])>datetime.fromisoformat(plan["created"]),
                   "holdout evaluated too early")
        if key in rounds[letter]:
            raw["inline-"+key]=rows
        summary[key]=assess(items,rows,raw["inline-"+letter+"0"])
    for versions in rounds.values():
        final=summary[versions[-1]]
        ensure(final["ok"]==36 and final["kept"]==12 and final["unbalanced"]==0,"final reference loss")
    result=dict(cases=list(items.values()),plan=plan,summary=summary)
    if directory:
        saved=json.loads(text(directory/"checks"/"inline-notes.json"))
        ensure(result==saved,"summary does not match raw data")
    return result,raw


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path,nargs="?")
    result,_=collect(parser.parse_args().directory)
    for key,data in result["summary"].items():
        print(key,"intact",data["ok"],"of 36, unchanged controls",data["kept"],"of 12, unbalanced",data["unbalanced"])
