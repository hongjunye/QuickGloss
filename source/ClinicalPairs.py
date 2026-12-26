"""Local holdout comparison on paired clinical/statistical text.
Only aggregate results, attribution, fixed hashes and row IDs leave the QA directory.

python source/ClinicalPairs.py --prepare
python source/CheckBuild.py --round clinical-pairs paired-mozilla paired-hy3
python source/ClinicalPairs.py --score
"""
from pathlib import Path
from collections import Counter
from decimal import Decimal
from statistics import median
import argparse,hashlib,json,math,random,re,sys,urllib.request,unicodedata
from Flores import check,sha256

base=Path(__file__).resolve().parent/"lib"/"140"/"biowmt"
url="https://huggingface.co/datasets/higgood/BioWMT20_zh2en/resolve/fb99645821a739eaf540d5d37a66ad73e9bbaac7/data/test-00000-of-00001.parquet"
sha="eee5869898c58bf7777588d28e218d470db90b13610ba6bcf1f1e0a58783595a"
hashes={"en":"2ac11deefa3151c6caa5b865d93907fd3d8672e857c36cd934b19b90c7ebfc40",
        "zh":"a756812583b682ab97332f80927d765460fdd0bcddff2ffc0fa48093b0f095b1"}
id_hash="269b90718cccb0a872788521752d881cd6d7a889d9e57380d15d5473469ee73e"
attribution="""Paired clinical/statistical evaluation using 127 rows of the 300-row
higgood/BioWMT20_zh2en test mirror. Selection, exclusions and reverse direction
are QuickGloss diagnostics. This is not the official WMT test methodology or a
leaderboard result. The mirror does not state a data license. Do not redistribute
the source, translated text or raw prompts with QuickGloss or the report.
Mirror https://huggingface.co/datasets/higgood/BioWMT20_zh2en
Bawden et al., Findings of the WMT 2020 Biomedical Translation Shared Task,
https://aclanthology.org/2020.wmt-1.76/
Original initiative https://github.com/biomedical-translation-corpora/corpora
"""

clinical=re.compile(r"\b(?:patients?|hospitals?|hospitalization|nurses?|nursing|mental|psycholog\w+|ci|risk[s]?|illness|prevalence|systolic|incidence|odds|cohort|disease[s]?|survival|mortality|death[s]?|pregnan\w*|children|infants?|adolescents?|women|men|participants?|population[s]?|epidemiolog\w+|clinical\w*|cancer|tumou?rs?|confidence|adjusted|ratios?|median|difference[s]?|regression|significant\w*|correlat\w+|retrospective|follow.up|proportion[s]?|ages?|aged|year[s]?|symptoms?|prognosis|lifestyle|survey[s]?|respondents?|questionnaire[s]?|preoperative|postoperative)\b|\d\s*%|\b[Pp]\s*[<>＝=]",re.I)
exclude=re.compile(r"\b(?:plasmid\w*|microsphere\w*|mouse|mice|rats?|in vitro|sequence\w*|cell[s]?|vector[s]?|strain[s]?|culture\w*|replicat\w*|infectivity|assay[s]?|inocula\w*|attenuat\w*|mutat\w*|virulence|animal[s]?|construct\w*|recombina\w*|gene[s]?|knock\w*|primer[s]?|express\w*|rna|dna|polymerase|synthesi\w*|enzyme\w*|sequencing|titer[s]?|virions?|pathogen[s]?|laboratory|bacter\w*|resistan\w*|toxin\w*|injections?|dosage)\b|病毒株|载体|基因|转染|合成|培养|感染性|致病|小鼠|毒力|实验室|细胞|突变|基因组|耐药|抗性|扩增|接种|接合|序列",re.I)
def select(data):
    seen_en=set()
    seen_zh=set()
    for i,row in enumerate(data,1):
        english,chinese=row["en"],row["zh"]
        if len(english)<42 or len(chinese)<16 or not clinical.search(english) or exclude.search(english+" "+chinese):continue
        if english in seen_en or chinese in seen_zh:continue
        seen_en.add(english)
        seen_zh.add(chinese)
        yield i,row

def pin(name,content):
    path=base/name
    if path.exists():check(path.read_bytes()==content,"changed input "+name)
    else:path.write_bytes(content)

def prepare():
    base.mkdir(parents=True,exist_ok=True)
    audit=base/"test.parquet"
    if not audit.exists():
        with urllib.request.urlopen(url,timeout=45) as f:blob=f.read(1000000)
        check(hashlib.sha256(blob).hexdigest()==sha,"upstream data has changed")
        pin(audit.name,blob)
    check(sha256(audit)==sha,"unexpected source")
    sys.path.insert(0,str(base/"deps"))
    import pyarrow.parquet as pq
    pairs=pq.read_table(audit,columns=["zh","en"]).to_pylist()
    rows=list(select(pairs))
    check(len(pairs)==300 and len(rows)==127,"unexpected row count")
    ids=",".join(str(i) for i,row in rows).encode()
    check(hashlib.sha256(ids).hexdigest()==id_hash,"changed sample IDs")
    pin("row_ids.txt",ids)
    for k in ["en","zh"]:
        data=("\n".join(row[k] for i,row in rows)+"\n").encode("utf8")
        check(hashlib.sha256(data).hexdigest()==hashes[k],"unexpected language selection")
        pin(k+".txt",data)
    pin("ATTRIBUTION.txt",attribution.encode("utf8"))
    print("Clinical pairs",len(rows),id_hash)

