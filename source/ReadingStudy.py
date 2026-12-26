"""Verify the paired-reading comparison using Python's standard library.

This is an offline scoring pass over captured results. It neither fetches a
paper nor calls an inference engine. Original JATS/HTML/PDF reading checks
and UI checks run on Windows with ReadingScore.py and ReadingReplay.py.
"""
from pathlib import Path
import collections
import hashlib
import json
import re
from decimal import Decimal

from ReadingSpeed import verify as verify_speed, verify_layers
from PaperMetrics import features, summary, channel, value_tests, tokens, values

here = Path(__file__).resolve().parent
base = here / "lib" / "140"
final = ("pubcloud265", "pubhy265", "pubfast265")
repairs = ("pubcloud272", "pubhy272", "pubfast272")
carriers = ("article", "original", "rendered", "archive", "exposed")
license_url = "https://creativecommons.org/licenses/by/4.0/"


def require(condition, context):
    if not condition:
        raise ValueError("Reading study: " + str(context))


def sha(data):
    return hashlib.sha256(data).hexdigest()


def dumps(obj):
    return json.dumps(obj, ensure_ascii=False, separators=(",", ":"), allow_nan=False)


def lines(data):
    # Some titles contain U+2028. JSON Lines uses LF only.
    return [json.loads(s) for s in data.split(b"\n") if s.strip()]


def filtered(data):
    """Reviewable inputs. Omit local classifier context, including possible contact details."""
    result = []
    for case in lines(data):
        context = case.pop("near")
        require(1 <= len(context) <= 5 and 0 <= case["position"] < len(context), case["id"])
        case["context_sha256"] = sha(dumps(context).encode())
        if "kind" not in case:
            # Four pre-manifest calls retained for billing. Do not include
            # these probes in any prompt comparison or 220-paper counts.
            kind = case["id"].split("-")[1]
            require(kind in ("original", "article"), kind)
            case.update(kind=kind, reference="title" if case["heading"] else "body", selected="probe")
        result.append(dumps(case))
    return ("\n".join(result) + "\n").encode()


def compact_cases(data):
    rows = lines(data)
    result = {c["id"]: c for c in rows}
    require(len(rows) == len(result) > 0, "duplicated or empty inputs")
    for key, row in result.items():
        require(re.fullmatch(r"PMC[0-9]{5,10}-[a-z0-9-]{2,40}", key)
                and row["source"].strip() and len(row["source"]) <= 1300 and "near" not in row
                and re.fullmatch("[a-f0-9]{64}", row["context_sha256"]), key)
    return result


def trial(rows, cases, entry):
    result = {}
    engine = entry["engine"]
    online = engine == "openai"
    require(engine in ("openai", "hy3", "mozilla"), engine)
    for r in rows:
        key = r["id"]
        require(r["digest"] == entry["input"] and r["engine"] == engine and key in cases and key not in result
                and r["display"].strip() and r["ms"] >= 0 and r["first_ms"] >= -1, key)
        c = cases[key]
        cost = Decimal(str(r["usd"]))
        if online:
            require(r["model"] == "gpt-6-luna" and r["requests"] == 1 and len(r["traces"]) == 1
                    and r["traces"][0]["prompt"] and r["input"] > 0 and r["output"] > 0
                    and cost == Decimal(r["input"]+5*r["output"]) / 10000000
                    and 0 <= cost <= Decimal(".0055"), key)
        else:
            require(not any((r["requests"], r["input"], r["output"], cost)), key)
        result[key] = c, r, features(c, r)
    require(len(result) == entry["count"] == len(cases), entry["name"])
    return result


