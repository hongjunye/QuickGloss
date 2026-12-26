"""Build the x64 Windows offline resource directory with Python 3.10+."""
import BridgeAssets
import PublicAssets
import csv, gzip, hashlib, json, os, pathlib, re, shutil, sqlite3, sys, urllib.request, zipfile

src = pathlib.Path(__file__).resolve().parent
cache = src / "lib" / "130"
cache.mkdir(parents=True, exist_ok=True)
sys.path.insert(0, str(cache / "py"))
from opencc import OpenCC

root = pathlib.Path(os.environ.get("QG_OFFLINE_DEST",str(src.parent / "Resources"))).resolve()
engine = root / "Mozilla"
engine.mkdir(parents=True, exist_ok=True)
licenses = root / "Notices"
licenses.mkdir(exist_ok=True)
pinned = json.loads((src / "Offline.lock.json").read_bytes())

def acquire(name, record):
    path = cache / name
    if not path.exists():
        # PowerShell uses the Windows trust store, including NAER's intermediate CA.
        if name in ("cross.csv", "life.csv", "pharma.csv", "medicine.csv") and os.name == "nt":
            import subprocess
            subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                            "$ProgressPreference='SilentlyContinue'; Invoke-WebRequest -UseBasicParsing "
                            "-Uri $env:QG_URL -OutFile $env:QG_DST"],
                           check=True, env=dict(os.environ, QG_URL=record["url"], QG_DST=str(path)))
        else:
            req = urllib.request.Request(record["url"],headers={"User-Agent":"QuickGloss/2.0.0-beta3 (https://github.com/hongjunye/QuickGloss)"})
            with urllib.request.urlopen(req, timeout=120) as stream:
                path.write_bytes(stream.read())
    if hashlib.sha256(path.read_bytes()).hexdigest() != record["sha256"]:
        raise ValueError("Resource changed; review the upstream revision before refreshing the lock: " + name)
    return path

for name, record in pinned.items():
    if name=="wikidata.json": continue  # Original seed provenance retained. Builds use the pinned TSV.
    f = acquire(name, record)
    if name.endswith(".gz"):
        suffix = ".bin" if f.stem.endswith("-model") else ".spm" if f.stem.lower().endswith("vocab") else ""
        with gzip.open(f) as data, (engine / (f.stem + suffix)).open("wb") as out:
            shutil.copyfileobj(data, out)
    if name in ("ecdict.license", "mpl.txt", "opencc.txt"):
        shutil.copyfile(f, licenses / name)

with zipfile.ZipFile(cache / "native.zip") as z:
    (engine / "bergamot.dll").write_bytes(z.read("runtimes/win-x64/native/bergamot.dll"))
for pair in ("en-zh", "zh-en"):
    vocab = ["en-zh-srcVocab.spm", "en-zh-trgVocab.spm"] if pair=="en-zh" else ["zh-en-vocab.spm"]*2
    (engine / (pair+".yml")).write_text(f"""relative-paths: true
models:
- {pair}-model.bin
vocabs:
- {vocab[0]}
- {vocab[1]}
shortlist:
- {pair}-lexicalShortlist
- false
beam-size: 1
normalize: 1.0
word-penalty: 0
max-length-break: 128
mini-batch-words: 1024
workspace: 96
max-length-factor: 2.0
skip-cost: true
cpu-threads: 0
quiet: true
quiet-translation: true
gemm-precision: int8shiftAlphaAll
""",encoding="ascii")

converter = OpenCC('tw2sp')
def rows(name):
    with (cache / (name+".csv")).open(encoding="utf-8-sig",newline="") as fh:
        yield from csv.DictReader(fh)

def normalized(value):
    return " ".join(value.strip().split()).replace('‐','-').replace('‑','-').replace('–','-')

