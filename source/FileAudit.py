"""Recount exact filenames. Verify that other sample outputs are undisturbed."""
import argparse
import csv
from datetime import datetime
import hashlib
import json
from pathlib import Path
import re

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"


def check(condition,why):
    if not condition:raise ValueError("File label check: "+why)


def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def text(file):
    return file.read_text("utf-8-sig")


def trial(path,sha):
    check(digest(path)==sha,"raw output changed")
    return [json.loads(x)for x in text(path).split("\n") if x]


def compare(directory=None,archive=None,code=src):
    folder=directory/"cases" if directory else src
    index=folder/"FilePlan.json"
    plan=json.loads(text(index))
    if archive:archive.add("cases/FilePlan.json",index)
    if not directory:
        for name,expected in plan["complete"]["code"].items():
            check(Path(name).name==name and digest(code/name)==expected,"source changed "+name)
    report=dict(groups=[],rechecks=[],batches=[],proof=plan["complete"])
    def load(entry,out):
        label="raw/file-"+out+".jsonl"
        check(re.fullmatch(r"(?:punctuation|relations-check)-\d{8}-\d{6}\.jsonl",entry["file"]),"unknown trial")
        path=directory/label if directory else cache/entry["file"]
        rows=trial(path,entry["sha"])
        report["batches"].append(entry["batch"])
        if archive:archive.add(label,path)
        return rows
    for key,file in (("F","FileLabels.tsv"),("W","FileAttachments.tsv")):
        path=folder/file
        check(digest(path)==plan["initial"]["fixtures"][file]==plan["complete"]["fixtures"][file],"sample changed")
        if archive:archive.add("cases/"+file,path)
        with path.open(encoding="utf-8-sig") as f:
            cases=list(csv.DictReader(f,delimiter="\t"))
        check([r["id"]for r in cases]==[key+f"{i:02d}"for i in range(1,49)],"unexpected case numbers")
        items=plan["files"][key]
        check(len(items)==3,"missing earlier language trial")
        runs=[]
        metrics=[]
        for j,entry in enumerate(items):
            raw=load(entry,key+"-"+str(j))
            if key=="W":
                check(datetime.fromisoformat(plan["initial"]["utc"])<datetime.fromisoformat(raw[0]["utc"]),"wrong trial time")
            lost=[]
            complete=0
            label_count=0
            for i,(case,row) in enumerate(zip(cases,raw,strict=True)):
                check(case["source"]==row["source"] and row["engine"]=="mozilla" and row["id"]==case["id"] and
                      row["answer"] and len(row["prompts"])==len(row["model_outputs"])>0 and row["required"]=="",
                      "unmatched request")
                if i>=32:
                    check(case["target"]=="-" and case["category"]=="control","missing control label")
                    if runs:check(row["answer"]==runs[0][i]["answer"],"ordinary control changed")
                    continue
                tokens=case["target"].split()
                check(tokens and all(t in case["source"] for t in tokens) and len(set(tokens))==len(tokens),"file list")
                label_count+=len(tokens)
                missing=[t for t in tokens if row["source"].count(t)!=row["answer"].count(t)]
                if missing:lost.append([row["id"],missing])
                else:complete+=1
            check(label_count==45,"unexpected filename count")
            runs.append(raw)
            zh_changed=[case["id"]for i,case in enumerate(cases[:32])if
                        re.search("[\u3400-\u9fff]",case["source"]) and raw[i]["answer"]!=runs[0][i]["answer"]]
            metrics.append(dict(complete=complete,kept=label_count-sum(len(r[1])for r in lost),missing=lost,zh_changed=zh_changed))
        check(not metrics[-1]["missing"] and not metrics[-1]["zh_changed"],"final name or Chinese sentence changed")
        examples=[dict(sample,answers=[r[i]["answer"]for r in runs],model=runs[-1][i]["model_outputs"])
                  for i,sample in enumerate(cases[:32])]
        report["groups"].append(dict(key=key,stats=metrics,examples=examples))

    extra=load(plan["probe"],"probe")
    total=0
    check(set(plan["recheck"])==set("dtvzrybg")|{"punct","mix","ind"},"replay list")
    for key,entry in plan["recheck"].items():
        before=(directory/"raw"/(entry["previous_archive"]+".jsonl") if directory else cache/entry["previous"])
        old=trial(before,entry["previous_sha"])
        current=load(entry,"verify-"+key)
        if key=="y":check(len(extra)==len(old),"different reference trial length")
        changed=[]
        for i,(a,b) in enumerate(zip(old,current,strict=True)):
            check(all(a[k]==b[k] for k in ("id","source","engine","mode")),"reordered sample")
            if key=="y":
                check(all(extra[i][k]==b[k] for k in ("id","answer","source","prompts","model_outputs")),"reference trial changed")
            if any(a[k]!=b[k]for k in ("answer","prompts","model_outputs","review","raw","glossary")):
                changed.append(b["id"])
                check(key=="y" and b["id"]=="Y45" and a["review"] and not b["review"],"unexpected difference")
                check(len(b["prompts"])==1 and len(b["prompts"][0]["slots"])==3 and
                      all(x in b["source"] and b["answer"].count(x)==1 for x in b["prompts"][0]["slots"]),"three filenames")
                report["case"]=dict(source=b["source"],before=a["answer"],after=b["answer"],warning=a["review"],slots=b["prompts"][0]["slots"])
        total+=len(old)
        report["rechecks"].append(dict(group=key,count=len(old),changed=changed))
    check(total==700 and "case" in report,"incomplete rechecks")
    if archive:archive.write("checks/files.json",json.dumps(report,ensure_ascii=False,separators=(",",":")))
    if directory:check(json.loads(text(directory/"checks/files.json"))==report,"summary changed")
    return report


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("directory",nargs="?",type=Path)
    data=compare(cli.parse_args().directory)
    print("Verified exact file labels",[(g["key"],[m["kept"] for m in g["stats"]])for g in data["groups"]])
    print("Compared",sum(r["count"] for r in data["rechecks"]),"other records.")
