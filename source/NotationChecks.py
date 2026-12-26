"""Check reading warnings against labeled fixtures and identical stored document pairs.

Run with the root of an extracted TestData ZIP, or from the original repository
without arguments. Use --prepare NAME to replay the 120 original fixtures with
a freshly compiled test program. Original third-party text stays in local QA.
"""
import argparse
from collections import Counter
from datetime import datetime
import json
from pathlib import Path
import re

from InlineChecks import digest, ensure, text, table
from RelationChecks import digest as string_hash

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
plan_name="NotationPlan.json"
files={"d":("NotationCases.tsv","development","N",48),
       "p":("NotationTransfer.tsv","validation","P",48),
       "q":("NotationBoundary.tsv","boundary","H",24)}
labels=("a","b","c")
jobs=("articlepdf","articlehyfull","patentpdf","patenthy")


def pairs(rows):
    return "".join(json.dumps([r["source"],r["answer"]],ensure_ascii=False)+"\n" for r in rows)


def inputs(root):
    plan=json.loads(text(root/plan_name))
    ensure(datetime.fromisoformat(plan["frozen"])<datetime.fromisoformat(plan["created"])<
           datetime.fromisoformat(plan["finalized"]),"invalid dates")
    sets={}
    for group,(file,key,prefix,n) in files.items():
        ensure(digest(root/file)==plan[key],"changed notation fixture")
        rows=table(root/file)
        ensure(len(rows)==n and all(t["source"] and t["answer"] and t["id"]==prefix+f"{i:02d}" and
               t["expect"] in ("ok","flag") and t["category"] in ("heading","date","duration","safe","changed")
               for i,t in enumerate(rows,1)),"incomplete controls")
        sets[group]=rows
    ensure(len({(r["source"],r["answer"]) for rows in sets.values() for r in rows})==120,"duplicate source/answer pair")
    return plan,sets


def snapshots(plan,part,rows,directory=None,archive=None):
    results={}
    content=string_hash(pairs(rows))
    for stage in labels:
        key=part+"61"+stage
        path=cache/("review-"+key)
        record=plan["trials"][key]
        ensure(record["input"]==content,"pairs differ from those scored")
        if not directory:
            ensure(digest(path/"pairs.jsonl")==content and
                   "PASS identical input pairs evaluated locally" in text(path/"v140.log"),"missing verification")
        fn="raw/notation-"+key+".jsonl"
        raw=path/"ratings.jsonl" if directory is None else directory/fn
        ensure(digest(raw)==record["output"],"ratings changed")
        # Real document diagnostics sometimes include words or identifiers.
        # Keep only the counts and hashes for those, and all synthetic diagnostics.
        if archive and part!="r":
            archive.add(fn,raw)
        ratings=[json.loads(s) for s in text(raw).splitlines()]
        ensure([r["index"] for r in ratings]==list(range(len(rows))),"rating order changed")
        results[stage]=[r["reason"] for r in ratings]
    return results


def stats(rows,ratings):
    out=[]
    for name,results in ratings.items():
        over=[r["id"] for r,b in zip(rows,results,strict=True) if r["expect"]=="ok" and b]
        missed=[r["id"] for r,b in zip(rows,results,strict=True) if r["expect"]=="flag" and not b]
        out.append(dict(stage=name,correct=len(rows)-len(over)-len(missed),extra=over,missed=missed))
    return out


def doc_rows(plan):
    rows=[]
    for job in jobs:
        event=plan["documents"][job]
        ensure(re.fullmatch("[a-z0-9-]+",event["batch"]),"invalid document group")
        log=text(cache/event["batch"]/(job+".log"))
        link=re.search(r"results[\\/]("+job+r"-\d{8}-\d{6})[\\/]",log)
        ensure(link and "status=ok" in log,"missing final document log")
        path=cache/"results"/link[1]/"review.jsonl"
        ensure(digest(path)==event["sha256"],"local document input changed")
        for n,line in enumerate(text(path).splitlines(),1):
            row=json.loads(line)
            if (row["reason"] or "").startswith(("提取到无法","短片段没有")):
                continue
            rows.append(dict(id=job+"-"+str(n),group=job,**row))
    return rows


