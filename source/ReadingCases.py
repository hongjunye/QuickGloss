"""Select paired excerpts by their position in the open-access article.

Input is the actual QuickGloss output, not a transcription of the JATS paper.
The XML anchors the same title and paragraph across both carriers. This
script never sends a request. Review cases.jsonl before approving a live run.
"""
from __future__ import annotations

import argparse
import collections
import hashlib
import json
import re
from pathlib import Path

from ReadingScore import base, load_pages, normalize, spots, spans, truth

# Different blocks by paper order, independent of model outputs.
roles = ("abstract", "body", "numeric", "figure", "abstract",
         "body", "numeric", "abstract", "body", "numeric")
# Stick to public context, results and interpretation rather than protocols,
# identifying contact details, prompts, URLs or damaged text layers.
outside = re.compile(
    r"[\x00-\x08\x0b-\x1f\ufffd]|@|https?://|www\.|(?:^|\b)(?:patients?' (?:names?|address)|"
    r"phone number|consent form|ignore (?:all|the|previous)|system prompt|"
    r"protocols?|procedures?|incubat\w*|reagent\w*|transfect\w*|plasmid\w*|"
    r"primers?|inocul\w*|knock-?in|centrifug\w*|aliquot\w*|cell cultures?|"
    r"strain\w*|oligonucleotides?|viral vectors?|gRNAs?|lysate\w*|"
    r"cocktail|biosafety|electroporat\w*|bacterial growth|synthesi[zs]\w*|PCR|"
    r"inject(?:ed|ing)|knockdown|lysis buffer|immunoprecipitat\w*|dilut(?:ed|ions?)|"
    r"mutagen\w*|titer\w*|homogeniz\w*|cell suspensions?|infection assays?|"
    r"sterili[zs]\w*|grown in|sequencing library|was cultured|were cultured|"
    r"was cloned|were cloned|pathogenic\w*|virulence|lentivir\w*)\b", re.I)
numbered = re.compile(r"\b\d+(?:[.,]\d+)?(?:\s*%|\s*(?:years?|months?|days?|mg|mL|kg|mm|h)\b)|\bCI\b|\bp\s*[<=>]")


def page_rows(folder, key, kind):
    name = kind + (".pdf" if kind == "article" else ".html")
    pages = load_pages(folder / (key + "-" + name + ".jsonl"))
    if not pages or any(p.get("error") for p in pages):
        raise ValueError((key, kind))
    return [(pg["page"], i, r, pg["rows"]) for pg in pages for i, r in enumerate(pg["rows"])]


def snippet(text, cap=820):
    # Use a prefix of the actual row. Never invent terminal punctuation,
    # join words or replace the model input with the reference string.
    if len(text) <= cap:
        return text
    ends = list(re.finditer(r"""[.?!]["’”)]?(?=\s+[A-Z])""", text[:cap + 1]))
    if ends and ends[-1].end() >= 90:
        return text[:ends[-1].end()]
    return text if len(text) <= 1120 else ""


def best_row(points, indices, rows, role):
    hits = collections.Counter(indices[w][0] for w in points if indices.get(w) is not None)
    for idx, count in hits.most_common(3):
        row = rows[idx][2]
        fragment = snippet(row["source"].strip())
        if row["kind"] == "table" or len(fragment) < (18 if role == "title" else 66) or outside.search(fragment):
            continue
        comp = normalize(fragment)
        if len(comp) < 15 or len(re.findall("[a-zA-Z]", fragment)) < len(fragment) * .46:
            continue
        # The largest PDF fragment can be the second half of a long
        # abstract on the next page. Anchor within the opening clause
        # before selecting a pair of visible *prefixes* for translation.
        if not any(w in comp for w in points[:8]):
            continue
        score = sum(w in comp for w in points[:140]) / max(1, min(140, len(points), len(comp) / 7))
        if score >= .28:
            return min(1., score), idx, fragment
    return None


def pick(anchors, carriers, role):
    if role != "title" and re.search(r"(?i)\b(?:virulence|pathogenicity|resistance genes)\b", anchors["title"][0]):
        # Restrict these records to the first ethics/compliance sentence.
        matches = {}
        for name, rows in carriers.items():
            for idx, (_, _, row, _) in enumerate(rows):
                s = re.split(r"(?<=\.)\s+(?=[A-Z])", row["source"].strip(), 1)[0]
                if len(s) < 380 and re.search(r"(?i)\b(?:regulation|ethics committee)\b", s) and "accordance with" in s:
                    matches[name] = 1., idx, s
                    break
        if len(matches) != len(carriers):
            return None
        return "ethics", "body", -1, matches
    if role == "title":
        # A front-page title is often repeated in the citation block. Only
        # look at opening lines and select the best match to the first words.
        ref = normalize(anchors["title"][0])
        matches = {}
        for name, rows in carriers.items():
            choices = []
            for i, (_, _, row, _) in enumerate(rows[:14]):
                raw = row["source"].strip()
                if re.search(r"[\x00-\x1f\ufffd@]|https?://", raw) or len(raw) > 580 or len(raw) < 10:
                    continue
                current = normalize(raw)
                if current.startswith(ref[:min(14, len(ref))]) or ref[:min(20, len(ref))] in current:
                    overlap = sum(w in current for w in spots(ref)) / max(1, len(list(spots(ref))))
                    choices.append((overlap + .22 * row["heading"] - .02 * i, overlap, i, raw))
            if not choices:
                return None
            _, score, idx, text = max(choices)
            matches[name] = score, idx, text
        return role, role, 0, matches
    indexes = {name: spans([normalize(r[2]["source"]) for r in rows]) for name, rows in carriers.items()}
    for target in dict.fromkeys((role, "abstract", "body", "figure")):
        pool = ("abstract", "body") if target == "numeric" else (target,)
        ranked = []
        for part in pool:
            for num, text in enumerate(anchors[part]):
                points = list(spots(normalize(text)))
                if len(points) < (1 if part == "title" else 6):
                    continue
                matches = {name: best_row(points, indexes[name], rows, part) for name, rows in carriers.items()}
                if any(row is None for row in matches.values()):
                    continue
                if target == "numeric" and not all(numbered.search(x[2]) for x in matches.values()):
                    continue
                lengths = [len(x[2]) for x in matches.values()]
                if part != "title" and max(lengths) > min(lengths) * 2.2:
                    continue
                quality = min(x[0] for x in matches.values())
                size = max(lengths)
                measure = min(4, min(len(numbered.findall(x[2])) for x in matches.values()))
                balance = min(lengths) / size
                score = (quality + .13 * balance - abs(size - 390) / 2000 - num * .001
                         + (.055 if target == "numeric" else .014) * measure)
                ranked.append((score, num, part, matches))
        if ranked:
            _, num, part, chosen = max(ranked, key=lambda v: v[0])
            return target, part, num, chosen
        if role == "title":
            break
    return None


