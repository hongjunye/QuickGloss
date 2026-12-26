"""Check marked PDF sentence comparisons from original test files, offline."""
import argparse
import csv
import hashlib
import io
import json
from datetime import datetime
from pathlib import Path
import re

src = Path(__file__).resolve().parent
cache = src / "lib" / "140"
marker = re.compile(r"\{v\d+\}|</?b\d+>")
dots = re.compile(r"\.{3}|…")


def require(ok, context):
    if not ok:
        raise ValueError(context)


def sha(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def text(file):
    return file.read_text(encoding="utf-8-sig")


def tables(file):
    return list(csv.DictReader(io.StringIO(text(file)), delimiter="\t"))


address = re.compile(r"(?:https?://|www\.|10\.[0-9]{4,9}/)[A-Za-z0-9_.~:/?%&=#{}-]+")
labels=("保留","措辞","偏差")


def assessment_digest(ident,source,a,b):
    return hashlib.sha256(json.dumps([ident,source,a,b],ensure_ascii=False,separators=(",",":")).encode("utf8")).hexdigest()


def assess(reviews,ident,source,a,b):
    note=reviews.pop(ident)
    require(note["sha256"]==assessment_digest(ident,source,a,b),"different reviewed pair "+ident)
    require(note["focus"] and note["note"] and note["earlier"] in labels and note["current"] in labels and
            (a!=b or note["earlier"]==note["current"]),"invalid assessment "+ident)
    return {k:note[k] for k in ("focus","earlier","current","note")}


def ratings(rows):
    return {k:{v:sum(r["assessment"][k]==v for r in rows) for v in labels}for k in ("earlier","current")}


def additional(plan,asset,records,reviews):
    fixtures=asset("FormulaMore.tsv")
    require(sha(fixtures)==plan["followup"]["cases"],"different supplemental inputs")
    tests=tables(fixtures)
    require(len(tests)==36 and len({r["source"]for r in tests})==36,"missing supplemental samples")
    extra=asset("FormulaImages.tsv")
    require(sha(extra)==plan["source"]["FormulaImages.tsv"],"different file-type fixtures")
    pictures=tables(extra)
    require(len(pictures)==12 and all(t["family"]=="address"for t in pictures)and
            len({t["source"]for t in tests+pictures})==48,"file-type examples")
    original={k:records("followup-"+k)for k in ("initial","split","pilot","intermediate")}
    address_runs={k:records("suffix-"+k) for k in ("initial","split","pilot")}
    final=records("followup-current")
    require(all(len(x)==48 for x in (*original.values(),*address_runs.values()))and len(final)==72,
            "incomplete supplemental results")
    require(datetime.fromisoformat(plan["followup"]["utc"])<datetime.fromisoformat(original["initial"][0]["utc"].replace("Z","+00:00")),
            "supplemental sample order")
    samples=[("mozilla",t) for t in tests if t["family"]=="address"]+[("hy3",t)for t in tests]
    require(len(samples)==48,"supplemental address samples")
    def pair(row):
        return (row["engine"],row["id"],row["source"],row["direction"])
    def identity(e,t):
        return (e,t["id"],t["source"],int(t["direction"]))
    old_order=[identity(*s)for s in samples]
    require(all([pair(r)for r in run]==old_order for run in original.values()),"earlier sample order")
    require([r["answer"]for r in original["pilot"]]==[r["answer"]for r in original["intermediate"]],
            "context replay changed")
    links=[t for t in tests if t["family"]=="address"]+pictures
    link_order=[identity(e,t)for e in ("mozilla","hy3")for t in links]
    require(all([pair(r)for r in run]==link_order for run in address_runs.values()),"file-type comparison order")
    require(datetime.fromisoformat(plan["suffix"]["created"])<datetime.fromisoformat(address_runs["initial"][0]["utc"].replace("Z","+00:00")),
            "file-type sample dates")
    reference={pair(r):r["answer"]for r in original["pilot"]if r["id"].startswith("L")}
    require(all(reference[pair(r)]==r["answer"] for r in address_runs["initial"]if pair(r) in reference),
            "different hidden-extension output")
    tests+=pictures
    samples=[("mozilla",t)for t in links]+[("hy3",t)for t in tests]
    extra_ids={t["id"]for t in pictures}
    series={}
    for tag in ("initial","split","pilot"):
        index={pair(r):r for r in original[tag]}
        index.update({pair(r):r for r in address_runs[tag] if r["id"]in extra_ids})
        series[tag]=[index[identity(*s)]for s in samples]
    series["current"]=final
    entries=[]
    for i,(engine,t) in enumerate(samples):
        name=engine+"-"+t["id"]
        source=t["source"]
        family="suffix" if t["id"]in extra_ids else t["family"]
        link=address.search(source)
        require((link is not None)==(t["family"]=="address"),"unexpected URI in "+name)
        path=link[0].rstrip(".,;") if link else ""
        versions={}
        for tag,data in series.items():
            row=data[i]
            answer=row["answer"]
            require((row["id"],row["engine"],row["direction"],row["source"])==
                    (t["id"],engine,int(t["direction"]),source) and
                    answer.strip() and row["ms"]>=0 and "QZ" not in answer and
                    marker.findall(source)==marker.findall(answer),"inconsistent supplemental result "+name)
            for call in row["calls"]:
                body=json.dumps(call["payload"],ensure_ascii=False)
                require(call["actual"] and not marker.search(body),"missing output or layout marker sent to model "+name)
                if path and tag in ("split","pilot","current"):
                    require(not re.search(r"example\.(?:com|org|net)|10\.[0-9]{4,9}/",body),"model got a partial link "+name)
            entry={k:row[k]for k in ("answer","calls","ms","review")}
            if path: entry["kept"]=answer.count(path)==1
            versions[tag]=entry
        a,b=versions["initial"]["answer"],versions["current"]["answer"]
        if path:require(versions["current"]["kept"],"address corrupted "+name)
        if family=="control":require(a==b,"ordinary control changed "+name)
        entries.append(dict(id=name,source=source,engine=engine,group=family,link=path,direction=int(t["direction"]),
                            versions=versions,assessment=assess(reviews,name,source,a,b)))
    groups=[]
    for eng,kind in (("mozilla","address"),("hy3","address"),("mozilla","suffix"),("hy3","suffix"),
                     ("hy3","math"),("hy3","control")):
        items=[r for r in entries if r["engine"]==eng and r["group"]==kind]
        require(len(items)==12,"supplemental group size")
        def statistics(stage):
            col=[r["versions"][stage]for r in items]
            return dict(calls=sum(len(t["calls"])for t in col),kept=sum(t.get("kept",0)for t in col) if kind in ("address","suffix") else None,
                        changed=sum(x["answer"]!=r["versions"]["initial"]["answer"]for r,x in zip(items,col,strict=True)))
        groups.append(dict(engine=eng,group=kind,n=len(items),ratings=ratings(items),
                           **{k:statistics(k) for k in series}))
    return dict(entries=entries,groups=groups)


def summary(result):
    return dict(groups=result["groups"],changed=result["changed"],revised=result["revised"],
                compared=result["compared"],followup=result["followup"]["groups"])


def collect(directory=None, archive=None):
    def asset(name):
        path = directory / ("cases/" + name) if directory else src / name
        if archive:
            archive.add("cases/" + name, path)
        return path

    plan = json.loads(text(asset("FormulaRuns.json")))
    cases = asset("FormulaCases.tsv")
    require(sha(cases) == plan["cases"], "different formula inputs")
    original = tables(cases)
    fixtures = {r["id"]: r for r in original}
    require(len(fixtures) == len(original) == 60, "incomplete or duplicate inputs")
    if not directory:
        for name, digest in plan["source"].items():
            require(Path(name).name == name and sha(src / name) == digest, "unmeasured source " + name)

    def records(label):
        spec = plan["runs"][label]
        file = "raw/formula/" + label + ".jsonl"
        path = directory / file if directory else cache / spec["name"]
        require(sha(path) == spec["sha256"], "different formula log " + label)
        if archive:
            archive.add(file, path)
        return [json.loads(line) for line in text(path).split("\n") if line.strip()]

    notes=asset("FormulaReview.tsv")
    require(sha(notes)==plan["reviews"],"different review table")
    reviews={r["id"]:r for r in tables(notes)}
    require(len(reviews)==len(tables(notes))==132,"incomplete or duplicate formula review")
    previous=records("previous")
    require(len(previous)==120,"missing previous paired comparison")
    interim=records("intermediate")
    before, first, replay = (records(k) for k in ("before", "first", "replay"))
    require(len(before) == len(first) == 60 and len(replay)==len(interim)==120, "missing model outputs")
    for p,q in zip(replay,interim,strict=True):
        require(all(p[k]==q[k]for k in ("id","source","joined","answer","accepted")),"unexpected change from file cues")
    require(datetime.fromisoformat(plan["validation_utc"]) < datetime.fromisoformat(before[0]["utc"].replace("Z", "+00:00")),
            "independent formulas were not frozen before evaluation")
    cases_by_set = {"context": [], "control": [], "independent": []}
    entries = []
    for i, item in enumerate(original):
        ident, s = item["id"], item["source"]
        group = item["set"]
        a, b = replay[2*i:2*i+2]
        require(a["joined"] is bool(i % 2) and b["joined"] is not a["joined"], "comparison order changed " + ident)
        old, current = (b, a) if a["joined"] else (a, b)
        p,q=previous[2*i:2*i+2]
        require(p["joined"]==a["joined"] and q["joined"]==b["joined"],"prior order changed "+ident)
        split0,joined0=(q,p) if p["joined"] else (p,q)
        runs = {"before": before[i], "first": first[i], "priorSplit":split0, "previous":joined0, "split": old, "joined": current}
        rendered = {}
        for k, r in runs.items():
            require((r["id"],r["source"]) == (ident,s) and not r.get("error") and r["ms"]>=0,
                    "different or incomplete request " + ident)
            answer = r["answer"]
            require(answer.strip() and marker.findall(s)==marker.findall(answer), "different layout slots " + ident)
            require("QZ" in s or "QZ" not in answer, "leaked formula substitute " + ident)
            for request in r["calls"]:
                messages = request["payload"]["messages"]
                require(messages and request["actual"] and not any(marker.search(m["content"]) for m in messages),
                        "missing raw result or exposed PDF marker " + ident)
            rendered[k] = dict(answer=answer, ms=r["ms"], review=r["review"], calls=r["calls"],
                               extra=bool(dots.search(answer) and not dots.search(s)))
        require(split0["answer"]==before[i]["answer"] and split0["accepted"]==old["accepted"]==0,
                "split reference changed " + ident)
        link=address.search(s)
        if link:
            require(current["answer"].count(link[0].rstrip(".,;"))==1,"lost address "+ident)
        if group == "control":
            require(old["answer"]==current["answer"] and current["accepted"]==0,"control changed " + ident)
        if rendered["joined"]["extra"]:
            require(current["review"], "unflagged possible truncation " + ident)
        row=dict(id=ident, group=group, source=s, accepted=current["accepted"], runs=rendered,
                 assessment=assess(reviews,ident,s,old["answer"],current["answer"]))
        cases_by_set[group].append(row)
        entries.append(row)

    summaries=[]
    for group, rows in cases_by_set.items():
        require(len(rows)==(12 if group=="control" else 24), "incorrect formula sample group")
        def counts(key):
            items=[r["runs"][key] for r in rows]
            return dict(extra=sum(t["extra"] for t in items), calls=sum(len(t["calls"]) for t in items),
                        ms=round(sum(t["ms"] for t in items),2), alerts=sum(bool(t["review"]) for t in items))
        summaries.append(dict(group=group,n=len(rows),adopted=sum(r["accepted"]>0 for r in rows),
                              changed=sum(r["runs"]["split"]["answer"]!=r["runs"]["joined"]["answer"] for r in rows),
                              ratings=ratings(rows),first=counts("first"), split=counts("split"), joined=counts("joined")))
    result=dict(groups=summaries, entries=entries, changed=[r["id"] for r in entries
                if r["runs"]["first"]["answer"]!=r["runs"]["joined"]["answer"]])
    result["revised"]=[r["id"]for r in entries if r["runs"]["previous"]["answer"]!=r["runs"]["joined"]["answer"]]
    result["compared"]=[r["id"]for r in entries if r["runs"]["priorSplit"]["answer"]!=r["runs"]["split"]["answer"]]
    result["followup"]=additional(plan,asset,records,reviews)
    require(not reviews,"unmatched assessments")
    if archive:
        archive.write("checks/formula-summary.json",json.dumps(summary(result),ensure_ascii=False,indent=2))
    return result


if __name__ == "__main__":
    cli=argparse.ArgumentParser()
    cli.add_argument("data",nargs="?",type=Path,help="Extracted test archive")
    measured=collect(cli.parse_args().data)
    print("PASS",len(measured["followup"]["entries"]),"address, math and control pairs with verified reviews")
    print("PASS",len(measured["entries"]),"formula cases. Sentences with added ellipses",
          [(r["split"]["extra"],r["joined"]["extra"]) for r in measured["groups"]])
