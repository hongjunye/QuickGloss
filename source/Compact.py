"""Build the optional compact, non-admin Windows self-extractor. No network."""
import hashlib
from PackFilters import branches,columns,index_delta,vocabulary,word_graph
import lzma
import os
from pathlib import Path
import subprocess
import struct
import sys
import tempfile
import time
from zipfile import ZipFile

src=Path(__file__).resolve().parent
repo=src.parent
cache=src/"lib"/"140"/"compressed"
cache.mkdir(parents=True,exist_ok=True)
setup=src/"Setup"

def sha(b):
    return hashlib.sha256(b).hexdigest()

def cache_replace(staging,entry):
    # A newly closed file can be briefly locked by Windows indexing or
    # scanning. Keep concurrent builds on their own staging paths.
    for attempt in range(7):
        try:
            staging.replace(entry)
            return
        except PermissionError as exc:
            if getattr(exc,"winerror",0) not in (5,32) or attempt==6:raise
            time.sleep(0.04*(2**attempt))

def compressed(data,*,columnar=False):
    # Store independent streams. Decoder memory is bounded, unchanged files
    # can reuse an earlier local build, and each decoded file has a digest.
    entry=cache/(sha(data)+("-3-0" if columnar else "")+".lzma")
    if not entry.exists():
        filters=[dict(id=lzma.FILTER_LZMA1,preset=7|lzma.PRESET_EXTREME,lc=3,pb=0 if columnar else 2)]
        packed=lzma.compress(data,format=lzma.FORMAT_ALONE,filters=filters)
        assert lzma.decompress(packed,format=lzma.FORMAT_ALONE)==data
        with tempfile.TemporaryDirectory(dir=cache,prefix="qg-stream-") as folder:
            tmp=Path(folder)/"stream"
            tmp.write_bytes(packed)
            cache_replace(tmp,entry)
    return entry.read_bytes()

def unpack_source(archive):
    with ZipFile(archive) as z:
        for name in z.namelist():
            if name.startswith("Resources/Packs/") and name.endswith(".zip"):
                import io
                with ZipFile(io.BytesIO(z.read(name))) as db:
                    entry,=db.namelist()
                    assert Path(entry).name==entry and entry.endswith(".db")
                    yield name[:-4]+".db",db.read(entry)
            else:
                yield name,z.read(name)

def matrices(data):
    # Marian binary model containers have a 16-byte header, file descriptors,
    # NUL-terminated labels, integer dimensions, padding and dense payloads.
    if len(data)<32 or len(data)>100000000:return
    version,count=struct.unpack_from("<QQ",data)
    if version!=1 or not 1<=count<=2000 or len(data)<16+32*count:return
    fields=list(struct.iter_unpack("<4Q",data[16:16+32*count]))
    at=16+32*count+sum(r[0] for r in fields)
    first=offset=len(data)-sum(r[3] for r in fields)
    if not 0<at<first:return
    groups=[]
    for size,kind,rank,num in fields:
        if at+4*rank>first:return
        if kind==16641 and rank==2 and num>32000:
            height,width=struct.unpack_from("<II",data,at)
            if not 0<height<=100000 or not 0<width<=65536 or not 0<=num-height*width<=1024:return
            groups.append((offset,height,width))
        at+=4*rank
        offset+=num
    if at+8>first or at+8+struct.unpack_from("<Q",data,at)[0]!=first:return
    if sum(h*w for o,h,w in groups)<len(data)*0.8:return
    return groups