def paired(work, pdf, html, numbers=range(1, 11), groups=None, both=True):
    papers = work / "reading-pairs"
    members = json.loads((papers / "set3.json").read_bytes())
    for group, keys in members.items():
        if groups and group not in groups:
            continue
        for i, key in enumerate(keys):
            if i + 1 not in numbers:
                continue
            site = next(k for k in ("original", "rendered", "archive") if (papers / key / (k + ".html")).exists())
            carriers = {"html": page_rows(html, key, site), "pdf": page_rows(pdf, key, "article")}
            anchors = truth(papers / key / "article.xml")
            for role in (("title", roles[i]) if both else (roles[i],)):
                result = pick(anchors, carriers, role)
                if not result:
                    raise ValueError(f"Review selection for {group} {key} {role}")
                target, part, ordinal, matches = result
                for name, rows in carriers.items():
                    score, idx, source = matches[name]
                    page, line, row, within = rows[idx]
                    a = max(0, line - 2)
                    near = [r["source"][:1390] for r in within[a:line+3]]
                    if target == "ethics":
                        near, a = [source], line
                    yield dict(id=f"{key}-{name}-{role}", group=group, index=i+1, kind=site if name == "html" else "article",
                               role=role, selected=target, reference=part, ordinal=ordinal, page=page, line=line, match=round(score, 3),
                               source=source, excerpt=(source != row["source"].strip()), heading=row["heading"], figure=row["kind"] == "figure",
                               position=line-a, near=near, style=2,
                               **({"math": row["math"]} if row.get("math") and source == row["source"] else {}))


def math_cases(work, html, protect=True):
    """Compare the same visible prose with and without preserved MathML offsets."""
    papers = work / "reading-pairs"
    groups = json.loads((papers / "set3.json").read_bytes())
    # Predeclared open math, physics and materials papers. Keep captions,
    # excerpts of broken paragraphs and extremely long expressions separate.
    for group, pos, cap in (("aaas", 0, 10), ("aaas", 2, 8), ("aaas", 5, 4),
                            ("acs", 6, 2), ("f1000", 0, 8)):
        key = groups[group][pos]
        site = "original" if (papers / key / "original.html").exists() else "rendered"
        origin = json.loads((papers / key / "article.json").read_bytes())["access"]
        if origin["license_code"] != "CC BY" or origin["is_retracted"]:
            raise ValueError(key)
        n = 0
        for page, line, row, _ in page_rows(html, key, site):
            source = row["source"]
            runs = row.get("math")
            if (not runs or row["kind"] != "text" or row["heading"] or not 58 <= len(source) <= 600
                    or len(source)-sum(runs[1::2]) < 30):
                continue
            n += 1
            yield dict(id=f"{key}-inline-{n:02}", group=group, index=pos+1, kind=site,
                       role="body", selected="math", reference="body", ordinal=n, page=page, line=line,
                       source=source, heading=False, figure=False, near=[source], position=0, style=2, excerpt=False,
                       math=runs, original_runs=runs, mask=protect)
            if n == cap:
                break


def save(folder, items):
    items = list(items)
    if len({c["id"] for c in items}) != len(items):
        raise ValueError("duplicate session key")
    content = "".join(json.dumps(c, ensure_ascii=False) + "\n" for c in items).encode()
    folder.mkdir(exist_ok=False)
    (folder / "cases.jsonl").write_bytes(content)
    print(folder.name, len(items), "rows", hashlib.sha256(content).hexdigest())
    print(collections.Counter(c["kind"] for c in items), collections.Counter(c["selected"] for c in items))


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--pdf", required=True)
    ap.add_argument("--html", required=True)
    ap.add_argument("--name", required=True)
    ap.add_argument("--number", nargs="+", type=int, default=range(1, 11))
    ap.add_argument("--group", nargs="+")
    ap.add_argument("--prose-only", action="store_true")
    args = ap.parse_args()
    if not re.fullmatch("[a-z0-9_-]{3,48}", args.name):
        ap.error("Invalid round")
    save(base / args.name, paired(base, base / args.pdf, base / args.html,
                                  args.number, args.group, not args.prose_only))


if __name__ == "__main__":
    main()
