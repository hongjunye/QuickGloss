"""Refresh a reviewed bilingual label snapshot. Normal builds read the checked-in TSV offline."""
import argparse, collections, hashlib, json, pathlib, re, time, urllib.parse, urllib.request

src = pathlib.Path(__file__).resolve().parent
cache = src / "lib" / "130"
fields = {"P699":"Disease Ontology","P494":"ICD-10","P1402":"FMA","P1554":"UBERON",
          "P7963":"Cell Ontology","P686":"Gene Ontology","P352":"UniProt","P351":"Entrez Gene","P715":"DrugBank",
          "P2275":"WHO international nonproprietary name","P267":"ATC code"}
endpoint = "https://query.wikidata.org/sparql"
template = """SELECT DISTINCT ?item ?en ?zh WHERE {
 ?item wdt:%s ?identifier .
 ?item rdfs:label ?zh . FILTER(LANG(?zh)="zh")
 ?item rdfs:label ?en . FILTER(LANG(?en)="en")
} LIMIT 15000"""
def fetch(prop, refresh):
    file = cache / (prop + ".json")
    if refresh or not file.exists():
        request = urllib.request.Request(endpoint + "?" + urllib.parse.urlencode({"format":"json","query":template % prop}),
             headers={"User-Agent":"QuickGloss/2.0.0-beta2 (https://github.com/hongjunye/QuickGloss; terminology snapshot)",
                      "Accept":"application/sparql-results+json"})
        with urllib.request.urlopen(request, timeout=100) as stream:
            records = json.load(stream)["results"]["bindings"]
        if not records or len(records)>=15000:
            raise ValueError("Incomplete result for "+prop)
        file.write_text(json.dumps(records),encoding="ascii")
        time.sleep(2)
    return json.loads(file.read_bytes())

def main():
    args=argparse.ArgumentParser()
    args.add_argument("--refresh",action="store_true")
    opt=args.parse_args()
    cache.mkdir(exist_ok=True,parents=True)
    rows={q:[en,zh,["seed"]] for q,en,zh in (line.split("\t") for line in (src/"Wikidata.seed.tsv").read_text(encoding="utf8").splitlines())}
    for prop in fields:
        for r in fetch(prop,opt.refresh):
            qid=r["item"]["value"].rsplit("/",1)[-1]
            en,zh=(r[k]["value"].strip() for k in ("en","zh"))
            if not re.fullmatch(r"Q[1-9]\d*",qid) or not re.search(r"[a-zA-Z]{2}",en) or not re.search(r"[一-龥]",zh): continue
            if len(en)<3 or len(zh)<2 or len(en)>100 or len(zh)>75 or re.search(r"[\x00-\x1f<>|{}\uFFFD]",en+zh): continue
            if re.search(r"(?i)^(?:unknown|unnamed|uncharacterized|hypothetical|predicted)\b|disambiguation",en): continue
            if re.search(r"(?i)^(?:and|the|can|was|may|not|new|one|two|for|from|even|low|high|other|down|out|all)$",en): continue
            if prop=="P267" and re.match(r"(?i)^ATC code\b",en): continue
            if qid not in rows: rows[qid]=[en,zh,[]]
            if prop not in rows[qid][2]: rows[qid][2].append(prop)
    path=src/"Wikidata.tsv"
    data="".join(q+"\t"+a+"\t"+b+"\t"+",".join(p)+"\n" for q,(a,b,p) in sorted(rows.items(),key=lambda r:int(r[0][1:])))
    path.write_bytes(data.encode())
    info={"source":endpoint, "query":template,"properties":fields,"license":"CC0-1.0",
          "snapshot":"Wikidata.tsv","entities":len(rows),"sha256":hashlib.sha256(path.read_bytes()).hexdigest()}
    (src/"Wikidata.snapshot.json").write_bytes((json.dumps(info,ensure_ascii=False,indent=2)+"\n").encode())
    print(len(rows),collections.Counter(p for _,_,ps in rows.values() for p in ps))
if __name__=="__main__": main()
