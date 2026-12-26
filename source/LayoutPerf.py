"""A/B test the packaged CPU layout recognizer offline on public documents.

Run in fresh child processes to measure model construction and peak working
set separately. Compare every ordered class, confidence and bounding box.
Measure test pages without translation, file export or a user document.
"""
import argparse
from pathlib import Path
import hashlib
import json
import os
import re
from statistics import median
import subprocess
import time
from types import SimpleNamespace

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"
inputs=src/"lib"/"130"/"names5"
runtime=src/"lib"/"130"/"test"/"Models"/("BabelDOC-"+next(
    r["Hash"][:12] for r in json.loads((src/"Catalog.json").read_bytes()) if r["Id"]=="babel"))
pages={"compbiol":[1,3],"plosbio":[1,4],"frontiers":[1,5],"attention":[1,3],
       "US20190162215A1":[7,8],"US4869529":[6,7]}


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()


def memory():
    import ctypes as ct
    from ctypes import wintypes as wt
    class Counters(ct.Structure):
        _fields_=[("cb",wt.DWORD),("PageFaultCount",wt.DWORD)]+[(n,ct.c_size_t) for n in (
            "PeakWorkingSetSize","WorkingSetSize","QuotaPeakPagedPoolUsage","QuotaPagedPoolUsage",
            "QuotaPeakNonPagedPoolUsage","QuotaNonPagedPoolUsage","PagefileUsage","PeakPagefileUsage")]
    c=Counters()
    c.cb=ct.sizeof(c)
    get=ct.windll.psapi.GetProcessMemoryInfo
    get.argtypes=(wt.HANDLE,ct.POINTER(Counters),wt.DWORD)
    if not get(wt.HANDLE(-1),ct.byref(c),c.cb):
        raise ct.WinError()
    return c.PeakWorkingSetSize,c.WorkingSetSize


def test_model(n,spin):
    import ast
    import threading
    import onnxruntime as ort
    from babeldoc.assets.assets import get_doclayout_onnx_model_path
    from babeldoc.docvision.doclayout import OnnxModel
    class Candidate(OnnxModel):
        def __init__(self):
            self.model_path=get_doclayout_onnx_model_path()
            opts=ort.SessionOptions()
            opts.intra_op_num_threads=n
            opts.add_session_config_entry("session.intra_op.allow_spinning",str(int(spin)))
            self.model=ort.InferenceSession(str(self.model_path),sess_options=opts,providers=["CPUExecutionProvider"])
            fields=self.model.get_modelmeta().custom_metadata_map
            self._stride=ast.literal_eval(fields["stride"])
            self._names=ast.literal_eval(fields["names"])
            self.lock=threading.Lock()
    return Candidate()


def worker(scenario,mode):
    import importlib.util
    spec=importlib.util.spec_from_file_location("qg",src/"bridge"/"pdf_stdio.py")
    bridge=importlib.util.module_from_spec(spec)
    spec.loader.exec_module(bridge)
    import pymupdf
    import onnxruntime
    from babeldoc.docvision.doclayout import DocLayoutModel
    fixed=json.loads((src/"PaperFixtures.json").read_bytes())
    selected={"compbiol":[1],"US4869529":[6]} if mode=="sample" else pages
    for title in selected:
        if sha(inputs/(title+".pdf"))!=fixed[title]["sha256"]:
            raise ValueError("fixture changed "+title)
    began=time.perf_counter()
    if scenario=="stock":
        layout=DocLayoutModel.load_onnx()
    elif scenario=="release":
        layout=bridge.layout_engine()
    else:
        layout=test_model(int(scenario[1:]),scenario[0]=="s")
    seconds=time.perf_counter()-began
    peak,live=memory()
    config=SimpleNamespace(raise_if_cancelled=lambda:None)
    tests=[]
    for title,numbers in selected.items():
        with pymupdf.open(inputs/(title+".pdf")) as doc:
            if mode=="full" and title not in ("US20190162215A1","US4869529"):
                numbers=range(1,len(doc)+1)
            for j in numbers:
                t=time.perf_counter()
                cpu=time.process_time()
                _,pred=next(layout.handle_document([SimpleNamespace(page_number=j-1)],doc,config,lambda *a:None))
                elapsed=time.perf_counter()-t
                proc=time.process_time()-cpu
                boxes=[[int(b.cls),float(b.conf),*[float(x) for x in b.xyxy]] for b in pred.boxes]
                tests.append(dict(name=title,page=j,ms=round(1000*elapsed,3),cpu_ms=round(1000*proc,3),
                                  boxes=boxes,sha=fixed[title]["sha256"]))
    options=layout.model.get_session_options()
    bridge.emit("layout",scenario=scenario,mode=mode,ort=onnxruntime.__version__,load_ms=round(1000*seconds,3),
                logical=os.cpu_count(),threads=options.intra_op_num_threads,model=sha(Path(layout.model_path)),
                script=sha(src/"bridge"/"pdf_stdio.py"),
                peak_load=peak,live=live,peak=memory()[0],tests=tests)