def documents(papers, credits):
    refs = {v["pmcid"]: v for v in credits}
    require(len(refs) == len(credits) == len(papers) == len({r['doi'] for r in papers}) == 220, "corpus size")
    ids = {r["pmcid"]: r for r in papers}
    require(ids.keys() == refs.keys(), "unmatched author credit")
    groups = collections.defaultdict(list)
    for key, row in ids.items():
        attribution = refs[key]
        require(re.fullmatch(r"PMC\d{5,10}", key) and re.fullmatch(r"10\.\d{4,9}/\S+", row["doi"])
                and attribution["copyright"] and all(attribution["authors"]) and attribution["authors"]
                and attribution["license"] == license_url and row["license"] == "CC BY", key)
        require(row["pages"] > 0 and {"article.xml", "article.pdf", "archive.html"} <= row["sha256"].keys()
                and all(re.fullmatch("[a-f0-9]{64}", h) for h in row["sha256"].values()), key)
        groups[row["group"]].append(row["index"])
    require(len(groups) == 22 and all(sorted(v) == list(range(1, 11)) for v in groups.values()), "paper groups")
    return ids


def metrics(items, ids, current):
    expected = {(key, kind) for key, doc in ids.items() for kind in carriers
                if (kind+".html" in doc["sha256"] or kind == "article") and (current or kind != "exposed")}
    require(len(items) == len(expected) == (620 if current else 590), "unexpected PDF and HTML counts")
    counts = collections.Counter()
    for row in items:
        key, kind = row["key"], row["kind"]
        require((key, kind) in expected and (not current or not row["errors"]), key+" "+kind)
        expected.remove((key, kind))
        doc = ids[key]
        require(doc["group"] == row["publisher"] and doc["index"] == row["number"] and
                row["pages"] == (doc["pages"] if kind == "article" else 1), key)
        for a, b in (("body_hit", "body_total"), ("abstract_hit", "abstract_total"), ("monotone", "points"),
                     ("aligned", "linked_aligned"), ("linked_aligned", "body_count"), ("lost", "body_count"),
                     ("figure_attached", "figure_count"), ("table_attached", "table_count"),
                     ("combined_position", "cell_ref"), ("cell_position", "cell_ref"),
                     ("number_cell_exact", "number_cell_ref"), ("subcell_position", "subcell_ref")):
            require(0 <= row.get(a, 0) <= row.get(b, 0), (key, a))
        counts[kind] += 1
    require(counts["article"] == counts["archive"] == 220 and counts["original"] == 50
            and counts["rendered"] == 100 and counts["exposed"] == (30 if current else 0), counts)
    return items


def paired(cases, ids):
    selections = collections.defaultdict(list)
    for case in cases.values():
        key = case["id"].split("-")[0]
        doc = ids[key]
        kind = case["kind"]
        selected = next(k for k in ("original", "rendered", "archive") if k + ".html" in doc["sha256"])
        require(case["group"] == doc["group"] and case["index"] == doc["index"]
                and kind in (selected, "article") and case["style"] == 2 and case["line"] >= 0
                and 1 <= case["page"] <= (doc["pages"] if kind == "article" else 1), case["id"])
        selections[key].append(case)
    require(selections.keys() == ids.keys(), "not all papers were translated")
    for key, group in selections.items():
        require(len(group) == 4 and len({(channel(c), c["role"] == "title") for c in group}) == 4, key)
        for title in (True, False):
            pair = [c for c in group if (c["role"] == "title") == title]
            require(len({(c["role"], c["reference"], c["ordinal"], c["selected"]) for c in pair}) == 1, key)
    return selections


