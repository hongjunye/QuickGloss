"""Recreate the cloud reading from fixed examples. No API, model or user files."""
import argparse
import copy
import json
from pathlib import Path
from Report import common_cloud_samples, ensure, oa_runs


def audit(root, published):
    notes = (root / "cases/CloudReview.tsv").read_text(encoding="utf-8-sig")
    raw = {}
    for name in ["accuracy", *oa_runs]:
        text = (root / ("raw/" + name + ".jsonl")).read_text(encoding="utf-8-sig")
        raw[name] = [json.loads(line) for line in text.split("\n") if line.strip()]
    result = common_cloud_samples(raw, notes)
    ensure(result == published["api"]["common"], "different OpenAI review evidence")
    # Verify the same billing and timing metadata shown in the browser.
    for name in oa_runs:
        views = published["raw"][name]
        ensure(len(views) == len(raw[name]), "missing reported reply")
        for row, view in zip(raw[name], views):
            ensure(all(view[k] == v for k, v in row.items()), "response differs in report")
    return raw, notes, result


def controls(raw, notes):
    """Edit small copies in memory and require explicit rejection."""
    count = 0

    def expect(rows, table, label):
        nonlocal count
        try:
            common_cloud_samples(rows, table)
        except ValueError:
            count += 1
            return
        raise AssertionError("accepted invalid case: " + label)

    def change(name, index=0, **updates):
        changed = dict(raw)
        changed[name] = copy.copy(raw[name])
        if updates:
            new = dict(raw[name][index])
            new.update(updates)
            changed[name][index] = new
        else:
            changed[name].append(raw[name][index])
        expect(changed, notes, name + str(list(updates)))

    change("accuracy")
    change("cloud-oa-probe")
    change("cloud-oa-holdout", source=raw["cloud-oa-holdout"][0]["source"]+" ")
    change("cloud-oa-holdout", 3, variant="unknown")
    change("cloud-oa-release", 5, raw=" ")
    change("cloud-oa-ab", 3, raw="changed")
    change("cloud-oa-stable", 1, prompt="changed")
    change("cloud-oa-duration", 1, variant="selected")
    change("cloud-oa-duration", 1, miss=["noise"])
    change("cloud-oa-ab", 1, id="v02")
    expect(raw, notes.replace("=保留", "=unknown", 1), "invalid label")
    expect(raw, "\n".join(notes.splitlines()[:-1]), "missing row")
    expect(raw, notes.rstrip()+"\n"+notes.splitlines()[1], "duplicate row")
    expect(raw, notes.replace("ab/style", "ab/unknown", 1), "wrong strategy")
    return count


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=Path, help="extracted QuickGloss TestData directory")
    root = parser.parse_args().root
    published = json.loads((root/"report-data.json").read_bytes())
    raw, notes, data = audit(root, published)
    print("PASS", data["samples"], "inputs,", data["responses"], "OpenAI replies,", controls(raw, notes), "negative controls")