def amounts(s):
    # Unsigned numeric inventory, no linguistic substitutions, no inference
    # about which result or group owns each occurrence.
    s=unicodedata.normalize("NFKC",s)
    return Counter(Decimal(x.replace(",","")) for x in re.findall(r"(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?",s))

def read(name):
    return (base/name).read_text(encoding="utf-8-sig")

def lines(name):
    # A field contains an embedded U+2029. ReadLine in the Windows runner
    # preserves this code point. Only LF delimits the pinned records.
    value=read(name)
    check(value.endswith("\n"),"partial output "+name)
    return value[:-1].split("\n")

def score():
    sys.path.insert(0,str(base.parent/"flores"/"deps"))
    import sacrebleu
    from sacrebleu.metrics import CHRF
    check(sacrebleu.__version__=="2.5.1","sacrebleu version")
    chrf=CHRF(word_order=2)
    ensure_ids=sha256(base/"row_ids.txt")
    check(ensure_ids==id_hash,"changed sample IDs")
    ids=list(map(int,read("row_ids.txt").split(",")))
    data=dict(dataset="BioWMT20_zh2en · clinical and statistical subset",url=url,sha256=sha,hashes=hashes.copy(),
              ids=ids,id_sha256=id_hash,scorer="sacrebleu "+sacrebleu.__version__,metric="chrF2++",
              results=[],differences=[],seed=140,repeats=2000)
    rows={}
    names=["mozilla","hy3"]
    for engine in names:
        name="paired-"+engine+".jsonl"
        data["hashes"][name]=sha256(base/name)
        rows[engine]=[json.loads(s) for s in lines(name)]
        check(len(rows[engine])==2*len(ids),"paired test row count")
    for k,expected in hashes.items():check(sha256(base/(k+".txt"))==expected,"source changed")
    for direction,origin,target in [(1,"en","zh"),(2,"zh","en")]:
        sources=lines(origin+".txt")
        reference=lines(target+".txt")
        check(len(sources)==len(reference)==len(ids),"language alignment")
        numbers=[amounts(x) for x in sources]
        vectors=[]
        for engine in names:
            subset=[r for r in rows[engine] if r["direction"]==direction]
            check(len(subset)==len(ids) and all(r["id"]==i+1 and r["source"]==sources[i] and r["engine"]==engine for i,r in enumerate(subset)),"source alignment")
            outputs=[r["answer"] for r in subset]
            mark=chrf.corpus_score(outputs,[reference])
            # Use the same statistic for all resamples. Verify equivalence
            # to the public API before relying on these pinned internals.
            points=chrf._extract_corpus_statistics(outputs,[reference])
            check(abs(mark.score-chrf._aggregate_and_compute(points).score)<1e-8,"unexpected metric implementation")
            vectors.append(points)
            found=[amounts(x) for x in outputs]
            times=sorted(r["ms"] for r in subset)
            result=dict(engine=engine,direction=direction,n=len(ids),score=round(mark.score,3),
                        failed=sum(bool(r["error"]) for r in subset),echo=sum(a.strip()==b.strip() for a,b in zip(outputs,sources)),
                        flagged=sum(bool(r["review"]) for r in subset),
                        total=sum(n.total() for n in numbers),found=sum((a&b).total() for a,b in zip(numbers,found)),
                        extra=sum((b-a).total() for a,b in zip(numbers,found)),
                        median_ms=round(median(times),2),p95_ms=round(times[math.ceil(.95*len(times))-1],2),
                        seconds=round(sum(times)/1000,3))
            print(result,flush=True)
            data["results"].append(result)
        rng=random.Random(data["seed"])
        diff=[]
        for _ in range(data["repeats"]):
            selection=rng.choices(range(len(ids)),k=len(ids))
            a,b=[chrf._aggregate_and_compute([v[i] for i in selection]).score for v in vectors]
            diff.append(b-a)
        diff.sort()
        data["differences"].append(dict(direction=direction,delta=round(data["results"][-1]["score"]-data["results"][-2]["score"],3),
                                        low=round(diff[49],3),high=round(diff[1949],3)))
    data["signature"]=str(chrf.get_signature())
    (base/"scores.json").write_text(json.dumps(data,ensure_ascii=False,indent=2)+"\n",encoding="utf8")
    print(data["differences"])
if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--prepare",action="store_true")
    ap.add_argument("--score",action="store_true")
    mode=ap.add_mutually_exclusive_group()
    mode.add_argument("--confirmed",action="store_true",help="Re-run local engines and passage review on the final sources")
    mode.add_argument("--latest",action="store_true",help="Preserve pre-terminology results and use new local logs")
    mode.add_argument("--final",action="store_true",help="Keep acceptance output separate from development replays")
    mode.add_argument("--release",action="store_true",help="Check a third run without touching previous records")
    mode.add_argument("--repeat",action="store_true",help="Recheck the same inputs without changing the original outputs or blind evaluation")
    opts=ap.parse_args()
    if not opts.prepare and not opts.score:ap.error("choose --prepare or --score")
    if opts.repeat or opts.release or opts.final or opts.latest or opts.confirmed:
        prior=base
        base=prior.with_name("biowmt-confirmed" if opts.confirmed else "biowmt-latest" if opts.latest else "biowmt-final" if opts.final else "biowmt-release" if opts.release else "biowmt-repeat")
        if opts.prepare:
            base.mkdir(exist_ok=True)
            for key,digest in dict(hashes,row_ids=id_hash).items():
                source=prior/(key+".txt")
                check(sha256(source)==digest,"changed replay input")
                pin(source.name,source.read_bytes())
    elif opts.prepare:prepare()
    if opts.score:score()
