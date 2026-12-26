"""Replay approved public translations in the test-only, isolated Windows reader.

Pass matching scope-papers runs. Verifies their case digests and selects
identical coordinates before the UI test reopens each source independently.
No new API calls, URL fetches or interactive desktop input.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path

from ReadingScore import base


def records(folder, name):
    return [json.loads(row) for row in (folder/name).read_bytes().split(b"\n") if row.strip()]


def samples(name):
    data = base/name
    digest = hashlib.sha256((data/"cases.jsonl").read_bytes()).hexdigest()
    cases = records(data, "cases.jsonl")
    output = records(data, "raw.jsonl")
    if len(cases) != len(output) or any(r["digest"] != digest for r in output):
        raise ValueError("Incomplete or different run")
    captured = {r["id"]: r for r in output}
    if len(captured) != len(cases):
        raise ValueError("Duplicate key")
    return {c["id"]: (c, captured[c["id"]]["display"]) for c in cases}


def prepare(name, labels, groups=None, numbers=None, replacements=None, presentation=None):
    runs = [samples(label) for label in labels]
    if replacements:
        if len(replacements) != len(labels):
            raise ValueError("Provide one repair run per engine")
        for base_run, patch in zip(runs, replacements):
            revised = samples(patch)
            for key, (case, answer) in revised.items():
                old = base_run[key][0]
                if any(old.get(k) != case.get(k) for k in ("reference", "ordinal", "kind", "group", "role", "index")):
                    raise ValueError("Different paragraph selected")
                base_run[key] = case, answer
    if presentation:
        inputs = records(base / presentation, "render.jsonl")
        result = records(base / presentation, "formatted.jsonl")
        if len(inputs) != sum(map(len, runs)) or len(result) != len(inputs):
            raise ValueError("Incomplete style replay")
        expected = {label + ":" + k: (run, k) for label, run in zip(labels, runs) for k in run}
        for source, target in zip(inputs, result):
            run, key = expected.pop(source["id"])
            case, display = run[key]
            if (source["source"] != case["source"] or display != source["answer"]
                    or target["id"] != source["id"] or not (target["stable"] and target["ok"])):
                raise ValueError("Presentation inputs changed")
            run[key] = case, target["formatted"]
    keys = runs[0].keys()
    if any(t.keys() != keys for t in runs):
        raise ValueError("Mismatched samples")
    jobs = []
    for key in keys:
        case = runs[0][key][0]
        if (groups and case["group"] not in groups) or (numbers and case["index"] not in numbers):
            continue
        if any(t[key][0] != case for t in runs):
            raise ValueError(key)
        pmc = key.split("-")[0]
        if not re.fullmatch(r"PMC\d{5,10}", pmc):
            raise ValueError(key)
        site = case["kind"]
        folder = base/"reading-pairs"/pmc
        url = ""
        if site == "archive":
            url = json.loads((folder/"article.json").read_bytes())["access"]["canonical_url"]
        elif site != "article":
            meta = "origin" if site == "original" else site
            url = json.loads((folder/(meta+".json")).read_bytes())["url"]
        jobs.append(dict(id=key, kind=site, page=case["page"], line=case["line"], source=case["source"],
                         url=url, excerpt=case["excerpt"], outputs=[r[key][1] for r in runs]))
    if not jobs:
        raise ValueError("Empty replay")
    path = base/name
    path.mkdir(exist_ok=False)
    (path/"replay.jsonl").write_text("".join(json.dumps(j, ensure_ascii=False)+"\n" for j in jobs),
                                     encoding="utf8", newline="\n")
    print(name, len(jobs), "rows,", len(labels), "captured translations per row")




def profiles(name, first, correction):
    """Prepare an offline request test using captured answers as fixtures."""
    rows = samples(first)
    patch = samples(correction)
    if len(rows) != 880 or len(patch) != 1 or not patch.keys() <= rows.keys():
        raise ValueError("unexpected fixture size")
    rows.update(patch)
    raw = {v["id"]: v for label in (first, correction) for v in records(base/label, "raw.jsonl")}
    if raw.keys() != rows.keys() or any(v["engine"] != "openai" or len(v["traces"]) != 1 for v in raw.values()):
        raise ValueError("missing response")
    path = base/name
    path.mkdir(exist_ok=False)
    with (path/"wire-input.jsonl").open("x", encoding="utf-8", newline="\n") as output:
        for key, (row, _) in rows.items():
            item = dict(row, fixture=raw[key]["traces"][0]["raw"])
            print(json.dumps(item, ensure_ascii=False), file=output)
    print(name, len(rows), "offline fixtures for three request formats")


def captions(name, source):
    """Known boundaries in the public test corpus. The dummy right-hand
    text exercises selection only. These four tests never enter scoring."""
    cases = [
        ("PMC12716435", 7, 1, [1]),
        ("PMC12716144", 8, 3, [1, 2]),
        ("PMC7617191", 5, 2, [0]),
        ("PMC7617191", 11, 5, [0]),
    ]
    jobs = []
    for pmc, page, number, spans in cases:
        layers = records(base/source, pmc+"-article.pdf.jsonl")
        first = layers[page-1]["rows"][0]
        right = layers[page]["rows"]
        if first["kind"] != "figure" or first["caption"] != f"Figure {number}":
            raise ValueError("Figure location changed")
        head = re.sub(r" \(continued on next page\. \. \. \)$", "", first["source"])
        extra = [r["source"] for i, r in enumerate(right) if i in spans]
        if spans[0]:
            if right[0]["source"] != f"Figure {number} (...continued)" or head == first["source"]:
                raise ValueError("Detached caption marker changed")
        else:
            prefix = f"Figure {number} (continued) "
            if not extra[0].startswith(prefix):
                raise ValueError("Attached caption marker changed")
            extra[0] = extra[0][len(prefix):]
        joined = " ".join([head]+extra)
        jobs.append(dict(id=f"{pmc}-pdf-figure-{number}", kind="article", page=page, line=0,
                         source=first["source"], continuation=joined, url="", excerpt=False,
                         outputs=["测试占位文字，仅检查跨页图注连读。"]))
    path = base/name
    path.mkdir(exist_ok=False)
    (path/"replay.jsonl").write_text("".join(json.dumps(job, ensure_ascii=False)+"\n" for job in jobs),
                                    encoding="utf8", newline="\n")
    print(name, len(jobs), "caption boundaries")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--name", required=True)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--runs", nargs="+")
    source.add_argument("--captions-from")
    source.add_argument("--profiles", nargs=2)
    parser.add_argument("--replacements", nargs="+")
    parser.add_argument("--presentation")
    parser.add_argument("--group", nargs="+")
    parser.add_argument("--number", type=int, nargs="+")
    args = parser.parse_args()
    if not all(re.fullmatch("[a-zA-Z0-9_-]{1,64}", tag) for tag in [args.name, args.captions_from or "none", *(args.profiles or []), *(args.runs or []), *(args.replacements or []), args.presentation or "none"]):
        parser.error("Bad run label")
    if args.profiles:
        profiles(args.name, *args.profiles)
    elif args.captions_from:
        captions(args.name, args.captions_from)
    else:
        prepare(args.name, args.runs, args.group, args.number, args.replacements, args.presentation)
