"""Archive a clean source tree, optionally test an end-to-end Windows rebuild.

Only maintained source files, licenses, declarations and documentation go in.
Use the matching Windows ZIP to recover the large native and dictionary inputs.
No project caches, benchmark results, application state or credentials.
"""
import argparse
from pathlib import Path
import hashlib
import os
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo
from PublicGuide import guide_files

src=Path(__file__).resolve().parent
repo=src.parent
version="2.0.0-beta5"
top=("LICENSE",".gitattributes",".gitignore","README.md","README.txt","ThirdParty.txt","RELEASE-2.0.0-beta1.md","RELEASE-2.0.0-beta2.md","RELEASE-2.0.0-beta3.md","RELEASE-2.0.0-beta4.md",f"RELEASE-{version}.md")
extensions={".cs",".py",".cmd",".md",".json",".tsv",".txt",".manifest",".js",".xaml",".html",".css"}

def digest(p):
    with p.open("rb") as f: return hashlib.file_digest(f,"sha256").hexdigest()

def comparable_program(image):
    """Compare output of the pinned Framework compiler without editing either file.

    This compiler generates a new COFF timestamp, a single metadata GUID,
    and the same GUID in its static array helper type name on every invocation.
    Inspect those precise metadata fields. All other bytes must match.
    """
    import struct,uuid
    def u32(pos):return struct.unpack_from("<I",image,pos)[0]
    def u16(pos):return struct.unpack_from("<H",image,pos)[0]
    def check(condition):
        if not condition:raise ValueError("Unexpected .NET executable layout")
    pe=u32(60)
    check(image[:2]==b"MZ" and image[pe:pe+4]==b"PE\0\0")
    opt=pe+24
    check(u16(opt) in (0x10b,0x20b))
    directories=opt+(96 if u16(opt)==0x10b else 112)
    check(u32(directories-4)>=15)
    table=opt+u16(pe+20)
    def offset(rva):
        for j in range(u16(pe+6)):
            head=table+40*j
            diff=rva-u32(head+12)
            if 0<=diff<u32(head+16):return u32(head+20)+diff
        raise ValueError("Bad .NET metadata address")
    clr=offset(u32(directories+14*8))
    root=offset(u32(clr+8))
    check(image[root:root+4]==b"BSJB" and root+u32(clr+12)<=len(image))
    cursor=root+16+u32(root+12)
    total=u16(cursor+2)
    cursor+=4
    streams={}
    for i in range(total):
        start=root+u32(cursor)
        size=u32(cursor+4)
        check(start>=root and start+size<=root+u32(clr+12))
        stop=image.index(b"\0",cursor+8,cursor+40)
        label=image[cursor+8:stop]
        check(label not in streams)
        streams[label]=(start,size)
        cursor=(stop+4)&~3
    guid,n=streams[b"#GUID"]
    strings,count=streams[b"#Strings"]
    check(n==16)
    value=uuid.UUID(bytes_le=image[guid:guid+n])
    tag=b"\0<PrivateImplementationDetails>{"
    token=tag+str(value).upper().encode("ascii")+b"}\0"
    check(image.count(token,strings,strings+count)==1)
    location=image.index(token,strings,strings+count)+len(tag)
    buffer=bytearray(image)
    for i,k in [(pe+8,4),(guid,16),(location,36)]:
        buffer[i:i+k]=bytes(k)
    return hashlib.sha256(buffer).hexdigest()

def source_files():
    for name in top: yield repo/name
    yield from guide_files()
    # Retain the original expanded-card capture for the archive only.
    yield repo/"docs"/"images"/"v2"/"expanded.png"
    # Only the final README artwork belongs in the source release.
    for name in ("cover.webp", "download.png", "models.webp", "word.webp"):
        yield repo/"docs"/"images"/"showcase"/name
    yield repo/"docs"/"guide-template.html"
    yield repo/"docs"/"verification.md"
    for folder in [src,src/"bridge",src/"Setup"]:
        for p in folder.glob("*"):
            if p.is_file() and (p.suffix.lower() in extensions or p.name=="LICENSE"): yield p
    # Explicitly include only source code in the upstream public domain decoder.
    for p in (src/"Setup").rglob("*.cs"): yield p

