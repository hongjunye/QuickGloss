"""Repeatable checks for document fragments, independent of model prompts.

Only the synthetic controls are exported verbatim. Audit public papers locally
and export counts, never the papers, prompts or their translation fragments.
"""
import argparse
import csv
import hashlib
import json
import re
from pathlib import Path

src = Path(__file__).resolve().parent
cache = src / "lib" / "140"
terms = dict(English="英", German="德", French="法", Spanish="西", Portuguese="葡",
             Italian="意", Dutch="荷", Russian="俄", Polish="波", Chinese="中",
             Japanese="日", Korean="韩", Arabic="阿", Swedish="瑞", Vietnamese="越")
names = "|".join(terms)
pairs = re.compile(r"\b(" + names + r")\s*[-‐‑–—]\s*(" + names + r")(?=\s+"
                   r"(?:(?:parallel|bilingual|machine|aligned|neural|sentence-aligned)\s+){0,2}"
                   r"(?:corpus|corpora|data[ -]?sets?|dictionar(?:y|ies)|glossar(?:y|ies)|"
                   r"translations?|interpreting|language pairs?|phrase books?|bitexts?)\b)", re.I)
leak = re.compile(r"统计符号[与和及、]?缩写|区分均值和中位数.{0,4}保留否定|只需要输出翻译后的结果|"
                  r"注意只需要输出|照录英文缩写|原文中的数字、单位和缩写保持不变|"
                  r"请?将以下文本翻译为(?:英语|简体中文)|不要额外解释|参考下面的翻译|"
                  r"仅翻译待翻译文本|保留否定(?:与|和)不确定性|Returnthetranslationonly", re.I)
median = re.compile(r"\b(?:medians?|mdn|IQR|P50|50th|quartiles?|percentiles?)\b|中位|中值", re.I)


def audit(source, answer):
    normalized = re.sub(r"\s", "", answer)
    missing = 0
    count = 0
    for m in pairs.finditer(source):
        x, y = (terms[v.title()] for v in m.groups())
        if x == y:
            continue
        count += 1
        if not re.search(x+r".{0,10}"+y, normalized):
            missing += 1
    echo = bool(leak.search(normalized)) and not leak.search(source)
    return dict(instruction=int(echo),
                added_median=int(not echo and "中位数" in normalized and not median.search(source)),
                language_tests=count, language_flags=missing)


def file_for(group):
    if not re.fullmatch(r"[a-zA-Z0-9_-]+", group):
        raise ValueError("Invalid test group")
    blob = (cache / group / "fragments.log").read_bytes()
    log = blob.decode("utf-16" if blob.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig")
    if not all("PASS no provider requests for "+e+" fragments" in log for e in ("mozilla", "hy3")):
        raise ValueError("Unverified fragment run "+group)
    record = re.search(r"Record (fragments-\d{8}-\d{6}\.jsonl)", log)
    if not record:
        raise ValueError("No trace recorded for "+group)
    return cache / record[1]


def controls(before, after, archive=None):
    cases = src / "ReadingFragments.tsv"
    with cases.open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f, delimiter="\t"))
    inputs = {r["id"]: r for r in rows}
    if len(rows) != len(inputs) or len(rows) != 48 or sum(r["set"] == "validation" for r in rows) != 24:
        raise ValueError("Unexpected test controls")
    expected = {(e, s) for e in ("mozilla", "hy3") for s in inputs}
    result = {}
    if archive:
        archive.add("cases/ReadingFragments.tsv", cases)
    for name, group in (("before", before), ("after", after)):
        path = file_for(group)
        values = [json.loads(line) for line in path.read_text(encoding="utf-8-sig").split("\n") if line]
        if len(values) != len(expected) or {(v["engine"], v["id"]) for v in values} != expected:
            raise ValueError("Incomplete fragment run")
        runs = []
        for r in values:
            base = inputs[r["id"]]
            if (r["source"],r["split"],r["group"]) != (base["source"],base["set"],base["control"]):
                raise ValueError("Changed fragment input")
            pattern = base["required"]
            match = (r["answer"] == r["source"] if pattern == "=" else
                     bool(re.search(pattern, re.sub(r"\s", "", r["answer"]))))
            tags = audit(r["source"], r["answer"])
            data = {k: r[k] for k in ("engine", "id", "split", "group", "source", "answer", "error", "review")}
            data.update(tags, calls=len(r["calls"]), match=match,
                        passed=bool(match and not r["error"] and not tags["instruction"]
                                    and not tags["added_median"] and not tags["language_flags"]))
            runs.append(data)
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        result[name] = dict(file=path.name, sha256=digest, rows=runs)
        if archive:
            archive.add("reading/fragments-"+name+".jsonl", path)
    if result["before"]["sha256"] == result["after"]["sha256"]:
        raise ValueError("Two independent runs required")
    if archive:
        if any(row["error"] or row["instruction"] or row["group"] == "notation" and
               (row["calls"] or not row["match"]) for row in result["after"]["rows"]):
            raise ValueError("Fragment error or an unguarded code")
        # Preserve the independently inspected round. The final replay
        # includes the same previously inspected validations and is not blind.
        first = controls(before, "fragments-39")["after"]
        archive.add("reading/fragments-reviewed.jsonl", file_for("fragments-39"))
        latest = {(r["engine"],r["id"]): r for r in result["after"]["rows"]}
        changes = []
        for row in first["rows"]:
            r = latest[(row["engine"],row["id"])]
            if row["answer"] != r["answer"]:
                changes.append(dict(engine=r["engine"], id=r["id"], source=r["source"], previous=row["answer"], current=r["answer"]))
        result["reviewed"] = dict(sha256=first["sha256"], changes=changes,
            totals=[[e, s, sum(r["passed"] for r in first["rows"] if r["engine"]==e and r["split"]==s)]
                    for e in ("mozilla","hy3") for s in ("development","validation")])
        archive.write("checks/reading-fragments.json", json.dumps(result, ensure_ascii=False, separators=(",",":")))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--before", default="fragments-before")
    parser.add_argument("--after", default="fragments-47")
    parser.add_argument("--show", choices=("all", "fail", "none"), default="fail")
    options = parser.parse_args()
    for phase, data in controls(options.before,options.after).items():
        for engine in ("mozilla", "hy3"):
            for split in ("development", "validation"):
                records = [r for r in data["rows"] if r["engine"] == engine and r["split"] == split]
                marks = [r for r in records if r["group"] == "notation"]
                print(phase, engine, split, "matched", sum(r["passed"] for r in records), "/", len(records),
                      "notation", sum(r["match"] for r in marks), "calls", sum(r["calls"] for r in marks),
                      "echo", sum(r["instruction"] for r in records))
                for row in records:
                    if options.show == "all" or options.show == "fail" and not row["passed"]:
                        print(row["id"], row["answer"], row["error"] or "")
