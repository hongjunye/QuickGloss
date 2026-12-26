"""Build self-contained recovery downloads without invalidating old offline packs."""
from pathlib import Path
from zipfile import ZipFile, ZipInfo
import hashlib
import io
import json

src = Path(__file__).resolve().parent
root = src.parent / "Resources"
catalog = src / "BaseAssets.json"


def package(path, item, licenses=root / "Notices"):
    data = path.read_bytes()
    if len(data) != item["Bytes"] or hashlib.sha256(data).hexdigest() != item["Hash"]:
        raise ValueError("Offline pack mismatch: " + path.name)
    result = io.BytesIO(data)
    notice = (src / "Resources.md").read_text(encoding="utf-8").split("## 单独下载的资源")[0]
    files = {"RESOURCE-NOTICE.md": notice.rstrip().encode("utf-8") + b"\n"}
    for name in ("mpl.txt", "ecdict.license", "opencc.txt"):
        files[name] = (licenses / name).read_bytes()
    files["sources.json"] = (src / "Offline.lock.json").read_bytes()
    files["LICENSE-QuickGloss.txt"] = (src.parent / "LICENSE").read_bytes()
    for name in ("Wikidata.snapshot.json", "FDAproducts.json", "PharmaSources.json"):
        files[name] = (src / name).read_bytes()
    # Store the appendices verbatim. Rebuilding does not depend on the zlib version.
    with ZipFile(result, "a") as archive:
        for name, body in files.items():
            if name in archive.namelist():
                raise ValueError("Duplicate notice: " + name)
            info = ZipInfo(name, (2026, 1, 1, 0, 0, 0))
            info.create_system = 0
            archive.writestr(info, body)
    return result.getvalue()


def describe(data):
    return dict(DownloadBytes=len(data), DownloadHash=hashlib.sha256(data).hexdigest())


if __name__ == "__main__":
    entries = json.loads(catalog.read_bytes())
    for entry in entries:
        folder = src / "lib" / "130" if entry["Id"] == "mozilla" else root / "Packs"
        pack = folder / entry["Url"].split("/")[-1]
        entry.update(describe(package(pack, entry)))
    catalog.write_text(json.dumps(entries, indent=2) + "\n", encoding="utf-8", newline="\n")