def archive(dest):
    paths=sorted(set(source_files()), key=lambda p:p.relative_to(repo).as_posix())
    if any(p.is_symlink() or not p.is_file() or not p.resolve().is_relative_to(repo) for p in paths):
        raise ValueError("Missing or linked input")
    dest.parent.mkdir(exist_ok=True,parents=True)
    names={p.relative_to(repo).as_posix() for p in paths}
    for branch in [src/"Setup",src/"bridge"]:
        for item in branch.rglob("*"):
            if "__pycache__" not in item.parts and item.is_file() and item.relative_to(repo).as_posix() not in names:
                raise ValueError("Check missing project input: "+str(item))
    with tempfile.TemporaryDirectory(dir=dest.parent,prefix="src-") as tmp:
        out=Path(tmp)/dest.name
        with ZipFile(out,"w") as z:
            for p in paths:
                name=p.relative_to(repo).as_posix()
                info=ZipInfo(name,(2026,1,1,0,0,0))
                info.create_system=0
                z.writestr(info,p.read_bytes(),compress_type=ZIP_DEFLATED,compresslevel=9)
        with ZipFile(out) as z:
            if z.testzip() or len(names)!=len(z.namelist()) or names!=set(z.namelist()):
                raise ValueError("Broken source archive")
            for p in paths:
                if z.read(p.relative_to(repo).as_posix())!=p.read_bytes():
                    raise ValueError("Changed source file: "+str(p))
        if dest.exists():
            if digest(dest)!=digest(out):raise FileExistsError("Use a separate destination for a different build.")
        else:
            out.rename(dest)
    Path(str(dest)+".sha256").write_text(digest(dest)+"  "+dest.name+"\n",encoding="ascii")
    print(dest.name,len(paths),"files",dest.stat().st_size,"bytes",digest(dest),flush=True)

def rebuild(bundle,archive_file):
    # Use only files in the supplied source and Windows archives. NuGet
    # assemblies are restored by the hash-pinned project restore program.
    scratch=src/"lib"/"140"/"q"
    scratch.mkdir(exist_ok=True,parents=True)
    with tempfile.TemporaryDirectory(dir=scratch,prefix="复建 ") as tmp:
        folder=Path(tmp)/"src"
        folder.mkdir()
        with ZipFile(bundle) as z: z.extractall(folder)
        def run(*command):
            subprocess.run(command, cwd=folder, stdin=subprocess.DEVNULL, check=True,
                           creationflags=subprocess.CREATE_NO_WINDOW, timeout=900,
                           env=dict(os.environ,TEMP=tmp,TMP=tmp,PYTHONUTF8="1"))
        run(sys.executable,"source/RestoreOffline.py",str(archive_file))
        run(str(folder/"source"/"Build.cmd"))
        run(sys.executable,"source/Package.py","--preview",str(Path(tmp)/"build"))
        rebuilt=Path(tmp)/"build"/archive_file.name
        with ZipFile(archive_file) as old, ZipFile(rebuilt) as new:
            if set(old.namelist())!=set(new.namelist()):raise ValueError("Package file list differs")
            for name in old.namelist():
                a,b=old.read(name),new.read(name)
                if name=="QuickGloss.exe":
                    a,b=comparable_program(a),comparable_program(b)
                    if a!=b:raise ValueError("Recompiled program differs outside the compiler identity fields")
                    print("PASS normalized executable SHA-256",a,flush=True)
                elif a!=b:raise ValueError("Unexpected resource difference: "+name)
            print("PASS clean build, ZIP payloads and both offline directions",len(new.namelist()),"files",flush=True)

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--output",type=Path,default=repo.parent)
    ap.add_argument("--verify",type=Path,metavar="WINDOWS_ZIP")
    args=ap.parse_args()
    dest=args.output.resolve()/f"QuickGloss-{version}-Source.zip"
    archive(dest)
    if args.verify: rebuild(dest,args.verify.resolve())