def weights(data,grouped=None):
    ranges=matrices(data)
    if not ranges:return
    code=setup/"Weights.cs"
    import WeightGroups
    if grouped is None:grouped=WeightGroups.available()
    key=sha(code.read_bytes()+(src/"WeightGroups.py").read_bytes()+bytes([grouped])+bytes.fromhex(sha(data)))
    item=cache/(key+".weights")
    if not item.exists():
        compiler=Path(os.environ["WINDIR"])/"Microsoft.NET"/"Framework64"/"v4.0.30319"/"csc.exe"
        with tempfile.TemporaryDirectory(dir=cache,prefix="qg-") as tmp:
            folder=Path(tmp)
            def run(*cmd):
                subprocess.run(cmd,cwd=folder,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
            run(compiler,"/nologo","/optimize+","/platform:x64","/define:QG_ENCODER","/out:Encode.exe",code)
            with (folder/"input").open("wb") as f:
                f.write(struct.pack("<I",len(ranges)))
                for r in ranges:f.write(struct.pack("<III",*r))
                f.write(data)
            WeightGroups.make(data,ranges,folder/"groups",grouped)
            run(folder/"Encode.exe","input","meta","stream","groups")
            meta=(folder/"meta").read_bytes()
            pre=compressed(meta)
            dest=folder/"built"
            with dest.open("wb") as f:
                f.write(struct.pack("<I",len(meta)))
                f.write(pre)
                f.write((folder/"stream").read_bytes())
                f.write(struct.pack("<I",len(pre)))
            cache_replace(dest,item)
    entry=item.read_bytes()
    return struct.unpack_from("<I",entry)[0],entry[4:]

def pack(name,data,previous=b""):
    if name.endswith("-model.bin"):
        encoded=weights(data)
        if encoded and len(encoded[1])<len(compressed(data)):
            print("Byte-exact weights",name,len(data),len(encoded[1]),flush=True)
            return "weights",*encoded
    transform=(index_delta if name.endswith("-lexicalShortlist") else
               branches if name.endswith(".dll") else
               word_graph if name.endswith(".traineddata") else
               columns if name.endswith(".db") and len(data)>=65536 else None)
    plain=compressed(data)
    if name.endswith(".spm"):
        reduced=vocabulary(data,previous)
        if reduced:
            filtered=compressed(reduced)
            if len(filtered)<len(plain):return "vocabulary",len(reduced),filtered
    if transform:
        reduced=transform(data)
        if reduced and len(reduced)<=100000000:
            filtered=compressed(reduced,columnar=transform in (columns,index_delta,word_graph))
            if len(filtered)<len(plain):
                print("Lossless prefilter",name,len(plain),len(filtered),flush=True)
                return transform.__name__,len(reduced),filtered
    return "none",len(data),plain

def warm():
    for path in [*(repo/"Resources"/"Mozilla").glob("*"),*(repo/"Resources"/"Packs").glob("*.zip"),
                 *(repo/"Resources"/"Ocr").glob("*")]:
        if path.suffix==".zip":
            with ZipFile(path) as z:
                data=z.read(z.namelist()[0])
        else:
            data=path.read_bytes()
        _,_,buf=pack(path.name if path.suffix!=".zip" else path.stem+".db",data)
        print(path.name,len(data),len(buf),flush=True)

r15_sha="0922eb56ca8d267191136041d3b1d1f9c39f81c7dc00a453a627f972825fec7e"
def patch_bytes(old,new):
    # Build-time alignment only. The installer never calls a patch tool.
    # Convert the three streams to a bounded local representation, then
    # compress the control words, byte differences and literals together.
    from importlib.metadata import version
    try:
        from bsdiff4 import core
    except ImportError as e:
        raise RuntimeError("Only upgrade builds require bsdiff4==1.4.4") from e
    if version("bsdiff4")!="1.4.4":raise ValueError("Use bsdiff4==1.4.4 for the upgrade packer")
    controls,delta,literals=core.diff(old,new)
    if len(controls)%24 or len(delta)+len(literals)!=len(new):raise ValueError("Unexpected delta lengths")
    records=bytearray()
    position=write=extra=0
    for size,add,move in struct.iter_unpack("<QQQ",controls):
        if move>=(1<<63):move=-(move-(1<<63))
        if not 0<=position<=len(old)-size or size+add==0:raise ValueError("Unsupported alignment")
        records+=struct.pack("<IIi",size,add,move)
        position+=size+move
        write+=size
        extra+=add
    if write!=len(delta) or extra!=len(literals):raise ValueError("Mismatched delta streams")
    return (describe(old)+struct.pack("<II",len(records)//12,len(delta))+records+delta+literals,
            delta.count(0))

def describe(data):
    return struct.pack("<I",len(data))+hashlib.sha256(data).digest()

# The updater restores these notices with the attributes and payloads
# they describe. The application license itself stays in both packages.
reuse_notices=tuple("Resources/Notices/"+name for name in (
    "Wikidata.snapshot.json","FDAproducts.json","PharmaSources.json","sources.json",
    "ecdict.license","opencc.txt","mpl.txt"))
prior_plain=("QuickGloss.exe","README.txt","Resources/Notices/README.md")
def source_parts(baseline):
    from io import BytesIO
    files={}
    with ZipFile(baseline) as old:
        for name in old.namelist():
            if name.startswith(("Resources/Mozilla/","Resources/Ocr/")) or name in reuse_notices:
                files[name]=sha(old.read(name))
            elif name.startswith("Resources/Packs/") and name.endswith(".zip"):
                original=old.read(name)
                with ZipFile(BytesIO(original)) as db:
                    entry,=db.namelist()
                    assert entry==Path(name).stem.replace("QuickGloss-","")+".db"
                    files[name[:-4]+".db"]=(describe(original),db.read(entry))
            elif name in prior_plain:
                files[name]=(b"",old.read(name))
    return files

def build(archive,dest,baseline=None):
    reused={}
    read_files=unpack_source
    if baseline is not None:
        if not baseline.exists() or baseline.stat().st_size!=125990662 or sha(baseline.read_bytes())!=r15_sha:
            raise ValueError("Provide the original QuickGloss 1.30.1 r15 Windows ZIP")
        reused=source_parts(baseline)
    framework=Path(os.environ["WINDIR"])/"Microsoft.NET"/"Framework64"/"v4.0.30319"
    compiler=str(framework/"csc.exe")
    with tempfile.TemporaryDirectory(prefix="QG-Setup-") as directory:
        folder=Path(directory)
        resources=folder/"resources.bin"
        listing=[]
        previous=b""
        extras=[]
        savings=0
        main=b""
        count=0
        patches=0
        if baseline is not None:
            (folder/"baseline.tsv").write_text(str(baseline.stat().st_size)+"\t"+r15_sha+"\n",encoding="ascii")
            extras.extend(("/res:baseline.tsv,baseline","/define:QG_UPGRADE"))
        with resources.open('wb') as fp:
            for name,data in read_files(archive):
                assert "\t" not in name and "\\" not in name and not name.startswith("/") and ".." not in name.split("/")
                embedded=main.find(data) if name in ("ThirdParty.txt","Resources/Notices/Catalog.json","Resources/Notices/Babel.lock.json") else -1
                if embedded>=0:
                    method,intermediate,buf="embedded",embedded,b""
                    print("Reused embedded bytes",name,len(data),flush=True)
                elif name in reused and sha(data)==reused[name]:
                    method,intermediate,buf="reuse",0,b""
                    savings+=len(data)
                    count+=1
                elif isinstance(reused.get(name),tuple):
                    header,old=reused[name]
                    if data==old and header:
                        encoded=header
                        savings+=len(data)
                        count+=1
                    elif name in prior_plain or name=="Resources/Packs/QuickGloss-quick.db":
                        diff,copied=patch_bytes(old,data)
                        encoded=header+diff
                        patches+=1
                        print("Reconstructed from r15 bytes",name,copied,"of",len(data),flush=True)
                    else:
                        raise ValueError("Unexpected change to the pinned r15 inputs: "+name)
                    method,intermediate,buf="baseline",len(encoded),compressed(encoded)
                else:
                    method,intermediate,buf=pack(name,data,previous)
                if name=="QuickGloss.exe":main=data
                if name.endswith(".spm"):previous=data
                fp.write(buf)
                listing.append("\t".join([name,str(len(data)),str(len(buf)),sha(data),sha(buf),method,str(intermediate)]))
        if baseline is not None:
            if count!=29 or patches!=4:raise ValueError("Not enough shared assets for a differential package.")
            print("Reusing",count,"verified assets",savings,"restored bytes and",patches,"deltas",flush=True)
        (folder/"manifest.tsv").write_text("\n".join(listing)+"\n",encoding="utf-8")
        flags=subprocess.CREATE_NO_WINDOW
        def run(*cmd):
            subprocess.run(cmd,check=True,creationflags=flags,cwd=folder)
        run(compiler,"/nologo","/r:System.Drawing.dll","/out:Mark.exe",src/"Mark.cs")
        run(folder/"Mark.exe","QuickGloss.ico","QuickGloss.png")
        run(compiler,"/nologo","/optimize+","/codepage:65001","/platform:x64","/target:winexe","/win32icon:QuickGloss.ico",
            "/win32manifest:"+str(src/"app.manifest"),"/r:System.Windows.Forms.dll","/r:System.Drawing.dll",
            "/res:resources.bin,content","/res:manifest.tsv,index","/res:QuickGloss.png,mark","/out:Setup.exe",setup/"Setup.cs",
            *([] if baseline is not None else [setup/"RestoreData.cs",setup/"Weights.cs"]),
            "/r:System.IO.Compression.dll",setup/"SourceAssets.cs",*extras,*sorted((setup/"LZMA").glob("*.cs")))
        test=folder/"离线验证 QuickGloss"
        arg=("--from",baseline) if baseline is not None else ()
        run(folder/"Setup.exe","--extract",test,*arg)
        for name,data in read_files(archive):
            assert (test/name).read_bytes()==data,name
        assert len([x for x in test.rglob("*") if x.is_file()])==len(listing)
        print("Verified", "upgrade" if baseline else "compact","extraction",len(listing),"files")
        for lang,text in (("en-zh","This meeting will begin tomorrow."),("zh-en","会议将于明天开始。")):
            import base64
            result=subprocess.run([test/"QuickGloss.exe","--cpu-worker",lang],input=base64.b64encode(text.encode())+b"\n",
                                  check=True,capture_output=True,timeout=50,creationflags=flags)
            translated=base64.b64decode(result.stdout).decode()
            assert translated and translated!=text
            print("Upgrade" if baseline else "Compact",lang,translated)
        if dest.exists():raise FileExistsError(dest)
        import shutil
        shutil.copy2(folder/"Setup.exe",dest)
    Path(str(dest)+".sha256").write_text(sha(dest.read_bytes())+"  "+dest.name+"\n",encoding="ascii")
    print(dest.name,dest.stat().st_size,sha(dest.read_bytes()))

if __name__=="__main__":
    if sys.argv[1:]==["--warm"]:warm()
    else:
        import argparse
        parser=argparse.ArgumentParser(description=__doc__)
        parser.add_argument("archive",type=Path)
        parser.add_argument("--upgrade-from",type=Path,help="Only build the small upgrade package against a pinned 1.30.1 r15 ZIP")
        args=parser.parse_args()
        archive=args.archive.resolve()
        source=args.upgrade_from.resolve() if args.upgrade_from else None
        if Path(str(archive)+".sha256").read_text(encoding="ascii").split()[0]!=sha(archive.read_bytes()):
            raise ValueError("Input ZIP SHA-256 mismatch")
        label="Upgrade" if source is not None else "Compact"
        build(archive,archive.with_name(archive.stem+"-"+label+".exe"),source)
