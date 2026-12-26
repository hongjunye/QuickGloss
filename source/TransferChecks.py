"""Score the supplementary test without revising any first-round rating.

Usage: pass the extracted TestData root or omit it to read local trial data.
The candidate and original programs are recorded by the normalized digests
of their changed source files. The 80 added cases are scored independently.
The 96 previous cases are useful for regressions but are no longer unseen.
"""
import argparse
import json
import re
from datetime import datetime
from hashlib import sha256
from pathlib import Path

import RelationChecks as checks

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
groups=("bayes","rates","money","contrast")
frozen_hash="8e7df56f44bc443b96beced1ed9f6d4408b0b299b09b2670e692b1b81e945005"
files=("Glossary.tsv","HyTranslation.cs","Lexicon.cs","LocalEngine.cs",
       "Magnitude.cs","StatisticalValues.cs","TranslationAudit.cs")


def inputs(root=src):
    plan=json.loads((root/"StatTransferPlan.json").read_text(encoding="utf-8-sig"))
    checks.expect(datetime.fromisoformat(plan["frozen"])<datetime.fromisoformat(plan["created"]),
                  "input predates candidate")
    checks.expect(all(set(plan[k])==set(files) and all(re.fullmatch("[0-9a-f]{64}",h) for h in plan[k].values())
                      for k in ("before","after")),"incomplete program description")
    path=root/"StatTransfer.tsv"
    checks.expect(checks.digest(path.read_text(encoding="utf-8-sig"))==plan["inputSha"]==frozen_hash,
                  "changed supplementary inputs")
    rows=checks.table(path)
    previous=checks.inputs()
    checks.expect(len(rows)==80 and len({r["source"] for r in rows+list(previous.values())})==176,
                  "missing or repeated supplementary test")
    for i,r in enumerate(rows):
        checks.expect(r["id"]==f"N{i+1:02d}" and r["split"]=="transfer" and r["category"]==groups[i//20]
                      and r["criterion"].strip() and r["source"].strip(),"invalid supplementary row")
    return plan,{r["id"]:r for r in rows}


def candidates(root=src):
    plan,_=inputs()
    return [k for k,v in plan["after"].items() if checks.digest((root/k).read_text(encoding="utf-8-sig"))!=v]


def previous_grades(root,data):
    grades={(r["id"],r["answer_sha256"]):dict(score=r["score"],why=r["why"])
            for r in checks.table(root/"StatReview.tsv")}
    checks.expect(all((key[0],checks.digest(r["answer"])) in grades for key,r in data.items() if r["split"]!="transfer"),
                  "original statistics grades missing")
    return grades


def pool(trials,known):
    fresh=checks.distinct(trials,"transfer")
    for split in ("development","validation"):
        for cid,items in checks.distinct(trials,split).items():
            unseen=[(h,text) for h,text in items if (cid,h) not in known]
            if unseen:
                fresh[cid]=unseen
    return fresh


def trials(base,probe,after,retest,root=src):
    _,fresh=inputs(root)
    old=checks.inputs()
    a,b=checks.run(base,old),checks.run(retest,old)
    return ({**checks.run(probe,fresh),**a},{**checks.run(after,fresh),**b})


def collect(directory=None):
    root=directory/"cases" if directory else src
    store=directory/"raw" if directory else cache
    logs=checks.table(root/"StatRuns.tsv")[-1:]+checks.table(root/"StatTransferRuns.tsv")
    checks.expect([r["stage"] for r in logs]==["final","probe","check","retest"],"trial order")
    for row in logs:
        checks.expect(re.fullmatch(r"relations-"+row["stage"]+r"-\d{8}-\d{6}\.jsonl",row["file"]) and
                      re.fullmatch(r"[a-z0-9-]+",row["batch"]),"unexpected trial source")
        checks.expect(sha256((store/row["file"]).read_bytes()).hexdigest()==row["sha256"],"changed trial")
    plan,fresh=inputs(root)
    pair=trials(*(store/r["file"] for r in logs),root=root)
    known=previous_grades(root,pair[0])
    additional=checks.marks(root/"StatTransferReview.tsv",pool(pair,known))
    cases={**fresh,**checks.inputs()}
    required={(cid,checks.digest(r["answer"])) for data in pair for (cid,_),r in data.items()}
    grades={k:v for k,v in {**known,**additional}.items() if k in required}
    report=checks.compare(cases,pair,grades,
                         {"transfer":groups,"validation":checks.groups,"development":checks.groups},frozen_hash)
    report.update(originalSha=checks.input_hash,plan=plan,cases=list(cases.values()),additional=len(additional),
                  trials=["relations-"+r["stage"] for r in logs])
    return report,logs,pair


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("directory",nargs="?",type=Path)
    ns=cli.parse_args()
    data,_,_=collect(ns.directory)
    if ns.directory:
        reference=json.loads((ns.directory/"checks"/"statistics-followup.json").read_text(encoding="utf-8"))
        reference.pop("sourceChanges",None)
        checks.expect(data==reference,"published comparison differs from raw data")
    for r in data["summary"]:
        print(r["split"],r["engine"],r["stage"],r["ok"],r["unsure"],r["wrong"],r["total"])


if __name__=="__main__":
    main()
