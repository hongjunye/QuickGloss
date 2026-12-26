"""Offline paired reading diagnostic. Keep both translations private.

1. Run --prepare after ClinicalPairs.py --score. Do not inspect order.json.
2. Read only review.jsonl, rating both sides before revealing engines.
3. Write notes.tsv in UTF-8, one row per item: id TAB gradeA TAB gradeB TAB comment.
4. Use --score once. Only ratings, source IDs and hashes may accompany a report.
"""
import argparse,hashlib,json,random,re
import ClinicalPairs as c

folder=c.base/"review"
seed=140032
count=32
engines=("mozilla","hy3")
rubric={
    "meaning":["关键事实或关系错漏","意思大体可辨，局部偏差","主要事实和限定条件保留"],
    "fluency":["多处难以理解","可读但需润色","表达自然顺畅"],
    "flags":{"n":"数字、单位或统计","t":"术语","r":"对象、关系或方向","q":"否定与强度",
             "o":"漏译","a":"额外内容或重复","u":"未译片段","f":"表达或格式"},
}

def digest(data):
    return hashlib.sha256(data.encode("utf8")).hexdigest()

def store(name,body):
    with (folder/name).open("x",encoding="utf8",newline="\n") as f:f.write(body+"\n")

def item_ids():
    rng=random.Random(seed)
    ids=rng.sample(range(1,128),2*count)
    return [(1 if i<count else 2,k) for i,k in enumerate(ids)]

def readfile(name):
    return (folder/name).read_text(encoding="utf-8-sig").strip()

def build(order):
    checks=json.loads(c.read("scores.json"))
    if len(order)!=2*count or any(k not in [0,1] for k in order):raise ValueError("invalid key")
    pairs=[]
    for engine in engines:
        name="paired-"+engine+".jsonl"
        if checks["hashes"][name]!=c.sha256(c.base/name):raise ValueError("changed trial")
        rows=[json.loads(s) for s in c.lines(name)]
        pairs.append({(r["direction"],r["id"]):r for r in rows})
    for i,identifier in enumerate(item_ids()):
        pos=order[i]
        a,b=pairs[pos][identifier],pairs[1-pos][identifier]
        if a["source"]!=b["source"]:raise ValueError("mismatched input")
        yield dict(id=i+1,source=a["source"],a=a["answer"],b=b["answer"])

def blinded(order):
    return "\n".join(json.dumps(row,ensure_ascii=True,separators=(",",":")) for row in build(order))

def prepare():
    rng=random.SystemRandom()
    sequence=[]
    for i in range(2):
        perm=[0,1]*(count//2)
        rng.shuffle(perm)
        sequence+=perm
    data=blinded(sequence)
    folder.mkdir(exist_ok=False)
    store("review.jsonl",data)
    store("order.json",json.dumps(sequence))
    store("rubric.json",json.dumps(rubric,ensure_ascii=False))
    print("Review only review.jsonl",len(sequence),digest(data))

def grade(value):
    if not re.fullmatch("[012][012][ntrqoauf]*",value) or len(value[2:])!=len(set(value[2:])):
        raise ValueError(value)
    return dict(meaning=int(value[0]),fluency=int(value[1]),flags=value[2:])

def score():
    notes=[line.split("\t") for line in readfile("notes.tsv").split("\n") if line.strip()]
    if len(notes)!=2*count:raise ValueError("all rows must be rated")
    for i,(j,a,b,note) in enumerate(notes):
        grade(a)
        grade(b)
        if int(j)!=i+1 or not 1<=len(note)<150:raise ValueError("rating format")
    order=json.loads(readfile("order.json"))
    trial=blinded(order)
    if trial!=readfile("review.jsonl"):raise ValueError("blind sequence changed")
    details=[]
    ids=list(map(int,c.read("row_ids.txt").split(",")))
    for (idx,a,b,note),(direction,num),first in zip(notes,item_ids(),order):
        item=dict(id=int(idx),row=ids[num-1],direction=direction,first=engines[first],note=note)
        item[engines[first]]=grade(a)
        item[engines[1-first]]=grade(b)
        details.append(item)
    report=dict(seed=seed,sample=count,review_sha=digest(trial),notes_sha=digest(readfile("notes.tsv")),
                trial_sha=c.sha256(c.base/"scores.json"),rubric=rubric,items=details)
    counts=[]
    for direction in [1,2]:
        for engine in engines:
            rows=[x[engine] for x in details if x["direction"]==direction]
            result=dict(direction=direction,engine=engine)
            for k in ("meaning","fluency"):
                result[k]=[sum(r[k]==v for r in rows) for v in range(3)]
            result["flags"]={f:sum(f in item["flags"] for item in rows) for f in rubric["flags"]}
            print(result)
            counts.append(result)
    report["counts"]=counts
    store("ratings.json",json.dumps(report,ensure_ascii=False,indent=2))

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    group=ap.add_mutually_exclusive_group(required=True)
    group.add_argument("--prepare",action="store_true")
    group.add_argument("--score",action="store_true")
    if ap.parse_args().prepare:prepare()
    else:score()