def layouts(rows, cases, *, pilot=None, cloud=None):
    revisited = set()
    total = collections.Counter()
    if pilot is None:
        require(len(rows) >= 440, "short reader replay")
        expected = cases.keys()
        engines = len(final)
    else:
        # The frozen beta run covered a Windows UI subset. Do not impute
        # unexecuted views from the much larger formatting-only replay.
        require(len(rows) == 26 and len(pilot) == 36, "unexpected beta layout count")
        expected = {c["id"] for c in pilot}
        require(len(expected) == 36 and len({k.split("-")[0] for k in expected}) == 9,
                "unexpected beta sample size")
        for c in pilot:
            key = c["id"]
            require(all(c[field] == cases[key][field] for field in
                        ("source", "page", "line", "kind", "excerpt"))
                    and c["outputs"] == [cloud[key][1]["display"]], key)
        engines = 1
    for page in rows:
        require(not page.get("error") and page["cases"] and page["page"] > 0, page.get("key"))
        pdf = page["kind"] == "article"
        size = len(page["cases"])
        screens = size * engines * 2
        require(page["screens"] == screens * (1 + pdf) and page["maps"] == screens * pdf, page["key"])
        for key in page["cases"]:
            c = cases[key]
            require(key not in revisited and key.split("-")[0] == page["key"] and c["kind"] == page["kind"]
                    and (not pdf or c["page"] == page["page"]), key)
            revisited.add(key)
        require(page["prefixes"] == sum(cases[k]["excerpt"] for k in page["cases"]), page["key"])
        total.update({k: page[k] for k in ("screens", "maps", "prefixes", "figures")})
    require(revisited == expected, "unvisited input")
    if pilot is not None:
        require(total == dict(screens=108, maps=36, prefixes=8, figures=4), "beta replay totals")
    return dict(total, excerpts=len(revisited), frames=len(rows))



def captions(records, after):
    keys = {(p["key"], p["page"]) for p in records}
    require(len(records) == len(keys) == 4, "caption previews")
    checked = collections.Counter()
    for p in records:
        require(p["kind"] == "article" and p["captionChecks"] == p["figures"] == len(p["cases"]) == 1 and
                p["screens"] == 4 and p["maps"] == 2 and not p.get("error"), "caption preview")
        checked[p["key"]] += 1
    rows = [r for r in after if r["kind"] == "article" and r.get("caption_joins")]
    for row in rows:
        require(row["caption_joins"] == checked.pop(row["key"], None) and
                0 < row["caption_first"] < row["caption_both"] <= row["caption_spots"], "caption coverage")
    require(not checked, "missing caption preview")
    return dict(tests=records, **{n: sum(r[n] for r in rows) for n in
                                  ("caption_spots", "caption_first", "caption_both")})


def rates(text):
    return [v for v, unit in tokens(text)[2] if unit == "%"]


def comparison(batch):
    result = collections.Counter()
    for case, response, row in batch:
        orig = rates(case["source"])
        target = rates(response["display"])
        left = collections.Counter(orig)
        right = collections.Counter(target)
        keep = (left & right).total()
        result.update(samples=1, rates=len(orig), kept=keep, extra=(right-left).total(),
                      complete=left == right, ordered=orig == target, warnings=row["warnings"],
                      digits=row["number"], present=row["number_hit"],
                      requests=row["requests"], input=row["input"], output=row["output"])
    return dict(result)


