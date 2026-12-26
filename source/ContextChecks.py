"""Verify the masked context study, either locally or from an extracted TestData.zip.

Evaluate the recorded meaning criterion in each source independently. A single
answer for a single source always has the same rating across builds and engines.
Keep the first transfer run separate from any subsequent tuning and re-test.
"""
import argparse
from collections import Counter
from datetime import datetime
import json
from pathlib import Path
import re

import RelationChecks as rc
from InlineChecks import digest, text

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
splits={"B":"senses","G":"freshsenses"}
kinds=("shopping","order","center","age")
stages=("base","proposed","interim","final")
parts=("ContextCases.tsv","ContextTransfer.tsv","ContextPlan.json","ContextRuns.tsv","ContextReview.tsv")


def inputs(root):
    plan=json.loads(text(root/parts[2]))
    rc.expect(datetime.fromisoformat(plan["frozen"])<datetime.fromisoformat(plan["created"])<
              datetime.fromisoformat(plan["adopted"]),"check context study chronology")
    rc.expect(all(re.fullmatch("[a-f0-9]{64}",h) for k in ("baseline","candidate","release")
                  for h in plan[k].values()),"bad source signature")
    cases={}
    for name,letter,key in zip(parts[:2],splits,("devSha","holdoutSha"),strict=True):
        path=root/name
        rc.expect(digest(path)==plan[key],"altered context inputs "+name)
        rows=rc.table(path)
        rc.expect(len(rows)==64 and Counter(r["category"] for r in rows)==dict.fromkeys(kinds,16),
                  "missing context group")
        for i,r in enumerate(rows,1):
            rc.expect(r["id"]==letter+f"{i:02d}" and r["split"]==splits[letter] and
                      r["source"] and r["criterion"],"missing source or criterion "+r["id"])
            cases[r["id"]]=r
    rc.expect(len({r["source"] for r in cases.values()})==128,"duplicate context input")
    return plan,cases


def recordings(directory,archive,plan,cases,logs):
    trials={k:{} for k in stages}
    rc.expect(Counter((r["stage"],r["set"]) for r in logs)==
              dict.fromkeys([(s,b) for b in splits for s in stages],1)
              and len({r["file"] for r in logs})==len(logs),"missing context recording")
    raw={}
    for rec in logs:
        stage=rec["stage"]
        letter=rec["set"]
        name=rec["file"]
        rc.expect(re.fullmatch(r"relations-check-\d{8}-\d{6}\.jsonl",name) and
                  re.fullmatch(r"sense-[a-z0-9-]+",rec["batch"]),"bad trial path")
        path=(directory/"raw" if directory else cache)/name
        rc.expect(digest(path)==rec["sha256"],"changed context trial "+name)
        if directory is None:
            log=text(cache/rec["batch"]/"relations-check.log")
            rc.expect("Record "+name in log and "PASS both local modes isolated from API transport" in log and
                      "PASS two outputs per statistical case" in log,"missing context checks")
        if archive:
            archive.add("raw/"+name,path)
        data=rc.run(path,{k:v for k,v in cases.items() if k[0]==letter})
        if letter=="G":
            rc.expect(all(datetime.fromisoformat(r["utc"])>datetime.fromisoformat(plan["created"])
                          for r in data.values()),"early transfer run")
        trials[stage].update(data)
        raw["context-"+letter+"-"+stage]=list(data.values())
    return trials,raw


def collect(directory=None,archive=None):
    root=directory/"cases" if directory else src
    plan,cases=inputs(root)
    if archive:
        for name in parts:
            archive.add("cases/"+name,root/name)
    logs=rc.table(root/parts[3])
    trials,raw=recordings(directory,archive,plan,cases,logs)
    pool={k:v for split in splits.values() for k,v in rc.distinct(trials.values(),split).items()}
    ratings=rc.marks(root/parts[4],pool)
    initial={k:v for split in splits.values() for k,v in rc.distinct(
        [trials["base"],trials["proposed"]],split).items()}
    lines="id\tanswer_sha256\tscore\twhy\n"
    for cid,answers in initial.items():
        for h,_ in answers:
            note=ratings[cid,h]
            lines+="\t".join((cid,h,note["score"],note["why"]))+"\n"
    rc.expect(rc.digest(lines)==plan["firstRatingSha"],"first ratings were changed")
    for stage in stages[:2]:
        rc.expect(all(datetime.fromisoformat(r["utc"])<datetime.fromisoformat(plan["adopted"])
                      for r in trials[stage].values()),"re-test chronology")
    results={}
    for letter in splits:
        subset={k:v for k,v in cases.items() if k[0]==letter}
        by_stage={}
        for stage,data in trials.items():
            detail=[]
            for (cid,engine),row in data.items():
                if cid not in subset:
                    continue
                h=rc.digest(row["answer"])
                detail.append(dict(id=cid,engine=engine,category=row["category"],sha256=h,**ratings[cid,h]))
            stats={}
            for engine in rc.engines:
                selected=[r for r in detail if r["engine"]==engine]
                counts=[sum(r["score"]==q for r in selected) for q in rc.scores]
                rc.expect(sum(counts)==64,"incomplete scores")
                stats[engine]=dict(zip(("ok","unsure","wrong"),counts,strict=True))
            by_stage[stage]=dict(stats=stats,detail=detail)
        results[letter]=by_stage
    result=dict(plan=plan,cases=list(cases.values()),summary=results,distinct=len(ratings))
    if directory:
        rc.expect(result==json.loads(text(directory/"checks"/"context.json")),"context report differs")
    return result,raw


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path,nargs="?")
    result,_=collect(parser.parse_args().directory)
    for letter,stage_stats in result["summary"].items():
        for label,stats in stage_stats.items():
            print(letter,label,stats["stats"])