def compare(base,next_run):
    if base["model"]!=next_run["model"] or base["ort"]!=next_run["ort"] or base["mode"]!=next_run["mode"]:
        raise ValueError("incompatible trials")
    identical=boxes=0
    max_offset=max_conf=0.0
    for a,b in zip(base["tests"],next_run["tests"],strict=True):
        if (a["name"],a["page"],a["sha"])!=(b["name"],b["page"],b["sha"]):
            raise ValueError("page order changed")
        identical+=int(a["boxes"]==b["boxes"])
        for x,y in zip(a["boxes"],b["boxes"],strict=True):
            if x[0]!=y[0]:
                raise ValueError("different class on "+a["name"])
            boxes+=1
            max_conf=max(max_conf,abs(x[1]-y[1]))
            max_offset=max(max_offset,max(abs(v-w) for v,w in zip(x[2:],y[2:],strict=True)))
    return dict(identical=identical,boxes=boxes,max_offset=max_offset,max_conf=max_conf)


def summarize(base,data):
    row=compare(base,data)
    return dict(scenario=data["scenario"],threads=data["threads"],pages=len(data["tests"]),
                ms=sum(t["ms"] for t in data["tests"]),med_ms=median(t["ms"] for t in data["tests"]),
                cpu_ms=sum(t["cpu_ms"] for t in data["tests"]),peak=data["peak"],live=data["live"],
                load_ms=data["load_ms"],**row)


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--round")
    cli.add_argument("--mode",choices=("sample","panel","full"),default="panel")
    cli.add_argument("--worker",help=argparse.SUPPRESS)
    cli.add_argument("--trials",nargs="+",default=["stock","q2","q3","q4","s4","q6","q1"])
    cli.add_argument("--background",action="store_true")
    args=cli.parse_args()
    if args.worker:
        worker(args.worker,args.mode)
        return
    if not args.round or not re.fullmatch(r"[a-z0-9-]+",args.round):
        cli.error("use a new --round label")
    folder=cache/args.round
    folder.mkdir()
    env=dict(os.environ,HOME=str(runtime),USERPROFILE=str(runtime),OPENBLAS_NUM_THREADS="2",OMP_NUM_THREADS="2")
    base=None
    flags=subprocess.CREATE_NO_WINDOW|(subprocess.BELOW_NORMAL_PRIORITY_CLASS if args.background else subprocess.NORMAL_PRIORITY_CLASS)
    for j,s in enumerate(args.trials):
        if not re.fullmatch(r"stock|release|[qs][0-9]",s):
            cli.error("invalid trial")
        response=subprocess.run([str(runtime/"python.exe"),"-I","-B",str(Path(__file__).resolve()),
                                 "--worker",s,"--mode",args.mode],stdout=subprocess.PIPE,stderr=subprocess.PIPE,
                                env=env,cwd=runtime,timeout=1200,creationflags=flags)
        if response.returncode:
            raise ValueError(response.stderr.decode("utf-8","replace")[-900:])
        data=json.loads(response.stdout)
        data.update(background=args.background,order=j)
        (folder/f"{j:02d}-{s}.json").write_text(json.dumps(data,separators=(",",":")),encoding="utf-8")
        if base is None:
            base=data
        print(json.dumps(summarize(base,data)),flush=True)


if __name__=="__main__":
    main()
