"""Verify fixed Mozilla sentence boundaries, literal tokens and direction.

The low-level outputs and slot tables stay available. Scores refer to the
final text delivered by the app. No model is consulted during evaluation.
"""
import argparse
import json
import re
from datetime import datetime
from hashlib import sha256
from pathlib import Path

from RelationChecks import digest,expect,table

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
format_table_digest = "2c9cb7b5f49198454e9850ab97d5dc493efd445850aa5cada6be51db1898aa1c"  # SHA-256 of the normalized TSV fixture
fixed={
    "MixedLabels.tsv":"81c36fbb84441d15a33ebe4112c983e965474d4a07ef28e81f71b9df4440678c",
    "Punctuation.tsv":"cad4b25403ae9899d29326342f7bc4d4ce268ef793c9c66ca18d4b4c1ce7268f",
    "FormatTransfer.tsv":"6a8efa368c3f3aa5df4cd6d31e1997279c15eba3e2a44aa96afaefd19641edbc",
    "FormatTokens.tsv":format_table_digest,
}
studies={"before":"punctuation-a-52","split":"form-debug-54d","space":"form-debug-54e",
         "count":"form-debug-54f","first":"punctuation-54","release":"punctuation-56",
         "probe":"format-probe-52b","fresh":"format-final-54","repair":"format-finish-56",
         "prelabel":"labels-first-54","labels":"labels-after-55","button":"labels-finish-56"}


def data(root=src):
    for f,h in fixed.items():
        expect(digest((root/f).read_text(encoding="utf-8-sig"))==h,f+" changed")
    plan=json.loads((root/"FormatPlan.json").read_text(encoding="utf-8-sig"))
    expect(plan["transfer"]==fixed["FormatTransfer.tsv"] and plan["punctuation"]==fixed["Punctuation.tsv"]
           and datetime.fromisoformat(plan["frozen"])<datetime.fromisoformat(plan["created"]),
           "trial order")
    primary=table(root/"Punctuation.tsv")
    independent=table(root/"FormatTransfer.tsv")
    expect(len(primary)==60 and len(independent)==48 and len({x["source"] for x in primary+independent})==108,
           "duplicate source")
    cases={r["id"]:r for r in primary+independent}
    tokens={r["id"]:r["exact"].split("|") for r in table(root/"FormatTokens.tsv")}
    expect(len(tokens)==51 and all(all(t and t in cases[k]["source"] for t in seq) for k,seq in tokens.items()),
           "unmatched literal token")
    labels=json.loads((root/"MixedPlan.json").read_text(encoding="utf-8-sig"))
    timing=[datetime.fromisoformat(x[k])for x in [plan,labels]for k in ["frozen","created"]]
    expect(labels["transfer"]==fixed["FormatTransfer.tsv"] and labels["mixed"]==fixed["MixedLabels.tsv"]
           and labels["punctuation"]==plan["punctuation"] and all(a<b for a,b in zip(timing,timing[1:])),
           "mixed experiment sequence")
    mixed=table(root/"MixedLabels.tsv")
    for item in mixed:
        key=item["id"]
        expect(re.fullmatch(r"M\d\d",key) and key not in cases,"duplicate label")
        tokens[key]=item.pop("tokens").split("|")
        expect(all(t and t in item["source"]for t in tokens[key]),"invalid sample literal")
        cases[key]=item
    expect(len(mixed)==48 and len({x["source"] for x in cases.values()})==156,"duplicate mixed source")
    return plan,labels,cases,tokens


def boundaries(original,answer):
    # Only on cases dedicated to sentence boundaries. Do not treat a point
    # in a file name, URL, abbreviation or genuine decimal as a new sentence.
    if re.search(r'(?<=[A-Za-z0-9%"”\)])[\.\?!](?=[a-zA-Z]{2})',answer):
        return "joined"
    numbers=re.findall(r"\d+(?:\.\d+)?",original)
    for num in re.findall(r"\d+\.\d+",answer):
        if num not in numbers and all(side in numbers for side in num.split(".")):
            return "decimal"
    return ""


