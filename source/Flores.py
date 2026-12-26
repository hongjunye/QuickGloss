"""Independently reproducible FLORES-200 devtest comparison, no paid calls.

python source/Flores.py --prepare
python source/CheckBuild.py --round flores flores-mozilla flores-hy3
python source/Flores.py --score
Only the aggregate scores go into the app's test report. Original,
attributed entries and model inputs stay in source/lib/140/flores.
"""
from pathlib import Path
from statistics import median
import argparse,hashlib,io,json,csv,sys,tarfile,urllib.request,math
base=Path(__file__).resolve().parent/"lib"/"140"/"flores"
url="https://dl.fbaipublicfiles.com/nllb/flores200_dataset.tar.gz"
sha="b8b0b76783024b85797e5cc75064eb83fc5288b41e9654dabc7be6ae944011f6"
languages=["eng_Latn.devtest","zho_Hans.devtest"]
license_url="https://creativecommons.org/licenses/by-sa/4.0/"
citation="""FLORES-200, Meta FAIR / NLLB Team, devtest English and Simplified Chinese.
Attribution and papers: https://github.com/facebookresearch/flores/tree/main/flores200
Original article URLs, topics and domain by row: metadata_devtest.tsv
This test directory contains the two unmodified slices, metadata, and translations
made by QuickGloss for evaluation. Original data and adapted texts are provided under
Creative Commons Attribution-ShareAlike 4.0, https://creativecommons.org/licenses/by-sa/4.0/.
No endorsement is implied. The app binaries do not include this test set.
"""
def check(ok,msg):
    if not ok:raise ValueError(msg)
def sha256(path):
    with path.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()
def archive():
    path=base/"flores200_dataset.tar.gz"
    if not path.exists():
        with urllib.request.urlopen(url,timeout=90) as stream:
            data=stream.read(25585844)
        check(hashlib.sha256(data).hexdigest()==sha,"upstream archive differs")
        path.write_bytes(data)
    check(sha256(path)==sha,"archive checksum")
    return path

def prepare():
    base.mkdir(exist_ok=True,parents=True)
    with tarfile.open(archive(),mode="r:gz") as z:
        for path in ["devtest/"+x for x in languages]+["metadata_devtest.tsv","dev/eng_Latn.dev","metadata_dev.tsv"]:
            info=z.getmember("./flores200_dataset/"+path)
            check(info.isfile() and info.size<256000,"unexpected member")
            data=z.extractfile(info).read()
            size=997 if path.endswith((".dev","_dev.tsv")) else 1012
            check(len(data.decode("utf8").splitlines())==size+int(path.endswith("tsv")),"line count")
            dest=base/Path(path).name
            if dest.exists():check(dest.read_bytes()==data,"input has changed")
            else:dest.write_bytes(data)
            print(dest.name,sha256(dest))
    (base/"ATTRIBUTION.txt").write_text(citation,encoding="utf8")
    (base/"ATTRIBUTION-dev.txt").write_text(citation.replace("devtest English and Simplified Chinese","dev English")
        .replace("metadata_devtest.tsv","metadata_dev.tsv").replace("two unmodified slices","unmodified English slice")
        .replace("and translations\nmade by QuickGloss for evaluation","and aggregate testing of word boundaries"),encoding="utf8")
def read(name):
    return (base/name).read_text(encoding="utf-8-sig")