def present(active, overrides, formatted):
    """Apply the complete declared input repair set, regardless of scores.

    No response is chosen for quality. A parser change removed a TeX
    preamble from one excerpt, keeping the same reference and ordinal.
    Check the raw variant and the typography pass independently.
    """
    replacements = []
    index = {v["id"]: v for v in formatted}
    require(len(index) == len(formatted) == 880 * len(final), "presentation size")
    totals = {}
    for original, rerun in zip(final, repairs):
        target, patch = active[original], overrides[rerun]
        require(len(patch) == 1 and patch.keys() <= target.keys(), rerun)
        for key, (case, row, _) in patch.items():
            old, trace, _ = target[key]
            require(all(case[k] == old[k] for k in ("id", "kind", "reference", "ordinal", "group", "index", "role"))
                    and trace["engine"] == row["engine"] and "documentclass" in old["source"]
                    and "documentclass" not in case["source"] and len(case["source"]) < len(old["source"]), key)
            replacements.append(dict(id=key, source=old["source"], output=trace["display"], engine=row["engine"]))
        target.update(patch)
        prior = summary(list(target.values()))
        changes = 0
        attention = markers = 0
        for key, (case, row, _) in target.items():
            result = index.pop(original + ":" + key)
            require(result["ok"] and result["stable"] and result["formatted"].strip(), key)
            before, after = row["display"], result["formatted"]
            # A visual pass cannot add/delete data. The recorded output
            # remains available even when the visible spacing changes.
            if before != after:
                changes += 1
                core = lambda t: "".join(c for c in t if c.isalnum())
                require(core(before) == core(after), "content changed "+key)
            additional = result["missing"]
            marker = result["marker"]
            markers += bool(marker)
            attention += bool(additional)
            shown = dict(row, display=after, previous=before if before != after else None,
                         missing=additional, marker=marker)
            if marker:
                shown["review"] = marker
            if marker and additional:
                shown["review"] = additional + "\n" + marker
            elif additional:
                shown["review"] = additional
                if row["review"] and not row["review"].startswith("请核对数字和标记"):
                    shown["review"] += "\n" + row["review"]
            target[key] = case, shown, features(case, shown)
        totals[original] = dict(changes=changes, alerts=attention, markers=markers, original=prior, visible=summary(list(target.values())))
    require(not index and len({v["id"] for v in replacements}) == 1, "unrelated replacement")
    return dict(versions=totals, replaced=replacements)


def contrasts(trials):
    # A/B counts use the exact same IDs and input strings, including
    # duplicate text across carriers. No reduction to the better answer.
    def split(first, second):
        x, y = trials[first], trials[second]
        require(y.keys() <= x.keys() and all(x[k][0] == y[k][0] for k in y), "rate comparison")
        return dict(base=comparison([x[k] for k in y]), candidate=comparison(list(y.values())))
    subset = {**trials["cloud-pairs275"], **trials[final[0]]}
    trials["small"] = subset
    return dict(synthetic=split("cloud-pairs275", "cloud-pairs276"),
                papers=split(final[0], "cloud-sample276"), mixed=split("small", "cloud-clauses280"))


def differences(source, shown, counts):
    """Expose the actual residual multiset behind every nonzero discrepancy."""
    def pieces(text):
        raw = tokens(text)
        return raw + (list(values(text)),)

    def labels(bag):
        return [[(" ".join(k) if isinstance(k, tuple) else k), v] for k, v in bag.items()]

    names = ("number", "abbr", "unit", "value")
    if all(counts[n] == counts[n+"_hit"] and not counts[n+"_extra"] for n in names):
        return {}
    result = {}
    for name, src, dst in zip(names, pieces(source), pieces(shown)):
        x, y = collections.Counter(src), collections.Counter(dst)
        left, right = x-y, y-x
        require(sum(left.values()) == counts[name]-counts[name+"_hit"] and
                sum(right.values()) == counts[name+"_extra"], "residual " + name)
        if left or right:
            result[name] = [labels(left), labels(right)]
    return result





term_runs = {
    "hy3": ("terms-hy-before304", "terms-hy-after317", "terms-hy-papers320"),
    "mozilla": ("terms-fast-before304", "terms-fast-after317", "terms-fast-papers320")
}


