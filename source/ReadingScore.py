"""Evaluate QuickGloss reading results against independent NLM JATS structure.

No API, model, clipboard or display access. Keep original texts and per-row
debugging in the local working directory. The summary contains no article text.
"""
from __future__ import annotations

import argparse
import bisect
import collections
import json
import re
import unicodedata
from pathlib import Path

from lxml import etree as ET

base = Path(__file__).resolve().parent / "lib" / "140"
WIDTH = 23
STRIDE = 7
variants = ("article", "archive", "original", "rendered")
choices = variants + ("exposed",)


def normalize(value):
    """Compare letters regardless of word wrapping, citations or ligatures.

    Numbers, punctuation and symbols are deliberately outside this metric.
    Their preservation must be measured separately.
    """
    return re.sub(r"[\W\d_]+", "", unicodedata.normalize("NFKC", value or "").casefold())


def spots(value):
    end = len(value) - WIDTH
    if end < 0:
        return
    for i in range(0, end + 1, STRIDE):
        yield value[i:i + WIDTH]
    if end % STRIDE:
        yield value[-WIDTH:]


def content(node):
    if node is None:
        return ""
    # Exclude floats embedded in paragraphs and author-year citation inline
    # references. Keep visible words in links and words split by markup.
    def inside(n):
        if not isinstance(n.tag, str):
            return
        if n.text:
            yield n.text
        for child in n:
            if child.tag not in ("fig", "fig-group", "table-wrap", "table-wrap-group",
                                 "supplementary-material", "fn", "graphic", "alt-text",
                                 "tex-math", "inline-formula", "disp-formula", "boxed-text", "list") and not (
                    child.tag == "xref" and child.get("ref-type") in ("bibr", "fn")):
                yield from inside(child)
            if child.tail:
                yield child.tail

    return "".join(inside(node)).strip()


def paragraphs(nodes):
    """Read parent prose, inserted list/quotes, then the parent tail in document order."""
    members = set(nodes)

    def chunks(n):
        if n.text:
            yield n.text
        for child in n:
            if child in members:
                yield None
                yield from chunks(child)
                yield None
            elif isinstance(child.tag, str) and child.tag not in (
                    "fig", "fig-group", "table-wrap", "table-wrap-group", "supplementary-material",
                    "fn", "graphic", "alt-text", "tex-math", "inline-formula", "disp-formula") and not (
                    child.tag == "xref" and child.get("ref-type") in ("bibr", "fn")):
                if child.tag in ("boxed-text", "list", "disp-quote", "statement"):
                    children = [p for p in child.iterdescendants("p") if p in members]
                    # Traverse item paragraphs only. Labels, titles and
                    # section numbers are scored separately from prose.
                    if children:
                        yield None
                        for paragraph in paragraphs(children):
                            yield paragraph
                            yield None
                    elif child.tag in ("disp-quote", "statement"):
                        yield content(child)
                else:
                    yield from chunks(child)
            if child.tail:
                yield child.tail

    for node in nodes:
        if any(p in members for p in node.iterancestors("p")):
            continue
        if node.find(".//p") is None:
            yield content(node)
            continue
        words = []
        for token in chunks(node):
            if token is None:
                text = "".join(words).strip()
                if text:
                    yield text
                words = []
            else:
                words.append(token)
        if words and (text := "".join(words).strip()):
            yield text


def truth(path):
    doc = ET.parse(str(path), ET.XMLParser(no_network=True, resolve_entities=False))
    b = "not(ancestor::fig or ancestor::table-wrap or ancestor::fn or ancestor::supplementary-material or ancestor::caption)"
    paths = {
        "title": "/article/front/article-meta/title-group/article-title",
        "abstract": "/article/front/article-meta/abstract[not(@abstract-type)]//p[" + b + "]",
        "body": "/article/body//p[" + b + "]",
        "figure": "/article/body//fig/caption|/article/floats-group//fig/caption",
        "table": "/article/body//table-wrap/caption|/article/floats-group//table-wrap/caption",
        "headings": "/article/body//sec/title",
        "references": "/article/back//ref//article-title",
    }
    result = {}
    for key, xpath in paths.items():
        nodes = doc.xpath(xpath)
        result[key] = list(paragraphs(nodes)) if key in ("abstract", "body") else [content(n) for n in nodes]
    return result