def score():
    sys.path.insert(0,str(base.with_name("flores")/"deps"))
    import sacrebleu
    from sacrebleu.metrics import CHRF
    check(sacrebleu.__version__=="2.5.1","Use the pinned sacrebleu version")
    sources=[read(s).splitlines() for s in languages]
    metadata=list(csv.DictReader(io.StringIO(read("metadata_devtest.tsv")),delimiter="\t"))
    check(len(metadata)==1012,"unequal metadata")
    data=dict(dataset="FLORES-200",split="devtest",url=url,sha256=sha,license=license_url,
              scorer="sacrebleu "+sacrebleu.__version__,metric="chrF2++",results=[],hashes={})
    for name in languages+["metadata_devtest.tsv"]:data["hashes"][name]=sha256(base/name)
    chrf=CHRF(word_order=2)
    domains=["all"]+sorted({r["domain"] for r in metadata})
    for engine in ("mozilla","hy3"):
        filename="flores-"+engine+".jsonl"
        rows=[json.loads(s) for s in read(filename).split("\n") if s]
        data["hashes"][filename]=sha256(base/filename)
        check(len(rows)==2024,filename+" rows")
        for direction in (1,2):
            subset=[r for r in rows if r["direction"]==direction]
            ref=sources[2-direction]
            check(len(subset)==1012,"incomplete language")
            for i,r in enumerate(subset):
                check(r["id"]==i+1 and r["engine"]==engine and r["source"]==sources[direction-1][i],"order changed")
            for domain in domains:
                indexes=[i for i,m in enumerate(metadata) if domain=="all" or m["domain"]==domain]
                hyp=[subset[i]["answer"] for i in indexes]
                trg=[ref[i] for i in indexes]
                # Keep any failed rows in the denominator with no edits.
                result=chrf.corpus_score(hyp,[trg])
                times=sorted(subset[i]["ms"] for i in indexes)
                rec=dict(engine=engine,direction=direction,domain=domain,n=len(hyp),
                     failed=sum(bool(subset[i]["error"]) for i in indexes),
                     flagged=sum(bool(subset[i]["review"]) for i in indexes),
                     echo=sum(subset[i]["source"].strip()==subset[i]["answer"].strip() for i in indexes),
                     median_ms=round(median(times),2),p95_ms=round(times[math.ceil(.95*len(times))-1],2),
                     seconds=round(sum(times)/1000,3),score=round(result.score,3))
                data["results"].append(rec)
                if domain=="all":print(rec)
    data["signature"]=str(chrf.get_signature())
    (base/"scores.json").write_text(json.dumps(data,ensure_ascii=False,indent=2)+"\n",encoding="utf8")
if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--prepare",action="store_true")
    ap.add_argument("--score",action="store_true")
    mode=ap.add_mutually_exclusive_group()
    mode.add_argument("--confirmed",action="store_true",help="Re-run local engines and passage review on the final sources")
    mode.add_argument("--latest",action="store_true",help="Preserve pre-terminology results and use new local logs")
    mode.add_argument("--final",action="store_true",help="Use a separate acceptance folder")
    mode.add_argument("--release",action="store_true",help="Read the pinned first-run data and keep release results separately")
    opts=ap.parse_args()
    if not opts.prepare and not opts.score:ap.error("choose --prepare or --score")
    if opts.release or opts.final or opts.latest or opts.confirmed:
        original=base
        base=original.with_name("flores-confirmed" if opts.confirmed else "flores-latest" if opts.latest else "flores-final" if opts.final else "flores-release")
        frozen=json.loads((original/"scores.json").read_text(encoding="utf-8"))
        check(frozen["sha256"]==sha and sha256(original/"flores200_dataset.tar.gz")==sha,"first-run archive changed")
        if opts.prepare:
            base.mkdir(exist_ok=True)
        for name in [*languages,"metadata_devtest.tsv","ATTRIBUTION.txt"]:
            before,after=original/name,base/name
            if name=="ATTRIBUTION.txt":check(before.read_text(encoding="utf-8")==citation,"missing citation")
            else:check(sha256(before)==frozen["hashes"][name],"first-run input changed")
            if opts.prepare and not after.exists():after.write_bytes(before.read_bytes())
            check(before.read_bytes()==after.read_bytes(),"replay input not identical")
        if opts.score:score()
    else:
        if opts.prepare:prepare()
        if opts.score:
            check((base/"flores200_dataset.tar.gz").exists(),"prepare inputs before scoring")
            prepare()
            score()