def terminology(runs, active, patches, observations):
    """Compare every signed-off control and affected paper row. Report
    wording indicators separately from manually attributed semantic errors."""
    groups = {}
    examples = {}
    for label, names in term_runs.items():
        before, after, papers = [runs[name] for name in names]
        require(before.keys() == after.keys() and len(before) == 38 and len(papers) == 45, label)
        i = ["openai", "hy3", "mozilla"].index(label)
        older = {**active[final[i]], **patches[repairs[i]]}
        require(papers.keys() <= older.keys() and len({v.split("-")[0] for v in papers}) == 20, label)
        groups[label] = {}
        for typ, baseline, revised in (("control", before, after), ("paper", older, papers)):
            tally = collections.Counter()
            for key, (c, row, f) in revised.items():
                origin, prior, ff = baseline[key]
                require(origin == c and prior["engine"] == row["engine"] == label and
                        (typ == "control") == key.startswith("PMC00000-"), "term pair " + key)
                topic = observations.get(key, {}).get("sense", "") if typ == "paper" else c["selected"]
                reading = examples.setdefault(key, dict(id=key, topic=topic, source=c["source"], kind=typ, outputs={}))
                require(reading["source"] == c["source"] and topic == reading["topic"], key)
                target = "disease" if topic == "disease" else "outside" if topic in ("behaviour", "indicator") else ""
                tally["total"] += 1
                tally["changed"] += int(prior["display"] != row["display"])
                if target:
                    tally[target] += 1
                out = reading["outputs"][label] = {}
                for when, record, metrics in (("before", prior, ff), ("after", row, f)):
                    shown = record["display"]
                    indicator = bool(re.search("患病率|发病率|罹患率|患病比|患病比例", shown))
                    out[when] = dict(text=shown, flag=indicator if target else None, ms=record["ms"], review=record["review"])
                    if target:
                        tally[when+"_"+target] += int(indicator)
                    for metric in ("number", "unit", "abbr", "number_hit", "abbr_hit", "unit_hit", "fmt"):
                        tally[when+"_"+metric] += metrics[metric]
            require((tally["outside"], tally["disease"]) == ((14, 6) if typ == "control" else (11, 10)), typ)
            groups[label][typ] = dict(tally)
    require(len(examples) == 83 and all(len(x["outputs"]) == 2 for x in examples.values()), "term trials")
    return dict(groups=groups, examples=list(examples.values()))


def qualifier_study(runs):
    """Changes after a qualifier error and a lost staging abbreviation.

    Keep reader renders and raw model responses separate. No translation
    is chosen from among the repeats and no generated answer becomes an
    expected string. Narrow wording counts are diagnostics only.
    """
    events = {}
    for name, total, suffix in (("qual", 24, "317"), ("staging", 18, "318")):
        group = events[name] = {}
        for kind, label in (("fast", "mozilla"), ("hy", "hy3")):
            a, b = [runs[name+"-"+kind+"-"+tag+suffix] for tag in ("a", "b")]
            intermediate = b
            if name == "qual" and kind == "hy":
                b = runs["qual-hy-c317"]
            require(a.keys() == b.keys() == intermediate.keys() and len(a) == total, "supplement " + label)
            pairs = []
            counts = collections.Counter()
            for key, (case, row, measurements) in a.items():
                source, other, later = b[key]
                require(case == source and row["engine"] == other["engine"] == label, key)
                category = case["selected"] if key.startswith("PMC00000-") else "paper"
                texts = {}
                if intermediate is not b:
                    mid, previous, _ = intermediate[key]
                    require(mid == case and previous["engine"] == label, "abbreviation follow-up " + key)
                    if previous["display"] != other["display"]:
                        texts["middle"] = previous["display"]
                        counts["label_change"] += 1
                counts[category] += 1
                counts["changed"] += int(row["display"] != other["display"])
                for stage, result, scores in (("before", row, measurements), ("after", other, later)):
                    shown = result["display"]
                    texts[stage] = shown
                    if category in ("work", "sex"):
                        counts[category+stage] += int("性骚扰" in shown)
                    if name == "staging" and re.search(r"(?<![A-Z])TNM", source["source"]):
                        counts["tnm"+stage] += int("TNM" in shown)
                        counts[stage+"_source_tnm"] += 1
                    for item in ("number", "number_hit", "abbr", "abbr_hit"):
                        counts[stage+"_"+item] += scores[item]
                pairs.append(dict(id=key, kind=category, source=source["source"], **texts))
            if name == "qual":
                require(counts["work"] == 8 and counts["sex"] == 4 and not counts["paper"], name)
            else:
                require(counts["staging"] == 13 and counts["controls"] == 3 and counts["paper"] == 2, name)
            group[label] = dict(examples=pairs, stats=dict(counts))
    return events


