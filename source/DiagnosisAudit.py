"""Verify paired term retention in four authored Chinese-to-English sets.

With an extracted TestData folder, re-evaluate all 1,200 archived translations.
No application, desktop or network access needed. With no arguments, also check
the local IDs and digests for the separate reading-warning replay.
"""
import argparse
import csv
from datetime import datetime
import hashlib
import json
from pathlib import Path
import re

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
groups={"D":"Cases","T":"Transfer","V":"Checks","Z":"Independent"}


def check(test,message):
    if not test:raise ValueError("Compound term audit: "+message)


def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def text(file):
    return file.read_text("utf-8-sig")


def diagnosis_match(subject,answer):
    def lex(v):return re.findall(r"[a-z0-9]+",v.lower())
    words=lex(answer)
    used=set()
    for term in sorted(subject.split("+"),key=len,reverse=True):
        target=lex(term)
        for i in range(len(words)-len(target)+1):
            piece=words[i:i+len(target)]
            if piece[:-1]!=target[:-1] or piece[-1] not in (target[-1],target[-1]+"s"):continue
            loc=set(range(i,i+len(target)))
            if loc&used:continue
            used.update(loc)
            break
        else:
            return False
    return True


def collect(directory=None,archive=None,code=src):
    cases=directory/"cases" if directory else src
    planfile=cases/"DiagnosisPlan.json"
    plan=json.loads(text(planfile))
    check(set(plan["groups"])==set(groups),"group list changed")
    if archive:archive.add("cases/DiagnosisPlan.json",planfile)
    if not directory:
        # The shipping translator also has the later filename change.
        # FileAudit compares those 192 replays with these frozen records.
        current=json.loads(text(cases/"FilePlan.json"))["complete"]["code"]
        check(set(current)==set(plan["frozen"]["after"]),"source list changed")
        for name,expected in current.items():
            check(Path(name).name==name and digest(code/name)==expected,"program changed "+name)
    loops=plan["loops"]
    if not directory:
        folder=cache/"review-repeat63n"
        for name in ("pairs.jsonl","ratings.jsonl","ids.txt"):
            check(digest(folder/name)==loops["sha"][name],"word loop evidence changed")
        items=[json.loads(t) for t in text(folder/"ratings.jsonl").splitlines()]
        ids=text(folder/"ids.txt").splitlines()
        check(len(ids)==len(items)==len(set(ids))==loops["count"]==9364,"pair count")
        check([i["index"] for i in items]==list(range(len(ids))),"different order")
        found=[dict(id=k,position=i) for i,(k,v) in enumerate(zip(ids,items,strict=True),1)if v["repeat"]]
        check(found==loops["found"] and all("重复词组" in item["reason"] for item in items if item["repeat"]),"word loop flags changed")
    report=dict(groups=[],loops=loops,examples=[],jobs=[])
    seen=set()
    for key,label in groups.items():
        path=cases/("Diagnosis"+label+".tsv")
        check(digest(path)==plan["frozen"]["inputs"][path.name],"case file changed")
        if archive:archive.add("cases/"+path.name,path)
        with path.open(encoding="utf-8-sig") as handle:
            fixtures=list(csv.DictReader(handle,delimiter="\t"))
        check([v["id"]for v in fixtures]==[key+f"{i:02d}" for i in range(1,49)],"different sample IDs")
        for i,r in enumerate(fixtures):
            check(bool(r["source"]) and r["source"] not in seen and
                  (r["target"]=="-")==(i>=32) and (r["category"]=="control")==(i>=32),"malformed case")
            seen.add(r["source"])
        records=plan["groups"][key]
        runs=[]
        history=[]
        check("".join(r["phase"] for r in records)=={"D":"abcdefghkm","T":"abcdefghkm","V":"vkm","Z":"wn"}[key],"wrong trial order")
        for entry in records:
            file=entry["file"]
            check(re.fullmatch(r"punctuation-\d{8}-\d{6}\.jsonl",file),"unexpected output filename")
            inside="raw/diagnosis-"+key+"-"+entry["phase"]+".jsonl"
            raw=directory/inside if directory else cache/file
            check(digest(raw)==entry["sha"],"translation digest changed")
            if archive:archive.add(inside,raw)
            trial=[json.loads(t) for t in text(raw).split("\n") if t]
            check(len(trial)==48,"incomplete run")
            if key in ("V","Z"):
                freeze=plan["frozen" if key=="Z" else "initial"]
                check(datetime.fromisoformat(trial[0]["utc"])>datetime.fromisoformat(freeze["utc"]),"chronology")
            correct=[]
            for original,t in zip(fixtures,trial,strict=True):
                check(t["id"]==original["id"] and original["source"]==t["source"] and t["engine"]=="mozilla" and
                      t["required"]==t["forbidden"]=="" and len(t["prompts"])==len(t["model_outputs"])>0 and t["answer"],
                      "misaligned translation")
                correct.append(None if original["target"]=="-" else diagnosis_match(original["target"],t["answer"]))
            history.append(trial)
            change=[v["id"] for v,w in zip(history[0],trial,strict=True) if v["answer"]!=w["answer"]]
            runs.append(dict(phase=entry["phase"],score=correct.count(True),changed=change,reviews=sum(bool(x["review"]) for x in trial),
                             calls=sum(len(x["prompts"]) for x in trial),missed=[t["id"] for t,v in zip(trial,correct) if v is False]))
            report["jobs"].append(entry["batch"])
        old,new=runs[0],runs[-1]
        check(set(new["missed"])<=set(old["missed"]) and set(new["changed"])==set(old["missed"])-set(new["missed"]),"unexplained change")
        for sample,initial,final in zip(fixtures,history[0],history[-1],strict=True):
            check(initial["prompts"][0]==final["prompts"][0] and initial["model_outputs"][0]==final["model_outputs"][0],
                  "first translation differs")
            if sample["id"] in old["missed"]:
                report["examples"].append(dict(sample,before=initial["answer"],after=final["answer"],kept=sample["id"] not in new["missed"],
                     calls=len(final["prompts"]),prompt=final["prompts"],model=final["model_outputs"]))
        report["groups"].append(dict(key=key,runs=runs))
    if archive:archive.write("checks/diagnoses.json",json.dumps(report,ensure_ascii=False,separators=(",",":")))
    if directory:check(json.loads(text(directory/"checks"/"diagnoses.json"))==report,"saved summary differs")
    return report


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",nargs="?",type=Path)
    data=collect(parser.parse_args().directory)
    for item in data["groups"]:
        seq=item["runs"]
        print(item["key"],"term matches",seq[0]["score"],"->",seq[-1]["score"],"of 32. Controls unchanged.")
