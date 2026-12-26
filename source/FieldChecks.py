"""Compare real application outputs for disambiguation and person-time.

The 64 new sentences are evaluated separately.  The other 176 inputs are
replays.  Retain every earlier rating by (source ID, final-output digest).
Re-run against the extracted TestData folder with Python 3.10+.
"""
import argparse
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
import re

import RelationChecks as rc
import TransferChecks as tc

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
frozen="9043c0a0273faeb4fa0e3041d291bc058ef622c0d04d68c13454b164249f8165"
categories=("school","time","interval","everyday")
rounds=("fields-base","fields-probe","fields-first","fields-current","fields-new","fields-repeat")
roles=("check","probe","retest","check","check","retest")


def inputs(root=src):
    plan=json.loads((root/"FieldPlan.json").read_text(encoding="utf-8-sig"))
    rc.expect(datetime.fromisoformat(plan["frozen"])<datetime.fromisoformat(plan["created"]),
              "new prompts must follow candidate freeze")
    rc.expect(set(plan["before"])==set(plan["after"])==set(tc.files)|{"DictionaryIndex.cs","Offline.cs"},
              "unexpected scope of change")
    rc.expect(all(re.fullmatch("[0-9a-f]{64}",h) for part in ("before","after") for h in plan[part].values()),
              "invalid program hash")
    path=root/"FieldSenses.tsv"
    rc.expect(rc.digest(path.read_text(encoding="utf-8-sig"))==frozen==plan["inputSha"],"field cases changed")
    new=rc.table(path)
    old=tc.inputs(root)[1]
    first=rc.inputs()
    rc.expect(len(new)==64 and len({r["source"] for r in [*new,*old.values(),*first.values()]})==240,
              "incomplete or repeated case")
    for i,r in enumerate(new):
        rc.expect(r["id"]=="C%02d"%(i+1) and r["split"]=="fields" and
                  r["category"]==categories[i//16] and r["criterion"].strip() and r["source"].strip(),
                  "incorrect fields case")
    return plan,(old,{r["id"]:r for r in new},first)


def tables(logs,directory=None):
    store=directory/"raw" if directory else cache
    root=directory/"cases" if directory else src
    plan,sets=inputs(root)
    prior,_,previous=tc.collect(directory)
    known={(r["id"],r["sha256"]):dict(score=r["score"],why=r["why"]) for r in prior["details"]}
    trials=[{},{}]
    for i,(record,name,role) in enumerate(zip(logs,rounds,roles,strict=True)):
        rc.expect(record["name"]==name and re.fullmatch(r"relations-"+role+r"-\d{8}-\d{6}\.jsonl",record["file"]) and
                  re.fullmatch(r"[a-z0-9-]+",record["batch"]),"invalid field log")
        raw=store/record["file"]
        rc.expect(sha256(raw.read_bytes()).hexdigest()==record["sha256"],"raw field record changed")
        trials[i//3].update(rc.run(raw,sets[i%3]))
    keys=("answer","prompts","model_outputs","review")
    rc.expect(all(all(record[key]==trials[0][k][key] for key in keys)for k,record in previous[1].items()),
              "pre-change 352 result replay differs")
    pool=rc.distinct(trials,"fields")
    for split in ("development","validation","transfer"):
        for cid,results in rc.distinct(trials,split).items():
            pending=[r for r in results if (cid,r[0]) not in known]
            if pending:pool[cid]=pending
    return plan,sets,trials,known,pool


def collect(directory=None):
    root=directory/"cases" if directory else src
    logs=rc.table(root/"FieldRuns.tsv")
    plan,sets,trials,known,pool=tables(logs,directory)
    added=rc.marks(root/"FieldReview.tsv",pool)
    rc.expect(not set(added).intersection(known),"previously rated output was scored again")
    grades={**known,**added}
    used={(k[0],rc.digest(r["answer"])) for q in trials for k,r in q.items()}
    cases={**sets[1],**sets[0],**sets[2]}
    result=rc.compare(cases,trials,{k:grades[k] for k in used},
                      {"fields":categories,"transfer":tc.groups,
                       "validation":rc.groups,"development":rc.groups},frozen)
    result.update(cases=list(cases.values()),additional=len(added),plan=plan,
                  trials=list(rounds),identical=352)
    return result,logs,trials


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path,nargs="?")
    args=parser.parse_args()
    result,_,_=collect(args.directory)
    if args.directory:
        ref=json.loads((args.directory/"checks"/"field-senses.json").read_text(encoding="utf-8"))
        rc.expect(result==ref,"published score differs")
    for r in result["summary"]:
        print(r["split"],r["engine"],r["stage"],r["ok"],r["unsure"],r["wrong"],r["total"])


if __name__=="__main__":
    main()
