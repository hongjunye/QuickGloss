"""Verify the local comparison corpus, or recreate the pinned PMC PDF/XML pairs.

Run from a source tree with Python 3.10+ and lxml. Default mode is offline.
--fetch explicitly permits HTTPS to the public PMC open-data bucket and NCBI's
pinned GitHub stylesheet. It never logs into journal sites or downloads site HTML.
The 150 publisher pages and 30 expansions are optional point-in-time captures.
The original files, text, snapshots and test caches are excluded from the build.
"""
from __future__ import annotations

import argparse
import collections
import hashlib
import json
import re
import time
import urllib.error
import urllib.request
from pathlib import Path

from lxml import etree

source = Path(__file__).resolve().parent
work = source / "lib/140"
root = work / "reading-pairs"
manifest = source / "ReadingPapers.json"
bucket = "https://pmc-oa-opendata.s3.amazonaws.com/"
revision = "4b99300fb8a440a77fdaaf8b582430be0c071977"
stylesheet = "https://raw.githubusercontent.com/ncbi/JATSPreviewStylesheets/" + revision + "/xslt/main/jats-html.xsl"
sheet_hash = "7cef36c2d806dc703e0bd066b0b69826a03db799dc15cb908652e4b9006fe045"
required = ("article.xml", "article.pdf", "archive.html")
sites = ("original.html", "rendered.html", "exposed.html")
origins = {"original.html": "origin.json", "rendered.html": "rendered.json", "exposed.html": "exposed.json"}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def records():
    rows = json.loads(manifest.read_bytes())
    grouped = collections.defaultdict(list)
    ids, dois = set(), set()
    for row in rows:
        k, doi = row["pmcid"], row["doi"].lower()
        files = row["sha256"]
        if not (re.fullmatch("PMC[0-9]{5,10}", k) and k not in ids and doi not in dois
                and re.fullmatch(r"10\.\d{4,9}/\S+", doi) and row["license"] == "CC BY"
                and re.fullmatch("[a-z0-9]+", row["group"]) and row["version"] in range(1, 100)
                and set(required) <= files.keys() <= set(required + sites)
                and all(re.fullmatch("[0-9a-f]{64}", v) for v in files.values())):
            raise ValueError("Invalid or duplicate article " + k)
        ids.add(k)
        dois.add(doi)
        grouped[row["group"]].append(k)
        if len(grouped[row["group"]]) != row["index"]:
            raise ValueError("The order of the development/validation split changed")
    if len(grouped) < 10 or any(len(v) != 10 for v in grouped.values()):
        raise ValueError("Incomplete membership")
    return rows, dict(grouped)


