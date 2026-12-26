"""Fetch public layout fixtures, then reproduce QuickGloss's paired figure checks."""
import argparse
import difflib
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import unicodedata

src = Path(__file__).resolve().parent
manifest = json.loads((src / "PairedFixtures.json").read_text(encoding="utf8"))
articles = manifest["articles"]


def fetch(url, file, digest=None):
    if not file.is_file():
        data = subprocess.check_output(["curl.exe", "-fsSL", "--proto", "=https", "--max-time",
                                        "90", "--max-filesize", "26000000", url])
        if file.suffix == ".html" and b"<html" not in data.lower():
            raise ValueError("Not an article: " + url)
        if digest and hashlib.sha256(data).hexdigest() != digest:
            raise ValueError("Changed upstream file: " + url)
        file.write_bytes(data)
    if digest and hashlib.sha256(file.read_bytes()).hexdigest() != digest:
        raise ValueError("Review changed local file: " + file.name)


def prepare(folder):
    raw = folder / "snapshots"
    assets = folder / "assets"
    for path in (raw, assets):
        path.mkdir(exist_ok=True, parents=True)
    for a in articles:
        fetch(a["article"], raw / (a["name"] + ".html"))
        fetch(a["pdf"], raw / (a["name"] + ".pdf"), a["sha256"])
    for url, _, filename, digest in manifest["images"]:
        fetch(url, assets / filename, digest)
    (folder / "assets.tsv").write_text("".join("\t".join(r[:3]) + "\n" for r in manifest["images"]), encoding="utf8")


def run(folder, name, **options):
    env = {k:v for k,v in os.environ.items() if not k.startswith(("QG_FIGURE_", "QG_WEB_ONLY", "QG_SKIP_RENDER"))}
    env["QG_FIGURE_TEST_INPUTS"] = "|".join(str(folder / "snapshots" / (a["name"] + ".pdf")) for a in articles)
    env["QG_FIGURE_HTML"] = "|".join(a["article"] for a in articles)
    env["QG_FIGURE_TEST_OUTPUT"] = str(folder / name)
    env.update({k:str(v) for k,v in options.items()})
    with (folder / (name + ".log")).open("wb") as log:
        subprocess.run([str(src / "Build.cmd"), "test", "quiet", "figures"], cwd=src.parent,
                       stdout=log, stderr=subprocess.STDOUT, env=env, check=True)


def plain(s):
    return re.sub("[^a-z0-9]", "", unicodedata.normalize("NFKC", s).lower())


def verify(pdf, web):
    # Publishers can number the same article differently. Match by order and
    # compare caption content, including the unnumbered HTML teaser.
    for i, a in enumerate(articles, 1):
        rows = (web / f"{i}.web.tsv").read_text(encoding="utf-8-sig").splitlines()
        # Raster tables are separate from numbered figures. Check their
        # count and labels, then keep the original PDF figure comparison.
        tables = [row for row in rows if re.match(r"^Table\s+\d+\t",row,re.I)]
        if [r.split("\t")[0] for r in tables] != [f"Table {n+1}" for n in range(a.get("tables",0))]:
            raise ValueError("Unexpected web table graphics: "+a["name"])
        rows = [row for row in rows if row not in tables]
        captions = sorted(pdf.glob(f"{i}-*.caption"), key=lambda f:tuple(map(int, f.stem.split("-"))))
        groups = []
        for row in rows:
            label, _, _, text = row.split("\t")
            key = label.split(" (")[0]
            if not groups or groups[-1][0] != key:
                groups.append((key, text))
        if len(rows) != a["images"] or len(groups) != a["figures"] or len(captions) != len(groups):
            raise ValueError("Unexpected image count: " + a["name"])
        for pos, (file, (label, caption)) in enumerate(zip(captions, groups), 1):
            s = file.read_text(encoding="utf-8-sig")
            match = re.match(r"^(?:fig(?:ure)?\.?\s*)([a-z]?\d+)\s*[:.]?\s*", s, re.I)
            if not match or not caption:
                raise ValueError("Missing caption: " + file.stem)
            number = "A"+str(pos-13) if a["name"] == "arxiv" and pos >= 14 else str(pos)
            if match[1].upper() != number:
                raise ValueError("Unexpected number: " + file.stem)
            similarity = difflib.SequenceMatcher(None, plain(s[match.end():]), plain(caption), autojunk=False).ratio()
            if similarity < .92:
                raise ValueError("Review caption pair: " + file.stem + " / " + label)
        print(a["name"], len(groups), "figures,", len(rows), "web images,",len(tables),"table images",flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=src / "lib/130/paired")
    parser.add_argument("--live", action="store_true", help="Also read the public URLs via the production HTTP client")
    args = parser.parse_args()
    folder = args.folder.resolve()
    prepare(folder)
    run(folder, "pdf-check", QG_FIGURE_TEST_BOUNDS=src / "PairedBounds.tsv")
    run(folder, "web-check", QG_FIGURE_ASSETS=folder / "assets.tsv")
    verify(folder / "pdf-check", folder / "web-check")
    if args.live:
        run(folder, "live-check", QG_FIGURE_ASSETS=folder / "assets.tsv", QG_FIGURE_LIVE="1")