def spans(rows):
    """Return only unique positions. Repeated text cannot pinpoint a row."""
    by_word = {}
    for n, row in enumerate(rows):
        for i in range(len(row) - WIDTH + 1):
            key = row[i:i + WIDTH]
            if key in by_word:
                by_word[key] = None
            else:
                by_word[key] = (n, i)
    return by_word


def ordered(points):
    """Length of the strict longest increasing subsequence of source offsets."""
    ends = []
    for x in points:
        at = bisect.bisect_left(ends, x)
        if at == len(ends):
            ends.append(x)
        else:
            ends[at] = x
    return len(ends)



def clean_cell(text):
    text = unicodedata.normalize("NFKC", text or "")
    return "".join(text.replace("−", "-").split())


def label_id(label, kind):
    pattern = r"(?:fig(?:ure)?\.?|图)" if kind == "figure" else r"(?:tab(?:le)?\.?|表)"
    m = re.match(r"(?i)^\s*(?:(supplementary|supplemental|补充)\s*)?" + pattern +
                 r"\s*([A-Z]?\d{1,3}[a-z]?)(?=\W|$)", label or "")
    if m:
        value = m[2].upper()
        return "S" + value if m[1] and value[0].isdigit() else value


def expected_cells(table):
    """JATS grid coordinates of nonempty cells, accounting for row/col spans."""
    occupied, cells = {}, {}
    rows = table.xpath("./tr|./thead/tr|./tbody/tr|./tfoot/tr")
    for i, tr in enumerate(rows):
        j = 0
        for node in tr.xpath("./th|./td"):
            while occupied.get(j, -1) >= i:
                j += 1
            try:
                h, w = int(node.get("rowspan", "1")), int(node.get("colspan", "1"))
            except ValueError:
                return {}
            if min(h, w) < 1 or max(h, w) > 1000 or j + w > 1000:
                return {}
            val = clean_cell("".join(node.itertext()))
            if val:
                cells[i, j] = val
            for col in range(j, j + w):
                occupied[col] = i + h - 1
            j += w
    return cells


def structures(path):
    doc = ET.parse(str(path), ET.XMLParser(no_network=True, resolve_entities=False))
    labels, grids, grouped = {}, {}, {}
    for part, tag in (("figure", "fig"), ("table", "table-wrap")):
        nodes = doc.xpath(f"/article/body//{tag}|/article/floats-group//{tag}")
        names = []
        for node in nodes:
            code = label_id(content(node.find("label")), part)
            names.extend(code for _ in node.findall("caption"))
            tables = node.xpath("./table|./alternatives/table") if part == "table" else []
            if code and len(tables) > 1:
                # Multiple tables under one caption are a separate test.
                multiple = [expected_cells(t) for t in tables]
                if all(multiple) and code not in grouped:
                    grouped[code] = multiple
                else:
                    grouped[code] = []
            if code and len(tables) == 1:
                # Repeated table IDs are ambiguous and cannot be scored.
                grids[code] = expected_cells(tables[0]) if code not in grids else {}
        labels[part] = names
    labels["subtables"] = {k: v for k, v in grouped.items() if v and k not in grids}
    return labels, {code: cells for code, cells in grids.items() if cells and code not in grouped}


def check_subtables(groups, rows, stats):
    for label, parts in groups.items():
        found = [r["cells"] for r in rows if r.get("cells") and label_id(r.get("caption"), "table") == label]
        stats["subtable_ref"] += len(parts)
        stats["subcell_ref"] += sum(map(len, parts))
        if len(found) != len(parts):
            continue
        stats["subtable_found"] += len(parts)
        for expected, grid in zip(parts, found):
            actual = {(c["r"], c["c"]): clean_cell(c["text"]) for c in grid}
            correct = sum(actual.get(pos) == val for pos, val in expected.items())
            stats["subcell_position"] += correct
            stats["subtable_full"] += int(correct == len(expected))



