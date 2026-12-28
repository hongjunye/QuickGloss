"""Run the Windows acceptance suites under isolated build and profile folders.

Usage: python source/CheckBuild.py --round release --full
No live provider tests. Run these separately with explicit opt-in (BUILD-OFFLINE.md).
"""
import argparse
from pathlib import Path
import os
import subprocess
import sys
import tempfile
import json
import time
from datetime import datetime, timezone

src = Path(__file__).resolve().parent
cache = src / "lib" / "140"
quick = "v140 surfaces offline integration desktop rich web web-back web-zoom web-plain browser screens panels"
full = quick + " library reading pdf papers figures grids continuation exports challenge samples tiers models resilience docs docshy docstest articlepdf articlehy ownership"
extra = "scope-plans scope-typography scope-papers scope-layers scope-reading indexperf scope-terms scope-counts scope-check scope-hy3 directparts replay537 compat-dev compat-holdout compat-session gethy getdocs getextra cooldown cooldownhy switchfast articlehyfull boundarypdf boundaryhy patentpdf patenthy flores-hy3 flores-mozilla paired-mozilla paired-hy3 packaged components localparts recovery soak soak-2h citations wordbreaks readingperf scope-formula scope-symbols scope-symbols-extra scope-symbols-replication scope-measure scope-measure-split fragments procedures-before procedures relations-base relations-dev relations-final relations-retest relations-probe relations-check wordforms punctuation logicpairs journals clinical clinical-fast clinical-hy dense-check dense-fast amounts amounts-fast accuracy evaluate-fast evaluate-hy fastcheck hycheck ownership wire-hy3 wire-cpu wire-extra fetch-components fetch-document"
quiet = set((full+" startup transfer transfer-python bundle installer report scope-paired subscription throughput throughput-local throughput-errors gallery").split())-set(extra.split())
offline = set(extra.split()) | {k+"-"+x for k in ("engine","samples") for x in ("mozilla","hy3")}

