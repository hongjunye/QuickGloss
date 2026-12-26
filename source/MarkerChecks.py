"""Recompute the warning previews without including third-party texts in the archive."""
from pathlib import Path
import json
from collections import Counter
from NotationChecks import inputs, doc_rows, pairs, path_for
from InlineChecks import text, ensure, digest
from RelationChecks import digest as string_hash
src=Path(__file__).resolve().parent
cache=src/"lib"/"140"


def examples():
    # Keep words on both sides of the mismatch to check the first position.
    for n in (0,4,11,12,13,23,64,160):
        prefix=" ".join(map(str,range(101,n+101)))
        for kind,before,after,look in (
            ("same","42 73% 42","42 73% 42",""),
            ("amount","42 73% 45","42 37% 45","73%|37%"),
            ("unit","55 mm 57","55 cm 57","mm|cm"),
            ("extra","10 23","10 77 23","77"),
            ("missing","11 61 35","11 35","61"),
            ("copies","16 16 12","16 12","16"),
            ("order","21 37 44","37 21 44","21|37"),
            ("repeat_order","28 88 28","88 28 28","28|88"),
            ("symbol","19 ≤ 6%","19 ≥ 6%","≤|≥"),
            ("duration","7 days","7","day"),
            ("abbr","ABC 47 61","XYZ 47 61","ABC|XYZ"),
            ("end","33 75 64","33 75 59","64|59"),
            ("near","34 9 11 44 73 24 73","34 6 11 44 73 67 73","9|6"),
            ("url","https://example.org/start?code=private123","https://example.org/end?code=private456","网址"),
            ("signed","8 -54 22","8 +54 22","-54|+54"),
            ("range","83 13 21 22 67","83 31 51 67","13|31"),
        ):
            a=("The record lists "+prefix+" "+before).replace("  "," ")
            b=("记录中列出 "+prefix+" "+after).replace("  "," ")
            yield dict(source=a,answer=b,kind=kind,n=n,look=look.split("|") if look else [])



def checks(items,before,after):
    ensure(len(items)==len(before)==len(after)==128,"incomplete marker controls")
    flags=0
    hidden=0
    rows=[]
    for item,prior,current in zip(items,before,after,strict=True):
        kind=item["kind"]
        ensure(bool(prior)==bool(current)==(kind!="same"),"flag status changed")
        rows.append(dict(**item,before=prior,after=current))
        if not current:continue
        flags+=1
        a,b=prior.rsplit("  ·  ",1)[-1].split(" → ")
        hidden+=a==b
        ensure(len(current)<90 and "http" not in current and "private" not in current,"warning too long or contains address")
        ensure(all(k in current for k in item["look"]),"expected marker absent")
        if " → " in current:
            x,y=current.split("　")[-1].split(" → ")
            ensure(x!=y,"same preview on both sides")
        if kind in ("order","repeat_order"):
            ensure("顺序" in current,"missed change of order")
        if kind in ("copies","missing","duration"):
            ensure("在译文中未匹配" in current,"incorrect missing side")
        if kind=="extra":
            ensure("在原文中未匹配" in current,"incorrect extra side")
    return dict(rows=rows,flagged=flags,hidden=hidden)


def read_reasons(file):
    values=[json.loads(s) for s in text(file).splitlines()]
    ensure([x["index"] for x in values]==list(range(len(values))),"incorrect order")
    return [x["reason"] for x in values]


def category(why):
    if not why:return "quiet"
    if not why.startswith("请核对数字"):return "other"
    if "在译文中未匹配" in why:return "missing"
    if "在原文中未匹配" in why:return "extra"
    if "顺序" in why:return "reordered"
    return "different"


def collect(directory=None,archive=None):
    items=list(examples())
    index="checks/marker-comparison.json"
    fn="cases/MarkerPlan.json"
    if directory:
        plan=json.loads(text(directory/fn))
        if (src/"MarkerPlan.json").exists():
            ensure(plan==json.loads(text(src/"MarkerPlan.json")),"unexpected plan")
        saved=json.loads(text(directory/index))
        summary=checks(items,[d["before"] for d in saved["rows"]],[d["after"] for d in saved["rows"]])
        ensure(all(saved[k]==v for k,v in summary.items()),"mismatched marker summaries")
        report=saved
    else:
        plan=json.loads(text(src/"MarkerPlan.json"))
        count=len(items)
        actual=doc_rows(inputs(src)[0])
        expected=string_hash(pairs(items+actual))
        responses=[]
        for name in ("m62a","m62c"):
            folder=path_for(name)
            ensure(plan["inputs"]==digest(folder/"pairs.jsonl")==expected,"passage input changed")
            ensure(plan[name]==digest(folder/"ratings.jsonl"),"passage output changed")
            responses.append(read_reasons(folder/"ratings.jsonl"))
        prior,now=responses
        ensure(len(prior)==len(now)==count+len(actual) and all(bool(x)==bool(y) for x,y in zip(prior,now)),
               "original and revised flags differ")
        report=checks(items,prior[:count],now[:count])
        prior,current=prior[count:],now[count:]
        ensure(all(x==y for x,y in zip(prior,current) if category(y) in ("quiet","other")),"unrelated warnings changed")
        report["pdf"]=dict(counts=dict(Counter(map(category,current))),total=len(actual),
            before_max=max(len(x or "") for x in prior),after_max=max(len(x or "") for x in current))
        if archive:
            archive.add(fn,src/"MarkerPlan.json")
            archive.write(index,json.dumps(report,ensure_ascii=False))
    ensure(string_hash(json.dumps(report,ensure_ascii=False,sort_keys=True))==plan["report"],"unrecognized marker evidence")
    return report


def replay(name,prepare):
    rows=list(examples())
    folder=path_for(name)
    content=pairs(rows)
    if prepare:
        folder.mkdir()
        (folder/"pairs.jsonl").write_text(content,encoding="utf8",newline="\n")
        print("Prepared",len(rows),"pairs")
        return
    ensure(digest(folder/"pairs.jsonl")==string_hash(content),"inputs changed")
    expected=json.loads(text(src/"MarkerPlan.json"))["replay"]
    answers=read_reasons(folder/"ratings.jsonl")
    ensure(len(answers)==len(rows) and string_hash(json.dumps(answers,ensure_ascii=False))==expected,
           "warning example changed")
    print("PASS",len(answers),"warning displays")


if __name__=="__main__":
    import argparse
    cli=argparse.ArgumentParser(description="Verify marker comparisons or repeat the authored controls offline.")
    cli.add_argument("directory",nargs="?",type=Path)
    group=cli.add_mutually_exclusive_group()
    group.add_argument("--check")
    group.add_argument("--prepare")
    args=cli.parse_args()
    if args.check or args.prepare:replay(args.prepare or args.check,bool(args.prepare))
    else:
        report=collect(args.directory)
        print("Verified",len(report["rows"]),"controls and",report["pdf"]["total"],"document records")