class Direct(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def request(url, cap):
    # Accept only constructed public data URLs. Ignore server-supplied links.
    if url != stylesheet and not url.startswith(bucket):
        raise ValueError("Invalid asset source")
    opener = urllib.request.build_opener(Direct())
    for attempt in range(3):
        try:
            q = urllib.request.Request(url, headers={"User-Agent": "QuickGloss-Reader-QA/1.4"})
            with opener.open(q, timeout=45) as reply:
                data = reply.read(cap + 1)
            if not data or len(data) > cap:
                raise ValueError("Unexpected asset size")
            return data
        except (urllib.error.URLError, TimeoutError) as e:
            if attempt == 2 or isinstance(e, urllib.error.HTTPError) and e.code not in (408, 429, 500, 502, 503, 504):
                raise
            time.sleep(2 ** attempt)


def checked(path, fingerprint, producer=None):
    if path.exists():
        data = path.read_bytes()
    elif producer:
        data = producer()
    else:
        raise FileNotFoundError(str(path) + " is missing. Use --fetch to download the public sources.")
    if digest(data) != fingerprint:
        raise ValueError("Asset changed. Keep the local copy separate for review: " + path.name)
    if not path.exists():
        with path.open("xb") as f:
            f.write(data)
    return data


def new_json(path, value):
    if not path.exists():
        with path.open("x", encoding="utf8") as f:
            json.dump(value, f, ensure_ascii=False, indent=2)


def verify(row, sheet, fetch=False, require_sites=False, reproduce=False):
    key = row["pmcid"]
    home = root / key
    if fetch:
        home.mkdir(exist_ok=True)
    stamps = row["sha256"]
    version = f'{key}.{row["version"]}'
    uri = bucket + version + "/" + version
    if fetch and not all((home / k).is_file() for k in ("article.json", "article.pdf", "article.xml")):
        info = json.loads(request(uri + ".json", 2_000_000))
        record = {k: info.get(k) for k in ("pmcid", "doi", "version", "pmid", "license_code",
                  "is_pmc_openaccess", "is_retracted", "is_manuscript", "is_historical_ocr")}
    else:
        record = json.loads((home / "article.json").read_bytes())["access"]
    if not (record["pmcid"] == key and record["version"] == row["version"] and
            record["doi"].lower() == row["doi"].lower() and record["license_code"] == row["license"]
            and record["is_pmc_openaccess"] is True and
            all(record[s] is False for s in ("is_retracted", "is_manuscript", "is_historical_ocr"))):
        raise ValueError("Article metadata or licence changed: " + key)
    meta = {k: v for k, v in row.items() if k not in {"index", "license", "version", "site", "sha256"}}
    meta.update(access=record, asset={})
    record["canonical_url"] = "https://pmc.ncbi.nlm.nih.gov/articles/" + key + "/"
    for ext, limit in (("xml", 12_000_000), ("pdf", 125_000_000)):
        name = "article." + ext
        dest = home / name
        url = uri + "." + ext
        record[ext + "_url"] = url
        value = checked(dest, stamps[name], (lambda: request(url, limit)) if fetch else None)
        meta["asset"][name] = {"sha": stamps[name], "size": len(value)}
        if ext == "xml":
            parser = etree.XMLParser(no_network=True, resolve_entities=False, load_dtd=False)
            tree = etree.parse(str(dest), parser)
            doi = tree.xpath("string(//front/article-meta/article-id[@pub-id-type='doi'][1])")
            if doi.strip().lower() != row["doi"].lower():
                raise ValueError("Different article: " + key)
        elif b"%PDF-" not in value[:512]:
            raise ValueError("Missing PDF signature: " + key)
    if fetch:
        new_json(home / "article.json", meta)
    def preview():
        return bytes(sheet(tree))
    archive = checked(home / "archive.html", stamps["archive.html"], preview if fetch else None)
    if reproduce and preview() != archive:
        raise ValueError("JATS transformation differs: " + key)
    usable = {name: record["canonical_url"] if name == "archive.html" else "-" for name in required[1:]}
    for name in sites:
        if name not in stamps or not require_sites and not (home / name).is_file():
            continue
        checked(home / name, stamps[name])
        origin = json.loads((home / origins[name]).read_bytes())
        url = origin["url"]
        if (not url.startswith("https://" + row["site"] + "/") or re.search(r"[\x00-\x20]", url)
                or origin["sha"] != stamps[name]):
            raise ValueError("Publisher capture metadata changed: " + key)
        usable[name] = url
    return usable


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--fetch", action="store_true", help="Download missing pinned PMC and stylesheet files")
    ap.add_argument("--reproduce", action="store_true", help="Regenerate and compare the JATS HTML in memory")
    ap.add_argument("--require-sites", action="store_true", help="Require all separately collected publisher fixtures")
    ap.add_argument("--group", nargs="+")
    ap.add_argument("--limit", type=int, choices=range(1, 11), default=10)
    ap.add_argument("--round", help="Prepare cases.tsv for CheckBuild.py scope-reading")
    args = ap.parse_args()
    rows, members = records()
    if args.group and not set(args.group).issubset(members):
        ap.error("Unknown group")
    if args.fetch:
        root.mkdir(exist_ok=True, parents=True)
        new_json(root / "set3.json", members)
    if json.loads((root / "set3.json").read_bytes()) != members:
        raise ValueError("Corpus membership/order changed")
    xsl = root / "jats-html.xsl"
    checked(xsl, sheet_hash, (lambda: request(stylesheet, 1_000_000)) if args.fetch else None)
    sheet = etree.XSLT(etree.parse(str(xsl), etree.XMLParser(no_network=True, resolve_entities=False)),
                       access_control=etree.XSLTAccessControl.DENY_ALL)
    jobs, counts = [], collections.Counter()
    for row in rows:
        if row["index"] > args.limit or args.group and row["group"] not in args.group:
            continue
        usable = verify(row, sheet, args.fetch, args.require_sites, args.reproduce)
        counts.update(usable.keys())
        jobs.extend((row["pmcid"], name, url) for name, url in usable.items())
    if args.round:
        if not re.fullmatch(r"[a-z0-9_-]{3,48}", args.round):
            ap.error("Invalid test folder name")
        folder = work / args.round
        folder.mkdir(exist_ok=False)
        (folder / "cases.tsv").write_text("".join("\t".join(j)+"\n" for j in jobs), encoding="utf8")
    print("Verified", len(jobs), "inputs", dict(counts))


if __name__ == "__main__":
    main()
