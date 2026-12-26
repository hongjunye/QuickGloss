"""Score unedited paper translations. Surface checks are not semantic ratings."""
from __future__ import annotations

import collections
import hashlib
import json
import math
import re
import statistics
import unicodedata

from pathlib import Path

# Rechecking captured translations alone does not require the XML parser.
base = Path(__file__).resolve().parent / 'lib' / '140'

han = r"\u3400-\u9fff"
nums = re.compile(r"[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?")
caps = re.compile(r"(?<![a-zA-Z0-9])(?:[A-Z][A-Z0-9]{1,12}|[a-z][A-Z]{2,10})(?:-[A-Z0-9]+)*(?![a-zA-Z0-9])")
abbr_skip = set("A AN THE FIG FIGURE FIGURES SCHEME TABLE ABSTRACT RESULTS PURPOSE METHODS CONCLUSIONS "
                "CONCLUSION DESIGN AND OR OF WITH TO BY FOR IN FROM ON AS AT THIS ITS IS ARE NOT NO VS".split())
units = re.compile(r"(?<![\d.])(\d+(?:\.\d+)?)[ \t]*(%|‰|mmHg|mg|kg|ng|μg|μL|mL|dL|mm|cm|nm|km|μm|°C|mM|μM|nM|h|min|ms|Hz)(?![A-Za-z])")
aliases = {"摄氏度": "°C", "毫米汞柱": "mmHg", "毫克": "mg", "千克": "kg", "公斤": "kg", "纳克": "ng",
           "微克": "μg", "微升": "μL", "毫升": "mL", "分升": "dL", "毫米": "mm", "厘米": "cm",
           "纳米": "nm", "公里": "km", "微米": "μm", "小时": "h", "分钟": "min", "毫秒": "ms", "赫兹": "Hz"}


def channel(x):
    return "pdf" if x["kind"] == "article" else "html"


# Do not fuse citations and powers with a preceding decimal when applying
# Unicode compatibility normalization. Do group 3-digit thousands and
# common journal-style decimal points with statistical evidence.
_sup = re.compile("[⁰¹²³⁴⁵⁶⁷⁸⁹]+|[₀-₉]+")
_centre = re.compile(r"(?<![A-Za-z\d.·])(\d{1,6})·(\d{1,5})(?![A-Za-z\d·⁰¹²³⁴⁵⁶⁷⁸⁹]|\.\d)")


def comparable(text):
    def mark(m):
        left, right = text[max(0, m.start()-26):m.start()], text[m.end():m.end()+28]
        if re.match(r"\s*(?:[=×*/^·]|[⁺⁻][⁰¹²³⁴⁵⁶⁷⁸⁹])", right) or re.search(r"(?:[×*/^·]|\d\s*=)\s*$", left):
            return m.group()
        # A printed negative sign and both bounds are part of the
        # confidence interval. Normalize the decimal point only.
        ci = r"(?:\bCI|置信区间|可信区间)"
        if (m[1] == "0" and re.search(r"(?i)(?:\bp[-‐‑ ]?value|p\s*值|\b(?:β|beta|r))\s*[<=>≤≥]\s*[-−–]?\s*$", left)
                or re.search(ci + r"\s*[:：,，=]?\s*[(（\[]?\s*(?:[-−–]?\d{1,6}(?:[.·]\d{1,5})?\s*[,，]\s*)?[-−–]?\s*$", left, re.I)):
            return m[1] + "." + m[2]
        if (re.match(r"\s*(?:[%％‰±]|(?:kg|mg|μg|mmHg|mL|mm|years?|months?)\b)", right)
                or re.search(r"(?i)(?:±|(?:\bp|\bCI|\bOR|\bHR|\bRR|\bSD)\s*[<=>≤≥:,]?)\s*$", left)
                or (re.search(r"(?:\bCI|区间).{0,20}$", left) and re.search("[-–—]| to |至", left + right))):
            return m.group(1) + "." + m.group(2)
        return m.group()

    text = _centre.sub(mark, text or "")
    text = _sup.sub(lambda m: "[" + m[0] + "]", text)
    text = unicodedata.normalize("NFKC", text).replace("−", "-")
    return re.sub(r"(?<![A-Za-z\d.])\d{1,3}(?: \d{3})+(?!\d)", lambda m: m[0].replace(" ", ""), text)


def tokens(text):
    text = comparable(text)
    numbers = [n.replace(",", "") for n in nums.findall(text)]
    symbols = [v for v in caps.findall(text) if v not in abbr_skip]
    for a, b in aliases.items():
        text = text.replace(a, b)
    return numbers, symbols, units.findall(text)


