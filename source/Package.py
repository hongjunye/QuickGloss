"""Prepare both the complete portable bundle and independent updater assets. No publishing."""
import argparse
from OcrAssets import ocr_files
import BridgeAssets
import PublicAssets
import base64
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from zipfile import ZipFile, ZIP_STORED, ZIP_DEFLATED

src = Path(__file__).resolve().parent
repo = src.parent
version = '2.0.0-beta4'
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--revision', type=int, default=1, help='Separate local test bundle number')
parser.add_argument('--preview', type=Path, help='Use a separate output directory for private package checks')
args = parser.parse_args()
revision = args.revision
base = args.preview.resolve() if args.preview else repo.parent
if revision < 1:
    parser.error('revision must be positive')
target = base / (f'QuickGloss-{version}-Windows' + (f'-r{revision}' if revision > 1 else ''))
if (target / 'QuickGloss.exe').exists() and (target / 'QuickGloss.exe').read_bytes() != (repo / 'QuickGloss.exe').read_bytes():
    parser.error('Version already exists. Choose a new local --revision number to keep the existing build intact.')
release = base / 'packages' / ('v'+version.replace('.',''))
release.mkdir(exist_ok=True, parents=True)
BridgeAssets.package(release)
packs = repo / 'Resources' / 'Packs'
cache = src / 'lib' / '130'
files = [repo / f for f in ('QuickGloss.exe','LICENSE','README.txt','ThirdParty.txt','RELEASE-2.0.0-beta4.md')]
notices = repo / 'Resources' / 'Notices'
notices.mkdir(exist_ok=True,parents=True)
BridgeAssets.install_readme(notices)
for manifest in ('Catalog.json','Babel.lock.json','Babel.notices.md','Wikidata.snapshot.json','FDAproducts.json','PharmaSources.json'):
    shutil.copyfile(src/manifest, notices/manifest)
    files.append(notices/manifest)
files.extend(notices / f for f in ('README.md','sources.json','ecdict.license','opencc.txt','mpl.txt'))

def checksum(path):
    with path.open('rb') as fp:
        return hashlib.file_digest(fp,'sha256').hexdigest()

def sidecar(path):
    Path(str(path)+'.sha256').write_text(checksum(path)+'  '+path.name+'\n',encoding='ascii')
    print(path.name, path.stat().st_size, checksum(path))

for item in json.loads((src/'BaseAssets.json').read_text(encoding='utf-8')):
    name = item['Url'].split('/')[-1]
    native = item['Id']=='mozilla'
    part = (cache if native else packs) / name
    assert part.stat().st_size == item['Bytes'] and checksum(part) == item['Hash']
    if native:
        with ZipFile(part) as package:
            for entry in package.namelist():
                assert entry==Path(entry).name
                local = repo / 'Resources' / 'Mozilla' / entry
                assert hashlib.sha256(package.read(entry)).hexdigest() == checksum(local)
                files.append(local)
    else:
        files.append(part)
    recovery = PublicAssets.package(part, item)
    if any(item.get(k) != v for k, v in PublicAssets.describe(recovery).items()):
        raise ValueError("Run PublicAssets.py and rebuild QuickGloss before packaging")
    (release/name).write_bytes(recovery)
    del recovery

files.extend(ocr_files(repo))
# Keep a verified adapter archive available for offline repair.
recovery = repo / "Resources" / "Recovery" / "QuickGloss-bridge.zip"
recovery.parent.mkdir(parents=True, exist_ok=True)
shutil.copyfile(release / recovery.name, recovery)
files.append(recovery)
bridge=repo/"Resources"/"BabelBridge"
bridge.mkdir(parents=True,exist_ok=True)
for name in ("pdf_stdio.py","LICENSE","README.md"):
    shutil.copyfile(src/"bridge"/name,bridge/name)
    files.append(bridge/name)

def bundle(dest, contents):
    temp=Path(str(dest)+'.tmp')
    with ZipFile(temp,'w') as z:
        for f in contents:
            z.write(f,f.relative_to(repo).as_posix(),ZIP_STORED if f.suffix=='.zip' else ZIP_DEFLATED,compresslevel=7)
    with ZipFile(temp) as z:
        assert z.testzip() is None
        assert len(z.namelist())==len(contents)
    temp.replace(dest)
    sidecar(dest)

legacy=release/'QuickGloss-Windows.zip'
bundle(legacy,files[:1])
assert legacy.stat().st_size<64*2**20 and files[0].stat().st_size<96*2**20
full=Path(str(target)+'.zip')
bundle(full,files)
assert full.stat().st_size<=150000000
print('Extracted',sum(f.stat().st_size for f in files),'bytes')
with tempfile.TemporaryDirectory(prefix='中英 互译 ',dir=release) as directory:
    with ZipFile(full) as z:
        z.extractall(directory)
    for direction,text in (('en-zh','The meeting starts tomorrow.'),('zh-en','会议将在明天开始。')):
        proc=subprocess.run([str(Path(directory)/'QuickGloss.exe'),'--cpu-worker',direction],
            input=base64.b64encode(text.encode())+b'\n',capture_output=True,
            creationflags=subprocess.CREATE_NO_WINDOW,timeout=30)
        assert proc.returncode==0,(direction,proc.returncode,proc.stderr[:160])
        ans=base64.b64decode(proc.stdout).decode()
        assert ans and ans!=text and any(('一'<=c<='鿿' if direction=='en-zh' else c.isascii() and c.isalpha()) for c in ans),ans
        print(direction,ans)
    for f in files:
        new=target / f.relative_to(repo)
        new.parent.mkdir(exist_ok=True,parents=True)
        if not new.exists() or checksum(new)!=checksum(f):
            shutil.copy2(Path(directory)/f.relative_to(repo),new)
offline=release/'QuickGloss-Offline-Windows.zip'
shutil.copyfile(full,offline)
sidecar(offline)
print(target)