def assess(label,rows,directions,cases,tokens):
    series="J" if label in ("probe","fresh","repair") else ("M" if label in ("prelabel","labels","button") else "P")
    batch=[q for q in cases.values() if q["id"].startswith(series)]
    details=[]
    if series!="P" or label in ("first","release"):
        expect(set(directions)=={q["id"] for q in batch},"missing recorded direction")
    for q,r in zip(batch,rows,strict=True):
        k=q["id"]
        failed=r["review"]=="EmptyFragment"
        expect(all(q[f]==r[f] for f in q) and r["engine"]=="mozilla" and r["mode"]=="Auto"
               and r["required"]==r["forbidden"]=="" and
               ((failed and not r["answer"] and r["first_ms"]==-1) or
                (not failed and r["answer"].strip() and 0<=r["first_ms"]<=r["ms"])) and
               len(r["model_outputs"])==len(r["prompts"])>0,
               "incomplete format test "+k)
        answer=r["answer"]
        required=tokens.get(k,[])
        missing=[s for s in required if s not in answer]
        issue=boundaries(q["source"],answer) if q["category"]=="sentence" else None
        direction=directions.get(k)
        expected=1 if q["category"]=="English" or (series=="M" and q["category"]!="reverse") else 2
        # This additional count was motivated by damaged Han labels in J.
        # It must not retroactively change the prespecified literal metric.
        secondary=re.findall(r"[\u3400-\u9fff]{2,}",q["source"]) if series=="J" and expected==1 else []
        details.append(dict(id=k,issue=issue,expected=expected,direction=direction,missing=missing,
                            required=required,observed=secondary,damaged=[s for s in secondary if s not in answer],
                            category=q["category"],warned=bool(r["review"]),failed=failed))
    return dict(total=len(details),failures=sum(t["failed"]for t in details),warnings=sum(t["warned"] for t in details),
                sentences=sum(t["issue"] is not None for t in details),
                joined=sum(t["issue"]=="joined" for t in details),
                decimal=sum(t["issue"]=="decimal" for t in details),
                tokens=sum(len(t["required"]) for t in details),
                missing=sum(len(t["missing"]) for t in details),
                routed=sum(t["direction"]==t["expected"] for t in details) if directions else None,
                observed=sum(len(t["observed"])for t in details),
                damaged=sum(len(t["damaged"])for t in details),
                details=details)


def evaluate(store,archive=None):
    root=store/"cases" if store else src
    plan,labels,cases,tokens=data(root)
    result,raw={},{}
    if archive:
        for name in [*fixed,"FormatPlan.json","MixedPlan.json"]:
            archive.add("cases/"+name,root/name)
    for label,folder in studies.items():
        if store:
            log=store/"checks"/"format"/(label+".txt")
            path=store/"raw"/("format-"+label+".jsonl")
            lines=log.read_text(encoding="utf-8").splitlines()
        else:
            log=cache/folder/"punctuation.log"
            lines=log.read_text(encoding="utf-8-sig").splitlines()
            name=next(l.split()[1]for l in lines if l.startswith("Record "))
            expect(re.fullmatch(r"punctuation-\d{8}-\d{6}\.jsonl",name),"format data path")
            path=cache/name
            lines=[l for l in lines if l.startswith(("Record ","Direction ","PASS "))]
            lines.append("SHA256 "+sha256(path.read_bytes()).hexdigest())
            if archive:
                archive.write("checks/format/"+label+".txt","\n".join(lines)+"\n")
                archive.add("raw/format-"+label+".jsonl",path)
        expect(lines[-1]=="SHA256 "+sha256(path.read_bytes()).hexdigest() and
               "PASS both local modes isolated from API transport" in lines and
               any(x.startswith(("PASS one fast output per punctuation case","PASS one fast result per punctuation case")) for x in lines),
               "not a complete format run")
        directions={}
        for line in lines:
            if line.startswith("Direction "):
                _,k,d=line.split()
                expect(k not in directions and d in ("1","2"),"invalid direction")
                directions[k]=int(d)
        rows=[json.loads(line) for line in path.read_text(encoding="utf-8-sig").splitlines()]
        result[label]=assess(label,rows,directions,cases,tokens)
        raw["format-"+label]=rows
    changes=sum(a["answer"]!=b["answer"] for a,b in zip(raw["format-count"],raw["format-release"],strict=True))
    expect(all(result[k]["observed"]==8 for k in ("probe","fresh","repair")),"incorrect diagnostic group")
    expect(all(result[k]["tokens"]==64 for k in ("prelabel","labels","button")),"incorrect literal count")
    return dict(summary=result,cases=list(cases.values()),changed=changes,plan=plan,labels=labels),raw


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("directory",type=Path,nargs="?")
    directory=cli.parse_args().directory
    result,_=evaluate(directory)
    if directory:
        reference=json.loads((directory/"checks"/"format"/"summary.json").read_text(encoding="utf-8"))
        expect(result==reference,"format report differs")
    for k,row in result["summary"].items():
        print(k,{f:v for f,v in row.items() if f!="details"})


if __name__=="__main__":
    main()