def row_differences(reference, actual):
    """Secondary diagnostic only. Keep the strict coordinate score unchanged.

    Count same-address word-internal hyphen variants separately. Then find
    a monotone one-to-one pairing of complete nonempty rows, retaining
    partial credit only at the original coordinates. Offset rows have to
    contain >=2 populated cells and exactly the same column indices and
    text. Never match a single label in a different row. A positive
    difference flags an alignment disagreement for inspection, not which
    of the two editions is correct.
    """
    def signature(cells):
        result = collections.defaultdict(dict)
        for (r, c), value in cells.items():
            if value:
                result[r][c] = re.sub(r"(?<=\w)[‐‑](?=\w)", "-", value)
        return sorted(result.items())

    expected, observed = signature(reference), signature(actual)
    by_position = dict(observed)
    same = {i: sum(by_position.get(i, {}).get(c) == t for c, t in row.items())
            for i, row in expected}
    at_address = sum(same.values())
    if not expected or not observed or at_address == len(reference):
        return at_address, 0
    prior = [0] * (len(observed) + 1)
    for i, row in expected:
        current = [0]
        for k, (j, columns) in enumerate(observed):
            points = same[i] if i == j else len(row) if len(row) >= 2 and row == columns else 0
            current.append(max(current[-1], prior[k + 1], prior[k] + points))
        prior = current
    assert at_address <= prior[-1] <= len(reference)
    return at_address, prior[-1] - at_address


def row_contents(reference, readback, stats):
    """A supplemental measure for differing spans. Keep the same row index.

    Some XML layouts encode a stub as two colspans while the print layout
    draws a single cell. The primary coordinate metric remains unchanged.
    Here only complete, identical nonempty rows get credit, in order.
    """
    def grouped(cells):
        groups = collections.defaultdict(list)
        for (r, c), text in sorted(cells.items()):
            if text:
                groups[r].append(text)
        return groups

    rows, seen = grouped(reference), grouped(readback)
    for i, values in rows.items():
        stats["row_ref"] += 1
        stats["row_equal"] += int(values == seen[i])
        if any(re.search(r"\d", v) for v in values):
            stats["data_row_ref"] += 1
            stats["data_row_equal"] += int(values == seen[i])
    for pos, value in reference.items():
        if re.search(r"\d", value):
            stats["number_cell_ref"] += 1
            stats["number_cell_exact"] += int(readback.get(pos) == value)


def check_grids(grids, rows, stats):
    for name, truth_cells in grids.items():
        found = [row for row in rows if row.get("cells") and
                 label_id(row.get("caption"), "table") == name]
        stats["grid_ref"] += 1
        stats["cell_ref"] += len(truth_cells)
        if not found:
            row_contents(truth_cells, {}, stats)
            continue
        stats["grid_found"] += 1
        stats["cell_available"] += len(truth_cells)
        # Only the first grid can be compared by row and column. A continued
        # grid on a later page may repeat a header or resume mid-row.
        extracted = {(c["r"], c["c"]): clean_cell(c["text"]) for c in found[0]["cells"]}
        stats["cell_position"] += sum(extracted.get(pos) == val for pos, val in truth_cells.items())
        # Additional metric for the explicit "combine continued table"
        # action. Never back-fill missing cells from the expected text.
        combined = found[0].get("joined")
        if combined:
            stats["combined_grids"] += 1
            joined = {(c["r"], c["c"]): clean_cell(c["text"]) for c in combined}
            stats["joined_gain"] += sum(joined.get(pos) == val for pos, val in truth_cells.items()) - sum(
                extracted.get(pos) == val for pos, val in truth_cells.items())
        else:
            joined = extracted
        matched = sum(joined.get(pos) == val for pos, val in truth_cells.items())
        row_contents(truth_cells, joined, stats)
        stats["combined_position"] += matched
        with_hyphens, offset = row_differences(truth_cells, joined)
        stats["only_hyphen"] += with_hyphens - matched
        stats["shifted_row_gain"] += offset
        stats["shifted_grids"] += int(offset > 0)
        stats["combined_full"] += int(all(joined.get(pos) == val for pos, val in truth_cells.items()))
        visible = collections.Counter(clean_cell(c["text"]) for r in found for c in r["cells"])
        expected = collections.Counter(truth_cells.values())
        stats["cell_present"] += sum((visible & expected).values())
        stats["grid_full"] += int(all(extracted.get(p) == v for p, v in truth_cells.items()))