# An additional check alongside the literal digits. Account only for
# explicit decimal scales, e.g. 3.45 million / 345万. Do not turn a
# sign, exponent, percentage, fraction or currency into a guessed value.
_scales = {
    "thousand": 3, "million": 6, "billion": 9, "trillion": 12,
    "万": 4, "十万": 5, "百万": 6, "千万": 7, "亿": 8, "十亿": 9,
    "百亿": 10, "千亿": 11, "万亿": 12,
}
_suffix = re.compile(
    r"[ \t]*(?:(thousand|million|billion|trillion)(?![a-z])|"
    r"(万亿|千亿|百亿|十亿|千万|百万|十万|亿|万)(?!分之|[一二三四五六七八九十百千万亿零〇\d]))", re.I)
# A connective hyphen in a translated label is not a unary sign.
_sign = re.compile(r"(?:^|[\s(\[=<>:;,/〈≤≥~±≈至为是约到于在达第、])[–-]\s*$")
_range = re.compile(r"[\d%]\s+[–-]\s*$")


def values(text):
    """Compare repeated digit values, separately from units and order."""
    text = comparable(text)
    for m in nums.finditer(text):
        number = m[0].replace(",", "")
        whole, _, fraction = number.partition(".")
        suffix = _suffix.match(text, m.end())
        power = _scales[(suffix[1] or suffix[2]).lower()] if suffix else 0
        digits = whole + fraction + "0" * max(0, power - len(fraction))
        midpoint = len(whole) + power
        integer = digits[:midpoint].lstrip("0") or "0"
        tail = digits[midpoint:].rstrip("0")
        prior = text[max(0, m.start()-32):m.start()]
        # Parenthesized labels before a negative decimal often lose
        # their intervening space in Chinese. Keep numbered compounds.
        attached = "." in number and prior.endswith((")-", "]-"))
        prefix = "-" if (attached or _sign.search(prior)) and not _range.search(prior) else ""
        yield prefix + integer + ("." + tail if tail else "")


def value_tests():
    positive = [
        ("P value = 0·045", "P 值 = 0.045"), ("95% CI: −0·14, −0·07", "95% 置信区间：−0.14，−0.07"),
        ("β = –0·028", "β = −0.028"), ("95% CI [0·13, 0·88]", "95% CI [0.13, 0.88]"),
        ("1 – 9", "1 至 9"), ("day –2", "第–2天"), ("at –15 °C", "于–15 °C"), ("4·10⁵", "4·10⁵"),
        (" (x) −0.050", "(x)-0.05"), ("(a)-1", "第1"), ("-2, -4", "-2、-4"),
        ("factor-3", "因子-3"), ("2 - 10", "2至10"), ("−3.6", "为-3.60"),
        ("12.67 million", "1267 万"), ("3.7 billion", "37亿"), ("0.3 trillion", "3000 亿"),
        ("0.15 thousand", "150"), ("−0.00450", "-0.0045"), ("1,209,000", "120.9 万"),
        ("1.8040", "1.804"), ("-1.025 million", "−102.5万"),
        ("1100000000000000000123", "1,100,000,000,000,000,000,123"),
        ("5.5 billion", "5,500,000,000"), ("7.31%", "7.31％"),
    ]
    negative = [
        ("β = –0·028", "β = 0.028"), ("x = 2·3", "x = 2.3"), ("4·10⁵", "4.10⁵"),
        ("P-value = 0·04", "P 值 = 0.4"), ("95% CI [1·2, 2·4]", "95% CI [2.4, 1.2]"),
        ("delta = -3.7", "差值为3.7"), ("mean = -0.006", "平均值为0.006"),
        ("325 million", "325万"), ("0.3 billion", "300万"), ("92", "-92"),
        ("12 million", "12"), ("10万分之1", "100000/1"),
        ("15 millionths", "15000000"), ("0.5 million", "500,001"), ("12", "12, 12"),
    ]
    for same, pairs in ((True, positive), (False, negative)):
        for a, b in pairs:
            if (list(values(a)) == list(values(b))) != same:
                raise ValueError(("Scale check", a, b))
    return len(positive) + len(negative)


