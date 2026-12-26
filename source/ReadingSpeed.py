"""Measure the reader with identical document content and matched page counts.

Run only on a local, approved corpus. Both render switches are compiled out
of the production app. The verification function uses the standard library.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import statistics

here = Path(__file__).resolve().parent
cache = here/"lib"/"140"
order = ("classic", "session", "scale", "current")
modes = {
    "classic": ("1", "1"),
    "session": ("0", "1"),
    "scale": ("1", "0"),
    "current": ("0", "0")
}


def require(test, name):
    if not test:
        raise ValueError("Reading speed: " + str(name))


def digest(obj):
    return hashlib.sha256(json.dumps(obj, ensure_ascii=False, separators=(",", ":"), sort_keys=True).encode()).hexdigest()


def read_lines(p):
    return [json.loads(t) for t in p.read_bytes().split(b"\n") if t.strip()]


def sample(papers):
    chosen = [r for r in papers if r["index"] == 1]
    require(len(chosen) == len({r["group"] for r in chosen}) == 22 and
            sum(r["pages"] for r in chosen) == 320, "sample")
    return chosen


def run(name):
    import CheckBuild
    papers = json.loads((here/"ReadingPapers.json").read_bytes())
    chosen = sample(papers)
    for paper in chosen:
        key = paper["pmcid"]
        require(re.fullmatch("PMC[0-9]+", key), key)
        path = cache/"reading-pairs"/key/"article.pdf"
        require(hashlib.sha256(path.read_bytes()).hexdigest() == paper["sha256"]["article.pdf"], key)
    results = []
    for trial, sequence in enumerate((order, order[::-1]), 1):
        for mode in sequence:
            folder = cache/(name+"-"+str(trial)+"-"+mode)
            folder.mkdir(exist_ok=False)
            (folder/"cases.tsv").write_text("".join(x["pmcid"]+"\tarticle.pdf\t-\n" for x in chosen),
                                           encoding="utf8", newline="\n")
            separate, native = modes[mode]
            env = {"QG_PDF_SINGLE_RENDER": separate, "QG_PDF_IGNORE_DPI": native, "QG_PAPER_JOINED": "1"}
            status = CheckBuild.check("scope-reading", folder, timeout=1600, env=env)
            require(status == 0, folder)
            selection = []
            for paper in chosen:
                key = paper["pmcid"]
                pages = read_lines(folder/(key+"-article.pdf.jsonl"))
                require(len(pages) == paper["pages"], key)
                for i, row in enumerate(pages, 1):
                    require(row.get("page") == i and not row.get("error"), key)
                    rows = row["rows"]
                    selection.append(dict(key=key, page=i, ms=row["ms"], load=row["load"], rows=len(rows),
                                          layout=digest(rows), text=digest([r["source"] for r in rows])))
            results.append(dict(trial=trial, mode=mode, pages=selection))
            print("Round", trial, mode, len(selection), "pages", round(sum(r["ms"]+r["load"] for r in selection)/1000, 3), flush=True)
    report = verify(results, papers)
    with (cache/(name+".json")).open("x", encoding="utf8", newline="\n") as output:
        json.dump(results, output, separators=(",", ":"), allow_nan=False)
    print(json.dumps(report["stats"], ensure_ascii=False))



def verify_layers(items, papers):
    pages = [(x["pmcid"], n) for x in sample(papers) for n in range(1, x["pages"]+1)]
    require([(r["key"], r["page"]) for r in items] == pages, "text layer coverage")
    require(all(r["ok"] and r["runs"] >= 0 and r["chars"] >= 0 and
                (r["hit"] or not r["runs"]) and all(math.isfinite(r[k]) and r[k] >= 0 for k in
                                                   ("all", "coordinates", "cached")) for r in items), "character boundary mismatch")
    results = {}
    for metric in ("all", "coordinates", "cached"):
        timings = sorted(r[metric] for r in items)
        results[metric] = dict(median=statistics.median(timings), p95=timings[math.ceil(.95*len(timings))-1],
                               total=sum(timings))
    return dict(pages=len(items), chars=sum(r["chars"] for r in items), hits=sum(r["hit"] for r in items),
                speeds=results)


def verify(results, papers):
    chosen = sample(papers)
    pages = [(x["pmcid"], n) for x in chosen for n in range(1, x["pages"]+1)]
    require([(r["trial"], r["mode"]) for r in results] ==
            [(1, m) for m in order]+[(2, m) for m in reversed(order)], "run order")
    rows = {}
    for run in results:
        values = run["pages"]
        require([(p["key"], p["page"]) for p in values] == pages, "page sequence")
        for item in values:
            require(all(math.isfinite(item[k]) and item[k] >= 0 for k in ("ms", "load")) and
                    (item["load"] == 0 or item["page"] == 1) and item["rows"] >= 0 and
                    all(re.fullmatch("[a-f0-9]{64}", item[k]) for k in ("text", "layout")), item["key"])
        rows[run["trial"], run["mode"]] = values
    stats, documents = {}, []
    for mode in order:
        pair = [rows[t, mode] for t in (1, 2)]
        def elapsed(p):
            return p["ms"] + p["load"]
        sample_ms = sorted(elapsed(p) for values in pair for p in values)
        totals = [sum(map(elapsed, values)) for values in pair]
        def changed(which, repeating=False):
            reference = [pair[0], pair[0]] if repeating else [rows[t, "classic"] for t in (1, 2)]
            return sum(any(base[i][which] != actual[i][which] for base, actual in zip(reference, pair))
                       for i in range(len(pages)))
        stats[mode] = dict(totals=totals, average=statistics.mean(totals), median=statistics.median(sample_ms),
                           p95=sample_ms[math.ceil(.95*len(sample_ms))-1],
                           text=changed("text"), layout=changed("layout"),
                           repeats=changed("layout", True))
    for x in chosen:
        key = x["pmcid"]
        times = {m: sum(v["ms"]+v["load"] for t in (1, 2) for v in rows[t, m] if v["key"] == key)/2 for m in order}
        documents.append(dict(key=key, group=x["group"], pages=x["pages"], times=times))
    return dict(stats=stats, papers=documents, pages=len(pages))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--name", required=True)
    options = parser.parse_args()
    if not re.fullmatch(r"[a-z0-9-]{3,32}", options.name):
        parser.error("Invalid folder")
    run(options.name)