def links(pages):
    """Indices into flattened physical rows, as linked by the actual reader."""
    previous, start = [], 0
    for page in pages:
        current = page.get("rows", [])
        for i, r in enumerate(current):
            if not r.get("previous"):
                continue
            key = int(r["previous"]) - 1
            if not 0 <= key < len(previous) or r["kind"] != "text" or previous[key]["kind"] != "text":
                raise ValueError("invalid cross-page paragraph")
            yield start - len(previous) + key, start + i
        previous, start = current, start + len(current)


def check_join(a, b, lookup, texts):
    """Near-boundary independent reference matches. Unknowns stay unknown."""
    def nearest(text, last):
        n = len(text) - WIDTH
        pos = range(n, max(-1, n - 65), -1) if last else range(0, min(65, n + 1))
        for j in pos:
            where = lookup.get(text[j:j+WIDTH])
            if where:
                return where[0], where[1] + (WIDTH if last else 0), n-j if last else j

    x, y = nearest(a, True), nearest(b, False)
    if x and y:
        if x[0] != y[0]:
            return "different"
        if abs(y[1] - x[1] - x[2] - y[2]) > 12:
            return "gap"
        return "continuous"
    if min(len(a), len(b)) >= 5 and any(a[-14:] + b[:14] in z for z in texts):
        return "continuous"
    return "unknown"


def check_links(expected, src, pairs, diagnostics=None):
    links_found = collections.Counter()
    nearby = collections.defaultdict(list)
    if not pairs:
        return nearby, links_found
    texts = [normalize(text) for name in ("body", "abstract", "figure", "table", "headings", "references")
             for text in expected[name]]
    ref = spans(texts)
    for left, right in pairs:
        state = check_join(src[left], src[right], ref, texts)
        links_found["links"] += 1
        links_found["links_" + state] += 1
        pair = src[left] + src[right]
        nearby[left].append(pair)
        nearby[right].append(pair)
        if diagnostics is not None:
            diagnostics.append((left, right, state))
    return nearby, links_found



def check_captions(expected, pages, labels, counts):
    """Keep explicit caption joins separate from ordinary prose alignment."""
    for upper, lower in zip(pages, pages[1:]):
        current, prior = lower.get("rows", []), upper.get("rows", [])
        for row in current:
            if not row.get("captionJoin"):
                continue
            first = int(row["captionFrom"]) - 1
            if first < 0 or first >= len(prior) or prior[first]["kind"] != "figure":
                raise ValueError("invalid cross-page figure")
            head, combined = prior[first], row["captionJoin"]
            code = label_id(head["caption"], "figure")
            if not code or code != label_id(combined, "figure"):
                raise ValueError("caption identity changed")
            counts["caption_joins"] += 1
            if labels.get("figure", []).count(code) != 1:
                continue
            n = labels["figure"].index(code)
            reference = list(spots(normalize(expected["figure"][n])))
            start, joined = normalize(head["source"]), normalize(combined)
            counts["caption_spots"] += len(reference)
            counts["caption_first"] += sum(t in start for t in reference)
            counts["caption_both"] += sum(t in joined for t in reference)


