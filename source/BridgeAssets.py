"""Build an optional source-only archive for earlier, executable-only updaters.

Full ZIP and compact builds already carry these files. The online installer only
needs this archive when the matching source folder is missing.
"""
from pathlib import Path
from zipfile import ZipFile, ZipInfo
import hashlib
import io
import json

src = Path(__file__).resolve().parent
names = ("pdf_stdio.py", "README.md", "LICENSE")
catalog = src / "Catalog.json"
# Set to the release tag only when that release ships this exact adapter.
# A preview must never fetch different bytes from an older public release.
public_tag = "v2.0.0-beta5"

def install_readme(notices):
    """The source checkout and the shipped program put the AGPL text in different folders."""
    marker=b"](bridge/LICENSE)"
    text=(src/"Resources.md").read_bytes()
    if text.count(marker)!=1 or not (src/"bridge"/"LICENSE").is_file():
        raise ValueError("Check the local PDF adapter license link")
    (notices/"README.md").write_bytes(text.replace(marker,b"](../BabelBridge/LICENSE)"))

def artifact():
    data = io.BytesIO()
    with ZipFile(data, "w") as z:
        for file in [*(src / "bridge" / p for p in names), src / "Babel.notices.md", src / "Babel.lock.json"]:
            info = ZipInfo(file.name, (2026, 1, 1, 0, 0, 0))
            info.create_system = 0
            z.writestr(info, file.read_bytes())
    buf = data.getvalue()
    return buf, dict(
        Id="bridge", Name="PDF 适配器源码", License="AGPL-3.0-only",
        Url=(f"https://github.com/hongjunye/QuickGloss/releases/download/{public_tag}/QuickGloss-bridge.zip" if public_tag else None),
        Bytes=len(buf), Hash=hashlib.sha256(buf).hexdigest(),
        ScriptHash=hashlib.sha256((src/"bridge"/names[0]).read_bytes()).hexdigest())

def package(directory):
    data, desc = artifact()
    assert desc in json.loads(catalog.read_text(encoding="utf-8")), "Run BridgeAssets.py, then rebuild QuickGloss"
    (directory/"QuickGloss-bridge.zip").write_bytes(data)

if __name__ == "__main__":
    entries = [x for x in json.loads(catalog.read_text(encoding="utf-8")) if x["Id"]!="bridge"]
    entries.append(artifact()[1])
    catalog.write_text(json.dumps(entries, indent=2, ensure_ascii=False)+"\n", encoding="utf-8",newline="\n")
    target = src/"lib"/"140"
    target.mkdir(parents=True, exist_ok=True)
    package(target)
    print(entries[-1]["Hash"])
