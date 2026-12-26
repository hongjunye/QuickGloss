"""Exercise offline distribution paths and the application's SQLite lookup chain."""
import argparse
import hashlib
import tempfile
import subprocess
import time
import json
from pathlib import Path
from zipfile import ZipFile
from Compact import unpack_source,pack,r15_sha,reuse_notices,prior_plain
from CheckBuild import check,cache

def digest(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()

def run(archive,setup,folder,baseline=None):
    update=archive.with_name(archive.stem+"-Upgrade.exe") if baseline else None
    folder.mkdir(exist_ok=True,parents=True)
    for p in ([archive,setup,update] if update else [archive,setup]):
        if not p.exists():raise FileNotFoundError(p.name)
        sig=Path(str(p)+".sha256")
        assert sig.exists(),sig
        if sig.exists():
            assert sig.read_text().strip()==digest(p)+"  "+p.name
            print("PASS distribution SHA-256",p.name,flush=True)
    def extract(package,path,fail=False,previous=None):
        start=time.perf_counter()
        args=["--from",str(previous)] if previous else []
        c=subprocess.run([str(package),"--extract",str(path),*args],timeout=150,
                    capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
        assert c.returncode==(1 if fail else 0),(c.returncode,c.stderr[:180])
        return round(time.perf_counter()-start,3)
    with ZipFile(archive) as z:app_digest=hashlib.sha256(z.read("QuickGloss.exe")).hexdigest()
    def settings(path):
        return {"QG_VERIFY_PACKAGE":str(path),"QG_VERIFY_EXECUTABLE":app_digest}
    facts={}
    with tempfile.TemporaryDirectory(prefix="双向测试 #10% ") as tmp:
        root=Path(tmp)
        for compact in [True,False]:
            label="compact" if compact else "portable"
            out=root/(label+" 安装与验证")
            if compact:
                seconds=extract(setup,out)
                entries=0
                for name,data in unpack_source(archive):
                    assert (out/name).read_bytes()==data,name
                    entries+=1
            else:
                start=time.perf_counter()
                with ZipFile(archive) as z:
                    assert not z.testzip()
                    for n in z.namelist():
                        assert not Path(n).is_absolute() and ':' not in n and '\\' not in n and '..' not in Path(n).parts
                    z.extractall(out)
                    entries=len(z.namelist())
                seconds=round(time.perf_counter()-start,3)
            files=[f for f in out.rglob("*") if f.is_file()]
            assert len(files)==entries
            assert not any(f.suffix in (".gguf",".whl",".pyd") or f.name in ("preferences.dat","Terms.db","llama-server.exe","python.exe") for f in files)
            facts[label]=dict(extract_seconds=seconds,entries=entries,extracted=sum(f.stat().st_size for f in files),
                              bytes=(setup if compact else archive).stat().st_size,sha256=digest(setup if compact else archive))
            print("PASS extraction",label,entries,seconds,flush=True)
            if check("packaged",folder/label,env=settings(out)):
                raise RuntimeError(label+" profile failed")
        if update:
            assert digest(baseline)==r15_sha
            baseline_dir=baseline.with_suffix("")
            unsafe=root/"损坏的旧版"
            with ZipFile(baseline) as z,ZipFile(archive) as v:
                shared=[n for n in v.namelist() if (n.startswith(("Resources/Ocr/","Resources/Mozilla/","Resources/Packs/")) or n in reuse_notices)
                        and n in z.namelist() and z.read(n)==v.read(n)]
                assert len(shared)==29 and set(reuse_notices)<=set(shared)
                deltas=[*prior_plain,"Resources/Packs/QuickGloss-quick.zip"]
                sources=shared+deltas
                z.extractall(unsafe)
                reference={n:digest(unsafe/n) for n in sources}
            # Confirm all 33 named sources, including the four delta inputs.
            # Reject attempts to overwrite or extract under the old directory.
            # Keep the user's working directory out of the test. Include an
            # unrelated file next to the old executable in the full fixture.
            candidate=unsafe
            (candidate/"保留我的笔记.txt").write_text("preserve me",encoding="utf8")
            def state():
                return {p.relative_to(candidate).as_posix():(digest(p),p.stat().st_mtime_ns)
                        for p in candidate.rglob("*") if p.is_file()}
            old_state=state()
            def check_tree():
                if state()!=old_state:raise ValueError("The old installation changed")
            extract(setup,candidate/"nested",True)
            extract(setup,candidate,True)
            check_tree()
            print("PASS complete package rejects existing or nested prior installation",flush=True)
            assert all(digest(candidate/n)==reference[n] for n in sources)
            portable=root/"compact 安装与验证"
            expected={p.relative_to(portable):digest(p) for p in portable.rglob("*") if p.is_file()}
            timings={}
            for method,origin in [("folder",candidate),("zip",baseline)]:
                target=root/("升级 "+method)
                timings[method]=extract(update,target,previous=origin)
                assert {p.relative_to(target):digest(p) for p in target.rglob("*") if p.is_file()}==expected
                if method=="folder" and check("packaged",folder/"upgrade",env=settings(target)):
                    raise RuntimeError("upgrade profile failed")
                check_tree()
                print("PASS upgrade",method,len(expected),timings[method],flush=True)
            assert all(digest(candidate/n)==reference[n] for n in sources) and digest(baseline)==r15_sha
            # Change only bytes in disposable fixtures, one at a time.
            wrong=root/"拒绝写入"
            old_set=set(root.iterdir())
            mutations=deltas+["Resources/Notices/mpl.txt"]
            for name in mutations:
                victim=unsafe/name
                pos=victim.stat().st_size//2
                with victim.open("r+b") as f:
                    f.seek(pos)
                    b=f.read(1)
                    f.seek(pos)
                    f.write(bytes([b[0]^1]))
                extract(update,wrong,True,previous=unsafe)
                assert old_set==set(root.iterdir()) and not wrong.exists()
                with victim.open("r+b") as f:
                    f.seek(pos)
                    f.write(b)
                assert digest(victim)==reference[name]
                print("PASS rejected modified baseline",name,flush=True)
            victim=unsafe/next(n for n in shared if n.startswith("Resources/Mozilla/"))
            with victim.open("r+b") as f:
                b=f.read(1)[0]
                f.seek(0)
                f.write(bytes([b^1]))
            old_set=set(root.iterdir())
            wrong=root/"拒绝写入"
            for target,origin in [(unsafe/"子文件夹",unsafe),(wrong,unsafe),(wrong,archive),
                                  (portable,baseline),(wrong,root/"没有源文件")]:
                extract(update,target,True,previous=origin)
                assert old_set==set(root.iterdir()) and not wrong.exists() and not (unsafe/"子文件夹").exists()
            assert {p.relative_to(portable):digest(p) for p in portable.rglob("*") if p.is_file()}==expected
            facts["upgrade"]=dict(legacy_files_preserved=len(old_state),nested_full_rejected=True,bytes=update.stat().st_size,sha256=digest(update),entries=len(expected),
                 extracted=facts["compact"]["extracted"],extract_seconds=timings["folder"],zip_seconds=timings["zip"],
                 failures_checked=len(mutations)+5,patches=len(deltas),reused=len(shared),reused_bytes=sum((unsafe/n).stat().st_size for n in shared),
                 baseline_sha256=r15_sha)
            print("PASS rejected nested or existing target, bad source, wrong ZIP and missing source",flush=True)
        # Simulate the user re-selecting a folder with existing contents.
        keep=root/"保留文件"
        keep.mkdir()
        probe=keep/"existing.txt"
        probe.write_bytes(b"do not replace")
        extract(setup,keep,True)
        assert list(keep.iterdir())==[probe] and probe.read_bytes()==b"do not replace"
        print("PASS existing folder protected",flush=True)
        # Only damage the test copy. The self-extractor must remove its
        # staging area and must never replace a valid installation.
        corrupted=root/"broken-copy.exe"
        payload=bytearray(setup.read_bytes())
        block=None
        for name,data in unpack_source(archive):
            if name.endswith("model.bin"):
                block=pack(name,data)[2]
                break
        pos=payload.find(block[:128])
        assert pos>=0
        payload[pos+1048576]^=0x10
        corrupted.write_bytes(payload)
        del payload
        stale=set(root.iterdir())
        extract(corrupted,root/"不要创建",True)
        assert stale==set(root.iterdir())
        print("PASS corrupted model rejected, temporary directory removed",flush=True)
        facts.update(protected_existing=True,rejected_changed_model=True)
    (folder/"artifacts.json").write_text(json.dumps(facts,indent=2)+"\n",encoding="utf-8")

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("archive",type=Path)
    ap.add_argument("--setup",type=Path)
    ap.add_argument("--upgrade-from",type=Path)
    ap.add_argument("--round",default="package-check")
    args=ap.parse_args()
    if not args.round.replace("-","").replace("_","").isalnum():ap.error("invalid name")
    archive=args.archive.resolve()
    setup=args.setup.resolve() if args.setup else archive.with_name(archive.stem+"-Compact.exe")
    run(archive,setup,cache/args.round,args.upgrade_from.resolve() if args.upgrade_from else None)