def evaluate(expected, pages, details=None, layout=None, diagnostics=None):
    rows = [row for pg in pages for row in pg.get("rows", [])]
    src = [normalize(r.get("source")) for r in rows]
    types = [r["kind"] for r in rows]
    index = spans(src)
    points = []
    measurement = dict(
        load=sum(p.get("load", 0) or 0 for p in pages),
        ms=sum(p["ms"] for p in pages),
        worst=max((p["ms"] for p in pages), default=0),
        errors=sum(bool(p.get("error")) for p in pages),
        pages=len(pages), rows=len(rows), headings=sum(bool(x["heading"]) for x in rows),
        **collections.Counter(types),
    )
    reading = [normalize(text) for text in expected["body"]]
    repetitions = collections.Counter(s for text in reading for s in spots(text))
    nearby, stats = check_links(expected, src, list(links(pages)), diagnostics)
    labels, grids = layout or ({}, {})
    check_captions(expected, pages, labels, stats)
    check_grids(grids, rows, stats)
    check_subtables(labels.get('subtables', {}), rows, stats)
    for part, texts in expected.items():
        for n, text in enumerate(texts):
            comp = normalize(text)
            if len(comp) < WIDTH:
                continue
            sample = list(spots(comp))
            counts = collections.Counter()
            seen = 0
            attached = 0
            for w in sample:
                if w not in index:
                    continue
                seen += 1
                pos = index[w]
                if pos is None:
                    continue
                i = pos[0]
                counts[i] += 1
                if part == "body" and repetitions[w] == 1:
                    points.append(pos)
                if (part == "figure" and types[i] == "figure") or (
                        part == "table" and types[i] in ("table", "table-image")):
                    attached += 1
            stats[part + "_total"] += len(sample)
            stats[part + "_hit"] += seen
            stats[part + "_count"] += 1
            full = seen >= len(sample) * .9
            stats[part + "_full"] += int(full)
            if part in ("figure", "table"):
                allowed = ("figure",) if part == "figure" else ("table", "table-image")
                if attached < len(sample) * .6:
                    attached = sum(any(w in src[i] for i in counts if types[i] in allowed)
                                   for w in sample)
                stats[part + "_attached"] += int(attached >= len(sample) * .6)
                if part in labels and labels[part][n]:
                    stats[part + "_label_count"] += 1
                    eligible = [i for i in counts if types[i] in allowed and
                                label_id(rows[i].get("caption"), part) == labels[part][n]]
                    match = sum(any(w in src[i] for i in eligible) for w in sample)
                    stats[part + "_label_match"] += int(match >= len(sample) * .6)
            matches = counts.most_common(1)
            best, hits = matches[0] if matches else (None, 0)
            # Repeated phrases also count when they occur in the very same
            # passage. Only unique spans are allowed to establish order.
            if best is not None:
                hits = sum(w in src[best] for w in sample)
            aligned = best is not None and hits >= .85 * len(sample) and (
                len(src[best]) <= 1.25 * len(comp) + 24) and types[best] == "text"
            if part == "body":
                stats["aligned"] += int(aligned)
                connected = aligned or any(len(text) <= 1.25 * len(comp) + 24 and
                                           sum(w in text for w in sample) >= .85 * len(sample)
                                           for i in counts for text in nearby.get(i, ()))
                stats["linked_aligned"] += int(connected)
                stats["lost"] += int(seen == 0)
                stats["fragmented"] += int(full and hits < .85 * len(sample))
                stats["merged"] += int(full and hits >= .85 * len(sample) and not aligned)
                stats["misplaced"] += int(best is not None and types[best] != "text")
            if details is not None:
                details.append((part, n, seen, len(sample), aligned, best, counts))
    stats["points"] = len(points)
    stats["monotone"] = ordered(points)
    stats["out_of_order"] = len(points) - stats["monotone"]

    # This signal identifies likely unrelated material, not proof of a wrong
    # row. It skips short fragments. Legitimate front matter or unannotated
    # bibliography items can also lack a matching sequence.
    source = "".join(normalize(t) for p in ("title", "abstract", "body", "figure",
                                            "table", "headings", "references") for t in expected[p])
    # A single letter sequence set is much cheaper than repeated large scans.
    signals = {source[i:i + WIDTH] for i in range(max(0, len(source) - WIDTH + 1))}
    title = normalize(expected["title"][0]) if expected["title"] else ""
    stats["title_copies"] = sum(bool(title) and title in s for s in src)
    stats["title_first"] = int(bool(title and src) and title[:min(len(title), WIDTH)] in src[0])
    for i, s in enumerate(src):
        if types[i] == "text" and len(s) >= WIDTH and not any(t in signals for t in spots(s)):
            stats["unmatched_rows"] += 1
            stats["unmatched_letters"] += len(s)
        if types[i] == "text" and len(s) > 2600:
            stats["overlong"] += 1
    measurement.update(stats)
    return measurement