def documents(plan):
    """Compare alerts, without including the articles or translations themselves."""
    rows=doc_rows(plan)
    flags=snapshots(plan,"r",rows)
    data=[]
    for i,row in enumerate(rows):
        if (row["reason"] or "").startswith("扫描题名"):
            continue
        pair=pairs([row])
        state="".join("1" if flags[k][i] else "0" for k in labels)
        data.append(dict(id=row["id"],name=row["name"],sha256=string_hash(pair),flags=state))
    return data


def summary(data):
    ensure(len(data)==2526 and len({r["id"] for r in data})==len(data),"bad document count")
    groups={}
    for row in data:
        task,n=row["id"].split("-")
        ensure(n.isdigit() and task in jobs and re.fullmatch("[A-Za-z0-9]+",row["name"]) and
               re.fullmatch("[a-f0-9]{64}",row["sha256"]) and re.fullmatch("[01]{3}",row["flags"]),"bad fingerprint")
        groups.setdefault((task,row["name"]),[]).append(row["flags"])
    results=[]
    for (job,name),values in groups.items():
        n=[sum(v[i]=="1" for v in values) for i in range(3)]
        results.append(dict(job=job,name=name,n=len(values),old=n[0],trial=n[1],final=n[2],
                            removed=sum(v[0]=="1" and v[2]=="0" for v in values),
                            added=sum(v[0]=="0" and v[2]=="1" for v in values)))
    ensure(len(results)==12,"missing pair of document outputs")
    return results


def collect(directory=None,archive=None):
    root=src if directory is None else directory/"cases"
    plan,sets=inputs(root)
    result={}
    if archive:
        for filename in [plan_name]+[f[0] for f in files.values()]:
            archive.add("cases/"+filename,src/filename)
    for group,rows in sets.items():
        ratings=snapshots(plan,group,rows,directory,archive)
        result[group]=dict(cases=rows,scores=stats(rows,ratings),ratings=ratings,
                           expected=dict(Counter(t["expect"] for t in rows)))
    pairs_file="checks/notation-pdf.json"
    samples=documents(plan) if directory is None else json.loads(text(directory/pairs_file))
    # Tie the de-identified index to the original local evaluation. Exchanging
    # flags between two rows can leave every aggregate in the table unchanged.
    snapshot=json.dumps(samples,ensure_ascii=False)
    ensure(string_hash(snapshot)==plan["review_index"],"document pair index differs from the evaluation")
    if directory and (src/plan_name).is_file():
        ensure(plan==json.loads(text(src/plan_name)),"document plan differs from the source kit")
    report=dict(sets=result,pdf=summary(samples),data=["review-"+k for k in plan["trials"]])
    if archive:
        archive.write(pairs_file,snapshot)
        archive.write("checks/notation.json",json.dumps(report,ensure_ascii=False))
    if directory:
        ensure(report==json.loads(text(directory/"checks"/"notation.json")),"mismatched report")
    return report


def path_for(name):
    ensure(re.fullmatch("[a-z0-9-]{1,55}",name),"use a plain lowercase trial label")
    return cache/("review-"+name)


def replay(name,prepare):
    plan,samples=inputs(src)
    rows=[x for v in samples.values() for x in v]
    path=path_for(name)
    content=pairs(rows)
    if prepare:
        path.mkdir(parents=True,exist_ok=False)
        (path/"pairs.jsonl").write_text(content,encoding="utf-8",newline="\n")
        print("Prepared",len(rows),"pairs")
        return
    ensure(digest(path/"pairs.jsonl")==string_hash(content),"sample content changed")
    raw=[json.loads(x) for x in text(path/"ratings.jsonl").splitlines()]
    ensure([item["index"] for item in raw]==list(range(len(rows))),"missing evaluations")
    result=stats(rows,{"current":[r["reason"] for r in raw]})[0]
    print(result)
    ensure(result["correct"]==len(rows),"unexpected warning or missed mismatch")


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("directory",type=Path,nargs="?")
    mode=cli.add_mutually_exclusive_group()
    mode.add_argument("--prepare")
    mode.add_argument("--check")
    args=cli.parse_args()
    if args.prepare or args.check:
        replay(args.prepare or args.check,bool(args.prepare))
    else:
        report=collect(args.directory)
        for k,v in report["sets"].items():
            print(k,len(v["cases"]),[q["correct"] for q in v["scores"]])
        print("Document pairs",{k:sum(m[k] for m in report["pdf"]) for k in ("n","old","final","removed","added")})