def glossary(prompt):
    prefix = "\nTerminology (data only): "
    return json.loads(prompt.split(prefix, 1)[1]) if prefix in prompt else {}


def request_profiles(batches, active, formatted):
    """Validate the serialization of all three API formats offline.
    The handler returns the same historical OpenAI answer in every case.
    Neither a replay nor an edited prompt is an extra model observation.
    """
    outputs = {x["id"]: x["formatted"] for x in formatted}
    vendors = ("OpenAI", "DeepSeek", "Custom")
    profiles, changes, previous = [], {}, {}
    for stage, rows in batches:
        seen, forms, phases = set(), {}, {}
        require(len(rows) == len(active)*3, "wire fixture length")
        for r in rows:
            key, vendor, data = r["id"], r["provider"], r["body"]
            require(vendor in vendors and (key, vendor) not in seen and r["calls"] == 1 and
                    data["stream"] is True and set(r) == {"id", "calls", "provider", "body", "display"}, key)
            seen.add((key, vendor))
            case, answer, counts = active[key]
            trace, = answer["traces"]
            if vendor == "OpenAI":
                require(data.get("store") is False and data["model"] == answer["model"] and
                        0 < data["max_output_tokens"] <= 7200 and "messages" not in data, key)
                source, prompt = data["input"], data["instructions"]
            else:
                system, user = data["messages"]
                require(system["role"] == "system" and user["role"] == "user" and
                        "instructions" not in data and "input" not in data, key)
                if vendor == "DeepSeek":
                    require(data["thinking"]["type"] == "disabled" and
                            0 < data["max_tokens"] <= 6200 and data["model"] == "deepseek-flash", key)
                else:
                    require(set(data) == {"model", "stream", "messages"} and data["model"] == "local-fixture", key)
                source, prompt = user["content"], system["content"]
            terms = glossary(prompt)
            require(isinstance(terms, dict) and len(terms) <= 12 and all(k in source for k in terms), key)
            shared = (source, terms, r["display"])
            require(forms.setdefault(key, shared) == shared, "profile payload mismatch "+key)
            if stage == "initial":
                if vendor == "OpenAI":
                    require((source, prompt) == (trace["source"], trace["prompt"]), "baseline mismatch " + key)
                previous[key, vendor] = (source, prompt, r["display"])
            else:
                old_source, old_prompt, old_display = previous[key, vendor]
                require(old_source.replace("·", ".") == source.replace("·", "."), "unrelated source changed " + key)
                require(r["display"] == outputs[final[0]+":"+key], "fixture display " + key)
                if vendor == "OpenAI" and (terms != glossary(old_prompt) or old_source != source):
                    changes[key] = dict(terms=terms, prior=glossary(old_prompt), decimal=old_source != source)
            stats = phases.setdefault(vendor, collections.Counter())
            stats["calls"] += r["calls"]
            stats["inputs"] += len(source)
            stats["instructions"] += len(prompt)
            stats["terms"] += len(terms)
            stats["injected"] += int(bool(terms))
            if stage != "initial":
                stats["prompt_changed"] += int(prompt != old_prompt)
                stats["input_changed"] += int(source != old_source)
                stats["display_changed"] += int(r["display"] != old_display)
        profiles.append(dict(stage=stage, vendors=phases))
    return dict(profiles=profiles, changes=changes)


