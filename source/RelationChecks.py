"""Reproduce a masked assessment of concept/value pairs in translation.

Both models translate the same 96 synthetic sentences. Only the first 48
may be used during development. Hide the engine, run, review hint, timings
and prompts until each distinct output for a held-out source has a rating.
Identical output for one source receives one rating across engines/runs.
"""
import argparse
import csv
import hashlib
import io
import json
import statistics
from pathlib import Path

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
input_hash="d387a5beb465e109afbc1ccf6b25199f02fc2277ee6914a220631e44f064ec77"
groups=("central","spread","interval","effect","inference","control")
engines=("mozilla","hy3")
scores=("保留","存疑","错误")


def expect(success,message):
    if not success:
        raise ValueError(message)


def digest(s):
    return hashlib.sha256(s.encode("utf-8")).hexdigest()


def table(path):
    return list(csv.DictReader(io.StringIO(path.read_text(encoding="utf-8-sig")),delimiter="\t"))


def inputs():
    path=src/"StatRelations.tsv"
    expect(digest(path.read_text(encoding="utf-8-sig"))==input_hash,"statistical inputs changed")
    rows=table(path)
    expected=[prefix+f"{i:02d}" for prefix in ("D","V") for i in range(1,49)]
    expect([r["id"] for r in rows]==expected and len({r["source"] for r in rows})==96,"invalid input order")
    for i,r in enumerate(rows):
        expect(r["split"]==("development" if i<48 else "validation") and r["category"] in groups
               and r["source"] and r["criterion"],"invalid input "+r["id"])
    return {r["id"]:r for r in rows}


def run(path,cases,dev=False):
    prefix="relations-dev-" if dev else "relations-"
    expect(path.name.startswith(prefix) and path.suffix==".jsonl","unexpected trial name")
    data={}
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        r=json.loads(line)
        key=(r["id"],r["engine"])
        test=cases[r["id"]]
        expect(key not in data and key[1] in engines,"duplicate output")
        expect(all(r[k]==test[k] for k in ("split","category","source")) and
               r["required"]==r["forbidden"]=="" and r["mode"]=="Auto","case differs from fixed input")
        expect(0<=r["first_ms"]<=r["ms"] and r["answer"].strip() and r["raw"] and
               len(r["prompts"])==len(r["model_outputs"])>0,"incomplete timing or capture "+key[0])
        if len(test["criterion"])>=12:
            # A Chinese scoring criterion may itself be a verbatim
            # substring of the Chinese test sentence. In that case, only
            # discount complete copies of the actual input sentence.
            prompt=json.dumps(r["prompts"],ensure_ascii=False)
            if test["criterion"] in test["source"]:
                literal=json.dumps(test["source"],ensure_ascii=False)[1:-1]
                prompt=prompt.replace(literal,"")
            expect(test["criterion"] not in prompt,"criterion in model input: "+key[0])
        data[key]=r
    expect(set(data)=={(cid,e) for cid,t in cases.items() if not dev or t["split"]=="development" for e in engines},
           "incomplete statistical run")
    return data


def distinct(trials,split):
    pool={}
    for data in trials:
        for (cid,_),r in data.items():
            if r["split"]!=split:
                continue
            answer=r["answer"]
            pool.setdefault(cid,{})[digest(answer)]=answer
    def order(cid,key):
        return digest("QuickGloss-1.40|"+cid+"|"+key)
    return {cid:sorted(items.items(),key=lambda kv:order(cid,kv[0])) for cid,items in sorted(pool.items())}


def review(cases,trials,split,first=1,last=48):
    for cid,answers in distinct(trials,split).items():
        if first<=int(cid[1:])<=last:
            print(cid,cases[cid]["source"],cases[cid]["criterion"])
            for i,(_,answer) in enumerate(answers):
                print(chr(65+i),answer.replace("\n"," ↵ "))


def marks(path,pool):
    rows=table(path)
    values={}
    for r in rows:
        key=(r["id"],r["answer_sha256"])
        expect(key not in values and r["score"] in scores and r["why"].strip(),"invalid rating "+key[0])
        values[key]=dict(score=r["score"],why=r["why"])
    expect(set(values)=={(cid,h) for cid,outputs in pool.items() for h,a in outputs},
           "missing rating or changed translation")
    return values


def compare(cases,trials,ratings,partitions=None,case_hash=input_hash):
    summary=[]
    details=[]
    for stage,data in zip(("before","after"),trials,strict=True):
        for (cid,engine),r in data.items():
            key=digest(r["answer"])
            details.append(dict(stage=stage,id=cid,engine=engine,category=r["category"],split=r["split"],
                                sha256=key,hint=r["review"],ms=r["ms"],cold=r["cold"],**ratings[cid,key]))
    if partitions is None:
        partitions={k:groups for k in ("development","validation")}
    for split,topics in partitions.items():
        for engine in engines:
            for stage in ("before","after"):
                rows=[r for r in details if r["stage"]==stage and r["engine"]==engine and r["split"]==split]
                def profile(selected):
                    return dict(total=len(selected),ok=sum(r["score"]==scores[0] for r in selected),
                                wrong=sum(r["score"]==scores[2] for r in selected),
                                unsure=sum(r["score"]==scores[1] for r in selected),
                                hinted=sum(bool(r["hint"]) for r in selected),
                                flaggedWrong=sum(bool(r["hint"]) and r["score"]==scores[2] for r in selected),
                                warm_ms=round(statistics.median(r["ms"] for r in selected if not r["cold"]),3))
                summary.append(dict(split=split,engine=engine,stage=stage,**profile(rows),
                                   groups={g:profile([r for r in rows if r["category"]==g]) for g in topics}))
    moves=[]
    for cid,c in cases.items():
        for engine in engines:
            a,b=[ratings[cid,digest(t[cid,engine]["answer"])]["score"] for t in trials]
            if a!=b:
                moves.append(dict(id=cid,engine=engine,split=c["split"],before=a,after=b,
                                  improved=scores.index(a)>scores.index(b)))
    return dict(inputSha=case_hash,distinct=len(ratings),summary=summary,details=details,moves=moves)


def assess(before,after,labels=None):
    cases=inputs()
    trials=[run(f,cases) for f in (before,after)]
    pool={**distinct(trials,"development"),**distinct(trials,"validation")}
    ratings=marks(labels or src/"StatReview.tsv",pool)
    return compare(cases,trials,ratings),trials


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("before",type=Path)
    cli.add_argument("after",type=Path)
    cli.add_argument("--mask",choices=("development","validation"))
    cli.add_argument("--first",type=int,default=1)
    cli.add_argument("--last",type=int,default=48)
    args=cli.parse_args()
    if args.mask:
        cases=inputs()
        trials=[run(f,cases) for f in (args.before,args.after)]
        review(cases,trials,args.mask,args.first,args.last)
        return
    result,_=assess(args.before,args.after)
    for stats in result["summary"]:
        print(json.dumps({k:v for k,v in stats.items() if k!="groups"},ensure_ascii=False))


if __name__=="__main__":
    main()
