"""Restore exact, packaged offline resources in a fresh source checkout.

Pass the corresponding full Windows ZIP. No network or credentials are used.
Refuse to overwrite a different Resources tree or consume unlisted paths.
"""
from pathlib import Path
import argparse, hashlib, json, shutil, tempfile
from zipfile import ZipFile, ZIP_DEFLATED, ZipInfo

src=Path(__file__).resolve().parent
root=src.parent
cache=src/"lib"/"130"
def digest(path):
    with path.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()

def install(archive,expected):
    if not expected or expected.lower()!=digest(archive):
        raise ValueError("Check the full ZIP and its SHA-256 first.")
    cache.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=cache,prefix="resources-") as temp:
        work=Path(temp)
        with ZipFile(archive) as z:
            names=set()
            for entry in z.infolist():
                name=entry.filename
                if not name.startswith("Resources/"):continue
                fields=name.split("/")
                if (len(fields)!=3 or (fields[1] not in ("Packs","Mozilla","Notices","Ocr","BabelBridge")
                                      and name!="Resources/Recovery/QuickGloss-bridge.zip")
                   or not fields[2] or fields[2] in (".","..") or any(t in name for t in ("\\",":","\0"))
                   or fields[2].endswith((" ",".")) or name.lower() in names or entry.file_size>100000000 or len(names)>100):
                    raise ValueError("Unexpected source path")
                names.add(name.lower())
                path=work/name
                path.parent.mkdir(parents=True,exist_ok=True)
                with z.open(entry) as stream,path.open("xb") as f:shutil.copyfileobj(stream,f)
        packed=work/"Resources"/"Packs"
        native=work/"Resources"/"Mozilla"
        moz=work/"QuickGloss-mozilla.zip"
        # Same normalized ZIP metadata as PrepareOffline.py. The reference
        # binary pack was built on Windows with CPython 3.12 / zlib.
        with ZipFile(moz,"w") as z:
            for f in sorted(native.iterdir(),key=lambda p:p.name.lower()):
                meta=ZipInfo(f.name,(2026,1,1,0,0,0))
                meta.create_system=0
                z.writestr(meta,f.read_bytes(),compress_type=ZIP_DEFLATED,compresslevel=7)
        for pack in json.loads((src/"BaseAssets.json").read_text(encoding="utf-8")):
            file=moz if pack["Id"]=="mozilla" else packed/("QuickGloss-"+pack["Id"]+".zip")
            if file.stat().st_size!=pack["Bytes"] or digest(file)!=pack["Hash"]:
                raise ValueError(f"Wrong asset {file.name}. Use the matching distribution and CPython/zlib version.")
        script=work/"Resources"/"BabelBridge"/"pdf_stdio.py"
        if script.read_bytes()!=(src/"bridge"/script.name).read_bytes():
            raise ValueError("PDF filter does not match the source revision")
        out=[(moz,cache/moz.name)]+[(f,root/f.relative_to(work)) for f in (work/"Resources").rglob("*") if f.is_file()]
        for f,dst in out:
            if dst.exists() and (not dst.is_file() or digest(f)!=digest(dst)):
                raise FileExistsError(f"Different local file. Restore into a new directory: {dst.name}")
        for f,dst in out:
            if dst.exists():continue
            dst.parent.mkdir(exist_ok=True,parents=True)
            with f.open("rb") as fp,dst.open("xb") as saved:shutil.copyfileobj(fp,saved)
        print("Verified offline files",len(out)-1,"and the native model archive")
if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("archive",type=Path)
    ap.add_argument("--sha256",help="Defaults to the adjacent .zip.sha256")
    args=ap.parse_args()
    file=args.archive.resolve()
    install(file,args.sha256 or Path(str(file)+".sha256").read_text(encoding="ascii").strip().split()[0])