def entries():
    for r in rows('ecdict'):
        word = normalized(r['word'])
        if not word: continue
        text = (r['translation'] or r['definition'] or "").replace('\\n','\n').strip()
        if not text: continue
        lemma = re.search(r'(?:^|/)0:([^/]+)',r['exchange'] or '')
        yield word, 'base', text, r['phonetic'] or '', lemma.group(1) if lemma else '', ''
    for name in ['cross','medicine','life','pharma']:
        for r in rows(name):
            word=normalized(r['英文名稱'] or '')
            original=(r['中文名稱'] or '').strip()
            cn=(r.get('中國大陸譯名') or '').strip()
            if not word or not (cn or original): continue
            text=converter.convert(cn or original)
            for k,v in {'胺基酸':'氨基酸','粒线体':'线粒体','核醣核酸':'核糖核酸','抗体亲和性':'抗体亲和力','醣蛋白':'糖蛋白'}.items():
                text=text.replace(k,v)
            yield word,name,text,'','',original if text!=original else ''
    manifest=json.loads((src/'Wikidata.snapshot.json').read_bytes())
    snapshot=(src/'Wikidata.tsv').read_bytes().replace(b'\r\n',b'\n')
    if hashlib.sha256(snapshot).hexdigest()!=manifest['sha256']: raise ValueError("Wikidata snapshot mismatch")
    grouped={}
    for line in snapshot.decode().splitlines():
        qid,en,zh,props=line.split('\t')
        text=converter.convert(zh)
        for k,v in {'胺基酸':'氨基酸','粒线体':'线粒体','核醣核酸':'核糖核酸','醣蛋白':'糖蛋白','荷尔蒙':'激素'}.items():
            text=text.replace(k,v)
        en=normalized(en)
        entry=grouped.setdefault((en.lower(),text),(en,[]))
        entry[1].append(qid+(' · '+zh if zh!=text else ''))
    for (_,text),(en,origins) in grouped.items():
        yield en,'wiki',text,'','',' / '.join(origins)
    for line in (src/'Glossary.tsv').read_text(encoding='utf8').splitlines():
        if not line or line.startswith('#'): continue
        word,text=line.split('\t')
        yield word,'quick',text,'','',''
    from Medicines import entries as medicines
    yield from medicines(converter)

tmp = root / "Lexicon.build"
if tmp.exists(): tmp.unlink()
db=sqlite3.connect(tmp)
db.executescript("""PRAGMA journal_mode=off; PRAGMA synchronous=off; PRAGMA cache_size=-96000;
CREATE TABLE dict(word TEXT COLLATE NOCASE, src TEXT, gloss TEXT, phone TEXT, lemma TEXT, original TEXT,
PRIMARY KEY(word,src,gloss)) WITHOUT ROWID;""")
db.executemany("INSERT OR IGNORE INTO dict VALUES(?,?,?,?,?,?)",entries())
db.execute("CREATE INDEX reverse_terms ON dict(gloss) WHERE src<>'base'")
db.commit()
db.execute("VACUUM")
print(db.execute("SELECT src,count(*) FROM dict GROUP BY src").fetchall())
assert db.execute("SELECT count(*) FROM dict WHERE src='base'").fetchone()[0] > 750000
db.close()
def packs():
    # Source packs use the same indexed schema. Each pack is independently replaceable.
    destination=root/"Packs"
    destination.mkdir(exist_ok=True)
    headers=[]
    def record(filename,name,count,files):
        with zipfile.ZipFile(filename,'w',zipfile.ZIP_DEFLATED,compresslevel=7) as bundle:
            for entry in files:
                info=zipfile.ZipInfo(entry.name,(2026,1,1,0,0,0))
                bundle.writestr(info,entry.read_bytes(),compress_type=zipfile.ZIP_DEFLATED,compresslevel=7)
        headers.append(dict(Id=name,Name=name,Bytes=filename.stat().st_size,Hash=hashlib.sha256(filename.read_bytes()).hexdigest(),
                          Count=count,Url='https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta3/'+filename.name))
        if count:
            headers[-1].update(DatabaseHash=hashlib.sha256(files[0].read_bytes()).hexdigest(),DatabaseBytes=files[0].stat().st_size)
        headers[-1].update(PublicAssets.describe(PublicAssets.package(filename, headers[-1], licenses)))
    record(cache/'QuickGloss-mozilla.zip','mozilla',0,sorted(f for f in engine.iterdir() if f.is_file()))
    with sqlite3.connect(tmp) as source:
        for key,count in source.execute('SELECT src,count(*) FROM dict GROUP BY src ORDER BY src').fetchall():
            filename=cache/(key+'.db')
            if filename.exists(): filename.unlink()
            part=sqlite3.connect(filename)
            part.execute(source.execute("SELECT sql FROM sqlite_master WHERE name='dict'").fetchone()[0])
            part.executemany("INSERT INTO dict VALUES(?,?,?,?,?,?)",source.execute("SELECT * FROM dict WHERE src=? ORDER BY word,src,gloss",(key,)))
            if key!='base': part.execute("CREATE INDEX reverse_terms ON dict(gloss)")
            part.commit()
            part.execute("VACUUM")
            part.close()
            record(destination/('QuickGloss-'+key+'.zip'),key,count,[filename])
    source.close()
    (src/'BaseAssets.json').write_text(json.dumps(headers,indent=2)+'\n', encoding='utf-8', newline='\n')
packs()
os.replace(tmp,cache/'Lexicon.db')
shutil.copyfile(src/'Offline.lock.json',licenses/'sources.json')
BridgeAssets.install_readme(licenses)
for manifest in ("Catalog.json","Babel.lock.json","Babel.notices.md","Wikidata.snapshot.json","FDAproducts.json"):
    shutil.copyfile(src/manifest,licenses/manifest)
print("Built",root)