def check(name,folder,timeout=1800,env=None):
    if name not in quiet|offline:
        raise ValueError("Unknown or non-isolated suite "+name)
    folder.mkdir(parents=True, exist_ok=True)
    log=folder/(name+".log")
    if log.exists():
        raise FileExistsError(f"Use a different --round to preserve {log.name}")
    # Only clean our own, newly created directory. Never touch pre-existing
    # builds, local application files or shared model caches.
    scratch=cache/"q"
    scratch.mkdir(parents=True, exist_ok=True)
    start=time.monotonic()
    now=datetime.now(timezone.utc).isoformat()
    print("Testing",name,now,flush=True)
    with tempfile.TemporaryDirectory(dir=scratch, prefix="t", ignore_cleanup_errors=True) as tmp:
        with log.open("wb") as f:
            overrides=dict(env or {})
            if name in ("gallery", "screens"):
                overrides["QG_FIXTURE_IMAGES"]=str((folder/"ui"/name).resolve())
            if name.startswith("scope-symbols"):
                from SymbolChecks import prepare
                prepare(folder,name.split("scope-symbols-",1)[-1] if name!="scope-symbols" else "initial")
            if name=="indexperf":overrides["QG_INDEX_TIMING"]=str((folder/"indexperf.json").resolve())
            if name.startswith("scope-"):overrides["QG_SCOPE_ROUND"]=folder.name
            if name=="figures" and not (overrides.get("QG_FIGURE_TEST_INPUTS") or os.environ.get("QG_FIGURE_TEST_INPUTS")):
                # Pin the fixture inputs to a short, private directory. These
                # calculations exercise rotation, columns and split captions.
                fixture=Path(tmp)/"figure-test"
                subprocess.run([sys.executable,str(src/"FigureFixtures.py"),str(fixture)],stdout=f,stderr=subprocess.STDOUT,
                               creationflags=subprocess.CREATE_NO_WINDOW,check=True,timeout=120)
                overrides.update(QG_FIGURE_TEST_INPUTS=str(fixture/"layouts.pdf"),
                                 QG_FIGURE_TEST_BOUNDS=str(fixture/"bounds.tsv"),
                                 QG_FIGURE_TEST_OUTPUT=str(folder/"figures-rendered"))
            target="scope-symbols" if name.startswith("scope-symbols-") else name
            if name in ("soak","soak-2h"):
                target="soak"
                overrides["QG_SOAK_HOURS"]="2" if name=="soak-2h" else "1"
            if name in ("grids","continuation"):
                fixture=Path(tmp)/"table-test"
                fixture.mkdir(exist_ok=True)
                script=src/("TableFixtures.py" if name=="grids" else "TableContinuationFixtures.py")
                subprocess.run([sys.executable,str(script),str(fixture)],stdout=f,stderr=subprocess.STDOUT,
                               creationflags=subprocess.CREATE_NO_WINDOW,check=True,timeout=120)
                render=folder/(name+"-rendered")
                overrides.update(QG_FIGURE_TEST_INPUTS=str(fixture/("tables.pdf" if name=="grids" else "split.pdf")),
                                 QG_FIGURE_TEST_OUTPUT=str(render),QG_LAYOUT_DIAGNOSTICS="1",QG_JOIN="1" if name=="continuation" else "0")
                target="figures"
            # CMD resumes reading the batch file by byte offset after the
            # child exits. A live edit during a long test would corrupt that
            # offset. Snapshot the launcher in our private scratch directory.
            runner=Path(tmp)/"Build.cmd"
            runner.write_bytes((src/"Build.cmd").read_bytes().replace(b'pushd "%~dp0"',b'pushd "%QG_SOURCE_DIRECTORY%"'))
            overrides["QG_SOURCE_DIRECTORY"]=str(src)
            try:
                p=subprocess.run([str(runner),"test","quiet" if name in quiet else "offline",target],
                        cwd=src.parent, stdout=f, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                        env=dict(os.environ, TEMP=tmp, TMP=tmp, **overrides), timeout=timeout,
                        creationflags=subprocess.CREATE_NO_WINDOW)
                code=p.returncode
                if not code and name in ("grids","continuation"):
                    code=subprocess.run([sys.executable,str(script),"--check",str(render)],stdout=f,stderr=subprocess.STDOUT,
                                        creationflags=subprocess.CREATE_NO_WINDOW,timeout=120).returncode
            except subprocess.TimeoutExpired:
                code=-1
    data=log.read_bytes()
    try: lines=data.decode("utf-8-sig").splitlines()
    except UnicodeDecodeError:
        lines=data.decode("mbcs", errors="replace").splitlines()
        log.write_text("\n".join(lines)+"\n",encoding="utf-8")
    checks=sum(line.startswith("PASS ") and "input desktop" not in line and "isolated desktop" not in line for line in lines)
    result=dict(name=name,utc=now,code=code,checks=checks,seconds=round(time.monotonic()-start,3))
    with (folder/"suite.jsonl").open("a",encoding="utf-8") as f:
        f.write(json.dumps(result)+"\n")
    print("Finished",name,code,checks,result["seconds"],flush=True)
    if code:print(*lines[-12:],sep="\n")
    return code

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("suite", nargs="*")
    ap.add_argument("--full",action="store_true")
    ap.add_argument("--round",default=datetime.now().strftime("run-%Y%m%d-%H%M%S"))
    ap.add_argument("--repeat",type=int,default=1)
    args=ap.parse_args()
    if not args.round.replace("-","").replace("_","").isalnum() or args.repeat<1:
        ap.error("invalid run name or repetition count")
    names=args.suite or (full if args.full else quick).split()
    rc=0
    for i in range(args.repeat):
        folder=cache/(args.round if args.repeat==1 else args.round+"-"+str(i+1))
        for name in names:
            if check(name,folder,timeout=15000 if name.startswith("flores-") or name in ("articlehyfull","patenthy","scope-reading","scope-layers","scope-papers","scope-paired") else 8100 if name=="soak-2h" else 4500 if name=="soak" else 1800):rc=1
    return rc

if __name__=="__main__":
    raise SystemExit(main())

