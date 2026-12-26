"""Maintainer tool: freeze the external Windows wheel set and bilingual assets.

Run only on dependency refresh after reviewing upstream notices. The application
downloads the listed unmodified files directly and verifies their SHA-256.
"""
import concurrent.futures
import hashlib
import json
from pathlib import Path
import runpy
import urllib.request
import zipfile
import email.parser
import time

src = Path(__file__).resolve().parent
cache = src / "lib/140"
root = cache / "test-babel"
assets = root / ".cache/babeldoc"
meta = runpy.run_path(str(root / "babeldoc/assets/embedding_assets_metadata.py"))
files = []

def fetch(url):
    with urllib.request.urlopen(urllib.request.Request(url,headers={"User-Agent":"QuickGloss/2.0.0-beta2"}),timeout=90) as r:
        return r.read()

def add(name,path,url,sha,kind,license):
    assert hashlib.file_digest(path.open("rb"),"sha256").hexdigest()==sha.lower(),name
    dest = path.relative_to(assets).as_posix() if kind=="asset" else path.name
    return dict(Name=name, Path=dest, Url=url, Hash=sha.lower(), Kind=kind, Bytes=path.stat().st_size, License=license)

def wheel(path):
    with zipfile.ZipFile(path) as z:
        assert not [s for s in z.namelist() if ".data/" in s]
        m=email.parser.BytesParser().parsebytes(z.read(next(s for s in z.namelist() if s.endswith(".dist-info/METADATA"))))
    name,version=m["Name"],m["Version"]
    p=cache/"metadata"/(path.name+".json")
    p.parent.mkdir(exist_ok=True)
    if not p.exists():
        for i in range(4):
            try:
                p.write_bytes(fetch(f"https://pypi.org/pypi/{name}/{version}/json"))
                break
            except Exception:
                if i==3: raise
                time.sleep(i+1)
    data=json.loads(p.read_bytes())
    f=next(f for f in data["urls"] if f["filename"]==path.name)
    overrides={
        "colorama":"BSD-3-Clause", "freetype-py":"BSD-3-Clause + FreeType notice",
        "markdown-it-py":"MIT", "mdurl":"MIT", "peewee":"MIT", "socksio":"MIT",
        "pymupdf":"AGPL-3.0 or Artifex commercial", "scikit-image":"BSD-3-Clause + file notices",
        "scipy":"BSD-3-Clause + bundled libraries", "numpy":"BSD-3-Clause + bundled libraries",
        "opencv-python-headless":"Apache-2.0 + third-party notices", "onnxruntime":"MIT + third-party notices",
        "babeldoc":"AGPL-3.0", "tiktoken":"MIT"
    }
    license=overrides.get(name.lower()) or m.get("License-Expression") or (m.get("License") or "").strip().split("\n")[0].strip()
    if not license or license=="UNKNOWN": raise ValueError("Review wheel license: "+name)
    return add(name+" "+version,path,f["url"],f["digests"]["sha256"],"wheel",license)

def asset(spec):
    folder,file,sha,urls=spec
    path=assets / folder / file
    path.parent.mkdir(exist_ok=True,parents=True)
    for i,url in enumerate(urls*2):
        try:
            raw=path.read_bytes() if path.is_file() and i==0 else fetch(url)
            if hashlib.sha3_256(raw).hexdigest()!=sha: raise ValueError("digest mismatch")
            path.write_bytes(raw)
            result=add(file,path,url,hashlib.sha256(raw).hexdigest(),"asset",{"cmap":"Adobe CMap","fonts":"OFL-1.1","models":"Apache-2.0 (model card)","tiktoken":"OpenAI encoding, separate data terms to confirm"}[folder])
            result["Mirrors"]=[u for u in urls if u!=url]
            return result
        except Exception as ex:
            print(file,str(ex)[:80],flush=True)
            time.sleep(1)
    raise RuntimeError(file)

def jobs():
    yield ("models","doclayout_yolo_docstructbench_imgsz1024.onnx",meta["DOCLAYOUT_YOLO_DOCSTRUCTBENCH_IMGSZ1024ONNX_SHA3_256"],[meta["DOC_LAYOUT_ONNX_MODEL_URL"][k] for k in ("modelscope","huggingface")])
    for f,h in meta["TIKTOKEN_CACHES"].items():
        yield ("tiktoken",f,h,["https://openaipublic.blob.core.windows.net/encodings/o200k_base.tiktoken"])
    for group,prefix in [("fonts","FONT"),("cmap","CMAP")]:
        for f,d in meta[("EMBEDDING_" if group=="fonts" else "")+prefix+"_METADATA"].items():
            if group=="fonts" and not (f.startswith(("Noto","GoNoto","SourceHanSansCN","SourceHanSerifCN","LXGWWenKaiGB"))): continue
            urls=[meta[prefix+"_URL_BY_UPSTREAM"][k](f) for k in ("github","huggingface","modelscope")]
            yield (group,f,d["sha3_256"],urls)

if __name__=="__main__":
    files.append(add("CPython 3.12.10",cache/"py.zip","https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip","4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3","python","PSF"))
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        tasks=[pool.submit(asset,j) for j in jobs()]+[pool.submit(wheel,f) for f in sorted((cache/"wheels").glob("*.whl"))]
        for task in tasks: files.append(task.result())
    (src/"Babel.lock.json").write_text(json.dumps(files,indent=2,ensure_ascii=False)+"\n",encoding="utf-8",newline="\n")
    key=hashlib.sha256("\n".join(f["Kind"]+"|"+f["Path"]+"|"+f["Hash"] for f in files).encode()).hexdigest()
    catalog=[item for item in json.loads((src/"Catalog.json").read_text(encoding="utf-8")) if item["Id"]!="babel"]
    catalog.append(dict(Id="babel",Name="BabelDOC 0.8.2",License="AGPL-3.0 等",Hash=key,
        Bytes=sum(f["Bytes"] for f in files),Url="https://github.com/funstory-ai/BabelDOC"))
    (src/"Catalog.json").write_text(json.dumps(catalog,indent=2,ensure_ascii=False)+"\n",encoding="utf-8",newline="\n")
    print("BabelDOC",len(files),"files",sum(f["Bytes"] for f in files),"bytes")
