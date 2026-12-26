"""Recheck QuickGloss dictionary timing records without Windows or the database files.

Use 'python source/IndexAudit.py PATH_TO_EXTRACTED_TESTDATA' or run in the QA tree.
The underlying lookup and integrity tests are in IndexTrials.cs. The input keys and
the primary definitions are represented only by digests. No account data is read.
"""
from pathlib import Path
import argparse
import base64
import hashlib
import json
import math
import statistics

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
groups={"term":128,"phrase":64,"reverse":64,"general":64,"form":64,"miss":64,"extension":64}
sequence=[False,True,True,False,True,False,False,True]
inputs=("IndexTrials.cs","Lexicon.cs","DictionaryIndex.cs","Offline.cs","BaseAssets.json","Catalog.json","Glossary.tsv")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def check(valid,reason):
    if not valid:raise ValueError("Dictionary index check: "+reason)


def read(path):
    return json.loads(path.read_text("utf-8-sig"))


def word_hash(s):
    return isinstance(s,str) and len(s)==44 and len(base64.b64decode(s,validate=True))==32


def measure(ticks,freq):
    check(all(type(t) is int and t>=0 for t in ticks),"negative duration")
    ordered=sorted(ticks)
    factor=1000000/freq
    return dict(n=len(ticks),median=round(statistics.median(ticks)*factor,3),
                low=round(ordered[0]*factor,3),high=round(ordered[-1]*factor,3),
                p95=round(ordered[math.ceil(.95*len(ticks))-1]*factor,3))


def summarize(raw,manifest):
    freq=raw["frequency"]
    check(raw["version"]==1 and type(freq) is int and freq>0,"timer unavailable")
    fields=raw["catalog"]
    n=sum(groups.values())
    check(len(fields)==n and len({c["key"]for c in fields})==n and
          all(word_hash(r["key"]) for r in fields),"input count or digest")
    split={g:[i for i,e in enumerate(fields)if e["group"]==g] for g in groups}
    check({k:len(v)for k,v in split.items()}==groups,"grouping")
    dbs=raw["databases"]
    expected=manifest["databases"]
    check({x["id"] for x in dbs}==set(expected) and len(dbs)==8,"database count")
    for db in dbs:
        item=expected[db["id"]]
        check(item["DatabaseHash"]==db["digest"] and
              (db["rows"]==item["Count"] if db["id"]!="extra" else db["rows"]>3000000),"database identity")
    legs=raw["legs"]
    check([x["extra"]for x in legs]==sequence and all(type(x["extra"]) is bool for x in legs),"condition order")
    for step,r in enumerate(legs):
        extra=r["extra"]
        tables=({"src_"+k for k in expected if k!="extra" or extra}|{"src_user"})
        check(sorted(tables)==r["active"],"unexpected attached database")
        check(sorted(r["permutation"])==list(range(n)) and r["permutation"]==legs[step-step%2]["permutation"],"unequal input order")
        for side in ("forward","reverse"):
            plans=r[side]
            check(sum(l.startswith("SEARCH ") for l in plans)>=8+int(extra and side=="forward")
                  and not any(l.startswith("SCAN ")for l in plans),"linear scan")
        check(all(len(r[k])==n for k in ("answers","fresh","repeat")),"incomplete lookup log")
        a=r["answers"]
        check(all(t=="" or word_hash(t)for t in a) and a==legs[int(extra)]["answers"],"result changed in repeat")
        check(all(not a[i]for i in split["miss"]) and all(bool(a[i])==extra for i in split["extension"]),
              "negative and extension controls")
    check(len({tuple(l["permutation"])for l in legs})==4,"repeated permutation")
    diff=[(i,a,b) for i,(a,b) in enumerate(zip(legs[0]["answers"],legs[1]["answers"],strict=True)) if a!=b]
    check(not any(a and not b for i,a,b in diff),"lost lookup after extension enabled")
    rows=[]
    for status in (False,True):
        chosen=[r for r in legs if r["extra"]==status]
        def segment(ix):
            return dict(keys=len(ix),hits=sum(bool(chosen[0]["answers"][i]) for i in ix),
                        **{k:measure([r[k][i]for r in chosen for i in ix],freq) for k in ("fresh","repeat")})
        rows.append(dict(extra=status,opening=measure([r["initial"]for r in chosen],freq),
                         overall=segment(range(n)),cohorts={k:segment(v)for k,v in split.items()}))
    return dict(rows=rows,units="microseconds",queries=len(legs)*(2*n+1),sqlite=raw["sqlite"],
                built_in=sum(r["rows"] for r in dbs if r["id"]!="extra"),
                extra=next(r["rows"]for r in dbs if r["id"]=="extra"),
                extra_hits=sum(not a and bool(b) for _,a,b in diff),
                common_changes=sum(bool(a and b) for _,a,b in diff),sha256=manifest["raw"])


def collect(directory=None,archive=None,run="index-75"):
    if directory:
        manifest=read(directory/"checks/index-plan.json")
        path=directory/"raw/indexperf.json"
    else:
        path=cache/run/"indexperf.json"
        sources=read(src/"BaseAssets.json")+read(src/"Catalog.json")
        databases={e["Id"]:{k:e[k]for k in ("Count","DatabaseHash")if k in e}
                   for e in sources if e.get("Count") or e["Id"]=="extra"}
        manifest=dict(source={name:digest(src/name)for name in inputs},raw=digest(path),databases=databases)
    check(digest(path)==manifest["raw"],"timings changed")
    check(sorted(manifest["source"])==sorted(inputs),"missing source identifiers")
    result=summarize(read(path),manifest)
    if archive:
        archive.add("raw/indexperf.json",path)
        archive.write("checks/index-plan.json",json.dumps(manifest,sort_keys=True))
        archive.write("checks/index-timing.json",json.dumps(result,sort_keys=True))
    if directory:
        check(result==read(directory/"checks/index-timing.json"),"summary differs")
    return result


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("directory",nargs="?",type=Path)
    p.add_argument("--run",default="index-75")
    args=p.parse_args()
    data=collect(args.directory,run=args.run)
    for row in data["rows"]:print("extension",row["extra"],"microseconds",row["overall"])
    print("Verified",data["queries"],"queries in 8 paired blocks.")