def features(case, row):
    source, answer = case["source"], row["display"]
    raw = row["traces"][0]["raw"] if len(row["traces"]) == 1 else ""
    a, b = tokens(source), tokens(answer)
    a += (list(values(source)),)
    b += (list(values(answer)),)
    out = dict(samples=1, requests=row["requests"], ms=row["ms"], input=row["input"],
               output=row["output"], usd=row["usd"], raw=len(row["traces"]), warnings=bool(row["review"]),
               heading=case["heading"], body=not case["heading"], excerpt=case.get("excerpt", False),
               repaired=len(row.get("repairs", [])), changed=bool(raw and raw != answer))
    for name, before, after in zip(("number", "abbr", "unit", "value"), a, b):
        src, tgt = collections.Counter(before), collections.Counter(after)
        out[name] = len(before)
        out[name+"_rows"] = bool(before)
        out[name+"_hit"] = sum((src & tgt).values())
        out[name+"_extra"] = sum((tgt - src).values())
        out[name+"_right"] = bool(before) and not (src - tgt)
        out[name+"_exact"] = bool(before) and src == tgt
    # The paper benchmark is English to Simplified Chinese.
    out["untranslated"] = not re.search("["+han+"]", answer)
    out["wrapper"] = bool(re.search(r"(^|\n)(?:[ \t]*#{1,6} |(?:译文|翻译结果|翻译|Translation)\s*[:：]|[ \t]*\*\*)|<think>|(?:^|\n)\x60\x60\x60", answer))
    out["blank"] = bool(re.search(r"\n[ \t]*\n", answer))
    out["title_stop"] = case["heading"] and not re.search(r"[?!.。！？]$", source) and bool(re.search(r"[。.]$", answer))
    out["ascii"] = bool(re.search("["+han+"][,;:!?](?![0-9])", answer))
    out["han_gap"] = bool(re.search("["+han+"] +["+han+"]", answer))
    out["mixed_width"] = bool(re.search(r"[(][^()（）\n]{0,65}）|（[^()（）\n]{0,65}[)]", answer))
    out["extra_lines"] = answer.count("\n") > source.count("\n")
    out["spacing"] = bool(re.search("["+han+"] +[0-9A-Za-z]|[0-9A-Za-z%] +["+han+"]", answer))
    out["tight"] = bool(re.search("["+han+"][0-9A-Za-z]|[0-9A-Za-z%]["+han+"]", answer))
    # Keep letter boundaries distinct from Arabic numeral conventions.
    out["mixed_spacing"] = out["spacing"] and out["tight"]
    out["joined_letters"] = bool(re.search("["+han+"][A-Za-z]|[A-Za-z]["+han+"]", answer))
    out["template_tail"] = "@" not in source and bool(re.search("@(endsection|endbody|endtranslation)$", answer))
    out["percent_gap"] = bool(re.search(r"\d[ \t]+[%％‰]", answer))
    out["fmt"] = any(out[k] for k in ("wrapper", "blank", "title_stop", "ascii", "han_gap", "mixed_width", "template_tail"))
    m = re.match(r"^(?:fig(?:ure)?\.?)\s*([A-Z]?\d+[a-z]?)(?=\s|[.:：|])", source, re.I)
    out["labelled"] = bool(m and (case["figure"] or case["reference"] == "figure"))
    out["uniform_label"] = bool(out["labelled"] and answer.startswith("图 "+m[1]+"　"))
    out["first_ms"] = row["first_ms"]
    return out


def load(label, work=base, strict=True):
    folder = work / label
    data = (folder / "cases.jsonl").read_bytes()
    sha = hashlib.sha256(data).hexdigest()
    rows = {t["id"]: t for t in (json.loads(line) for line in data.decode("utf8").split("\n") if line)}
    results = {}
    for line in (folder / "raw.jsonl").read_text("utf-8").split("\n"):
        if not line:
            continue
        r = json.loads(line)
        item = r["id"]
        if r["digest"] != sha or item in results or item not in rows or not r["display"].strip():
            raise ValueError((item, label))
        c = rows[item]
        results[item] = (c, r, features(c, r))
    if strict and results.keys() != rows.keys():
        raise ValueError(f"Partial {label}: {len(results)}/{len(rows)}")
    return results


def summary(records):
    combined = collections.Counter()
    keys = {}
    for c, r, f in records:
        combined.update(f)
        keys.setdefault(c["id"].split("-")[0], set()).add(channel(c))
    if not records:
        return {}
    combined.update(papers=len(keys), paired_papers=sum(len(t) == 2 for t in keys.values()))
    for k in ("ms", "first_ms"):
        times = sorted(v[2][k] for v in records if v[2][k] >= 0)
        if times:
            combined[k+"_median"] = round(statistics.median(times), 1)
            combined[k+"_p95"] = round(times[math.ceil(.95 * len(times))-1], 1)
    combined["usd"] = round(combined["usd"], 8)
    return dict(combined)


def print_summary(label, groups=False):
    data = list(load(label).values())
    for group in [None] + (sorted({v[0]["group"] for v in data}) if groups else []):
        sub = [v for v in data if group is None or v[0]["group"] == group]
        s = summary(sub)
        metrics = " ".join(f"{name}={s[name+'_hit']}/{s[name]}(+{s[name+'_extra']})"
                           for name in ("number", "abbr", "unit"))
        print(f"{group or label} rows {s['samples']} {metrics} format={s['fmt']} space={s['mixed_spacing']} "
              f"labels={s['uniform_label']}/{s['labelled']} warnings={s['warnings']} {s['ms_median']}ms USD {s['usd']}")


if __name__ == "__main__":
    import sys
    for name in sys.argv[1:]:
        print_summary(name)