def load_pages(file):
    return [json.loads(s) for s in file.read_text("utf-8-sig").split("\n") if s.strip()]


def observations(root, paths, kinds=variants, groups=None, numbered=None):
    members = json.loads((root / "set3.json").read_bytes())
    for group, keys in members.items():
        if groups and group not in groups:
            continue
        for idx, key in enumerate(keys):
            if numbered and idx + 1 not in numbered:
                continue
            ref = truth(root / key / "article.xml")
            layout = structures(root / key / "article.xml")
            meta = json.loads((root / key / "article.json").read_bytes())
            for kind in kinds:
                file = kind + (".pdf" if kind == "article" else ".html")
                if not (root / key / file).exists():
                    if kind in ("article", "archive"):
                        raise FileNotFoundError(key + "-" + file)
                    continue
                src = paths[kind] / (key + "-" + file + ".jsonl")
                pages = load_pages(src)
                if not pages or len(pages) != (meta["pages"] if kind == "article" else 1):
                    raise ValueError("Incomplete run for " + key + "-" + file)
                results = evaluate(ref, pages, layout=layout)
                yield dict(key=key, publisher=group, number=idx + 1, kind=kind, **results)


def summarize(rows):
    total = collections.Counter()
    for r in rows:
        total.update({k: v for k, v in r.items() if isinstance(v, (float, int))})
    total["docs"] = len(rows)
    return total


def overview(rows, by_group=True):
    print("source        N   body  order aligned linked   abs   fig table bindF bindT  first  lost  extra   sec")
    for g in ([None] + sorted({r["publisher"] for r in rows}) if by_group else [None]):
        sel = [r for r in rows if g is None or r["publisher"] == g]
        z = summarize(sel)
        def pc(a, b):
            return f"{z[a] * 100 / z[b]:>5.1f}" if z[b] else "    -"

        print(f"{g or 'all':11} {len(sel):3} ", pc("body_hit", "body_total"),
              pc("monotone", "points"), " ", pc("aligned", "body_count"), pc("linked_aligned", "body_count"),
              *(pc(s + "_hit", s + "_total") for s in ("abstract", "figure", "table")),
              pc("figure_attached", "figure_count"), pc("table_attached", "table_count"),
              f'{z["title_first"]:5} {z["lost"]:5} {z["unmatched_rows"]:6} {z["ms"]/1000:5.1f}')


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--work", type=Path, default=base)
    ap.add_argument("--input", default="reading-base109", help="Directory name of one isolated C# run")
    ap.add_argument("--kind", nargs="+", choices=choices, default=variants)
    ap.add_argument("--group", nargs="+")
    ap.add_argument("--number", nargs="+", type=int)
    ap.add_argument("--save", type=Path)
    args = ap.parse_args()
    paths = {kind: args.work / args.input for kind in args.kind}
    results = list(observations(args.work / "reading-pairs", paths, args.kind,
                                args.group, args.number))
    if args.save:
        with args.save.open("x", encoding="utf-8") as f:
            json.dump(results, f, ensure_ascii=False, indent=1)
    for kinds in (("article",), ("archive",), ("original", "rendered"), ("exposed",)):
        selected = [r for r in results if r["kind"] in kinds]
        if selected:
            print("/".join(kinds))
            overview(selected)


if __name__ == "__main__":
    main()
