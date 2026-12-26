"""Reproduce the follow-up audit of lost subjects and counts.

Scores for the first 240 sentences are frozen. New ratings cover previously
unseen outputs plus 32 new inputs, with engine identity and prompts hidden.
"""
import argparse
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
import re

import FieldChecks as fc
import RelationChecks as rc
import TransferChecks as tc

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
frozen="d66e1b67e67ae043192466356a739478c088b964f2b5eb436e11a8e744ea3ebb"
categories=("time","interval","method")
names=("subject-probe","subject-check","subject-fields","subject-transfer","subject-repeat")
roles=("probe","check","check","check","retest")
splits=("subjects","subjects","fields","transfer","development")


def inputs(root=src):
    plan=json.loads((root/"SubjectPlan.json").read_text(encoding="utf-8-sig"))
    prev,sets=fc.inputs(root)
    rc.expect(datetime.fromisoformat(prev["created"])<datetime.fromisoformat(plan["frozen"])<
              datetime.fromisoformat(plan["created"]),"candidate order")
    rc.expect(set(prev["after"])==set(plan["code"]) and all(re.fullmatch("[a-f0-9]{64}",h)
              for h in plan["code"].values()),"candidate files")
    path=root/"SubjectCases.tsv"
    rc.expect(frozen==plan["inputSha"]==rc.digest(path.read_text(encoding="utf-8-sig")),"modified subject tests")
    rows=rc.table(path)
    groups=(*sets,{r["id"]:r for r in rows})
    rc.expect(len(rows)==32 and len({r["source"] for s in groups for r in s.values()})==272,"overlapping subjects")
    for i,r in enumerate(rows):
        rc.expect(r["id"]=="S%02d"%(i+1) and r["split"]=="subjects" and r["category"]==
                  categories[0 if i<12 else 1 if i<24 else 2] and r["criterion"].strip(),"invalid subject row")
    return plan,groups


def tables(logs,directory=None,partial=False):
    root=directory/"cases" if directory else src
    store=directory/"raw" if directory else cache
    prior,_,prior_trials=fc.collect(directory)
    grades={(r["id"],r["sha256"]):dict(score=r["score"],why=r["why"]) for r in prior["details"]}
    plan,groups=inputs(root)
    data=[prior_trials[1].copy() if not partial else {},{}]
    n=2 if partial else 5
    for i,(row,name,role) in enumerate(zip(logs,names[:n],roles[:n],strict=True)):
        rc.expect(row["name"]==name and re.fullmatch(r"relations-"+role+r"-\d{8}-\d{6}\.jsonl",row["file"]) and
                  re.fullmatch("[a-z0-9-]+",row["batch"]),"invalid audit record")
        path=store/row["file"]
        rc.expect(sha256(path.read_bytes()).hexdigest()==row["sha256"],"changed input or reply")
        data[0 if i==0 else 1].update(rc.run(path,groups[(3,3,1,0,2)[i]]))
    pool=rc.distinct(data,"subjects")
    for split in ("fields","transfer","development","validation"):
        for cid,items in rc.distinct(data,split).items():
            diff=[p for p in items if (cid,p[0]) not in grades]
            if diff:pool[cid]=diff
    return plan,{k:v for s in reversed(groups) for k,v in s.items()},data,grades,pool


def collect(directory=None):
    root=directory/"cases" if directory else src
    logs=rc.table(root/"SubjectRuns.tsv")
    plan,cases,results,prior,pool=tables(logs,directory)
    new=rc.marks(root/"SubjectReview.tsv",pool)
    rc.expect(not set(prior).intersection(new),"existing rating changed")
    all_ratings={**prior,**new}
    used={(k[0],rc.digest(r["answer"]))for q in results for k,r in q.items()}
    report=rc.compare(cases,results,{k:all_ratings[k]for k in used},
                      {"subjects":categories,"fields":fc.categories,"transfer":tc.groups,
                       "validation":rc.groups,"development":rc.groups},frozen)
    report.update(cases=list(cases.values()),plan=plan,additional=len(new),trials=list(names))
    return report,logs,results


post_names=("post-subjects","post-fields","post-transfer","post-repeat")
post_roles=("check","check","check","retest")


def replay_data(logs,directory=None):
    """Revisit all 272 items. These replays are not unseen items."""
    root=directory/"cases" if directory else src
    store=directory/"raw" if directory else cache
    _,groups=inputs(root)
    prior,_,original=collect(directory)
    ratings={(r["id"],r["sha256"]):dict(score=r["score"],why=r["why"]) for r in prior["details"]}
    revised={}
    for i,(row,name,role) in enumerate(zip(logs,post_names,post_roles,strict=True)):
        rc.expect(row["name"]==name and re.fullmatch(r"relations-"+role+r"-\d{8}-\d{6}\.jsonl",row["file"]) and
                  re.fullmatch("[a-z0-9-]+",row["batch"]),"invalid retest file")
        path=store/row["file"]
        rc.expect(sha256(path.read_bytes()).hexdigest()==row["sha256"],"changed retest output")
        revised.update(rc.run(path,groups[(3,1,0,2)[i]]))
    pool={}
    for split in ("subjects","fields","transfer","development","validation"):
        for cid,items in rc.distinct([revised],split).items():
            pending=[p for p in items if (cid,p[0]) not in ratings]
            if pending:pool[cid]=pending
    return prior,original,revised,ratings,pool


def replay(directory=None):
    root=directory/"cases" if directory else src
    logs=rc.table(root/"SubjectFinalRuns.tsv")
    prior,original,revised,known,pool=replay_data(logs,directory)
    ratings=rc.marks(root/"SubjectFinalReview.tsv",pool)
    rc.expect(not set(ratings).intersection(known),"rerating prior output")
    cases={c["id"]:c for c in prior["cases"]}
    parts={"subjects":categories,"fields":fc.categories,"transfer":tc.groups,
           "validation":rc.groups,"development":rc.groups}
    trials=[original[0],revised]
    grades={**known,**ratings}
    used={(k[0],rc.digest(r["answer"]))for q in trials for k,r in q.items()}
    result=rc.compare(cases,trials,{k:grades[k]for k in used},parts,frozen)
    result.update(additional=len(ratings),trials=list(post_names))
    plan=json.loads((root/"SubjectFinalPlan.json").read_text(encoding="utf-8-sig"))
    rc.expect(set(plan["code"])==set(prior["plan"]["code"]) and plan["inputSha"]==frozen and
              datetime.fromisoformat(prior["plan"]["created"])<datetime.fromisoformat(plan["adopted"]) and
              all(re.fullmatch("[a-z0-9]{64}",v) for v in plan["code"].values()),"incorrect revision record")
    result["plan"]=plan
    return result,logs,revised


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path,nargs="?")
    opts=parser.parse_args()
    report,_,_=collect(opts.directory)
    final,_,_=replay(opts.directory)
    if opts.directory:
        expected=json.loads((opts.directory/"checks"/"subjects.json").read_text(encoding="utf-8"))
        rc.expect(report==expected,"published results differ")
        expected=json.loads((opts.directory/"checks"/"subjects-final.json").read_text(encoding="utf-8"))
        rc.expect(final==expected,"replay comparison changed")
    for r in report["summary"]+final["summary"]:
        print(r["split"],r["engine"],r["stage"],r["ok"],r["unsure"],r["wrong"],r["total"])