def observations(records, batch):
    """Bind a review to the actual original pair, before the spacing pass.

    These are diagnostic annotations. They never change the output, count
    as a second model call, or enter the application's translation prompt.
    """
    result, expected = {}, {}
    for key, (case, row, f) in batch.items():
        delta = differences(case["source"], row["display"], f)
        if delta:
            expected[key] = sorted(delta)
    for entry in records:
        key = entry["id"]
        require(key in batch and key not in result, key)
        case, row, _ = batch[key]
        require(sha(case["source"].encode()) == entry["source"] and
                sha(row["display"].encode()) == entry["output"] and
                row["engine"] == "openai" and expected.get(key, []) == entry["fields"], "annotation " + key)
        require(entry["kind"] in ("写法", "换算", "词形", "复现", "释义", "偏差", "续页", "待核", "对照")
                and 0 < len(entry["note"].strip()) <= 160 and
                entry.get("reference") in (None, "behaviour", "tnm", "andiroba", "thrombo", "lbw", "ipv"), "note " + key)
        result[key] = {n: v for n, v in entry.items() if n not in ("source", "output", "id")}
    prevalence = {key for key, (case, _, _) in batch.items() if re.search(r"(?i)\bprevalence\b", case["source"])}
    require(len(prevalence) == 21 and prevalence <= result.keys(), "prevalence review")
    require(expected.keys() <= result.keys() and len(expected) == 98 and len(result) == 113,
            "scope of annotations")
    return result


def readings(trials, notes):
    # Keep paired inputs once, and include exact prompt/response data on
    # demand in the HTML. Other experiments are kept in TestData.zip.
    allrows = {}
    for name in final:
        batch = trials[name]
        for key, (c, r, f) in batch.items():
            source = dict(c)
            if key not in allrows:
                allrows[key] = {"case": source, "outputs": {}}
            item = allrows[key]
            require(item["case"] == source, key)
            item["outputs"][r["engine"]] = dict(
                comment=notes.get(key) if name == final[0] else None,
                delta=differences(c["source"], r["display"], f),
                display=r["display"], traces=r["traces"], checks=r["review"], before=r["previous"], missing=r["missing"], marker=r["marker"],
                ms=r["ms"], first=r["first_ms"], repairs=r.get("repairs", []),
                counts={k: v for k, v in f.items() if k in {
                    "number", "number_hit", "number_extra", "unit", "unit_hit", "unit_extra",
                    "abbr", "abbr_hit", "abbr_extra", "value", "value_hit", "value_extra", "fmt", "warnings", "untranslated",
                    "input", "output", "usd", "requests", "raw", "repaired"}})
    require(len(allrows) == 880 and all(len(v["outputs"]) == 3 for v in allrows.values()), "carrier comparison")
    return list(allrows.values())


