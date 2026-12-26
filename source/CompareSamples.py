"""Check paired offline runs and prepare model-blinded TSVs. No network or user data."""
import argparse
import collections
import csv
import math
from pathlib import Path
import random
import re
import statistics
import unicodedata

root = Path(__file__).resolve().parent / "lib" / "130"
models = ["mozilla", "hy3"]
keys = ("category", "direction", "input", "reference")

def load(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f, delimiter="\t"))
    expected = {"term": 50, "research": 50, "data": 25, "daily": 25}
    for d in ("1", "2"):
        counts = collections.Counter(r["category"] for r in rows if r["direction"] == d)
        if counts != expected:
            raise ValueError(f"{path.name} incomplete for direction {d}: {counts}")
    if len(rows) != 300 or len({(r['input'], r['reference'], r['direction']) for r in rows}) != 300:
        raise ValueError(f"Unexpected size or duplicate test pairs in {path.name}")
    for r in rows:
        if not r["translation"].strip() or re.search(r"\[QG\d+\]|ZXQ\d+XZ", r["translation"]):
            raise ValueError(f"Empty output or leftover slot in {path.name}")
    return rows

def save(path, table):
    with path.open("w", encoding="utf-8-sig", newline="") as f:
        csv.writer(f, delimiter="\t", lineterminator="\n").writerows(table)

def norm(text):
    return re.sub(r"[\W_]+", "", unicodedata.normalize("NFKC", text).casefold())

def metrics(tag, category, rows):
    terms = [r for r in rows if r["category"] == "term"]
    matches = sum(norm(r["reference"]) in norm(r["translation"]) for r in terms)
    engine = [r for r in rows if r["category"] != "term" and r["lookup"] == "False"]
    times = []
    for field in ("first_ms", "total_ms"):
        values = sorted(int(r[field]) for r in engine)
        times.extend([statistics.median(values), values[math.ceil(.95*len(values))-1]] if values else ["", ""])
    return [tag, category, len(rows), sum(r["lookup"] == "True" for r in rows), len(terms),
            matches if terms else "", sum(bool(r["review"]) for r in rows), len(engine), *times]

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--output", type=Path, default=root/"compare")
    args = ap.parse_args()
    dst = args.output
    dst.mkdir(exist_ok=True, parents=True)
    data = {}
    table = [["run", "category", "n", "dictionary", "term_n", "term_reference_contained",
              "review_flags", "non_term_non_lookup_n", "first_median_ms", "first_p95_ms",
              "total_median_ms", "total_p95_ms"]]
    signature = None
    for mode in ("engine", "results"):
        for model in models:
            tag = f"{mode}-{model}"
            records = load(root/(tag+".tsv"))
            fields = [tuple(r[k] for k in keys) for r in records]
            if signature is None:
                signature = fields
            if fields != signature:
                raise ValueError("Mismatched test set in "+tag)
            data[tag] = records
            table.append(metrics(tag, "all", records))
            print(*table[-1])
            for category in ("term", "research", "data", "daily"):
                table.append(metrics(tag, category, [r for r in records if r["category"] == category]))
    save(dst/"metrics.tsv", table)

    rng = random.Random(1400)
    mapping = [["编号", "A", "B", "C", "D"]]
    blind = [["编号", "类别", "方向", "原文", "译文A", "译文B", "译文C", "译文D", "A评分", "B评分", "C评分", "D评分", "备注"]]
    for n, d in enumerate(data["engine-mozilla"]):
        order = list(data)
        rng.shuffle(order)
        mapping.append([n+1, *order])
        row = [n+1, d["category"], d["direction"], d["input"]]
        blind.append(row+[data[k][n]["translation"] for k in order]+[""]*5)
    save(dst/"blind-300.tsv", blind)
    save(dst/"blind-key.tsv", mapping)

if __name__ == "__main__":
    main()
