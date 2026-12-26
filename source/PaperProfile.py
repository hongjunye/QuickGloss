"""Measure one isolated QuickGloss PDF test and its local model processes.

Read-only. It writes one sample every ten seconds until the specified test
exits. No document text, command lines, credentials or machine paths logged.
"""
from datetime import datetime,timezone
from pathlib import Path
import argparse,json,os,re,subprocess,sys,time
import psutil

src=Path(__file__).resolve().parent
base=src/"lib/140"
roles={"quickgloss.exe":"host","python.exe":"layout","llama-server.exe":"hy3"}

def profile(suite,pid,folder=base):
    test=psutil.Process(pid)
    if (not test.name().lower()=="quickgloss.exe" or suite not in test.cmdline() or
            not Path(test.exe()).resolve().is_relative_to(src.parent)):
        raise ValueError("Select a running QuickGloss test for the requested suite")
    start=test.create_time()
    total=0
    with (folder/("profile-"+suite+".jsonl")).open("x",encoding="utf8",newline="\n") as report:
        while test.is_running() and time.time()-start<236*60:
            stamp=datetime.now(timezone.utc)
            row=dict(utc=stamp.isoformat(),elapsed=round(time.time()-start,3))
            try:
                group=[test]+test.children()
            except psutil.NoSuchProcess:break
            for q in group:
                try:
                    with q.oneshot():
                        role=roles.get(q.name().lower())
                        if not role or not Path(q.exe()).resolve().is_relative_to(src.parent):continue
                        cpu=q.cpu_times()
                        memory=q.memory_info()
                        row[role]=dict(rss=memory.rss,peak=memory.peak_wset,private=memory.private,
                            cpu=round(cpu.system+cpu.user,3))
                except (psutil.NoSuchProcess,psutil.AccessDenied):continue
            if "host" in row:
                total+=1
                report.write(json.dumps(row)+"\n")
                report.flush()
            try:
                test.wait(timeout=10)
                break
            except psutil.TimeoutExpired:pass
    print("Captured",suite,total,"samples")
    if not total:raise RuntimeError("empty test timeline")

def run(suite,group):
    """Start a single isolated benchmark and sample its actual test process."""
    if not re.fullmatch("[a-zA-Z0-9_-]+",group):raise ValueError("Invalid round")
    folder=base/group
    folder.mkdir(exist_ok=True,parents=True)
    if (folder/("profile-"+suite+".jsonl")).exists() or (folder/(suite+".log")).exists():
        raise FileExistsError("Choose an unused round for this suite")
    with subprocess.Popen([sys.executable,str(src/"CheckBuild.py"),"--round",group,suite],
            env=dict(os.environ,QG_PAPER_TRACE="1"),creationflags=subprocess.CREATE_NO_WINDOW) as proc:
        parent=psutil.Process(proc.pid)
        sampled=False
        while proc.poll() is None and not sampled:
            try:
                for child in parent.children(recursive=True):
                    if child.name().lower()=="quickgloss.exe" and suite in child.cmdline():
                        profile(suite,child.pid,folder)
                        sampled=True
                        break
            except psutil.NoSuchProcess:pass
            if not sampled:time.sleep(.25)
        if proc.wait():raise RuntimeError("Benchmark failed")
        if not sampled:raise RuntimeError("Missing test process")

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("suite",choices=["patenthy","articlehyfull","patentpdf","articlepdf"])
    ap.add_argument("pid",type=int,nargs="?")
    ap.add_argument("--run",help="Start a new isolated test under this round name")
    args=ap.parse_args()
    if (args.pid is None)==(args.run is None):ap.error("Supply one PID or --run ROUND")
    if args.run is not None:run(args.suite,args.run)
    else:profile(args.suite,args.pid)
