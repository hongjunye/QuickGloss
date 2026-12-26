"""Summarize the saved parsing run without opening a browser or calling a model.

The public test bundle contains counts and fingerprints, never whole papers.
A rebuild of this audit requires the corresponding local reading captures.
"""
import hashlib
import json

from lxml import html

from ReadingCases import paired
from ReadingScore import base, load_pages, normalize, spots, truth, WIDTH


def lines(path):
    return (json.loads(line) for line in path.read_bytes().split(b"\n") if line)


def fingerprint(value):
    payload = json.dumps(value, sort_keys=True, ensure_ascii=False, separators=(",", ":"))
    return hashlib.sha256(payload.encode("utf-8")).hexdigest()


def anchor_check(records, extracted):
    """Compare selected originals and every saved position against the last extraction."""
    sent = {}
    for run in ("pubcloud265", "pubcloud272"):
        for item in lines(records / run / "cases.jsonl"):
            sent[item["id"]] = item
    parsed = {c["id"]: c for c in paired(records, extracted, extracted)}
    if not (len(sent) == 880 and sent == parsed):
        raise ValueError("source, context, identifier or position changed")
    return dict(pairs=len(parsed), sent=fingerprint(sent), parsed=fingerprint(parsed))


def gaps(records, extracted, row):
    """Check consecutive unmatched body windows, including partially matched paragraphs."""
    key, kind = row["key"], row["kind"]
    folder = records / "reading-pairs" / key
    doc = kind + (".pdf" if kind == "article" else ".html")
    path = extracted / (key + "-" + doc + ".jsonl")
    blocks = [normalize(r.get("source")) for page in load_pages(path) for r in page["rows"]]
    observed = {s[i:i + WIDTH] for s in blocks for i in range(len(s) - WIDTH + 1)}
    refs = truth(folder / "article.xml")["body"]
    missing, weak, peak = [], [], (0, 0)
    total = hit = 0
    for i, text in enumerate(refs):
        normalized = normalize(text)
        if len(normalized) < WIDTH:
            continue
        sample = list(spots(normalized))
        flags = [w in observed for w in sample]
        found = sum(flags)
        total += len(sample)
        hit += found
        run = 0
        for flag in flags:
            run = 0 if flag else run + 1
            if run > peak[0]:
                peak = (run, i)
        if not found:
            item = dict(index=i, letters=len(normalized))
            if len(normalized) >= 100 and kind != "article":
                tree = html.fromstring((folder / doc).read_bytes(),
                                       parser=html.HTMLParser(encoding="utf-8", no_network=True))
                available = normalize(" ".join(tree.itertext()))
                item["html_matches"] = sum(w in available for w in sample)
                item["samples"] = len(sample)
            missing.append(item)
        elif len(normalized) >= 100 and found * 2 < len(flags):
            weak.append(dict(index=i, letters=len(normalized), matches=found, samples=len(flags)))
    if (hit, total, len(missing)) != (row["body_hit"], row["body_total"], row["lost"]):
        raise ValueError((key, kind, hit, total, len(missing)))
    return dict(key=key, kind=kind, missing=missing, weak=weak,
                longest_unmatched_run=peak[0], ref_index=peak[1], sha256=hashlib.sha256(path.read_bytes()).hexdigest())


def site_evidence(records, rows):
    """Separate the visible article body and an author pane where both are present."""
    for row in rows:
        if row["kind"] not in ("rendered", "exposed", "original"):
            continue
        check = [v for v in row["weak"] + row["missing"] if v["letters"] >= 100]
        if not check:
            continue
        folder = records / "reading-pairs" / row["key"]
        data = (folder / (row["kind"] + ".html")).read_bytes()
        tree = html.fromstring(data, parser=html.HTMLParser(encoding="utf-8", no_network=True))
        parts = {"all_html": [tree], "bodymatter": tree.xpath("//*[@id='bodymatter']"),
                 "author_conflicts": tree.xpath("//*[@class='core-conflict']")}
        refs = truth(folder / "article.xml")["body"]
        for item in check:
            samples = list(spots(normalize(refs[item["index"]])))
            for key, nodes in parts.items():
                if nodes:
                    available = normalize(" ".join(n.text_content() for n in nodes))
                    item[key] = sum(w in available for w in samples)
    return rows


def audit(records=base):
    extracted = records / "after312"
    summary = (records / "after312.json").read_bytes()
    index = json.loads(summary)
    if len(index) != 620:
        raise ValueError("unexpected number of saved documents")
    return dict(after=hashlib.sha256(summary).hexdigest(),
                binding=anchor_check(records, extracted),
                rows=site_evidence(records, [gaps(records, extracted, item) for item in index]))


if __name__ == "__main__":
    out = base / "audit331.json"
    out.write_text(json.dumps(audit(), ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(out.name)
