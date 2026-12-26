"""Recreate the optional component and benchmark fixtures without touching the app profile.

The default operation only verifies local files. Use --download for missing
archives and --seed to populate the isolated installer's validated inputs.
No provider access, document upload, saved options or personal glossary.
"""
from pathlib import Path
import argparse
import hashlib
import json
import shutil
import subprocess
import tempfile
import zipfile

src=Path(__file__).resolve().parent
old=src/"lib/130"
cache=src/"lib/140"
profile=old/"test"/"Models"

def load(name):
    return json.loads((src/name).read_text(encoding="utf8"))

def verified(path,record):
    if not path.is_file() or path.stat().st_size!=record["Bytes"]:return False
    with path.open("rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()==record["Hash"].lower()

def obtain(file,rec,download):
    file=file.resolve()
    if not file.is_relative_to(src/"lib"):raise ValueError("Invalid fixture path")
    if file.exists():
        if not verified(file,rec):raise ValueError("Unrecognized input. Refusing to overwrite "+file.name)
        return
    if not download:raise FileNotFoundError(file.name+" is missing. Re-run with --download to fetch test assets.")
    file.parent.mkdir(exist_ok=True,parents=True)
    with tempfile.TemporaryDirectory(dir=file.parent,prefix="qg-fetch-") as tmp:
        dest=Path(tmp)/"part"
        for url in [rec["Url"],*rec.get("Mirrors",[])]:
            if not url.startswith("https://"):raise ValueError("HTTPS inputs only")
            cmd=["curl.exe","-q","-fsSL","--proto","=https","--proto-redir","=https","--max-time","2400",
                 "--connect-timeout","30","--retry","2","--max-filesize",str(rec["Bytes"]),"--output",str(dest),url]
            result=subprocess.run(cmd,stdin=subprocess.DEVNULL,creationflags=subprocess.CREATE_NO_WINDOW)
            if result.returncode or not verified(dest,rec):continue
            dest.rename(file)
            return
    raise ValueError("No matching verified upstream for "+file.name)

def inputs(gpu):
    targets={"cpu":old/"cpu.zip","extra":old/"ecd-extended.part","hy3":cache/"hy3.gguf"}
    for rec in load("Catalog.json"):
        if rec["Id"] in targets:yield rec,targets[rec["Id"]]
    for rec in load("Babel.lock.json"):
        path=rec["Path"]
        if not path or ":" in path or "\\" in path or path.startswith("/") or ".." in path.split("/"):
            raise ValueError("Invalid manifest path")
        yield rec,(cache/"py.zip" if rec["Kind"]=="python" else cache/"wheels"/path if rec["Kind"]=="wheel"
                   else cache/"test-babel"/".cache/babeldoc"/path)
    if gpu:yield load("BenchGpu.json"),cache/"vulkan.zip"

def write_index(path,entries):
    # A relative, local-only list of the files just verified on this machine.
    # Digests and lengths used to install them are built into the application.
    path=path.absolute()
    if path.suffix!=".qgsources" or not path.parent.is_dir():raise ValueError("Use an existing directory and a .qgsources filename")
    lines=["QuickGloss local components 1"]
    for rec,source in entries:
        if rec.get("Id")=="vulkan":continue
        rel=source.resolve().relative_to(path.parent.resolve()).as_posix()
        if any(c in rel for c in "\t\r\n"):raise ValueError("Unexpected path")
        lines.append(rec["Hash"].lower()+"\t"+rel)
    data=("\n".join(lines)+"\n").encode("utf-8")
    if path.exists():
        if path.read_bytes()!=data:raise FileExistsError(path)
    else:
        with path.open("xb") as f:f.write(data)
    print("Verified local-only index",path.name,len(lines)-1,"entries",len(data),"bytes")

def media(folder,entries):
    """Make a self-contained local index for personal use on an offline PC."""
    folder=folder.absolute()
    if folder.exists() or not folder.parent.is_dir():raise FileExistsError("Choose a new folder inside an existing directory")
    if not entries or any(r.get("Id")=="vulkan" for r,_ in entries):raise ValueError("Unsupported selection")
    if shutil.disk_usage(folder.parent).free<sum(r["Bytes"] for r,_ in entries)+2**20:
        raise OSError("Not enough space on destination drive")
    # Publish the folder only after verifying the copies, even on removable drives.
    with tempfile.TemporaryDirectory(dir=folder.parent,prefix="qg-media-") as tmp:
        staged=Path(tmp)/"media"
        (staged/"Data").mkdir(parents=True)
        files=[]
        for rec,source in entries:
            digest=rec["Hash"].lower()
            if len(digest)!=64 or not set(digest)<=set("0123456789abcdef"):raise ValueError("Invalid component digest")
            dest=staged/"Data"/digest
            with source.open("rb") as stream,dest.open("xb") as out:shutil.copyfileobj(stream,out,1024*1024)
            if not verified(dest,rec):raise OSError("Unable to verify copy of "+source.name)
            files.append((rec,dest))
        write_index(staged/"QuickGloss-2.0.0-beta1.qgsources",files)
        staged.rename(folder)
    print("Offline inputs verified. Keep the entire folder together.")

def seed(file,rec):
    if rec.get("Id")=="vulkan":return
    dest=(profile/"BabelDownloads"/rec["Hash"]) if "Kind" in rec else (profile/(rec["Hash"]+".part"))
    if dest.exists():
        if not verified(dest,rec):raise ValueError("Different partial input in QA profile: "+dest.name)
        return
    dest.parent.mkdir(exist_ok=True,parents=True)
    with file.open("rb") as stream,dest.open("xb") as f:shutil.copyfileobj(stream,f,1024*1024)
    if not verified(dest,rec):raise ValueError("Copy did not match input")

def benchmark(file,dest):
    # Each binary has to come from the pinned package. No .exe is launched.
    with zipfile.ZipFile(file) as z:
        chosen=[e for e in z.infolist() if Path(e.filename).suffix.lower()==".dll" or Path(e.filename).name=="llama-server.exe"]
        if len({Path(e.filename).name.lower() for e in chosen})!=len(chosen):raise ValueError("duplicate runtime filename")
        if not any(Path(e.filename).name=="llama-server.exe" for e in chosen):raise ValueError("Missing inference binary")
        dest.mkdir(parents=True,exist_ok=True)
        for e in chosen:
            name=Path(e.filename).name
            if ":" in name or e.file_size>600000000:raise ValueError(name)
            target=dest/name
            data=z.read(e)
            if target.exists():
                if target.read_bytes()!=data:raise FileExistsError(target)
            else:
                with target.open("xb") as f:f.write(data)

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--download",action="store_true",help="Fetch any missing files from the pinned upstreams")
    ap.add_argument("--seed",action="store_true",help="Copy to the isolated test installer profile before first install")
    ap.add_argument("--bench",action="store_true",help="Prepare the CPU-only runner for BenchmarkHy.py")
    ap.add_argument("--gpu",action="store_true",help="Include Vulkan binaries in the developer test only")
    ap.add_argument("--index",type=Path,help="Create a local .qgsources index above these cache files without copying them")
    ap.add_argument("--media",type=Path,help="Copy verified optional components into a new self-contained folder")
    ap.add_argument("--only",choices=("balanced","dictionary","documents"),nargs="+",help="Select components for --media (default all)")
    opt=ap.parse_args()
    if opt.only and not opt.media:ap.error("--only requires --media")
    if opt.media and (opt.gpu or opt.index or opt.seed or opt.bench):ap.error("Use --media separately from test setup and --index")
    entries=list(inputs(opt.gpu))
    if opt.only:
        groups={"cpu":"balanced","hy3":"balanced","extra":"dictionary",None:"documents"}
        entries=[(rec,file) for rec,file in entries if groups[rec.get("Id")] in opt.only]
    total=0
    for i,(rec,path) in enumerate(entries):
        obtain(path,rec,opt.download)
        total+=rec["Bytes"]
        if (i+1)%25==0 or i<3 or i+1==len(entries):print("Verified",i+1,"/",len(entries),"bytes",total,flush=True)
    if opt.media:media(opt.media,entries)
    if opt.index:write_index(opt.index,entries)
    if opt.seed:
        for rec,path in entries:seed(path,rec)
        print("Ready for the offline gethy, getextra and getdocs suites")
    if opt.bench:benchmark(old/"cpu.zip",old/"llamacpu")
    if opt.gpu and opt.bench:benchmark(cache/"vulkan.zip",cache/"vulkan")

if __name__=="__main__":main()
