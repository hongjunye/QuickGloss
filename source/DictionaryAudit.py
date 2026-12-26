"""Inspect the four pinned NAER sources. No automatic replacements from similarity tests."""
import csv
import difflib
import hashlib
import itertools
import json
import re
import sqlite3
from collections import defaultdict
from pathlib import Path

src=Path(__file__).resolve().parent
raw=src/"lib"/"130"

def related(w,t):
    a,b=(re.sub('[^a-z ]','',x.lower()) for x in (w,t))
    return (bool(set(a.split()) & set(b.split())) or a[:4]==b[:4] or a[-4:]==b[-4:] or
            any(len(x)>3 and x in b for x in a.split()) or any(len(x)>3 and x in a for x in b.split()) or
            difflib.SequenceMatcher(None,a,b).ratio()>.59)

def amendments(ecdict=False):
    lines=(src/"DictionaryErrata.tsv").read_text(encoding="utf-8-sig").splitlines()
    rows=[line.split("\t") for line in lines if line and not line.startswith("#")]
    if not all(len(r)==6 and all(r) and r[3]!=r[4] for r in rows) or len({r[2].lower() for r in rows})!=len(rows):
        raise ValueError("Invalid or ambiguous glossary overlay")
    return [r for r in rows if (r[0]=="ecdict")==ecdict]

def base_amendments(extra=None):
    """Validate ECDICT source record numbers (starting at one after the header).

    If the extended pack is available, require its word and indexed label
    to match as well. The pinned source CSV and the shipped databases are
    never edited by this test.
    """
    from contextlib import closing
    lock=json.loads((src/"Offline.lock.json").read_bytes())
    path=raw/"ecdict.csv"
    expected={int(r[1]):r for r in amendments(True)}
    if not expected or hashlib.sha256(path.read_bytes()).hexdigest()!=lock[path.name]["sha256"]:
        raise ValueError("Missing ECDICT source or amendments")
    verified=[]
    with path.open(encoding="utf-8-sig",newline="") as f:
        for no,t in enumerate(csv.DictReader(f),1):
            if no not in expected:continue
            row=expected[no]
            if (t["word"],t["translation"])!=(row[2],row[5]):raise ValueError("ECDICT source mismatch")
            verified.append(no)
    if set(verified)!=set(expected):raise ValueError("Missing ECDICT row")
    for db,query in [(raw/"base.db","SELECT gloss FROM dict WHERE src='base' AND word=?"),
                     (extra,"SELECT translation FROM stardict WHERE word=?")]:
        if db is None:continue
        with closing(sqlite3.connect(db.resolve().as_uri()+"?mode=ro",uri=True)) as connection:
            for _,_,word,gloss,_,_ in expected.values():
                if connection.execute(query,(word,)).fetchall()!=[(gloss,)]:
                    raise ValueError("Unexpected ECDICT entry "+word)
    return dict(verified=verified,extra=extra is not None,sha=lock[path.name]["sha256"])

def audit():
    records=amendments()
    lock=json.loads((src/"Offline.lock.json").read_bytes())
    counts={}
    interesting={}
    validated=[]
    for key in ("medicine","pharma","life","cross"):
        path=raw/(key+".csv")
        if hashlib.sha256(path.read_bytes()).hexdigest()!=lock[path.name]["sha256"]:
            raise ValueError("Recheck source version of "+key)
        with path.open(encoding="utf-8-sig",newline="") as f:
            data=list(csv.DictReader(f))
        counts[key]=len(data)
        labels=defaultdict(list)
        for i,row in enumerate(data,1):
            word=(row["英文名稱"] or "").strip()
            gloss=(row["中文名稱"] or "").strip()
            if len(word)>=3 and len(gloss)>=2:
                labels[gloss].append((i,word))
        interesting[key]=[seq for seq in labels.values()
                          if any(y[0]-x[0]<=10 and not related(x[1],y[1])
                                 for x,y in itertools.combinations(seq,2))]
        changes=[r for r in records if r[0]==key]
        if changes:
            db=sqlite3.connect((raw/(key+".db")).as_uri()+"?mode=ro",uri=True)
            try:
                for pack,idx,word,old,new,original in changes:
                    row=data[int(idx)-1]
                    if row["英文名稱"]!=word or row["中文名稱"]!=original:
                        raise ValueError("Source changed for "+word)
                    if not db.execute("select 1 from dict where src=? and word=? and gloss=?",(pack,word,old)).fetchone():
                        raise ValueError("Indexed sense changed for "+word)
                    validated.append(int(idx))
            finally:
                db.close()
    if len(validated)!=len(records):raise ValueError("Unknown dictionary pack")
    return dict(counts=counts,candidates=interesting,verified=validated)

if __name__=="__main__":
    print(json.dumps(audit(),ensure_ascii=False,indent=2))