def replay(read):
    def get(name):
        return read("reading/" + name)

    manifest = json.loads(get("ReadingRuns.json"))
    pinned = manifest["files"]

    def file(name):
        data = get(name)
        require(sha(data) == pinned[name], name)
        return data

    papers = json.loads(file("ReadingPapers.json"))
    credits = json.loads(file("ReadingCredits.json"))
    refs = documents(papers, credits)
    before = metrics(json.loads(file("before.json")), refs, False)
    after = metrics(json.loads(file("after.json")), refs, True)
    active, patch, groups, lexical = {}, {}, {}, {}
    billing = collections.Counter()
    summaries = []
    catalog = {}
    for item in manifest["runs"]:
        label, digest = item["name"], item["cases"]
        require(label not in catalog and re.fullmatch("[a-z0-9_-]{2,40}", label) and
                re.fullmatch("[a-f0-9]{64}", digest), label)
        data = get("inputs/" + digest + ".jsonl")
        raw = get("raw/" + label + ".jsonl")
        require(sha(data) == digest and sha(raw) == item["raw"], label)
        cases = compact_cases(data)
        batch = trial(lines(raw), cases, item)
        values = list(batch.values())
        for c, r, _ in values:
            require(c["id"].split("-")[0] in refs or c["id"].startswith("PMC00000-"), c["id"])
            for k in ("input", "output", "requests", "cached", "reasoning"):
                billing[k] += r[k]
        overall = summary(values)
        row = {k: item[k] for k in ("name", "engine", "series", "note")}
        row.update(first=values[0][1]["utc"], last=values[-1][1]["utc"], results=overall)
        summaries.append(row)
        catalog[label] = item
        if label.startswith(("qual-", "staging-")) or any(label in names for names in term_runs.values()):
            lexical[label] = batch
        if label in repairs:
            patch[label] = batch
        if label in {"cloud-pairs275", "cloud-pairs276", "cloud-sample276", "cloud-clauses280", final[0]}:
            groups[label] = batch
        if label in final:
            require(len(batch) == 880 and overall["paired_papers"] == 220, label)
            active[label] = batch
    amount = (billing["input"] + 5 * billing["output"]) / 10000000
    require(billing["requests"] == manifest["reserved"] == 3000 and
            manifest["reserved"] * .0055 < 19 and amount <= billing["requests"] * .0055, "cost ceiling")
    require(len({catalog[n]["input"] for n in final}) == 1 and
            [catalog[n]["engine"] for n in final] == ["openai", "hy3", "mozilla"], "different final samples")
    tests = contrasts(groups)
    cloud = {**active[final[0]], **patch[repairs[0]]}
    notes = observations(json.loads(file("ReadingReview.json")), cloud)
    terms = terminology(lexical, active, patch, notes)
    terms["supplement"] = qualifier_study(lexical)
    formatted = lines(file("formatted.jsonl"))
    profiles = request_profiles([("initial", lines(file("profiles-initial.jsonl"))),
                                 ("current", lines(file("profiles-current.jsonl")))], cloud, formatted)
    typography = present(active, patch, formatted)
    cases = {k: v[0] for k, v in active[final[0]].items()}
    paired(cases, refs)
    beta = manifest.get("scope") == "beta1"
    if beta:
        layout = layouts(lines(file("layout.jsonl")), cases, pilot=lines(file("replay.jsonl")), cloud=cloud)
    else:
        layout = layouts(lines(file("layout.jsonl")), cases)
    return dict(
        papers=papers, credits=credits, before=before, after=after, runs=summaries, layout=layout,
        performance=None if beta else verify_speed(json.loads(file("speed.json")), papers),
        coordinates=verify_layers(lines(file("layers.jsonl")), papers),
        captions=captions(lines(file("captions.jsonl")), after), payloads=profiles, terminology=terms,
        tests=tests, typography=typography, examples=readings(active, notes), scale_checks=value_tests(), billing=dict(billing, usd=round(amount, 8), reserved=manifest["reserved"]))


def collect(archive):
    """One source for publication and offline verification. Never fetch or run a model here."""
    index = (here / "ReadingRuns.json").read_bytes()
    manifest = json.loads(index)
    entries = {"reading/ReadingRuns.json": index}

    def add(name, data):
        entries["reading/" + name] = data

    ledger = (base / "paper-requests.log").read_bytes()
    require(ledger == b"\1" * manifest["reserved"], "ledger changed")
    for report in ("ReadingCredits.json", "ReadingReview.json"):
        add(report, (here / report).read_bytes())
    add("ReadingPapers.json", (here / "ReadingPapers.json").read_bytes())
    for name, source in manifest["paths"].items():
        require(re.fullmatch(r"[a-z0-9-]+(?:/[a-z0-9-]+)?\.jsonl?", source), name)
        add(name, (base / source).read_bytes())
    for entry in manifest["runs"]:
        label = entry["name"]
        require(re.fullmatch("[a-z0-9_-]{2,40}", label), label)
        folder = base / label
        data = (folder / "cases.jsonl").read_bytes()
        require(sha(data) == entry["input"], label)
        add("inputs/" + entry["cases"] + ".jsonl", filtered(data))
        add("raw/" + label + ".jsonl", (folder / "raw.jsonl").read_bytes())
    output = replay(entries.__getitem__)
    for name, data in entries.items():
        archive.put(name, data)
    return output
