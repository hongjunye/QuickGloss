# SPDX-License-Identifier: AGPL-3.0-only
# Copyright 2026 PDF stdio bridge contributors
"""Independent bilingual PDF filter. One UTF-8 JSON object per line, see README."""
from pathlib import Path
import asyncio
import json
import logging
import os
import re
import sys
import threading

# Never ask an upstream service to translate, extract terminology, or fetch
# missing resources during processing. asyncio can create a local socket pair.
def offline(event, args):
    if event in ("socket.connect", "socket.getaddrinfo", "socket.sendto"):
        address = args[0] if event == "socket.getaddrinfo" else args[-1]
        host = address[0] if isinstance(address, tuple) else address
        if host not in ("127.0.0.1", "::1", "localhost", None):
            raise PermissionError("Document filter is offline")


sys.addaudithook(offline)
wire = sys.stdout.buffer
sys.stdout = sys.stderr
logging.disable(logging.CRITICAL)
write_lock = threading.Lock()
root = Path(sys.executable).resolve().parent
os.environ["USERPROFILE"] = os.environ["HOME"] = str(root)
os.environ["OMP_NUM_THREADS"] = os.environ["OPENBLAS_NUM_THREADS"] = "2"


def emit(event, **data):
    with write_lock:
        wire.write((json.dumps({"event": event, **data}, ensure_ascii=True) + "\n").encode("ascii"))
        wire.flush()


def receive():
    raw = sys.stdin.buffer.readline()
    if not raw:
        raise EOFError
    return json.loads(raw.decode("utf-8-sig"))


def preflight(job, folder):
    import pymupdf as fitz
    try:
        pdf = fitz.open(job["file"])
    except (ValueError, RuntimeError) as exc:
        raise ValueError("locked") from exc
    with pdf:
        return inspect_pdf(job, folder, pdf, fitz)


def searchable_scan(fitz, page, raster, matrix, ocr_bytes):
    """Keep original scan pixels when the OCR raster is just a resampled photo.

    Annotations, overlays, clipped page fragments or composite scans require
    the rendered page. If in doubt the original OCR representation is retained.
    """
    doc = fitz.open("pdf", ocr_bytes)
    try:
        images = page.get_images()
        layer = doc[0]
        targets = layer.get_images()
        if (page.rotation or page.first_annot or page.first_widget or len(images) != 1
                or len(targets) != 1 or images[0][1] or page.get_text().strip()
                or images[0][2] * images[0][3] > 16_000_000
                or abs(page.rect.width - layer.rect.width) > 0.01
                or abs(page.rect.height - layer.rect.height) > 0.01):
            return doc
        paint = page.get_bboxlog()
        if len(paint) != 1 or paint[0][0] != "fill-image":
            return doc
        info = page.get_image_info()
        expected = (page.rect.width, 0, 0, page.rect.height, 0, 0)
        if len(info) != 1 or any(abs(a-b) > 0.01 for a,b in zip(info[0]["transform"], expected)):
            return doc
        original = page.parent.extract_image(images[0][0])
        if not original or original.get("smask") or original.get("ext") not in ("jpeg", "png", "jpg"):
            return doc
        layer.replace_image(targets[0][0], stream=original["image"])
        layer.clean_contents()
        # Compare all RGB bytes. A colorspace or rendering difference falls
        # back to the OCR raster without asking the engine for another pass.
        check = layer.get_pixmap(matrix=matrix, colorspace=fitz.csRGB, alpha=False)
        if (raster.width == check.width and raster.height == check.height
                and raster.samples_mv == check.samples_mv):
            return doc
    except (ValueError, TypeError, RuntimeError, OSError, AttributeError, IndexError):
        pass
    doc.close()
    return fitz.open("pdf", ocr_bytes)


def scan_layer(page, fitz):
    """Detect scanned pages with an existing invisible searchable text layer.

    The visible image contains the original glyphs. A normal digital PDF
    rewrite would draw the new words directly over those old glyphs.
    Coordinates from get_bboxlog are in the unrotated page space.
    """
    if not page.get_images():
        return False
    bounds = page.rect * page.derotation_matrix
    minimum = bounds.get_area() * 0.65
    hidden = False
    raster = 0
    for kind, box in page.get_bboxlog():
        if kind in ("fill-text", "stroke-text"):
            return False
        if kind == "ignore-text":
            hidden = True
        elif kind == "fill-image":
            raster += (fitz.Rect(box) & bounds).get_area()
    return hidden and raster >= minimum


def composite_layer(page):
    # A stamp, covering rectangle, or annotation can obscure original OCR
    # words. Re-read the visible page rather than reusing such a layer.
    return (page.first_annot is not None or
            any(kind in ("fill-path", "stroke-path", "fill-shade")
                for kind, _ in page.get_bboxlog()))


def has_sentence(text):
    # Count short function words too. A printed sentence takes priority over
    # any numbered masthead, even on a sparse sheet with a large illustration.
    for line in text.splitlines():
        words = re.findall(r"[A-Za-z]+", line)
        if (len(words) >= 5 and sum(w.islower() for w in words) >= 2 or
                len(words) >= 3 and re.search(r"[a-z][.!?]\s*$", line)):
            return True
    return bool(re.search(r"(?:[\u3400-\u9fff][ \t]*){5}|[\u3400-\u9fff]{2,}[。？！]", text))


def drawing_boundary(page):
    # Very sparse OCR garbage in drawings (arrows, hatching, label digits)
    # can generate huge white paragraph masks. Only consider the isolated
    # tail below a real text band on image-only sheets with invisible OCR.
    if page.rotation or page.first_annot:
        return None
    blocks = sorted(page.get_text("blocks"), key=lambda b: b[1])
    def prose(block):
        words = re.findall(r"[A-Za-z]{2,}", block[4].lower())
        han = re.findall(r"[\u3400-\u9fff]", block[4])
        return (has_sentence(block[4]) or (len(words) >= 2 and len(set("".join(words))) >= 7) or
                (len(han) >= 5 and len(set(han)) >= 4))
    bottom = max((b[3] for b in blocks if prose(b)), default=0)
    if not 0 < bottom < page.rect.height * 0.75:
        return None
    tail = [b for b in blocks if b[1] > bottom and b[4].strip()]
    if (not tail or tail[0][1] - bottom < page.rect.height * 0.06 or
            sum(len(re.sub(r"(.)\1+", r"\1", b[4]).strip()) for b in tail) > 160):
        return None
    return bottom + 4


def drawing_page(fitz, page, cut):
    # Omit sparse *invisible* recognition in the figure, never the raster,
    # and discard this temporary copy if the rendered appearance changes.
    copy = fitz.open()
    try:
        copy.insert_pdf(page.parent, from_page=page.number, to_page=page.number, links=False)
        p = copy[0]
        p.add_redact_annot(fitz.Rect(0, cut, p.rect.width, p.rect.height),
                           fill=False, cross_out=False)
        p.apply_redactions(images=0, graphics=0, text=0)
        zoom = min(1, (2_000_000 / max(1, p.rect.get_area())) ** 0.5)
        matrix = fitz.Matrix(zoom, zoom)
        x = p.get_pixmap(matrix=matrix)
        y = page.get_pixmap(matrix=matrix)
        if x.samples_mv == y.samples_mv:
            return copy
    except (ValueError, RuntimeError):
        pass
    copy.close()
    return None


def patent_cover(page):
    """Recognize two-column INID fields on an unobstructed, searchable scan.

    Only translate (54) and the body of a labelled (57) abstract. A number
    on its own is insufficient. Restrict this path to the first page with
    a patent masthead, separate identifiers and a bounded narrative.
    """
    if page.number or page.rotation or page.first_annot or page.first_widget:
        return None
    width, height = page.rect.width, page.rect.height
    mid = width / 2
    rows = []
    for block in page.get_text("dict", flags=0)["blocks"]:
        for line in block.get("lines", []):
            text = " ".join("".join(s["text"] for s in line["spans"]).split())
            if not text:
                continue
            if line.get("dir") != (1.0, 0.0):
                return None
            x, y, r, b = line["bbox"]
            rows.append(((y+b)/2, x, r, text, b-y))
    rows.sort()
    header = " ".join(a[3] for a in rows if a[0] < height*0.15)
    if not re.search(r"\bpatent\b", header, re.I) or not re.search(
            r"(?i)\b(?:patent\s+(?:number|application|\(\s*19\s*\))|pub\s*\.?\s*no\b|date of patent)", header):
        return None
    # Parentheses frequently disappear in searchable facsimiles. Require
    # both standard identifiers, matching heading and column geometry.
    pattern = r"^\(?\s*54\s*[\),.]?\s+"
    left = []
    for item in rows:
        if item[2] >= mid or item[1] >= mid*0.75:
            continue
        if (left and abs(left[-1][0]-item[0]) < 4 and item[1] > left[-1][2]
                and re.fullmatch(r"\(?\s*54\s*\)?", left[-1][3])):
            code = left.pop()
            item = (item[0], code[1], item[2], "54 "+item[3], item[4])
        left.append(item)
    right = [a for a in rows if a[1] > mid]
    titles = [i for i, a in enumerate(left) if a[0] < height*0.36 and re.match(pattern, a[3])]
    heads = [a for a in rows if a[3].upper() == "ABSTRACT"]
    if len(titles) != 1 or len(heads) != 1:
        return None
    ti = titles[0]
    top, heading = left[ti], heads[0]
    two_columns = heading[2] < mid
    if not two_columns and heading[1] <= mid:
        return None
    column = left if two_columns else right
    if not top[0]-4 < heading[0] < height*0.78 or not any(
            abs(a[0]-heading[0]) < 4 and re.fullmatch(r"\(?\s*57\s*\)?", a[3])
            for a in column):
        return None
    stops = [j for j in range(ti+1, min(ti+7, len(left)))
             if re.match(r"^\(?\s*(?:7[123456]|21|22)(?:\s*\)|\s*(?:applicant|inventor|assignee)\b|$)", left[j][3], re.I)]
    if not stops:
        return None
    end = stops[0]
    title = left[ti:end]
    title_words = [w[0] for w in page.get_text("words")
                   if abs((w[1]+w[3])/2-top[0]) < 3 and top[1] <= w[0] < top[2]
                   and re.search("[A-Za-z]", w[4])]
    if not title_words or left[end][0]-title[-1][0] < 7:
        return None
    title_x = min(title_words)
    if title_x-top[1] < 12 or any(a[1] < title_x-4 for a in title[1:]):
        return None
    paragraph = []
    prev = heading[0]
    lead = []
    if two_columns:
        # A short introduction beneath (57) can continue at the top right.
        # Require ordinary lowercase continuation and an incomplete last
        # line, never a reference table or an independent paragraph.
        for item in left[left.index(heading)+1:]:
            if item[0]-prev > 18:
                break
            if item[0]-prev < 7 or len(item[3]) < 16:
                return None
            lead.append(item)
            prev = item[0]
        body = [r for r in right if r[0] >= top[0]-5]
        if (not 1 <= len(lead) <= 4 or re.search(r"[.?!]$", lead[-1][3]) or
                not body or abs(body[0][0]-top[0]) > 8 or not re.match("[a-z]", body[0][3])):
            return None
        prev = body[0][0]-10
    else:
        body = right[right.index(heading)+1:]
    for item in body:
        gap = item[0]-prev
        if not paragraph and abs(gap) < 7 and re.fullmatch(r"\(?\s*57\s*\)?", item[3]):
            continue
        if gap > max(18 if paragraph else 36, item[4]*1.3) or re.match(
                r"(?i)^(?:\(\s*\d\d\s*\)|\d+\s+claims?\b|(?:fig|drawing)\b)", item[3]):
            break
        # Ignore isolated OCR echoes inside the preceding line's glyphs.
        if (paragraph and 0 < gap < 6 and re.fullmatch("[a-z]", item[3])
                and item[3] in paragraph[-1][3] and paragraph[-1][1] < item[1] < item[2] < paragraph[-1][2]):
            continue
        if gap < 6 or item[4] < 6:
            return None
        paragraph.append(item)
        prev = item[0]
    if not 2 <= len(paragraph) <= 40:
        return None
    def prose(lines):
        s = " ".join(a[3] for a in lines)
        s = re.sub(r"\s+([.,:;?!])", r"\1", s)
        return re.sub(r"(?<=\w) - (?=\w)", "-", s)
    subject = re.sub(pattern, "", prose(title))
    summary = prose(lead+paragraph)
    if (not 6 < len(subject) < 300 or not 65 < len(summary) < 3300 or
            not re.search(r"[.!?]$", summary) or len(re.findall("[a-zA-Z]", summary)) < len(summary)*0.55):
        return None
    # Keep the numbered codes and surrounding forms outside the white paint.
    # OCR font boxes often overlap the row above or below, so use baselines.
    x1 = min(a[1] for a in paragraph)-2
    x2 = max(a[2] for a in paragraph)+2
    head_end = (heading[0]+(lead or paragraph)[0][0])/2
    y1 = paragraph[0][0]-6 if two_columns else head_end
    if x1 < mid-3 or x2 > width-2 or x2-x1 < width*0.19 or (not two_columns and heading[1]-x1 < 20):
        return None
    tx = min([title_x]+[r[1] for r in title[1:]])-1
    title_box = (tx, top[0]-6.5, min(mid-1, max(a[2] for a in title)+2), (title[-1][0]+left[end][0])/2)
    heading_box = (heading[1]-1, heading[0]-6, heading[2]+1, head_end)
    end_y = paragraph[-1][0]+5.7
    if end_y >= height or title_box[2]-tx < 56 or head_end <= heading_box[1]+7:
        return None
    if any(y1 < y < end_y and x < mid and r >= x1-1 for y, x, r, _, _ in rows):
        return None
    fields = [(title_box, subject), (heading_box, "")]
    if lead:
        begin = min(a[1] for a in lead)-1
        end = max(a[2] for a in lead)+1
        if end-begin < width*0.25 or end >= mid or heading[1]-begin < 12:
            return None
        fields.append(((begin, head_end, end, lead[-1][0]+5.7), ""))
    fields.append(((x1, y1, x2, end_y), summary))
    return fields


def translated_form(path, fields, translator):
    """Render only the narrative fields, keeping original pixels, codes and references."""
    from html import escape
    import pymupdf as fitz
    content = [translator.translate(text) if text else "摘要" for _, text in fields]
    if len(fields) == 4:
        # Split one translated abstract into reading order, preferring a
        # phrase boundary. Preserve every character, including punctuation.
        whole = content[-1]
        x, y, r, b = fields[2][0]
        n = min(int((r-x)*(b-y)/112), len(whole)//3)
        if n < 3:
            raise ValueError("result")
        breaks = [i for i in range(max(1,n//2), n+1) if whole[i-1] in "，。；、：,.; "]
        stop = breaks[-1] if breaks else n
        while stop > 1 and re.match(r"[0-9a-zA-Z]{2}", whole[stop-1:stop+1]):
            stop -= 1
        content[2:] = [whole[:stop], whole[stop:]]
    out = fitz.open()
    with fitz.open(path) as source:
        out.insert_pdf(source, from_page=0, to_page=0, links=False)
    page = out[0]
    for bounds, _ in fields:
        x, y, r, b = bounds
        # Only the hidden text is removed. Narrow insets keep the OCR boxes
        # of a neighbouring field, whose font ascenders may overlap this one.
        page.add_redact_annot(fitz.Rect(x+1, y+3, r-1, b-3), fill=False, cross_out=False)
    page.apply_redactions(images=0, graphics=0, text=0)
    for i, ((box, _), text) in enumerate(zip(fields, content)):
        frame = fitz.Rect(box)
        page.draw_rect(frame, color=None, fill=(1, 1, 1))
        css = "body{margin:0;padding:0;font-family:sans-serif;font-size:9.3pt;line-height:1.14}"
        if i == 1:
            css += "body{text-align:center;}"
        spare, scale = page.insert_htmlbox(frame, escape(text), css=css)
        if spare < 0 or scale < 0.45:
            out.close()
            raise ValueError("result")
    out.subset_fonts()
    return out


def drawing_sheet(page, extra=""):
    """A numbered patent masthead and only diagram labels or sparse OCR below."""
    if page.rotation or page.first_annot or page.first_widget:
        return False
    blocks = sorted(page.get_text("blocks"), key=lambda b: b[1])
    top = page.rect.height*0.23
    label = extra+" "+" ".join(b[4] for b in blocks if b[1] < top)
    if not re.search(r"\b(?:18|19|20)\d\d\b", label):
        return False
    # Newer mastheads use "Sheet x of y", older forms reverse this order.
    match = re.search(r"\bsheet\s+(\d{1,3})\s+(?:[o0]f|/)\s*(\d{1,3})\b", label, re.I)
    previous = re.search(r"\b(\d{1,3})\.?\s+sheets\s*[-–—]\s*sheet\b", label, re.I)
    if match:
        if not 0 < int(match[1]) <= int(match[2]) or not re.search(r"\bpatent\b", label, re.I):
            return False
    elif previous:
        if (not int(previous[1]) or not re.search(r"\b(?:patented|filed)\b", label, re.I)
                or not re.search(r"\d{1,3},\d{3},\d{3}", label)):
            return False
    else:
        return False
    # Broken words on diagrams can look like prose to a layout classifier.
    # Never skip a dense page, a sentence block or a long chain of labels.
    text = page.get_text()
    # Thin lines produce isolated CJK characters and numbers. Detect runs
    # of language on a line separately from total non-whitespace density.
    return (len(re.sub(r"\s+", "", text)) < 620 and len(re.findall(r"[a-zA-Z]{4,}", text)) <= 32
            and not re.search(r"(?:[A-Za-z]{3,}[ \t,-]+){6}|(?:[a-z]{3,}[\s,-]+){7}", text)
            and not has_sentence(text))


class CheckedTitle(str):
    """A locally re-read title. Request a visible review in the host application."""


def plausible_title(before, after):
    """Only add missing boundaries and at most one interior letter in a long word.

    Existing spaces, case, numbers, punctuation and short words are immutable.
    Never replace a letter or remove a character from the original text layer.
    """
    if (
        before == after
        or not 11 <= len(before) < len(after) <= min(len(before) + 3, 128)
        or not all(re.fullmatch(r"[A-Z]+(?: [A-Z]+)*", t) for t in (before, after))
    ):
        return False
    parts = after.split()
    pos = changes = letters = 0
    for word in before.split():
        if pos >= len(parts):
            return False
        first = parts[pos]
        pos += 1
        if word == first:
            continue
        if len(word) < 7:
            return False
        if len(first) < len(word):
            if pos >= len(parts) or min(len(first), len(parts[pos])) < 3:
                return False
            if {first, parts[pos]} & {"NOT", "NON", "NOR", "WITHOUT"}:
                return False
            # One new boundary in this word. No simultaneous letter edits.
            if first + parts[pos] != word:
                return False
            pos += 1
        else:
            if (
                len(first) != len(word) + 1 or letters
                or not any(first[:i] + first[i + 1:] == word for i in range(1, len(first) - 1))
            ):
                return False
            letters += 1
        changes += 1
    return pos == len(parts) and 1 <= changes <= 2


def reread_title(fitz, page, box, title, ocr):
    """Read only the identified title area of a searchable English grant scan.

    Uncertain layout or missing OCR resources must not block the existing path.
    """
    if (not ocr or not 11 <= len(title) < 128 or not re.fullmatch(r"[A-Z]+(?: [A-Z]+)*", title)
            or not re.search(r"[A-Z]{7}", title)):
        return title
    clip = fitz.Rect(box)
    if clip.is_empty or clip.width > 420 or clip.height > 132:
        return title
    proposed = None
    try:
        for scale in (4, 3, 5):
            pix = page.get_pixmap(clip=clip, matrix=fitz.Matrix(scale, scale), colorspace=fitz.csRGB,
                                  alpha=False, annots=False)
            pix.set_dpi(72 * scale, 72 * scale)
            data = pix.pdfocr_tobytes(language="eng", tessdata=ocr)
            with fitz.open("pdf", data) as doc:
                text = " ".join(doc[0].get_text().split())
            if proposed is None:
                if not plausible_title(title, text):
                    return title
                proposed = text
            elif proposed != text:
                return title
        return CheckedTitle(proposed)
    except (OSError, ValueError, RuntimeError, AttributeError):
        return title


def numbered_text(page, fitz):
    """Detect a searchable grant with two numbered columns and a line-number gutter.

    Reject unstructured text, math/table candidates, skewed or crowded baselines,
    and any page where the line numbers cannot be separated from the text in ink.
    This path is only entered for a scan with a hidden, horizontal text layer.
    """
    from statistics import median

    if page.rotation or page.first_annot or page.first_widget or composite_layer(page):
        return
    width, height = page.rect.width, page.rect.height
    if not (400 <= width <= 920 and width < height < 1.8 * width):
        return
    rows = []
    for block in page.get_text("dict", flags=0)["blocks"]:
        for line in block.get("lines", []):
            text = " ".join("".join(s["text"] for s in line["spans"]).split())
            if not text:
                continue
            if line.get("dir") != (1.0, 0.0) or len(text) > 150 or not text.isascii():
                return
            x, y, r, b = line["bbox"]
            rows.append((line["spans"][0]["origin"][1], x, r, text))
    if not 75 <= len(rows) <= 220:
        return
    rows.sort()
    baseline, x, r, label = rows[0]
    mid = (x + r) * 0.5
    if (
        baseline > height * 0.14
        or abs(mid - width * 0.5) > width * 0.055
        or not re.fullmatch(r"(?:US\s*)?\d{1,2},\d{3},\d{3}(?:\s+[AB]\d)?", label)
    ):
        return
    a, b = sorted(rows[1:3], key=lambda line: line[1])
    if (
        not all(re.fullmatch(r"\d{1,3}\.?", row[3]) for row in (a, b))
        or int(a[3].rstrip(".")) + 1 != int(b[3].rstrip("."))
        or abs(a[0] - b[0]) > 3
        or not 3 < min(a[0], b[0]) - baseline < 22
        or not 0.17 * width < a[1] < 0.40 * width
        or not 0.60 * width < b[1] < 0.84 * width
    ):
        return
    top = max(a[0], b[0])
    column_number = int(a[3].rstrip("."))
    columns = [[], []]
    marks = []
    for y, x, r, s in rows[3:]:
        center = (x + r) * 0.5
        if abs(mid - center) < width * 0.027 and r - x < width * 0.042 and re.fullmatch(r"[0-9SOIl]{1,3}\.?", s):
            n = s.strip(".")
            if n.isdigit() and 5 <= int(n) <= 100 and not int(n) % 5:
                marks.append((y, center, int(n)))
            continue
        if (
            x < mid - width * 0.035
            and r > mid + width * 0.035
            or r - x > width * 0.45
            or any(c in s for c in "=~^{}|")
            or x < width * 0.036
            or r > width * 0.974
        ):
            return
        columns[int(center > mid)].append((y, x, r, s))
    if len(marks) < 5 or not all(len(c) >= 25 for c in columns):
        return
    mid = median(m[1] for m in marks)
    pitch = median([b[0] - a[0] for c in columns for a, b in zip(c, c[1:])])
    if (
        not 7 <= pitch <= 16
        or max(abs(m[1] - mid) for m in marks) > width * 0.01
        or sum(abs((b[0] - a[0]) - pitch * (b[2] - a[2])) < pitch for a, b in zip(marks, marks[1:]))
        < len(marks) - 2
    ):
        return
    # A row of spaced printer's ornaments can have multiple short, noisy
    # OCR fragments. Retain that row as-is below the column, including ink.
    stops = []
    for c in columns:
        tail = [t for t in c if c[-1][0] - t[0] < pitch * 0.2]
        ornaments = (
            len(tail) >= 3
            and c[-1][0] > top + height * 0.5
            and all(len(t[3]) <= 2 and not any(ch.isdigit() for ch in t[3]) for t in tail)
        )
        stops.append(tail[0][0] - 0.31 * pitch if ornaments else height)
        if ornaments:
            del c[-len(tail) :]
        if (
            sum(len(s) for y, x, r, s in c) < 950
            or sum(len(re.findall(r"[a-zA-Z]{3,}", s)) for y, x, r, s in c) < 120
            or any(not 0.62 * pitch < r[0] - p[0] < 3.4 * pitch for p, r in zip(c, c[1:]))
            or c[0][0] - top < 0.68 * pitch
            or c[0][0] - top > 5 * pitch
            or c[-1][0] > height - 0.03 * height
        ):
            return
    import numpy as np

    scale = 3
    pix = page.get_pixmap(matrix=fitz.Matrix(scale, scale), colorspace=fitz.csGRAY, alpha=False)
    ink = np.frombuffer(pix.samples, dtype=np.uint8).reshape(pix.height, pix.width) < 152

    # Look for two blank cuts on the actual page image, one on each side
    # of the numbers. Keep the full gutter including unknown OCR symbols.
    def cut(vector, lo, hi, ideal):
        candidates = [j for j in range(int(lo * scale) + 1, int(hi * scale)) if vector[j - 1 : j + 2].sum() <= 2]
        if not candidates:
            return
        return min(candidates, key=lambda x: abs(x - ideal * scale)) / scale

    strip = ink[
        round((top + pitch * 0.35) * scale) : round((max(c[-1][0] for c in columns) + pitch * 0.3) * scale)
    ]
    profile = strip.sum(0)
    left = cut(profile, mid - 1.6 * pitch, mid - 0.32 * pitch, mid - 0.75 * pitch)
    right = cut(profile, mid + 0.13 * pitch, mid + 1.55 * pitch, mid + 0.47 * pitch)
    if left is None or right is None or right - left < 0.6 * pitch:
        return
    result = []
    for side, c in enumerate(columns):
        lo = right if side else min(t[1] for t in c) - pitch * 0.7
        hi = max(t[2] for t in c) + pitch * 0.4 if side else left
        if not 0.30 * width < hi - lo < 0.46 * width or any(
            x < lo - 0.45 * pitch or r > hi + 0.9 * pitch for y, x, r, s in c
        ):
            return
        yprofile = ink[:, round(lo * scale) : round(hi * scale)].sum(1)
        start = cut(
            yprofile,
            max(top + 0.04 * pitch, c[0][0] - pitch * 1.22),
            c[0][0] - 0.58 * pitch,
            c[0][0] - 0.92 * pitch,
        )
        end = cut(
            yprofile, c[-1][0] + pitch * 0.04, min(stops[side], c[-1][0] + pitch * 0.83), c[-1][0] + pitch * 0.21
        )
        if start is None or end is None:
            return
        # An old OCR layer often omits the visible end-of-line hyphen.
        # Recover it only when the last component has the ink and placement
        # of a dash. QuickGloss then checks the two spellings in its lexicon.
        for j, ((y, x, r, s), next_row) in enumerate(zip(c, c[1:])):
            word = re.search(r"[A-Za-z]+$", s)
            if not word or not next_row[3][0].islower() or hi - r > 1.5 * pitch or next_row[0] - y > 1.28 * pitch:
                continue
            y0 = round((y - 0.77 * pitch) * scale)
            patch = ink[
                y0 : round((y + 0.08 * pitch) * scale), round((hi - 2.5 * pitch) * scale) : round(hi * scale)
            ]
            xx = np.flatnonzero(np.any(patch, axis=0))
            gaps = np.flatnonzero(np.diff(xx) > 1)
            if not len(gaps):
                continue
            xx = xx[gaps[-1] + 1 :]
            yy = np.flatnonzero(np.any(patch[:, xx], axis=1))
            thick = yy[-1] - yy[0] + 1
            step = pitch * scale
            if (
                0.16 * step <= len(xx) <= 0.34 * step
                and len(xx) >= thick * 1.6
                and 0.24 * step <= y * scale - y0 - yy.mean() <= 0.56 * step
                and patch[:, xx].sum() >= len(xx) * thick * 0.62
            ):
                c[j] = (y, x, r, s + "-")
        result.append((lo, hi, start, end, pitch, c))
    return (label, column_number), result


def column_fields(columns):
    """Keep paragraphs and headings in separate non-overlapping vertical bands."""
    fields = []
    for lo, hi, start, end, pitch, lines in columns:
        groups = []
        indent = min(r[1] for r in lines)
        for y, x, r, text in lines:
            cap = text.isupper() and len(text) >= 4 and not re.match(r"^F(?:I|\.)G\.?\s*[0-9SOIl]+\b", text)
            if groups:
                prev = groups[-1]
                last = prev[-1]
                clause = last[3].endswith((".", ":", "!", "?"))
                split = (
                    cap != last[4]
                    or y - last[0] > pitch * 1.38
                    or (
                        not cap
                        and (
                            re.match(r"^\d{1,2}\.\s+[A-Z]", text)
                            or (clause and (x - indent > pitch * 0.62 or hi - last[2] > pitch * 2.6))
                            or (
                                text[0].isupper()
                                and x - indent > pitch * 0.65
                                and last[1] - indent < pitch * 0.32
                                and hi - last[2] > pitch * 1.25
                            )
                        )
                    )
                    or sum(len(q[3]) for q in prev) > 1800
                )
                if split:
                    groups.append([])
            else:
                groups.append([])
            groups[-1].append((y, x, r, text, cap))
        top = start
        for i, g in enumerate(groups):
            bottom = end if i + 1 == len(groups) else (g[-1][0] + groups[i + 1][0][0]) * 0.5 - 0.34 * pitch
            if bottom - top < 0.67 * pitch or bottom > end:
                return
            content = " ".join(t[3] for t in g)
            content = re.sub(r"(?<![A-Za-z])([A-Z])- ([a-z])", r"\1-\2", content)
            fields.append(((lo, top, hi, bottom), content, g[0][4]))
            top = bottom
    return fields


def split_answer(answer, proportion):
    """Break an already translated sentence at a natural, adjacent column edge.

    Prefer punctuation and avoid splitting Latin words, numbers and their units.
    Never drop or duplicate text even if the result contains only one token.
    """
    if len(answer) < 2:
        return (answer, "") if proportion >= 0.5 else ("", answer)
    target = len(answer) * proportion
    close = "，。！？；、：,.!?;:%％)]}」”’）》"
    choices = []
    for i in range(1, len(answer)):
        a, b = answer[i - 1 : i + 1]
        if b in close or a in "《（【“‘([{「":
            continue
        if not (
            a.isspace() or b.isspace() or a in close or "\u3400" <= a <= "\u9fff" or "\u3400" <= b <= "\u9fff"
        ):
            continue
        if a in ".," and i >= 2 and answer[i - 2].isdigit() and b.isdigit():
            continue
        bonus = min(11, len(answer) * 0.06) if a in close else 0
        choices.append((abs(i - target) - bonus, i))
    if choices:
        i = min(choices)[1]
        return answer[:i], answer[i:]
    return (answer, "") if proportion >= 0.5 else ("", answer)


def column_answers(use, translator, advance):
    """Keep one short continuation across adjacent columns in the same request.

    Continuity across a page edge also requires consecutive printed column
    labels on the same patent. Nonconsecutive selections stay independent.
    """
    pages = sorted(use)
    pending = None
    for n in pages:
        (label, number), fields = use[n]
        results = []
        for i, (box, text, title) in enumerate(fields):
            advance()
            if pending is not None:
                results.append((box, pending, title))
                pending = None
                continue
            other = None
            if i + 1 < len(fields):
                if fields[i + 1][0][0] >= box[2]:
                    other = fields[i + 1]
            elif n + 1 in use and use[n + 1][0] == (label, number + 2):
                other = use[n + 1][1][0]
            if (
                not title
                and other
                and not other[2]
                and other[1][0].islower()
                and not text.endswith((".", ":", ";", "!", "?"))
                and len(text) + len(other[1]) <= 1800
            ):
                # A trailing article is the start of the next sentence.
                article = re.search(r"(?<=[.!?]) (?:The|An|A)$", text)
                if article:
                    translated = translator.translate(text[: article.start()])
                    pending = translator.translate(text[article.start() + 1 :] + " " + other[1])
                else:
                    answer = translator.translate(text + " " + other[1])
                    translated, pending = split_answer(answer, len(text) / (len(text) + len(other[1])))
            else:
                translated = translator.translate(text)
            results.append((box, translated, title))
        yield n, results


def translated_columns(source, n, fields):
    from html import escape

    import pymupdf as fitz

    out = fitz.open()
    out.insert_pdf(source, from_page=n, to_page=n, links=False)
    sheet = out[0]
    # Remove the previous invisible raw OCR before covering the corresponding
    # image strips. Gutter and header glyphs remain part of the page image.
    for (x, y, r, b), _, _ in fields:
        sheet.add_redact_annot(fitz.Rect(x + 3, y + 2, r - 3, b - 2), fill=False, cross_out=False)
    sheet.apply_redactions(images=0, graphics=0, text=0)
    for box, _, _ in fields:
        sheet.draw_rect(fitz.Rect(box), color=None, fill=(1, 1, 1))
    for box, translated, title in fields:
        if not translated:
            continue
        style = "body{margin:0;padding:0;font-family:sans-serif;font-size:9.3pt;line-height:1.14}"
        if title:
            style += " body{text-align:center;font-weight:bold;}"
        spare, scale = sheet.insert_htmlbox(fitz.Rect(box), escape(translated), css=style)
        if spare < 0 or scale <= 0:
            out.close()
            raise ValueError("result")
    out.subset_fonts()
    return out


def render_numbered(path, folder, layout, candidates, translator, total):
    """BabelDOC independently vetoes diagrams, tables and math regions.
    If detection is uncertain, leave the page in the regular BabelDOC run.
    """
    from types import SimpleNamespace

    import pymupdf as fitz

    use = {}
    with fitz.open(path) as doc:
        units = [SimpleNamespace(page_number=n) for n in sorted(candidates)]
        config = SimpleNamespace(raise_if_cancelled=lambda: None)
        for page, pred in layout.handle_document(units, doc, config, lambda *args: None):
            kinds = [pred.names[b.cls] for b in pred.boxes]
            if kinds.count("plain text") >= 2 and set(kinds) <= {"plain text", "title", "abandon"}:
                use[page.page_number] = candidates[page.page_number]
        count = sum(len(rows) for key, rows in use.values())
        done = 0

        def update():
            nonlocal done
            emit("progress", stage="translate", percent=int(96 * done * len(use) / (count * total)))
            done += 1

        for n, answers in column_answers(use, translator, update):
            with translated_columns(doc, n, answers) as page:
                page.save(folder / ("column-" + str(n) + ".pdf"), garbage=3, deflate=True)
    return set(use)


def attach_fixed(path, folder, kind, pages, protected, other=None, columns=()):
    """Replace only protected sheets and keep the page numbers intact."""
    from contextlib import nullcontext
    import pymupdf as fitz
    dual = kind == "dual"
    front = folder / "front.pdf"
    with fitz.open(path) as original, (fitz.open(front) if front.is_file() else nullcontext()) as form:
        with (fitz.open(other) if other else fitz.open()) as doc:
            if other and len(doc) != pages:
                raise ValueError("result")
            for n in sorted(protected):
                w, h = original[n].rect.width, original[n].rect.height
                if other:
                    sheet = doc[n]
                    doc.xref_set_key(sheet.xref, "Contents", "[]")
                    doc.xref_set_key(sheet.xref, "Resources", "<<>>")
                    sheet.set_mediabox(fitz.Rect(0, 0, w*2 if dual else w, h))
                    sheet = doc.reload_page(sheet)
                else:
                    sheet = doc.new_page(width=w*2 if dual else w, height=h)
                if dual:
                    sheet.show_pdf_page(fitz.Rect(0, 0, w, h), original, n)
                box = fitz.Rect(w if dual else 0, 0, w*2 if dual else w, h)
                if n in columns:
                    with fitz.open(folder / ("column-" + str(n) + ".pdf")) as body:
                        sheet.show_pdf_page(box, body, 0)
                else:
                    target = form if not n and form is not None else original
                    sheet.show_pdf_page(box, target, n)
            doc.save(folder / (kind + ".pdf"), garbage=3, deflate=True)


def translated_ranges(pages, protected):
    start = 1
    ranges = []
    for stop in sorted(protected) + [pages]:
        if stop >= start:
            ranges.append(f"{start}-{stop}")
        start = stop + 2
    return ",".join(ranges)


# A bibliography can be laid out as one huge paragraph. If parts of it are
# mathematical placeholders, even returning the input verbatim can reorder a
# DOI across the column. Keep the *positions* of independently confirmed
# references using BabelDOC's existing fixed-layout region type.
ref_year = re.compile(r"\b(?:18|19|20)\d{2}[a-z]?\b", re.I)
ref_key = re.compile(r"\b(?:10\.\d{4,9}\s*/|arXiv\s*:\s*\d|PMID\s*:\s*\d)", re.I)
ref_authors = re.compile(r"^(?:\[\d{1,3}\]|\d{1,3}[.)])\s+"
                         r"(?:[A-ZÀ-Þ][\w'’\-]{1,28},?\s+(?:[A-Z]{1,5}(?:\.|,|\s|$)|\([12]\d{3}\))"
                         r"|(?:[A-ZÀ-Þ][\w'’\-]*\.?\s+){1,4}[A-ZÀ-Þ][\w'’\-]+(?:,|\.|\s+and\b|\s+\([12]\d{3}\))"
                         r"|[A-ZÀ-Þ][\w'’\-]+,\s+[A-Z]\.)")
ref_ordinal = re.compile(r"(?:\[(\d{1,3})\]|(\d{1,3})[.)])")
ref_end = re.compile(r"\b(?:conflict of interest|competing interests?|data availability|"
                     r"author contributions?|copyright|acknowledge?ments|supplementary material|"
                     r"publisher.s note|funding statement|ethical approval|disclosure statement)\b|©", re.I)


def bibliography(rect, words):
    x, y, right, bottom = rect
    if right - x < 84 or bottom - y < 30 or len(words) < 24:
        return False
    def center(word):
        return (word[1] + word[3]) * 0.5
    margin = x + min(10, (right-x) * .08)
    labels = []
    for word in words:
        mark = ref_ordinal.fullmatch(word[4]) if word[0] <= margin else None
        if mark:
            labels.append((center(word), int(mark[1] or mark[2]), word[4][-1]))
    labels.sort()
    if len(labels) < 3 or labels[0][1] < 1 or min(map(center, words)) < labels[0][0]-4:
        return False
    if any(b[1] != a[1]+1 or b[0]-a[0] < 7 or a[2] != b[2] for a, b in zip(labels, labels[1:])):
        return False
    # Build visual lines before grouping. PDF object order need not coincide
    # with reading order, especially for journal names in a different font.
    lines = []
    for w in sorted(words, key=center):
        if not lines or center(w) - lines[-1][0] > 3:
            lines.append((center(w), []))
        lines[-1][1].append(w)
    entries = [[] for _ in labels]
    i = 0
    for row, line in lines:
        while i+1 < len(labels) and row > labels[i+1][0]-4:
            i += 1
        entries[i].append(" ".join(w[4] for w in sorted(line, key=lambda w:w[0])))
    # A column that ends with running prose or a section transition should
    # still go through the normal translator. Require a bibliographic tail.
    if not entries[-1] or not re.search(r"\d", entries[-1][-1]):
        return False
    authors = identifiers = 0
    for entry in entries:
        text = " ".join(entry)
        if (len(text) < 38 or len(text) > 1200 or not ref_year.search(text)
                or ref_end.search(text) or not re.search(r"[A-Z][A-Za-z'\-]{2,}", text[:95])):
            return False
        if ref_authors.match(text[:110]):
            authors += 1
        if ref_key.search(text):
            identifiers += 1
    return authors * 3 >= len(labels) * 2 and identifiers >= 2 and identifiers * 4 >= len(labels)


def continued_table_note(lines, bounds):
    """Locate one two-line note below a table, separated by a clear gap."""
    x, y, r, v = bounds
    nearby = sorted((l for l in lines if y <= (l["bbox"][1]+l["bbox"][3])*.5 < v and
                     l["bbox"][0] < r and l["bbox"][2] > x), key=lambda l: l["bbox"][1])
    if len(nearby) < 5:
        return
    first, last = nearby[-2:]
    a, top, z, bottom = first["bbox"]
    left, low, right, end = last["bbox"]
    if (not 0 <= a-x <= 10 or abs(left-a) > .8 or not 0 <= v-end < 10 or not 0 <= r-z <= (r-x)*.19
            or not 25 < right-left < z-a-10 or not -.5 <= low-bottom < 3 or
            not 5 < end-low < 13 or abs(end-low-(bottom-top)) > .8 or
            top-max(l["bbox"][3] for l in nearby[:-2]) < 4 or
            any(l["dir"] != (1., 0.) or len(l["spans"]) != 1 for l in (first,last))):
        return
    before, after = first["spans"][0], last["spans"][0]
    t, u = before["text"].strip(), after["text"].strip()
    if (before["font"] != after["font"] or abs(before["size"]-after["size"]) > .2 or
            not re.match(r"^Notes?:\s+[A-Z].{20,}[a-z]$", t) or
            not re.fullmatch(r"[a-z][a-zA-Z ,'-]{6,100}\.", u)):
        return
    return top-2


def separate_table_notes(page, pred):
    import pymupdf as fitz
    tables = [b for b in pred.boxes if pred.names[b.cls] == "table"]
    kind = next((i for i, name in pred.names.items() if name == "plain text"), None)
    if kind is None or not tables or len(pred.boxes)+len(tables) > 160:
        return
    lines = [l for b in page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
             for l in b.get("lines", ()) if l["spans"]]
    if len(lines) > 600:
        return
    for box in tables:
        x, y, r, v = map(float, box.xyxy)
        if r-x < 125 or v-y < 60:
            continue
        cut = continued_table_note(lines, (x,y,r,v))
        if cut is None or any(b is not box and b.xyxy[0] < r and b.xyxy[2] > x and
                             b.xyxy[1] < v and b.xyxy[3] > cut for b in pred.boxes):
            continue
        from babeldoc.docvision.base_doclayout import YoloBox
        import numpy as np
        # The original box is partitioned, without hiding any part of it.
        note = YoloBox(xyxy=np.array([x, cut, r, v], dtype=np.float32), conf=box.conf, cls=kind)
        pred.boxes.append(note)
        box.xyxy[3] = note.xyxy[1]


def align_duplicate_edges(page, pred):
    """Keep the last letter in two near-identical boxes on the same pixel.

    The layout map rounds to whole points. Two copies of a text region
    with different right edges can split the last glyph onto an unrelated
    line. Move both edges together only where the text layer confirms
    a repeated, justified margin, with no other content in the strip.
    """
    if page.rotation or len(pred.boxes) > 160:
        return
    plain = [b for b in pred.boxes if pred.names[b.cls] == "plain text"]
    words = None
    for a in plain:
        x, y, r, b = map(float, a.xyxy)
        if r-x < 120 or b-y < 65:
            continue
        copies = [z for z in plain if z is not a and
                  all(abs(float(u)-v) < 1 for u, v in zip(z.xyxy, (x, y, r, b)))]
        if len(copies) != 1 or int(copies[0].xyxy[2]) <= int(r):
            continue
        other = copies[0]
        right = float(other.xyxy[2])
        if right + 1 >= page.rect.width:
            continue
        top, bottom = min(y, float(other.xyxy[1])), max(b, float(other.xyxy[3]))
        if any(z is not a and z is not other and z.xyxy[0] < right+2 and
               z.xyxy[2] > r and z.xyxy[1] < bottom and z.xyxy[3] > top
               for z in pred.boxes):
            continue
        if words is None:
            words = page.get_text("words")
            if len(words) > 6000:
                return
        edge = [w for w in words if w[0] < right+2 and w[2] > r and
                w[1] < bottom and w[3] > top]
        if (len({round(w[1]) for w in edge}) < 6 or any(
                w[0] > r-3 or w[2] > right+.8 or not top < (w[1]+w[3])*.5 < bottom
                for w in edge)):
            continue
        margin = [w for w in edge if w[0] < r-10 and w[2] > r+.35 and
                  re.search(r"[a-zA-Z]{3}", w[4])]
        if (len({round(w[1]) for w in margin}) >= 5 and
                max(w[2] for w in margin) - min(w[2] for w in margin) < .6):
            a.xyxy[2] = other.xyxy[2] = right+1


def align_nested_text(page, pred):
    """Keep the last letter of a line with its word in nested text boxes."""
    if page.rotation or len(pred.boxes) > 160:
        return
    plain = [b for b in pred.boxes if pred.names[b.cls] == "plain text"]
    lines = None
    for inner in plain:
        x, y, r, v = map(float, inner.xyxy)
        if v-y < 65 or r-x < 120:
            continue
        # Two almost identical text regions can share their bottom edge.
        # When the narrower one cuts through the final letter, the engine
        # lays out the letter in a separate paragraph at the right margin.
        enclosing = [other for other in plain if other is not inner and
                     abs(other.xyxy[0]-x) < 1.5 and other.xyxy[1] < y-25 and
                     abs(other.xyxy[3]-v) < 1.5 and .35 < other.xyxy[2]-r < 2]
        if len(enclosing) != 1:
            continue
        right = float(enclosing[0].xyxy[2])
        if lines is None:
            lines = page.get_text("words")
        words = [w for w in lines if y <= (w[1]+w[3])*.5 <= v and w[0] < r and w[2] > x]
        edge = [w for w in words if w[0] < r-4 and r+.35 < w[2] <= right+.6]
        if (len(edge) < 5 or len({round(w[1]) for w in edge}) < 5 or
                any(w[2] > right+.6 for w in words) or
                any(r <= w[0] < right+1 and y < w[3] and w[1] < v for w in lines) or
                any(b is not inner and b is not enclosing[0] and b.xyxy[0] < right+1
                    and b.xyxy[2] > r and b.xyxy[1] < v and b.xyxy[3] > y for b in pred.boxes)):
            continue
        inner.xyxy[2] = right+1


def extend_table_captions(page, pred, guide=None):
    """Avoid cutting through a word at the edge of a table caption.

    Use the complete horizontal line from the text layer. Require an
    explicit table label and no other text or layout in either added strip.
    Never infer a missing word or change the underlying glyphs.
    """
    if page.rotation or len(pred.boxes) > 160:
        return
    captions = [b for b in pred.boxes if pred.names[b.cls] == "table_caption"]
    if not captions:
        return
    import pymupdf as fitz
    lines = [line for block in page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
             for line in block.get("lines", ()) if line["spans"]]
    if len(lines) > 600:
        return

    def value(row):
        return "".join(s["text"] for s in row["spans"]).strip()

    def labelled(row):
        if re.match(r"(?i)^table\s+[A-Z]?[0-9]{1,3}[a-z]?[.: ]", value(row)):
            return True
        # In some journals the bold label and its rule are separate. Do
        # not pull the label, adjacent cells or a second column into the box.
        x, y, _, v = row["bbox"]
        return any(3 <= x-l["bbox"][2] <= 26 and abs(l["bbox"][1]-y) <= 1.5
                   and abs(l["bbox"][3]-v) <= 1.5 and l["dir"] == (1., 0.)
                   and re.fullmatch(r"(?i)table\s+[A-Z]?[0-9]{1,3}[a-z]?[.:]?", value(l))
                   for l in lines)

    for cap in captions:
        x, y, r, v = map(float, cap.xyxy)
        if not 5 <= v-y <= 30 or r-x < 110:
            continue
        present = sorted((l for l in lines if y < (l["bbox"][1]+l["bbox"][3])*.5 < v
                          and l["bbox"][0] < r and l["bbox"][2] > x),
                         key=lambda l: l["bbox"][1])
        if not 1 <= len(present) <= 2 or not labelled(present[0]):
            continue
        if any(l["dir"] != (1., 0.) or len(l["spans"]) > 6 or
               not 5 <= l["bbox"][3]-l["bbox"][1] <= 17 or
               l["bbox"][1] < y-2 or l["bbox"][3] > v+2 or
               not re.search(r"[A-Za-z]{4}", value(l)) for l in present):
            continue
        first = present[0]["bbox"]
        if len(present) == 2:
            last = present[1]["bbox"]
            if abs(first[0]-last[0]) > 3 or not -1 <= last[1]-first[3] <= 7:
                continue
        left = min(l["bbox"][0] for l in present)
        right = max(l["bbox"][2] for l in present)
        if not (5 < x-left < min(135, (right-left)*.34) and
                -6 < right-r < 20 and left > 1 and right < page.rect.width-1):
            continue
        start, end = left-.5, max(r, right+.5)

        # A table border can overlap the detector's empty bottom margin.
        # Trim only that whitespace, never a glyph or an overlapping row.
        if len(present) == 1:
            bottom = first[3]
            for b in pred.boxes:
                if (pred.names[b.cls] == "table" and left < b.xyxy[2] and right > b.xyxy[0]
                        and bottom+.05 <= b.xyxy[1] < v):
                    v = (bottom+float(b.xyxy[1]))*.5

        def crosses(bounds):
            a, b, c, d = bounds
            return b < v and d > y and ((a < x and c > start) or (a < end and c > r and end > r))

        if any(crosses(b.xyxy) for b in pred.boxes if b is not cap):
            continue
        if any(crosses(l["bbox"]) for l in lines if l not in present):
            continue
        cap.xyxy[0] = start
        cap.xyxy[2] = end
        cap.xyxy[3] = v
        if guide is not None and len(present) == 1:
            # Use the printed word boundaries only on an exact match.
            record_cell_spaces(guide, " ".join(value(present[0]).split()))


def adjust_reference_heading(page, pred):
    """Keep the first author on the same line as the rest of the entry."""
    titles = [q for q in pred.boxes if pred.names[q.cls] == "title"
              and 28 < q.xyxy[2]-q.xyxy[0] < 150 and 5 < q.xyxy[3]-q.xyxy[1] < 18]
    if not titles:
        return
    import pymupdf as fitz
    ref_label = re.compile(r"(?:references(?: and notes)?|bibliography)", re.I)
    rows = [line for block in page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
            for line in block.get("lines", ()) if line["dir"] == (1.0, 0.0) and line["spans"]]
    for heading in rows:
        h = heading["spans"][0]
        if (len(heading["spans"]) != 1 or not h["flags"] & fitz.TEXT_FONT_BOLD
                or not ref_label.fullmatch(h["text"].strip())):
            continue
        x, _, r, _ = heading["bbox"]
        baseline = h["origin"][1]
        starters = [line for line in rows if abs(line["bbox"][0]-x) < 3
                    and 6 < line["spans"][0]["origin"][1]-baseline < 12
                    and re.match(r"^\s*1[.)](?:\s|$)", "".join(s["text"] for s in line["spans"]))]
        if len(starters) != 1:
            continue
        top = starters[0]["bbox"][1]
        first = "".join(s["text"] for s in starters[0]["spans"]).strip()
        # The detector can treat the initial or punctuation as part of
        # the title even with a sliver of white space in between.
        limit = baseline - .55 if top-baseline < 1.25 or len(first) <= 2 else baseline + .35
        for title in titles:
            a, y, c, b = map(float, title.xyxy)
            if (abs(a-x) < 4 and abs(c-r) < 5 and 0 < b-limit < 3
                    and limit-y > (b-y)*.65 and limit < top and -1.8 <= b-top <= 2):
                title.xyxy[3] = limit


def separate_font_titles(page, pred, fitz, lines):
    """Some PDF subsets mark bold in the font name but omit the bold flag."""
    from babeldoc.docvision.base_doclayout import YoloBox
    import numpy as np
    extra = []
    for title in pred.boxes:
        if pred.names[title.cls] != "title":
            continue
        x, top, right, bottom = map(float, title.xyxy)
        if not 7 <= bottom-top <= 18 or right-x < 32:
            continue
        rows = sorted((ln for ln in lines if abs(ln["bbox"][0]-x) < 2
                       and top <= ln["spans"][0]["origin"][1] <= bottom+28),
                      key=lambda ln: ln["spans"][0]["origin"][1])
        if len(rows) < 2 or len(rows[0]["spans"]) != 1 or abs(rows[0]["bbox"][2]-right) > 3:
            continue
        h = rows[0]["spans"][0]
        if (not h["font"].endswith(".B") or h["flags"] & fitz.TEXT_FONT_BOLD
                or not re.search(r"[A-Za-z]{3}", h["text"])):
            continue
        def paragraph(row):
            words = [s for s in row["spans"] if s["text"].strip()]
            return (len(words) >= 3 and all(s["font"] == words[0]["font"] and
                    abs(s["origin"][1]-words[0]["origin"][1]) < .2 for s in words)
                    and words[0]["font"] != h["font"] and not words[0]["flags"] & fitz.TEXT_FONT_BOLD)
        def bodies(y):
            return [s for s in pred.boxes if pred.names[s.cls] == "plain text"
                    and abs(x-s.xyxy[0]) <= 2 and abs(s.xyxy[1]-y) < 1 and s.xyxy[3]-y >= 30]
        base = h["origin"][1]
        second = rows[1]
        next_base = second["spans"][0]["origin"][1]
        if not 8 < next_base-base < 14:
            continue
        if (paragraph(second) and len(bodies(bottom)) == 1 and 0 < second["bbox"][1]-bottom < 2.5
                and 1.2 < bottom-base < 3.2 and base+.6 > top+.65*(bottom-top)):
            title.xyxy[3] = base+.6
            continue
        # A second short line in a third font may be missing from the
        # predicted regions. Anchor a new region only when it fills the
        # exact gap and the row below is the established body paragraph.
        if len(rows) < 3 or len(second["spans"]) != 1 or not paragraph(rows[2]):
            continue
        sub = second["spans"][0]
        sx, sy, sr, sb = second["bbox"]
        body = rows[2]["spans"][0]
        candidate = bodies(sb)
        if (len(candidate) != 1 or sub["font"] in (h["font"], body["font"])
                or not 0 < sy-bottom < 4 or not 0.5 < rows[2]["bbox"][1]-sb < 4
                or abs(body["origin"][1]-2*next_base+base) > .25
                or not 55 < sr-sx < candidate[0].xyxy[2]-x-5
                or len(re.findall(r"[A-Za-z]{3,}", sub["text"])) < 3
                or any(b.xyxy[0] < sr and b.xyxy[2] > sx and b.xyxy[1] < next_base < b.xyxy[3]
                       for b in pred.boxes+extra)):
            continue
        extra.append(YoloBox(xyxy=np.array([sx-.3, sy-.4, sr+.3, next_base+.6], dtype=np.float32),
                             conf=title.conf, cls=title.cls))
        candidate[0].xyxy[1] = sb+.5
    if extra:
        pred.boxes = extra+pred.boxes


def adjust_heading_rows(page, pred):
    """Keep the heading's layout box off the first line of the body.

    Some layout boxes extend across the ascenders immediately below a
    title. That can split a single word into multiple overlapping blocks.
    Only trim a narrow band below a confirmed, single bold line. The PDF
    text, the body box and the positions of all glyphs remain unchanged.
    """
    if page.rotation or len(pred.boxes) > 160:
        return
    titles = [b for b in pred.boxes if pred.names[b.cls] == "title"]
    bodies = [b for b in pred.boxes if pred.names[b.cls] == "plain text"]
    if not titles or not bodies:
        return
    import pymupdf as fitz
    lines = None
    if any(f[3].endswith(".B") for f in page.get_fonts()):
        lines = [line for block in page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
                 for line in block.get("lines", ()) if line["spans"] and line["dir"] == (1., 0.)]
        if len(lines) <= 500:
            separate_font_titles(page, pred, fitz, lines)
    for title in titles:
        x, y, r, b = map(float, title.xyxy)
        if not (6 <= b-y <= 21 and r-x >= 42):
            continue
        below = [s for s in bodies if abs(x-s.xyxy[0]) < 4 and -0.5 <= s.xyxy[1]-b <= 2
                 and s.xyxy[2] >= r-3 and s.xyxy[3]-s.xyxy[1] >= 14]
        if len(below) != 1:
            continue
        if lines is None:
            lines = [line for block in page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
                     for line in block.get("lines", ()) if line["spans"] and line["dir"] == (1.0, 0.0)]
        window = [line for line in lines if abs(line["bbox"][0]-x) < 4
                  and y <= line["spans"][0]["origin"][1] <= b+15]
        if len(window) < 2:
            continue
        window.sort(key=lambda line: line["spans"][0]["origin"][1])
        heading, body = window[:2]
        if len(heading["spans"]) > 1:
            words = [h for h in heading["spans"] if h["text"].strip()]
            first = [h for h in body["spans"] if h["text"].strip()]
            if (abs(heading["bbox"][2]-r) > 8 or len(words) < 2 or len(first) < 3
                    or any(not h["flags"] & fitz.TEXT_FONT_BOLD for h in words)
                    or any(h["flags"] & fitz.TEXT_FONT_BOLD for h in first)
                    or not all(abs(h["origin"][1]-words[0]["origin"][1]) < .2 for h in words)
                    or not all(abs(h["origin"][1]-first[0]["origin"][1]) < .2 for h in first)
                    or not any(re.search(r"[A-Za-z]{2}-[A-Za-z]{2}", h["text"]) for h in first)):
                continue
            baseline = words[0]["origin"][1]
            end = baseline + .6
            if (0 < b-end < 2.5 and b < first[0]["bbox"][1] < b+2.5
                    and 7 < first[0]["origin"][1]-baseline < 14 and end-y > (b-y)*.7):
                title.xyxy[3] = end
            continue
        if (abs(heading["bbox"][2]-r) > 8 or len(heading["spans"]) != 1
                or body["bbox"][2]-body["bbox"][0] < 58):
            continue
        h, first = heading["spans"][0], body["spans"][0]
        if (not h["flags"] & fitz.TEXT_FONT_BOLD or first["flags"] & fitz.TEXT_FONT_BOLD
                or not re.search(r"[A-Za-z]{3}", h["text"]) or not re.search(r"[A-Za-z]{3}", first["text"])):
            continue
        baseline = h["origin"][1]
        top = first["bbox"][1]
        limit = max(top-0.45, baseline+0.5)
        if (0 <= b-top < 2.5 and limit < top and 0 < b-limit <= 3
                and 5 < first["origin"][1]-baseline <= 17 and limit-y > (b-y)*0.65):
            title.xyxy[3] = limit


def narrative_rows(page, rect):
    """Find one column of quoted prose, with all lines of each cell intact.

    With a single table box the upstream layout parser translates individual
    lines. Never join different PDF blocks or adjacent columns. Only subdivide
    an established column of multi-line quotations, leaving the table header,
    other fields and any ambiguous rows on the ordinary table path.
    """
    import pymupdf as fitz
    x, y, r, b = rect
    if page.rotation or r - x < 220 or b - y < 63:
        return []
    blocks = page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
    if len(blocks) > 300:
        return []
    lines = [line for blk in blocks for line in blk.get("lines", ()) if line["spans"]]
    if len(lines) > 500:
        return []

    def phrase(line):
        return "".join(s["text"] for s in line["spans"]).strip()

    def horizontal(line):
        return line["dir"] == (1.0, 0.0) and not line["wmode"] and line["spans"]

    opening = re.compile(r"""[‘“"'](?:[A-Z\[(]|(?:…|\.{3})\s*[a-zA-Z])""")
    ending = re.compile(r"""[’”"']\.?(?:\s+(?:\([^()]{2,110}\)|[1-9]\d{0,2}[A-Z]\d{1,4}))?\.?$""")
    # A wrapped quotation can have its opening glyph directly after the
    # previous participant code. The text still belongs to separate cells.
    # Only recognise that boundary in an aligned, tagged series, with the
    # ellipsis on the next line and the end of the first word hyphenated.
    lead = re.compile(r"[”’]\s+[1-9]\d{0,2}[A-Z]\d{1,4}“$")
    continued = re.compile(r"(?:…|\.{3})\s*[a-zA-Z].*[a-z]{3,}\u00ad$")
    def split_quote(i):
        if i == 0 or i >= len(items):
            return False
        last, nxt = items[i-1:i+1]
        if not (horizontal(last) and horizontal(nxt) and lead.search(phrase(last))
                and continued.fullmatch(phrase(nxt))):
            return False
        a, c = last["bbox"], nxt["bbox"]
        return (abs(c[0]-a[0]) < 1.1 and a[2] < r-54
                and y < a[1] < a[3] < b and -.6 < c[1]-a[3] < 3.5)

    groups = []
    for block in blocks:
        items = block.get("lines", ())
        for k, line in enumerate(items):
            if not horizontal(line):
                continue
            left, top, right, low = line["bbox"]
            # A single-column list uses a bullet at the margin and
            # hanging indentation, not a key in a preceding column.
            initial = phrase(line)
            bullet = x <= left < x+5 and re.match(r"•\s+", initial)
            if not ((bullet or x + 44 < left < x + .66 * (r - x)) and y < top < low < b
                    and r - 54 < right <= r + 1 and right - left > 122):
                continue
            continuation = not bullet and split_quote(k)
            if not continuation and not opening.match(initial[bullet.end():] if bullet else initial):
                continue
            run = [line]
            for candidate in items[k+1:]:
                a, c, d, e = candidate["bbox"]
                gap = c - run[-1]["bbox"][3]
                aligned = abs(a - left) < 1.1
                if bullet:
                    if phrase(candidate).startswith("•"):
                        break
                    aligned = 5 < a-left < 18 and (len(run) == 1 or abs(a-run[1]["bbox"][0]) < 1.1)
                if not (aligned and -.6 < gap < max(3.5, .4 * (e - c))
                        and d <= r + 1 and e <= b and horizontal(candidate)):
                    break
                if opening.match(phrase(candidate)) or split_quote(k+len(run)):
                    break
                run.append(candidate)
            if not 2 <= len(run) <= 8:
                continue
            phrases = [phrase(part) for part in run]
            text = " ".join(phrases)
            # Never absorb the second response or change the position
            # of the quote character in the source character stream.
            clipped = split_quote(k+len(run)) and lead.search(text)
            check_text = text[:-1] if clipped else text
            if continuation and not re.search(r"[”’]\s+[1-9]\d{0,2}[A-Z]\d{1,4}$", check_text):
                continue
            if (len(text) > 920 or len(re.findall(r"[A-Za-z]{2,}", text)) < (12 if bullet else 18)
                    or len(re.findall("[0-9]", text)) > 14 or not ending.search(check_text)
                    or any(part["bbox"][2] < r - 72 for part in run[:-1])
                    or re.search(r"""[’”"']\s+\d{1,3}[A-Z]\d{1,4}\s*[‘“"']""", check_text)
                    or re.search(r"[=<>_±∑√∆≈→]|https?://|www\.", text)):
                continue
            heights = [part["bbox"][3] - part["bbox"][1] for part in run]
            if min(heights) < 4.25 or max(heights) > 16 or min(heights) < max(heights) * .78:
                continue
            min_x = x if bullet else min(part["bbox"][0] for part in run) - 1
            box = min_x, max(y, top - .12), r, min(b, run[-1]["bbox"][3] + .12)
            # Veto even a partial incursion into an unrelated text line.
            if any(not any(other is t for t in run)
                   and min(other["bbox"][2], r) - max(other["bbox"][0], min_x) > .2
                   and min(other["bbox"][3], box[3]) - max(other["bbox"][1], box[1]) > .3
                   for other in lines):
                continue
            groups.append((box, text))

    if not 3 <= len(groups) <= 36:
        return []
    starts = [box[0] for box, _ in groups]
    if max(starts) - min(starts) > 1.4:
        return []
    groups.sort(key=lambda v: v[0][1])
    if any(first[0][3] >= second[0][1] for first, second in zip(groups, groups[1:])):
        return []
    return groups


# In dense survey summaries the PDF layout engine can group the digits
# of several fractions inside the first sample-size object, leaving
# strings like "/ . %)" in the text. Only restore *printed* plain text
# with its own left and right context. Never calculate the percentages.
sample_size = re.compile(r"\([Nn] *= *[0-9]{1,9}\)")
survey_level = re.compile(r"\([A-Za-z]{2,20} [0-9]{1,3}, [0-9]{1,9}/[0-9]{1,9}, [0-9]{1,3}(?:\.[0-9]{1,4})?%\)")


def record_fraction_runs(guide, lines):
    for i, line in enumerate(lines):
        start = "".join(s["text"] for s in line["spans"])
        if "(" not in start or "=" not in start or len(guide) >= 256:
            continue
        start = " ".join(start.split())
        sample = sample_size.search(start)
        if not sample or not 12 <= sample.start() <= 96:
            continue
        key = ("ratios", start[:sample.start()+2])
        if key in guide:
            guide[key] = None
            continue
        guide[key] = None
        group = lines[i:i+3]
        if len(group) < 3 or any(a["dir"] != (1.0, 0.0) for a in group):
            continue
        if any(abs(b["bbox"][0]-line["bbox"][0]) > 3 or
               not 5 <= b["bbox"][1]-a["bbox"][1] <= 24 for a, b in zip(group, group[1:])):
            continue
        spans = [s for a in group for s in a["spans"]]
        if any(s.get("alpha") != 255 or not s.get("char_flags", 0) & (8 | 16)
               or s["flags"] & 1 or abs(s["size"]-spans[0]["size"]) > .2 for s in spans):
            continue
        raw = " ".join("".join(s["text"] for s in a["spans"]) for a in group)
        raw = " ".join(raw.split())
        end = raw.find("%). ") + 3
        if not 100 <= end <= 640 or len(raw) < end+65:
            continue
        prefix = raw[:end]
        if (not re.fullmatch(r"[ A-Za-z0-9,:.()/%=-]+", raw[:end+65])
                or prefix.count("=") != 1 or prefix.count("/") != prefix.count("%")
                or not 3 <= prefix.count("%") <= 8
                or len(survey_level.findall(prefix)) != prefix.count("%")):
            continue
        guide[key] = (prefix, raw[end:end+65])


def restore_fraction_run(guide, text):
    if (not guide or len(guide) >= 256 or not 150 <= len(text) <= 8000
            or text[:640].count("/ . %") < 2 or text.count("{v1}") != 1):
        return text
    mark = text.find("{v1}")
    item = guide.get(("ratios", text[:mark]))
    if not item or text[mark+4:mark+5] != ")":
        return text
    prefix, tail = item
    end = text.find("%). ") + 3
    if end < 70 or end > 640 or not text.startswith(tail, end):
        return text
    # Require the same unbroken sequence of words, punctuation and all
    # remaining digits. Only digits and commas may have moved into {v1}.
    damaged = "".join(text[:end].replace("{v1}", "=").split())
    j = 0
    for c in "".join(prefix.split()):
        if j < len(damaged) and damaged[j] == c:
            j += 1
        elif c not in "0123456789,":
            return text
    if j != len(damaged):
        return text
    return prefix + text[end:]


def decimal_key(text):
    return re.sub(r"[\s0-9.,]", "", text)


def record_decimal_blocks(guide, page):
    """Keep a small set of single-column source blocks with many decimals."""
    import pymupdf as fitz
    if len(guide) >= 256:
        return
    flags = fitz.TEXTFLAGS_DICT & ~fitz.TEXT_PRESERVE_IMAGES
    for block in page.get_text("dict", flags=flags)["blocks"]:
        lines = block.get("lines", ())
        if 3 <= len(lines) <= 60 and len(guide) < 256:
            record_fraction_runs(guide, lines)
        if not 4 <= len(lines) <= 60 or len(guide) >= 256:
            continue
        if (any(line["dir"] != (1.0, 0.0) for line in lines)
                or any(not 3 <= b["bbox"][1]-a["bbox"][1] <= 30
                       for a, b in zip(lines, lines[1:]))
                or any(abs(line["bbox"][0]-lines[1]["bbox"][0]) > 26 for line in lines)):
            continue
        spans = [s for line in lines for s in line["spans"]]
        if any(s.get("alpha") != 255 or not s.get("char_flags", 0) & (8 | 16) for s in spans):
            continue
        raw = " ".join("".join(s["text"] for s in line["spans"]) for line in lines)
        text = " ".join(raw.replace("\u00ad", " ").split())
        if (not 180 <= len(text) <= 3000 or re.search(r"[{}<>\ufffc\ufffd]|\.\s+\.", text)
                or len(re.findall(r"\b[0-9]+\.[0-9]+\b", text)) < 4):
            continue
        key = decimal_key(text)
        if len(key) < 100:
            continue
        guide[key] = text if key not in guide or guide[key] == text else None


def restore_decimal_order(guide, text):
    # Some text layers report successive digits as a single run, followed
    # by all the decimal points. Use the exact source paragraph only when
    # it unambiguously accounts for every visible non-space character.
    # Once the index is full we can no longer exclude later duplicates.
    if (not guide or len(guide) >= 256 or not 180 <= len(text) <= 3200 or ". ." not in text
            or not re.search(r"\b[0-9]{1,4}(?:[,;]?[ \t]+[0-9]{1,4}){6,}\b", text)):
        return text
    original = guide.get(decimal_key(text))
    if (not original or original[:64] != text[:64] or original[-64:] != text[-64:]
            or sorted("".join(original.split())) != sorted("".join(text.split()))):
        return text
    return original


def record_cell_spaces(guide, text):
    # The PDF engine can replace brackets, or a bracket and a trailing comma,
    # with a single marker. Only use a unique, exact spacing template.
    if (not 42 <= len(text) <= 1024 or len(guide) >= 1024
            or re.search(r"[{}<>\ufffc]|\r|\n", text)):
        return
    for pattern in (r"[\[\]]", r"\[|\],?"):
        proposal = re.sub(pattern, "\ufffc", text)
        if proposal.startswith("•"):
            proposal = "\ufffc"+proposal[1:].lstrip()
        key = re.sub(r"\s+", "", proposal)
        if key in guide and guide[key] != proposal:
            guide[key] = None
        else:
            guide[key] = proposal


def restore_cell_spaces(guide, text):
    if not guide or not 42 <= len(text) <= 1400 or "\ufffc" in text:
        return text
    pattern = r"\{v[0-9]+\}"
    key = re.sub(r"\s+", "", re.sub(pattern, "\ufffc", text))
    saved = guide.get(key)
    if not saved:
        return text
    tokens = re.findall(pattern, text)
    if saved.count("\ufffc") != len(tokens):
        return text
    it = iter(tokens)
    rebuilt = re.sub("\ufffc", lambda m: next(it), saved)
    # No new letters, digits, punctuation or layout markers are permitted.
    return rebuilt if re.sub(r"\s+", "", rebuilt) == re.sub(r"\s+", "", text) else text


def definition_rows(page, rect):
    """Recover two-line definitions broken at discretionary hyphens.

    The hanging indent and a separate label at the start of each row are
    independent evidence of a cell boundary. Require a repeated pattern
    and terminal punctuation. A line near another column fails closed.
    """
    import pymupdf as fitz
    x, y, r, b = rect
    if page.rotation or not 195 <= r - x <= 530 or b - y < 57:
        return []
    lines = [line for blk in page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
             for line in blk.get("lines", ()) if line["spans"] and
             line["bbox"][0] < r and line["bbox"][2] > x and
             line["bbox"][1] < b and line["bbox"][3] > y]
    if not 9 <= len(lines) <= 200:
        return []

    def text(line):
        return "".join(s["text"] for s in line["spans"]).strip()

    def regular(line):
        if line["dir"] != (1.0, 0.0) or line["wmode"] or len(line["spans"]) != 1:
            return False
        span = line["spans"][0]
        return (span.get("alpha") == 255 and not span["flags"] & 1 and
                span.get("char_flags", 0) & (8 | 16))

    groups = []
    split = False
    for first in lines:
        left, top, right, low = first["bbox"]
        if not (x + 40 < left < x + .58 * (r - x) and y < top < low < b and
                5 < low - top < 15 and r - 24 < right <= r + 1 and right - left > 115 and
                regular(first) and re.match(r"^[A-Z][a-z]+ ", text(first)) and
                re.search(r"[a-z]\xad?$", text(first))):
            continue
        labels = [z for z in lines if x - 1 < z["bbox"][0] < x + 5 and
                  z["bbox"][2] + 3 < left and abs(z["bbox"][1] - top) < .7 and
                  regular(z) and re.fullmatch(r"[A-Za-z][A-Za-z -]{1,52}", text(z))]
        if len(labels) != 1:
            continue
        followers = [z for z in lines if 3 < z["bbox"][0] - left < 19 and
                     .1 < z["bbox"][1] - low < 4.5 and z["bbox"][3] <= b and
                     z["bbox"][2] <= r + 1 and regular(z) and
                     re.fullmatch(r"[a-z0-9][^{}=+<>*/]{8,108}[a-zA-Z]\.", text(z))]
        if len(followers) != 1:
            continue
        second = followers[0]
        a, c = (z["spans"][0] for z in (first, second))
        label = text(first) + " " + text(second)
        if (a["font"] != c["font"] or abs(a["size"] - c["size"]) > .2 or
                len(re.findall(r"[a-zA-Z]{2,}", label)) < 7 or
                re.search(r"[{}=+<>*/]|(?:www|doi)\.", label, re.I)):
            continue
        box = left - 1, top - .12, r, second["bbox"][3] + .12
        if any(z is not first and z is not second and
               min(z["bbox"][2], r) - max(z["bbox"][0], box[0]) > .2 and
               min(z["bbox"][3], box[3]) - max(z["bbox"][1], box[1]) > .3 for z in lines):
            return []
        if text(first).endswith("\xad") and text(second)[0].islower():
            split = True
        groups.append((box, label, second["bbox"][0]))
    if not split or not 3 <= len(groups) <= 32:
        return []
    groups.sort(key=lambda pair: pair[0][1])
    for pos in ([box[0] for box, _, _ in groups], [indent for _, _, indent in groups]):
        if max(pos) - min(pos) > 1:
            return []
    if any(u[0][3] >= v[0][1] for u, v in zip(groups, groups[1:])):
        return []
    return [(box, label) for box, label, _ in groups]


def wrapped_labels(page, rect):
    """Keep a cell's prose together when a quoted label wraps mid-word.

    Require two independent blocks in the same rightmost column. Each
    block must be a single run of evenly spaced lines with balanced
    labels, discretionary hyphenation and an unambiguous sentence end.
    """
    import pymupdf as fitz
    x, y, r, b = rect
    if page.rotation or r-x < 235 or b-y < 78:
        return []
    blocks = page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
    lines = [t for block in blocks for t in block.get("lines", ()) if t["spans"]]
    if len(blocks) > 300 or len(lines) > 500:
        return []
    groups = []
    broken_label = False
    for block in blocks:
        run = block.get("lines", ())
        if not 4 <= len(run) <= 14 or any(len(t["spans"]) != 1 for t in run):
            continue
        left, top, right, low = run[0]["bbox"]
        bottom = run[-1]["bbox"][3]
        if not (x+75 < left < r-100 and y < top < low < bottom < b and
                r-38 < right <= r+1 and 5 <= low-top <= 15):
            continue
        head = run[0]["spans"][0]

        def regular(line):
            a, c, d, e = line["bbox"]
            span = line["spans"][0]
            return (line["dir"] == (1., 0.) and not line["wmode"] and
                    abs(left-a) < .8 and abs(e-c-(low-top)) < .4 and d <= r+1 and
                    span["font"] == head["font"] and abs(span["size"]-head["size"]) < .2 and
                    span.get("alpha") == 255 and not span["flags"] & 1 and
                    span.get("char_flags", 0) & (8 | 16))

        if not all(regular(t) for t in run):
            continue
        gaps = [t["bbox"][1]-s["bbox"][3] for s, t in zip(run, run[1:])]
        if not (.05 < min(gaps) and max(gaps) < 3 and max(gaps)-min(gaps) < .35):
            continue
        parts = [t["spans"][0]["text"].strip() for t in run]
        text = " ".join(parts)
        if (not re.fullmatch(r"[A-Z][A-Za-z0-9: .,‘’“”\xad–-]{100,750}\.", text)
                or len(re.findall(r"\b[A-Za-z]{3,}", text)) < 16
                or text.count(".") > 3 or len(re.findall(r"\d", text)) > 18 or "\xad" not in text):
            continue
        if any("\xad" in s and not (re.search(r"[a-z]{3}\xad$", s) and
                                     re.match(r"[a-z]{2}", t)) for s, t in zip(parts, parts[1:])):
            continue
        labels = re.findall(r"‘[^‘’“”]{2,60}’|“[^‘’“”]{2,60}”", text)
        if len(labels) < 2 or len(re.findall(r"[‘’“”]", text)) != len(labels)*2:
            continue
        box = left-1, top-.12, r, bottom+.12
        if any(not any(other is t for t in run) and
               min(other["bbox"][2], r)-max(other["bbox"][0], box[0]) > .2 and
               min(other["bbox"][3], box[3])-max(other["bbox"][1], box[1]) > .3
               for other in lines):
            return []
        broken_label |= any("\xad" in label for label in labels)
        groups.append((box, text))
    if not broken_label or not 2 <= len(groups) <= 24:
        return []
    groups.sort(key=lambda p: p[0][1])
    if (max(v[0] for v, _ in groups)-min(v[0] for v, _ in groups) > .8 or
            any(s[0][3] >= t[0][1] for s, t in zip(groups, groups[1:]))):
        return []
    return groups


def question_rows(page, rect):
    """Keep a two-line survey question inside one rightmost table cell."""
    import pymupdf as fitz
    x, y, r, b = rect
    if page.rotation or r - x < 260 or b - y < 70:
        return []
    blocks = page.get_text("dict", flags=fitz.TEXTFLAGS_TEXT)["blocks"]
    lines = [line for block in blocks for line in block.get("lines", ()) if line["spans"]]
    if len(blocks) > 300 or len(lines) > 500:
        return []

    def text(line):
        return "".join(s["text"] for s in line["spans"]).strip()

    def regular(line, head):
        spans = line["spans"]
        if len(spans) > 60 or line["dir"] != (1., 0.) or line["wmode"]:
            return False
        # A span per word and synthetic spaces are common. Do not join
        # columns or a superscript across a gap on the same baseline.
        return all(s.get("alpha") == 255 and s["font"] == head["font"] and
                   abs(s["size"] - head["size"]) < .15 and not s["flags"] & 1 and
                   s.get("char_flags", 0) & (8 | 16) for s in spans) and all(
            -1.5 <= after["bbox"][0] - before["bbox"][2] < head["size"] * .72
            for before, after in zip(spans, spans[1:]))

    pairs = []
    for block in blocks:
        run = block.get("lines", ())
        if len(run) < 2 or not run[-1]["spans"] or not run[-2]["spans"]:
            continue
        first, second = run[-2:]
        left, top, right, low = first["bbox"]
        start, following, end, bottom = second["bbox"]
        if not (x + 62 < left < r - 135 and r - 36 < right <= r + 1 and
                abs(start - left) < .65 and left + 25 < end <= r + 1 and
                y < top < low < following < bottom < b and 5 < low - top < 14 and
                abs(bottom - following - (low - top)) < .3 and .1 < following - low < 3.5):
            continue
        head = first["spans"][0]
        if not regular(first, head) or not regular(second, head):
            continue
        a, c = text(first), text(second)
        if (not re.fullmatch(r"[A-Z][A-Za-z ,()’'-]{31,104}[a-z]", a)
                or not re.fullmatch(r"[A-Za-z][A-Za-z ,()’'-]{6,100}[a-z](?:\?(?: Please explain\.)?|\.)", c)
                or len(a.split()) < 6 or a.count("(") != a.count(")")
                or c.count("(") != c.count(")")):
            continue
        ask = r"(?:What|When|Where|Which|Who|Why|How|Do|Does|Did|Are|Is|Can|Would|Could|Have|Has|Will)\b"
        if re.match(ask, c) or c.startswith("Please "):
            continue
        if not ((re.match(ask, a) and "?" in c) or
                (re.match(r"Please (?:describe|explain|list) ", a) and c.endswith("."))):
            continue
        # The two lines must be an isolated pair in the same text block.
        # A prior or subsequent line in this column rules out longer cells.
        box = left - 1, top - .12, r, bottom + .12
        if any(line is not first and line is not second and
               min(line["bbox"][2], r) - max(line["bbox"][0], box[0]) > .2 and
               line["bbox"][3] > top - 3.5 and line["bbox"][1] < bottom + 3.5
               for line in lines):
            continue
        pairs.append((box, a + " " + c, low, following))
    if not 3 <= len(pairs) <= 32 or sum("?" in s for _, s, _, _ in pairs) < 3:
        return []
    pairs.sort(key=lambda p: p[0][1])
    if max(p[0][0] for p in pairs) - min(p[0][0] for p in pairs) > .7:
        return []
    # Reject solid and dotted rules, including thin filled rectangles.
    # A request must never span a visible row separator.
    paths = page.get_cdrawings()
    if len(paths) > 12000:
        return []
    for box, _, low, following in pairs:
        for path in paths:
            x0, y0, x1, y1 = path["rect"]
            if (x1 > box[0] and x0 < r and y0 >= low - .2 and
                    y1 <= following + .2 and x1 - x0 > .1):
                return []
    return [(box, s) for box, s, _, _ in pairs]


def separate_narratives(page, pred, guide):
    label = next((i for i, name in pred.names.items() if name == "plain text"), None)
    tables = [q for q in pred.boxes if pred.names[q.cls] == "table"]
    if label is None or len(tables) != 1:
        return
    table = tables[0]
    rect = tuple(map(float, table.xyxy))
    cells = (narrative_rows(page, rect) or definition_rows(page, rect) or
             wrapped_labels(page, rect) or question_rows(page, rect))
    if not cells:
        return

    def overlaps(t, v):
        return (min(t[2], v[2]) - max(t[0], v[0]) > .25
                and min(t[3], v[3]) - max(t[1], v[1]) > .25)

    remainder = [q for q in pred.boxes if q is not table]
    if any(overlaps(q.xyxy, box) for q in remainder for box, _ in cells):
        return
    from babeldoc.docvision.base_doclayout import YoloBox
    import numpy as np
    boxes = []

    def add(bounds, kind):
        if bounds[2] > bounds[0] and bounds[3] > bounds[1]:
            boxes.append(YoloBox(xyxy=np.array(bounds, dtype=np.float32), conf=table.conf, cls=kind))

    x, y, r, b = rect
    left = min(box[0] for box, _ in cells)
    add((x, y, left, b), table.cls)
    previous = y
    for (_, top, _, bottom), _ in cells:
        # The engine rounds layout edges to pixels. Leave a small inset
        # to keep descenders on the line above with their own row.
        inset = 1.75 if left == x else .52
        first, last = top + 1.22, bottom - inset
        add((left, previous, r, first), table.cls)
        add((left, first, r, last), label)
        previous = last
    add((left, previous, r, b), table.cls)
    # The boxes partition exactly the original table. Never mask any part.
    if len(boxes) + len(remainder) > 160:
        return
    pred.boxes = boxes + remainder
    for _, text in cells:
        record_cell_spaces(guide, text.replace("\u00ad", "-"))


class ReferenceLayout:
    """Keep headings apart from body text and protect entire reference columns."""
    def __init__(self, model, candidates, headings=False, guide=None, decimals=None):
        self.decimals = decimals
        self.guide = guide
        self.headings = headings
        self.model = model
        self.candidates = candidates
        self.protected = 0

    def handle_document(self, pages, source, config, save_image):
        for page, pred in self.model.handle_document(pages, source, config, save_image):
            if self.headings or page.page_number in self.candidates:
                try:
                    with self.model.lock:
                        p = source[page.page_number]
                        if not p.rotation and len(pred.boxes) <= 160:
                            if self.headings:
                                adjust_heading_rows(p, pred)
                                adjust_reference_heading(p, pred)
                                extend_table_captions(p, pred, self.guide)
                                align_nested_text(p, pred)
                                align_duplicate_edges(p, pred)
                            if page.page_number in self.candidates:
                                self.protect(p, pred)
                            if self.guide is not None:
                                separate_narratives(p, pred, self.guide)
                                separate_table_notes(p, pred)
                            if self.decimals is not None:
                                record_decimal_blocks(self.decimals, p)
                except (ValueError, RuntimeError, IndexError, KeyError, AttributeError):
                    # Input not understood. Leave the original layout in use.
                    pass
            yield page, pred

    def protect(self, page, pred):
        from babeldoc.docvision.base_doclayout import YoloBox
        import numpy as np
        labels = pred.names
        kind = next((i for i, name in labels.items() if name == "isolate_formula"), None)
        if kind is None:
            return
        words = page.get_text("words")
        if not words or len(words) > 6000:
            return
        boxes = []
        for box in pred.boxes:
            x, y, r, b = map(float, box.xyxy)
            if labels[box.cls] != "plain text" or b-y < 30 or r-x < 84:
                continue
            inside = [w for w in words if x <= (w[0]+w[2])*.5 <= r and y <= (w[1]+w[3])*.5 <= b]
            if not bibliography((x,y,r,b), inside):
                continue
            # Enclose whole glyphs, without expanding into neighbouring lines.
            x = max(0, min(w[0] for w in inside)-1)
            y = max(0, min(w[1] for w in inside)-1)
            r = min(page.rect.width, max(w[2] for w in inside)+1)
            b = min(page.rect.height, max(w[3] for w in inside)+1)
            if x >= r or y >= b:
                continue
            if sum(1 for w in words if x <= (w[0]+w[2])*.5 <= r and y <= (w[1]+w[3])*.5 <= b) != len(inside):
                continue
            boxes.append((x, y, r, b))
        if not boxes:
            return
        def overlap(a, b):
            return max(0,min(a[2],b[2])-max(a[0],b[0])) * max(0,min(a[3],b[3])-max(a[1],b[1]))
        def area(a):
            return (a[2]-a[0]) * (a[3]-a[1])
        # A predictor can return a whole column and overlapping individual
        # entries. Keep the largest one. Do not cover a figure or a table.
        valid = []
        for a in sorted(boxes, key=area, reverse=True):
            if any(overlap(a,other)>0 for other in valid):
                continue
            if any(labels[item.cls] in ("figure","table") and
                   overlap(a,item.xyxy) > .1 * min(area(a),area(item.xyxy)) for item in pred.boxes):
                continue
            valid.append(a)
        if not valid:
            return
        def covers(item):
            return any(overlap(a,item.xyxy) >= .65 * area(item.xyxy) for a in valid)
        original = [item for item in pred.boxes if not covers(item)]
        pred.boxes = [YoloBox(xyxy=np.asarray(a, dtype=np.float32), conf=np.float32(.999), cls=kind)
                      for a in valid] + original
        self.protected += len(valid)
        if "--debug" in sys.argv:
            print("Protected reference columns", page.number+1, valid, file=sys.stderr)


def selected_pages(page_range, total):
    pages = set()
    for part in page_range.split(",") if page_range else []:
        interval = [int(x) for x in part.split("-")]
        if interval[0] < 1 or interval[-1] > total or interval[0] > interval[-1]:
            raise ValueError("pages")
        pages.update(range(interval[0] - 1, interval[-1]))
    selected = sorted(pages) if pages else range(total)
    if not selected:
        raise ValueError("pages")
    return selected


def inspect_text(page, fitz):
    # Both formats use the same extraction flags in the pinned runtime. Parse
    # the page once, then release the text page before loading images or OCR.
    layer = page.get_textpage(flags=fitz.TEXTFLAGS_TEXT)
    text = page.get_text(textpage=layer)
    blocks = page.get_text("blocks", textpage=layer if fitz.TEXTFLAGS_TEXT == fitz.TEXTFLAGS_BLOCKS else None)
    return text, len(blocks)


def inspect_pdf(job, folder, pdf, fitz):
    if not pdf.is_pdf or pdf.needs_pass:
        raise ValueError("locked")
    selected = selected_pages(job["pages"], len(pdf))
    english = chinese = blocks = scans = 0
    drawings = {}
    cover = None
    plates = set()
    references = set()
    candidates = {}
    # Reuse a full text PDF directly. Copying every page to a second
    # document loses links and duplicates image/font objects in large files.
    out = fitz.open() if job["pages"] else None
    sample = []
    room = 8192
    for order, index in enumerate(selected):
        page = pdf[index]
        text, page_blocks = inspect_text(page, fitz)
        searchable = scan_layer(page, fitz)
        if (not searchable and not page.rotation and len(text) <= 90000
                and len(ref_key.findall(text)) >= 2 and len(ref_year.findall(text)) >= 3
                and len(re.findall(r"(?m)^\s*(?:\[\d{1,3}\]|\d{1,3}[.)])\s", text)) >= 3):
            references.add(order)
        if ((len(re.sub(r"\W", "", text)) < 12 and page.get_images()) or
                (searchable and composite_layer(page))):
            # Raster-only pages need a real OCR layer for layout translation.
            # Read only the selected pages, using local English and Chinese data.
            emit("progress", stage="OCR", percent=100 * order / len(selected))
            zoom = min(3, (11_000_000 / max(1, page.rect.get_area())) ** 0.5)
            matrix = fitz.Matrix(zoom, zoom)
            pix = page.get_pixmap(matrix=matrix, colorspace=fitz.csRGB, alpha=False)
            pix.set_dpi(max(1, round(72 * zoom)), max(1, round(72 * zoom)))
            try:
                data = pix.pdfocr_tobytes(language="eng+chi_sim", tessdata=job["ocr"])
                doc = searchable_scan(fitz, page, pix, matrix, data)
                del data, pix
            except Exception as err:
                raise ValueError("ocr") from err
            plain = not (text.strip() or page.rotation or page.first_annot or page.first_widget
                         or composite_layer(page))
            with doc:
                text, page_blocks = inspect_text(doc[0], fitz)
                # Page OCR may miss a small masthead above a large drawing.
                # Retry just that strip on nearly textless, unobstructed scans.
                plate = plain and drawing_sheet(doc[0])
                if plain and not plate and len(re.sub(r"\W", "", text)) < 80:
                    try:
                        band = fitz.Rect(0, 0, page.rect.width, page.rect.height*0.18)
                        head = page.get_pixmap(matrix=matrix, clip=band, colorspace=fitz.csRGB, alpha=False)
                        dpi = max(1, round(72*zoom))
                        head.set_dpi(dpi, dpi)
                        raw = head.pdfocr_tobytes(language="eng+chi_sim", tessdata=job["ocr"])
                        with fitz.open("pdf", raw) as top:
                            plate = drawing_sheet(doc[0], top[0].get_text())
                        del raw, head
                    except (RuntimeError, ValueError):
                        pass
                if plate:
                    plates.add(order)
                if out is None:
                    out = fitz.open()
                    if index:
                        out.insert_pdf(pdf, from_page=0, to_page=index-1, links=False, final=0)
                if plate:
                    # Neither the resampled raster nor its OCR noise belongs
                    # in the output. Keep the exact pixels of this plain scan.
                    out.insert_pdf(pdf, from_page=index, to_page=index, links=False, final=0)
                else:
                    out.insert_pdf(doc)
            scans += 1
        else:
            drawing = None
            if searchable:
                scans += 1
                if not index and job["direction"] != 2:
                    cover = patent_cover(page)
                    if cover:
                        box, subject = cover[0]
                        cover[0] = box, reread_title(fitz, page, box, subject, job.get("ocr"))
                cut = None if cover and not index else drawing_boundary(page)
                if not (cover and not index) and drawing_sheet(page):
                    plates.add(order)
                    cut = None
                if cut:
                    drawing = drawing_page(fitz, page, cut)
                elif (order not in plates and (index or not cover) and job["direction"] != 2
                        and 1000 <= len(text) <= 25000 and len(page.get_images()) == 1):
                    try:
                        columns = numbered_text(page, fitz)
                        fields = column_fields(columns[1]) if columns else None
                        if fields:
                            if columns[0][1] == 1 and fields[0][2]:
                                box, subject, _ = fields[0]
                                fields[0] = box, reread_title(fitz, page, box, subject, job.get("ocr")), True
                            candidates[order] = (columns[0], fields)
                            page_blocks = max(page_blocks, len(fields))
                    except (ValueError, RuntimeError, IndexError, KeyError, AttributeError):
                        pass
            if drawing is not None:
                with drawing:
                    drawings[order] = (page.rect.width, page.rect.height, cut)
                    text, page_blocks = inspect_text(drawing[0], fitz)
                    if out is None:
                        out = fitz.open()
                        if index:
                            out.insert_pdf(pdf, from_page=0, to_page=index-1, links=False, final=0)
                    out.insert_pdf(drawing)
            elif out is not None:
                out.insert_pdf(pdf, from_page=index, to_page=index, links=False, final=int(order+1 == len(selected)))
        if not index and cover:
            text = "\n".join(t for _, t in cover if t)
            page_blocks = 2
        if order in plates:
            text, page_blocks = "", 0
        if room:
            sample.append(text[:room])
            room -= len(sample[-1])
        blocks += 0 if order in plates else max(1, page_blocks)
        han = len(re.findall(r"[\u3400-\u9fff]", text))
        chinese += han
        english += len(text) - han
    if english + chinese == 0 and len(plates) != len(selected):
        raise ValueError("empty")
    if out is not None:
        path = folder / "selected.pdf"
        out.save(path, garbage=3, deflate=True)
        out.close()
    else:
        path = Path(job["file"])
    direction = job["direction"] or (2 if chinese * 3 > english else 1)
    emit("estimate", pages=len(selected), scans=scans, plates=len(plates), form=int(bool(cover)),
         plate_pages=[n+1 for n in sorted(plates)] if "--debug" in sys.argv else None, english=english, chinese=chinese,
         patent=bool(cover or candidates), blocks=blocks, direction=direction, sample="\n".join(sample))
    mode = "on" if scans == len(selected) else "auto" if scans else "off"
    return path, direction, mode, drawings, cover, len(selected), plates, candidates, references


def layout_engine():
    """BabelDOC 0.8.2 CPU layout, with a bounded thread pool per batch."""
    import ast
    import onnxruntime as ort
    from babeldoc.assets.assets import get_doclayout_onnx_model_path
    from babeldoc.docvision.doclayout import OnnxModel

    class CpuLayout(OnnxModel):
        def __init__(self, model_path):
            # The upstream loader retains both a parsed protobuf and a
            # serialized copy during startup. ORT reads the same model and
            # metadata directly from the pinned local path.
            self.model_path = model_path
            opts = ort.SessionOptions()
            opts.intra_op_num_threads = min(6, max(1, ((os.cpu_count() or 2) + 1) // 2))
            opts.add_session_config_entry("session.intra_op.allow_spinning", "0")
            self.model = ort.InferenceSession(str(model_path), sess_options=opts,
                                              providers=["CPUExecutionProvider"])
            fields = self.model.get_modelmeta().custom_metadata_map
            self._stride = ast.literal_eval(fields["stride"])
            self._names = ast.literal_eval(fields["names"])
            self.lock = threading.Lock()

    return CpuLayout(get_doclayout_onnx_model_path())


def engine():
    from babeldoc.assets import embedding_assets_metadata as fonts
    from babeldoc.translator.translator import BaseTranslator
    # Only the bilingual font subsets are installed. Do not trigger BabelDOC's
    # automatic network warmup for unrelated regional variants.
    for tag in ("en", "zh-cn"):
        family = fonts.get_font_family(tag)
        for items in family.values():
            items[:] = [f for f in items if f.startswith(("Noto", "GoNoto", "SourceHanSansCN",
                                                         "SourceHanSerifCN", "LXGWWenKaiGB"))]
    class TextFilter(BaseTranslator):
        name = "pdf-stdio"
        model = "external"
        failed = False
        window = 1

        def __init__(self, *args, **kwargs):
            super().__init__(*args, **kwargs)
            self.cell_guide = {}
            self.decimal_guide = {}
            self.arrivals = threading.Condition()
            self.waiting = []

        def do_llm_translate(self, *args, **kwargs):
            raise NotImplementedError

        def translate(self, text, *args, **kwargs):
            return self.do_translate(text)

        def do_translate(self, text, rate_limit_params=None):
            if not text or not text.strip():
                return text
            if self.cell_guide and type(text) is str:
                text = restore_cell_spaces(self.cell_guide, text)
            if self.decimal_guide and type(text) is str:
                text = restore_decimal_order(self.decimal_guide, text)
                text = restore_fraction_run(self.decimal_guide, text)
            # One leader owns stdin. Each layout worker receives only the
            # answer for its own ticket, even when requests finish out of order.
            with self.arrivals:
                self.arrivals.wait_for(lambda: self.failed or len(self.waiting) < self.window)
                if self.failed:
                    raise RuntimeError("text")
                self.translate_call_count += 1
                ticket = [text, None]
                self.waiting.append(ticket)
                if len(self.waiting) > 1:
                    self.arrivals.notify_all()
                    self.arrivals.wait_for(lambda: self.failed or ticket[1] is not None)
                    if ticket[1] is None:
                        raise RuntimeError("text")
                    return ticket[1]
                try:
                    # Send the first request alone. Never wait indefinitely
                    # for siblings on a short page or at the end of a job.
                    if self.window > 1 and self.translate_call_count > 1:
                        self.arrivals.wait_for(lambda: len(self.waiting) == self.window, timeout=0.012)
                    if len(self.waiting) == 1:
                        emit("translate", text=text, rechecked=isinstance(text, CheckedTitle))
                        answers = [receive().get("text")]
                    else:
                        emit("translate_many", texts=[entry[0] for entry in self.waiting])
                        answers = receive().get("texts")
                    if (not isinstance(answers, list) or len(answers) != len(self.waiting)
                            or any(not isinstance(s, str) or not s.strip() for s in answers)):
                        raise RuntimeError("text")
                    for entry, answer in zip(self.waiting, answers):
                        entry[1] = answer
                    return ticket[1]
                except BaseException:
                    self.failed = True
                    raise
                finally:
                    self.waiting.clear()
                    self.arrivals.notify_all()

        def get_formular_placeholder(self, placeholder_id):
            mark = "{v" + str(placeholder_id) + "}"
            return mark, re.escape(mark)

        def get_rich_text_left_placeholder(self, placeholder_id):
            mark = "<b" + str(placeholder_id) + ">"
            return mark, re.escape(mark)

        def get_rich_text_right_placeholder(self, placeholder_id):
            mark = "</b" + str(placeholder_id) + ">"
            return mark, re.escape(mark)

    return layout_engine(), TextFilter


# A generated OCR layer may paint the first glyph of every paragraph
# before the second glyph of any paragraph. It looks fine, but copying the
# result returns interleaved characters. Accept only self-contained black
# text with absolute horizontal origins and no graphics or clipping commands.
_OCR_BEGIN = b"\nq 0 Tr 0 g 0 G\nBT "
_OCR_END = b" ET\nQ\n"
_OCR_DRAW = re.compile(
    rb"(?:(/([a-zA-Z0-9_.+-]{1,96}) ([0-9]{1,3}(?:\.[0-9]{1,10})?) Tf) )?"
    rb"(1 0 0 1 ([0-9]{1,5}(?:\.[0-9]{1,10})?) ([0-9]{1,5}(?:\.[0-9]{1,10})?) Tm "
    rb"<((?:[0-9A-Fa-f]{2}){1,128})> Tj)"
)


def ordered_ocr(data, width, height):
    """Regroup only streams with strong evidence of interleaving. No new text."""
    if not data or len(data) > 2000000 or not data.endswith(_OCR_END) or data.count(_OCR_BEGIN) != 1:
        return None
    prefix, body = data[:-len(_OCR_END)].split(_OCR_BEGIN)
    if b"\nq 1 g 1 G\n" not in prefix or b"\nBI" in prefix:
        return None
    records = body.split(b"\n")
    if not 160 <= len(records) <= 16000:
        return None
    font = None
    runs = {}
    left, right = [], []
    ems = []
    jumps = cjk = 0
    last_y = None
    for line in records:
        m = _OCR_DRAW.fullmatch(line)
        if not m:
            return None
        if m[1]:
            font, em = m[1], float(m[3])
            han = m[2].startswith(b"SourceHan")
            if not 3 <= em <= 72 or not (han or re.fullmatch(rb"F[0-9]+", m[2])):
                return None
        if not font:
            return None
        x, y = float(m[5]), float(m[6])
        if x >= width or y >= height or (han and len(m[7]) % 4):
            return None
        span = em * len(m[7]) / (4 if han else 2) * (1 if han else 0.6)
        if han:
            cjk += 1
        ems.append(em)
        jumps += last_y is not None and last_y != y
        last_y = y
        runs.setdefault(y, []).append((x, em, span, font, m[4]))
        if x < width / 2:
            left.append(x + span)
        else:
            right.append(x)
    count = len(records)
    if (cjk * 2 < count or jumps < count * .70 or
            not 8 <= len(runs) <= count // 5 or not left or not right):
        return None
    unit = sorted(ems)[len(ems) // 2]
    divided = min(right) - max(left) >= unit * .20
    columns = ({}, {}) if divided else ({},)
    across = 0
    for y, items in runs.items():
        if items[0][0] < width * .4 and items[-1][0] > width * .6:
            across += 1
        for item in items:
            side = int(divided and item[0] >= width / 2)
            row = columns[side].setdefault(y, [])
            if row:
                # Preserve original order within a line even when punctuation
                # slightly overlaps. Do not infer order across gaps or RTL text.
                x, em, span, _, _ = row[-1]
                if item[0] < x - .4 * em or item[0] > x + span + em * .80:
                    return None
            row.append(item)
    if not divided and across < len(runs) * .70:
        return None
    if any(sum(len(row) >= 4 for row in col.values()) < 6 for col in columns):
        return None
    # Keep detached running heads before the columns. Preserve every original
    # font, glyph string, transform and rendering state. Only change order.
    head = min(max(col) for col in columns) + 2 * unit
    seq = sorted((-1 if y > head else side, -y, side)
                 for side, col in enumerate(columns) for y in col)
    out = []
    active = None
    for _, neg_y, side in seq:
        for _, _, _, style, cmd in columns[side][-neg_y]:
            out.append((style + b" " if style != active else b"") + cmd)
            active = style
    return prefix + _OCR_BEGIN + b"\n".join(out) + _OCR_END


def order_scans(pdf, dual, excluded):
    """Apply only to translated pages. A rendering mismatch restores the old stream."""
    import hashlib
    import pymupdf as fitz

    def pixels(page, clip):
        pix = page.get_pixmap(clip=clip, alpha=False, annots=False)
        return hashlib.sha256(pix.samples_mv).digest()

    changed = False
    for n in range(len(pdf)):
        if n in excluded:
            continue
        page = pdf[n]
        w, h = page.rect.width / (2 if dual else 1), page.rect.height
        if page.rotation or not (100 <= w <= 2400 and 100 <= h <= 2400 and w*h <= 2200000):
            continue
        try:
            if dual:
                forms = page.get_xobjects()
                parents = {i for i, _, parent, box in forms
                           if not parent and abs(box[0]-w) < 0.5 and abs(box[2]-2*w) < 0.5}
                streams = [i for i, name, parent, _ in forms if parent in parents and name == "fullpage"]
                if len(streams) != 1 or sum(i == streams[0] for i, _, _, _ in forms) != 1:
                    continue
            else:
                streams = page.get_contents()
                if len(streams) != 1:
                    continue
            ref = streams[0]
            old = pdf.xref_stream(ref)
            new = ordered_ocr(old, w, h)
            if not new or new == old:
                continue
            clip = fitz.Rect(w if dual else 0, 0, page.rect.width, h)
            prior = pixels(page, clip)
        except (ValueError, RuntimeError, KeyError, IndexError, TypeError, AttributeError):
            continue
        keep = False
        try:
            pdf.update_stream(ref, new)
            page = pdf.reload_page(page)
            keep = pixels(page, clip) == prior
            changed |= keep
        except (ValueError, RuntimeError, KeyError, IndexError, TypeError, AttributeError):
            # A failed verification must never leave the edited stream in place.
            keep = False
        finally:
            if not keep:
                pdf.update_stream(ref, old)
    return changed


def protect_drawings(output, kind, drawings, *, restore_order=False, excluded=()):
    """Clip overlong OCR white-outs on translated drawing sheets only.

    BabelDOC 0.8.2 may grow a paragraph all the way down to the paper
    margin. The original drawing stays intact behind the generated white
    rectangles. Intersect just that graphics group with the text area.
    Skip unrecognized wrappers, page geometry, or operator layouts.
    """
    import pymupdf as fitz
    start = b"\nq 1 g 1 G\n"
    end = b"\nQ\nq 0 Tr 0 g 0 G\n"
    rectangle = re.compile(rb"(-?[0-9]+(?:\.[0-9]+)? ){4}re f")
    with fitz.open(output) as pdf:
        changed = False
        for order, (width, height, cut) in drawings.items():
            page = pdf[order]
            multiple = 2 if kind == "dual" else 1
            if page.rotation or abs(page.rect.width-multiple*width) > 0.5 or abs(page.rect.height-height) > 0.5:
                continue
            if multiple == 1:
                streams = page.get_contents()
            else:
                forms = page.get_xobjects()
                parents = {i for i, _, parent, box in forms
                           if not parent and abs(box[0]-width) < 0.5 and abs(box[2]-2*width) < 0.5}
                streams = [i for i, name, parent, _ in forms if parent in parents and name == "fullpage"]
            if len(streams) != 1:
                continue
            ref = streams[0]
            data = pdf.xref_stream(ref)
            if not data or data.count(start) != 1:
                continue
            begin = data.index(start) + len(start)
            final = data.find(end, begin)
            if final < 0:
                continue
            lines = data[begin:final].splitlines()
            if not lines or not all(rectangle.fullmatch(row) for row in lines):
                continue
            # PDF content coordinates use the bottom left corner.
            if all(float(row.split()[1]) >= height-cut for row in lines):
                continue
            clip = ("0 %.5f %.5f %.5f re W n\n" % (height-cut, width, cut)).encode("ascii")
            pdf.update_stream(ref, data[:begin] + clip + data[begin:])
            changed = True
        if restore_order:
            changed = order_scans(pdf, kind == "dual", excluded) or changed
        if changed:
            pdf.saveIncr()


# Only reconstruct destinations from structured data. Do not transplant the
# original annotation dictionary or run any action during translation.
def web_address(uri):
    from urllib.parse import urlsplit
    if not isinstance(uri, str) or not (1 <= len(uri) <= 2048):
        return False
    if not re.fullmatch(r"""https?://[A-Za-z0-9][A-Za-z0-9.-]*(?::\d{1,5})?(?:[/?#][A-Za-z0-9._~:/?#@!$&'()*+,;=%-]*)?""", uri, re.I | re.ASCII):
        return False
    try:
        host = urlsplit(uri)
        return bool(host.hostname and "." in host.hostname and host.port != 0)
    except ValueError:
        return False


def link_target(pdf, fitz, link, sequence):
    import math
    kind = link.get("kind")
    if kind == fitz.LINK_URI:
        uri = link.get("uri")
        if web_address(uri):
            return dict(kind=fitz.LINK_URI, uri=uri)
        return
    if kind not in (fitz.LINK_GOTO, fitz.LINK_NAMED):
        return
    index = link.get("page", -1)
    if index not in sequence:
        return
    name = link.get("nameddest")
    if name:
        # Named destinations returned by get_links may use the PDF's
        # bottom-left origin. Resolve to top-left page coordinates first.
        if not isinstance(name, str) or len(name) > 512 or not re.fullmatch(r"[\w.:/*+-]+", name):
            return
        target, x, y = pdf.resolve_link("#nameddest=" + name)
        if target != index:
            return
    elif kind == fitz.LINK_GOTO:
        point = link.get("to")
        if not isinstance(point, fitz.Point):
            return
        x, y = point
    else:
        return
    page = pdf[index]
    size = page.rect
    if (page.rotation or abs(page.cropbox_position) > 0.1
            or not isinstance(x, (float, int)) or not isinstance(y, (float, int))
            or not math.isfinite(x) or not math.isfinite(y)
            or not 0 <= x <= size.width or not 0 <= y <= size.height):
        return
    return dict(kind=fitz.LINK_GOTO, page=sequence[index], to=fitz.Point(x, y), zoom=0)


def continuous_box(boxes, start, length, fitz):
    span = boxes[start:start+length]
    if not span:
        return
    rect = fitz.Rect(span[0])
    for box in span[1:]:
        if box.x0 < rect.x0-1 or box.x0 > rect.x1+rect.height or box.y1 <= rect.y0 or box.y0 >= rect.y1:
            return
        rect.include_rect(box)
    if rect.width < 480 and rect.height < 48:
        return rect


def adjacent_lines(top, bottom, page):
    if top is None or bottom is None or not page.contains(top) or not page.contains(bottom):
        return False
    size = max(top.height, bottom.height)
    return (min(top.height, bottom.height) >= .60 * size
            and .65 * size <= bottom.y0 - top.y0 <= 1.85 * size
            and size < top.x0 - bottom.x0 < page.width * .47)


def figure_regions(text, boxes, fitz, breaks=None, area=None):
    labels = r"(?P<supp>Supplementary|Suppl\.?|补充|附)?(?:(?P<f>Figs?\.?|Figures?|图)|(?P<t>Tables?|Tab\.?|表)|Eqs?\.?|Equations?|(?<![a-zA-Z])(?:eqs?\.?|equations?)|公式|方程式?|(?<=[由从用将如见按据至到和与及入照了。,(、])式)"
    suffix = r"(?P<id>S?\d{1,4}(?:[A-Z](?:[-,][A-Z]){0,8})?)(?!\d)"
    for m in re.finditer(labels + suffix, text):
        key = ("figure" if m["f"] else "table" if m["t"] else "equation", bool(m["supp"]), m["id"])
        bounds = continuous_box(boxes, m.start(), len(m[0]), fitz)
        if (bounds is None and breaks is not None and area is not None
                and re.fullmatch(r"(?:图|表)S?\d{1,4}[A-Z]?", m[0])):
            # A short label can wrap just before the number. Use only
            # consecutive lines in the same column. Compare the first glyph
            # to the source position, retaining the number as a separate hit
            # area so that the space between lines is never clickable.
            pos = m.start()
            head = boxes[pos]
            tail = continuous_box(boxes, pos+1, m.end()-pos-1, fitz)
            if (adjacent_lines(head, tail, area)
                    and head.width >= 3 and tail.width >= 2
                    and region_indices(boxes, head) == [pos]
                    and region_indices(boxes, tail) == list(range(pos+1, m.end()))):
                bounds = head
                breaks[tuple(head)] = (tail,)
        if bounds is not None:
            yield key, m.start(), bounds


def matching_box(page, location, origins, matches, start):
    if len(origins) != len(matches):
        return
    rank = next((i for i, (at, _) in enumerate(origins) if at == start), None)
    if rank is None:
        return
    rect = matches[rank][1]
    if len(matches) > 1:
        # Only accept reciprocal nearest matches with the same order.
        def nearest(a, group):
            return min(range(len(group)), key=lambda j: abs(group[j][1].tl - a.tl))
        if nearest(location, matches) != rank or nearest(rect, origins) != rank:
            return
    if (abs(rect.x0-location.x0) < page.width*0.40 and abs(rect.y0-location.y0) < page.height*0.22
            and page.contains(rect)):
        return rect


def page_text_regions(page, fitz, offset, breaks=None, area=None):
    """Map each visible character to the same local coordinate space per half."""
    import unicodedata
    chars = []
    boxes = []
    flags = fitz.TEXTFLAGS_RAWDICT & ~fitz.TEXT_PRESERVE_IMAGES
    for block in page.get_text("rawdict", flags=flags)["blocks"]:
        for line in block.get("lines", ()):
            for span in line["spans"]:
                for item in span["chars"]:
                    x, y, r, b = item["bbox"]
                    if (x+r)/2 < offset or x >= r or y >= b:
                        continue
                    for ch in unicodedata.normalize("NFKC", item["c"]):
                        if not ch.isspace() and ch not in "\u200b\xad":
                            chars.append(ch)
                            boxes.append(fitz.Rect(x-offset, y, r-offset, b))
    # Match a citation as a whole group and then select the corresponding
    # digits. Never link a bare number found elsewhere in a paragraph.
    text = "".join(chars).replace("–", "-").replace("−", "-").replace("，", ",")
    groups = {}
    numbers = r"\d{1,4}(?:[,\-;]\d{1,4}){0,24}"
    for m in re.finditer(r"\[" + numbers + r"\]|\(" + numbers + r"\)", text):
        for token in re.finditer(r"\d+", m[0]):
            start = m.start()+token.start()
            rect = continuous_box(boxes, start, len(token[0]), fitz)
            if rect is not None:
                groups.setdefault((m[0], token.start()), []).append((start, rect))
    for key, start, rect in figure_regions(text, boxes, fitz, breaks, area):
        groups.setdefault(key, []).append((start, rect))
    return text, boxes, groups


def region_indices(boxes, region):
    return [i for i, rect in enumerate(boxes) if region.x0 <= (rect.x0+rect.x1)/2 <= region.x1
            and region.y0 <= (rect.y0+rect.y1)/2 <= region.y1]


def add_separate_caption(fitz, source, key, origins):
    """An uppercase caption on its own line also counts during pairing."""
    label, supplementary, number = key
    if supplementary or label not in ("figure", "table"):
        return origins
    text, boxes, _ = source
    caption = label.upper()+number
    if text.count(caption) != 1:
        return origins
    start = text.index(caption)
    end = start + len(caption)
    rect = continuous_box(boxes, start, len(caption), fitz)
    if rect is None or region_indices(boxes, rect) != list(range(start, end)):
        return origins
    # Do not count the start of "TABLE 11" as "TABLE 1", a lettered
    # subfigure, a supplement, or an all-caps reference in running prose.
    for pos in (start-1, end):
        if 0 <= pos < len(boxes) and boxes[pos].y1 > rect.y0 and boxes[pos].y0 < rect.y1:
            return origins
    return sorted([*origins, (start, rect)], key=lambda p: p[0])


def translated_region(fitz, page, location, source, target, uri):
    first, boxes, before = source
    second, other, after = target
    index = region_indices(boxes, location)
    if not index or index[-1]-index[0]+1 != len(index):
        return
    label = first[index[0]:index[-1]+1]
    if uri is None:
        for key, origins in before.items():
            if len(key) == 2:
                expected = re.match(r"\d+", key[0][key[1]:])[0]
                if expected != label:
                    continue
            else:
                base = next((rect for start, rect in origins if start == index[0]), None)
                if (base is None or not label.rstrip(".,;:。").endswith(key[2])
                        or abs(base.br - location.br) > max(10, location.height)):
                    continue
                if len(after.get(key, ())) == len(origins)+1:
                    origins = add_separate_caption(fitz, source, key, origins)
            bound = matching_box(page, location, origins, after.get(key, ()), index[0])
            if bound is not None:
                return bound
    elif len(label) >= 12 and label in uri and first.count(label) == 1 and second.count(label) == 1:
        at = second.find(label)
        rect = continuous_box(other, at, len(label), fitz)
        if rect is not None:
            return matching_box(page, location, [(index[0], location)], [(at, rect)], index[0])
    # Unmoved DOI, URL or citation label. Translated prose does not
    # inherit a hit area just because it occupies the same column.
    if "\ufffd" in label or not (len(label) >= 5 or uri is None and label.isdecimal()):
        return
    at = region_indices(other, location)
    if len(at) != len(index) or at[-1]-at[0]+1 != len(at) or second[at[0]:at[-1]+1] != label:
        return
    if len(label) < 5:
        # An unchanged numbered bibliography entry often has a return
        # link. Match its text as well as the number and original position.
        following = first[index[-1]+1:index[-1]+17]
        if (len(following) < 12 or not following.startswith(".")
                or following.replace("、", ",") != second[at[-1]+1:at[-1]+17].replace("、", ",")):
            return
    return fitz.Rect(location)


def wrapped_web_regions(fitz, page, location, source, target, uri):
    """Recover a unique full URL after a line break in the translation."""
    first, boxes, _ = source
    second, other, _ = target
    if not web_address(uri):
        return ()
    indices = region_indices(boxes, location)
    if len(indices) < 12 or indices[-1] - indices[0] + 1 != len(indices):
        return ()
    start = indices[0]
    label = first[start:indices[-1]+1]
    doi = re.fullmatch(r"https?://(?:dx\.)?doi\.org/+(10\.\d{4,9}/.+)", uri, re.I | re.ASCII)
    prefix = ""
    if label != uri and not (doi and label == doi[1]):
        # Some PDFs put the scheme on a separate line and give the rest
        # of the address its own annotation. Only accept that entire suffix
        # when both pages spell the same complete and unique URL.
        prefix = uri[:uri.find("://")+3]
        pos = start - len(prefix)
        if (pos < 0 or prefix + label != uri or first[pos:start] != prefix
                or first.count(uri) != 1 or second.count(uri) != 1
                or not adjacent_lines(continuous_box(boxes, pos, len(prefix), fitz),
                                      continuous_box(boxes, start, len(label), fitz), page)):
            return ()
    if (first.count(label) != 1 or second.count(label) != 1
            or continuous_box(boxes, start, len(label), fitz) is None):
        return ()
    at = second.find(label)
    end = at + len(label)
    # Avoid linking a substring of a longer address. Spaces removed during
    # indexing are still visible in the gap between consecutive glyphs.
    def joined(i):
        return (0 < i < len(other) and abs(other[i].y0-other[i-1].y0) < 1
                and other[i].x0 >= other[i-1].x0 and other[i].x0-other[i-1].x1 < 0.6)

    address_start = at - len(prefix)
    if prefix and (address_start < 0 or second[address_start:at] != prefix or
                   continuous_box(other, address_start, len(prefix)+1, fitz) is None):
        return ()
    if ((joined(address_start) and re.match(r"[A-Za-z0-9_/#?=]", second[address_start-1]))
            or (joined(end) and re.match(r"[A-Za-z0-9_/#?=%&+-]", second[end]))
            or (joined(end) and joined(end+1) and re.match(r"\.[a-zA-Z]", second[end:end+2]))):
        return ()
    # The address can move from the right margin to the start of the
    # next line. Accept that large shift only for a unique, exact label
    # in a narrow vertical band, with no other text inside the region.
    breaks = [i for i in range(at + 1, end) if other[i].x0 < other[i - 1].x0 - 1]
    if not breaks:
        rect = continuous_box(other, at, len(label), fitz)
        if (rect is not None and page.contains(rect)
                and 0.40 * page.width <= abs(rect.x0-location.x0) < 0.65 * page.width
                and abs(rect.y0-location.y0) < 0.12 * page.height
                and 0.5 * location.width < rect.width < 2 * location.width
                and 0.5 * location.height < rect.height < 2 * location.height
                and region_indices(other, rect) == list(range(at, end))):
            return (rect,)
        return ()
    if len(breaks) != 1:
        return ()
    cut = breaks[0]
    a = continuous_box(other, at, cut - at, fitz)
    b = continuous_box(other, cut, end - cut, fitz)
    if a is None or b is None or min(a.width, b.width) < 3:
        return ()
    height = max(a.height, b.height)
    if (not 0.65 * height <= b.y0 - a.y0 <= 1.8 * height
            or min(a.height, b.height) < height * 0.6
            or b.x0 > a.x0 + height or a.x0 - b.x0 > page.width * 0.4):
        return ()
    for left, right, rect in ((at, cut, a), (cut, end, b)):
        if matching_box(page, location, [(start, location)], [(left, rect)], start) is None:
            return ()
        # A merged region must not include neighbouring prose or a second
        # overprinted text layer.
        if region_indices(other, rect) != list(range(left, right)):
            return ()
    return a, b


def active_links(pdf, fitz, src, sequence, area):
    for item in src.get_links():
        hit = item["from"]
        if hit.is_empty or not area.contains(hit) or hit.get_area() > area.get_area()*0.10:
            continue
        if item.get("xref", 0) <= 0:
            continue
        flag, value = pdf.xref_get_key(item["xref"], "F")
        if flag == "int" and int(value) & (1 | 2 | 32):
            continue
        target = link_target(pdf, fitz, item, sequence)
        if target:
            yield hit, target


def reaches_column(boxes, start, x):
    """Check the same line actually extends as far as the other hit."""
    origin = boxes[start]
    step = 1 if x > origin.x0 else -1
    previous = origin
    for j in range(1, 161):
        pos = start + j*step
        if not 0 <= pos < len(boxes):
            return False
        glyph = boxes[pos]
        left, right = (previous, glyph) if step > 0 else (glyph, previous)
        if (right.x0 < left.x0-1 or right.x0-left.x1 > min(10, 1.5*origin.height)
                or abs(glyph.y0+glyph.y1-origin.y0-origin.y1) > 2*origin.height):
            return False
        if glyph.x0-1 <= x <= glyph.x1+1:
            return True
        previous = glyph
    return False


def wrapped_reference_line(boxes, pos, x):
    """A short final line can follow a full line spanning both positions."""
    if pos < 3 or x <= boxes[pos].x1:
        return False
    base = boxes[pos-2]
    for j in range(pos-2, max(0, pos-42), -1):
        first, prev = boxes[j], boxes[j-1]
        if abs(first.y0-base.y0) > 1 or abs(first.y1-base.y1) > 1:
            return False
        if prev.x0 > first.x1:
            return (prev.x1 >= x and abs(prev.height-first.height) < 1
                    and .8*first.height < first.y0-prev.y0 < 1.6*first.height
                    and reaches_column(boxes, j-1, first.x0))
        if prev.x1 < first.x0-base.height or prev.x0 > first.x0+1:
            return False
    return False


def raised_reference(text, boxes, pos, number, rect):
    """A superscript at a sentence end may move up several lines."""
    end = pos+len(number)
    if (pos < 2 or end+1 >= len(boxes) or (text[pos-1], text[end]) not in (("(", ")"), ("[", "]"))
            or text[end+1] not in ".。"):
        return False
    before, opening, closing, stop = boxes[pos-2], boxes[pos-1], boxes[end], boxes[end+1]
    return (abs(before.x1-opening.x0) <= rect.height and abs(stop.x0-closing.x1) <= rect.height
            and all(abs(r.y0-rect.y0) < .5 and abs(r.y1-rect.y1) < .5 for r in (opening, closing))
            and all(r.height > rect.height*1.2 and r.y0 < rect.y1 < r.y1-rect.height*.25
                    for r in (before, stop)))


def aligned_citation(page, location, source, translated, links, target):
    """Verify every original target when a citation moves during reflow."""
    if "page" not in target:
        return
    first, boxes, groups = source
    second, other, matches = translated
    positions = region_indices(boxes, location)
    if not positions or len(positions) > 10 or positions[-1]-positions[0]+1 != len(positions):
        return
    label = first[positions[0]:positions[-1]+1]
    numeric = label.isdecimal() and len(label) <= 4
    if not numeric and not re.fullmatch(r"(?:Figure|Table)[0-9]{1,4}", label):
        return
    for key, origins in groups.items():
        if not 1 <= len(origins) <= 16:
            continue
        if numeric:
            if len(key) != 2 or re.match(r"\d+", key[0][key[1]:])[0] != label:
                continue
            expected = label
        else:
            # Multiple mentions can exchange their left/right positions.
            # Only map full labels when every mention links to the same
            # destination. A caption or a partial link disqualifies it.
            if (len(key) != 3 or len(origins) < 2 or key[1] or key[0] not in ("figure", "table")
                    or label != key[0].title()+key[2]):
                continue
            expected = ("图" if key[0] == "figure" else "表")+key[2]
        rank = next((i for i, (at, _) in enumerate(origins) if at == positions[0]), None)
        if rank is None:
            continue
        dest = matches.get(key, ())
        # Two panels can refer to the same table in one sentence, while
        # the translation names that table once. Only one clickable label
        # remains. Verify both original annotations against that same label
        # and destination. A second pass must never create a duplicate.
        if not numeric and len(origins) == 2 and len(dest) == 1:
            if rank != 0:
                return
            dest = dest * 2
        if len(dest) != len(origins):
            return
        for (at, rect), (pos, translated_box) in zip(origins, dest):
            # A number in an unlinked group, or overlapping annotations,
            # cannot inherit another occurrence's destination.
            centre = (rect.tl+rect.br)*.5
            anchors = [(box, ref) for box, ref in links if box.contains(centre)]
            # An equation number at the unmoved right margin is not
            # another reference to itself. Leave that occurrence inert.
            if (not anchors and numeric and key[0] == "("+label+")" and at != positions[0]
                    and rect.x0 > page.width*.75
                    and not any(b.intersects(rect) for b, _ in links)
                    and all(abs(boxes[at+i].tl-other[pos+i].tl) < .2
                            and abs(boxes[at+i].br-other[pos+i].br) < .2
                            for i in range(-1, len(label)+1))
                    and re.search(r"(?:Eqs?\.?|Equations?)\($", first[max(0, positions[0]-12):positions[0]])
                    and re.search(r"(?:式|方程|Eqs?\.?|Equations?)\($",
                                  second[max(0, dest[rank][0]-12):dest[rank][0]])):
                continue
            if len(anchors) != 1:
                return
            box, ref = anchors[0]
            if (ref != target or abs(box.tl-rect.tl) > 2 or abs(box.br-rect.br) > 2
                    or abs(rect.y0-translated_box.y0) > page.height*.08
                    or not page.contains(translated_box)
                    or not first.startswith(label, at) or not second.startswith(expected, pos)
                    or region_indices(other, translated_box) != list(range(pos, pos+len(expected)))):
                return
            if len(origins) > 1:
                if abs(rect.x0-translated_box.x0) > page.width*.4:
                    return
            else:
                across = reaches_column(boxes, at, translated_box.x0)
                back = reaches_column(other, pos, rect.x0)
                dy = abs(rect.y0-translated_box.y0)
                if not across or not back or dy > max(8, rect.height):
                    if (dy > min(page.height*.04, rect.height*4)
                            or abs(rect.height-translated_box.height) > .25
                            or abs(rect.width-translated_box.width) > .25
                            or not raised_reference(first, boxes, at, label, rect)
                            or not raised_reference(second, other, pos, expected, translated_box)
                            or not (across or wrapped_reference_line(boxes, at, translated_box.x0))
                            or not (back or wrapped_reference_line(other, pos, rect.x0))):
                        return
        return dest[rank][1]


def transfer_links(fitz, pdf, doc, sequence, dual):
    changed = 0
    for old, new in sequence.items():
        src = pdf[old]
        if src.rotation or abs(src.cropbox_position) > 0.1 or not src.first_link:
            continue
        dest = doc[new]
        area = src.rect
        shift = area.width if dual else 0
        if (dest.rotation or dest.first_link or abs(dest.rect.width-area.width-shift) > 0.1
                or abs(dest.rect.height-area.height) > 0.1):
            continue
        original = translated = None
        links = list(active_links(pdf, fitz, src, sequence, area))
        for hit, target in links:
            if dual:
                dest.insert_link({**target, "from": hit})
                changed += 1
            if original is None:
                original = page_text_regions(src, fitz, 0)
                breaks = {}
                translated = page_text_regions(dest, fitz, shift, breaks, area)
            other = translated_region(fitz, area, hit, original, translated, target.get("uri"))
            if other is None and "page" in target:
                other = aligned_citation(area, hit, original, translated, links, target)
            if other is None and "uri" in target:
                for box in wrapped_web_regions(fitz, area, hit, original, translated, target["uri"]):
                    dest.insert_link({**target, "from": box + (shift, 0, shift, 0)})
                    changed += 1
            if other is not None:
                if dual and "page" in target:
                    target = dict(target, to=target["to"] + fitz.Point(doc[target["page"]].rect.width/2, 0))
                extra = breaks.get(tuple(other), ()) if "page" in target else ()
                for part in (other,) + extra:
                    dest.insert_link({**target, "from": part + (shift, 0, shift, 0)})
                    changed += 1
    return changed


def recover_outline_titles(doc, fitz, expected, written):
    """Repair known one-byte PDF string conversions without changing actions."""
    if len(expected) != len(written):
        return 0
    # A one-byte nonbreaking space can become a euro sign in PDFDocEncoding.
    # A soft hyphen can become NUL, and a control character a middle dot.
    converted = str.maketrans({"\u00a0": "€", "\u00ad": "\x00", "\x06": "·"})
    corrections = []
    for index, (entry, row) in enumerate(zip(expected, written)):
        level, text, page = entry[:3]
        if level != row[0] or page != row[2]:
            return 0
        if text == row[1]:
            continue
        if (not 1 <= page <= len(doc) or not text.strip()
                or not all(ord(c) <= 255 for c in text)
                or text.translate(converted) != row[1]):
            return 0
        corrections.append((index, text, page))
    if not corrections:
        return 0
    details = doc.get_toc(simple=False)
    if len(details) != len(written):
        return 0
    changed = 0
    for index, text, page in corrections:
        info = details[index][3]
        node = info.get("xref", 0)
        if (node > 0 and info.get("kind") == fitz.LINK_GOTO and info.get("page") == page-1
                and doc.xref_get_key(node, "Title")[0] == "string"):
            doc.xref_set_key(node, "Title", "<FEFF" + text.encode("utf-16-be").hex() + ">")
            changed += 1
    return changed


def chapter_links(pdf, doc, fitz, sequence):
    """Keep resolved local chapters, including distinct headings on one page."""
    source = pdf.get_toc(simple=False)
    if not source:
        return 0
    current = doc.get_toc()
    if current:
        if len(sequence) != len(pdf) or any(sequence.get(i) != i for i in range(len(pdf))):
            return 0
        if current != [entry[:3] for entry in source]:
            return recover_outline_titles(doc, fitz, source, current)
    items = []
    parents = []
    for index, (level, title, number, link) in enumerate(source):
        parents = parents[:max(0, level-1)]
        target = link_target(pdf, fitz, link, sequence) if number-1 in sequence and title.strip() else None
        active = bool(target and target.get("page") == sequence[number-1])
        parents.append(active)
        if active:
            for name in ("bold", "italic", "color", "collapse"):
                if name in link:
                    target[name] = link[name]
            if current:
                doc.set_toc_item(index, dest_dict=target)
            items.append([sum(parents), title, target["page"]+1, target])
    if items and not current:
        doc.set_toc(items)
        recover_outline_titles(doc, fitz, items, doc.get_toc())
    return len(items)


def source_stamp(path):
    info = Path(path).stat()
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns


def restore_navigation(path, stamp, pages, folder, output):
    """Navigation is optional. A failure must leave a readable translation."""
    import pymupdf as fitz
    from tempfile import TemporaryDirectory
    try:
        if source_stamp(path) != stamp:
            return
        with fitz.open(path) as pdf:
            linked = pdf.has_links()
            if not linked and not pdf.get_toc():
                return
            sequence = {n: j for j, n in enumerate(selected_pages(pages, len(pdf)))}
            for kind in ("dual", "mono"):
                if output not in (kind, "both"):
                    continue
                target = folder / (kind + ".pdf")
                if target.resolve() == Path(path).resolve() or target.resolve().parent != folder:
                    continue
                with TemporaryDirectory(dir=folder) as tmp:
                    candidate = Path(tmp) / "linked.pdf"
                    with fitz.open(target) as doc:
                        if len(doc) != len(sequence):
                            continue
                        # A remapped destination must still refer to a page
                        # with the same origin, scale and orientation.
                        scale = 2 if kind == "dual" else 1
                        aligned = {}
                        for old, new in sequence.items():
                            src = pdf[old]
                            dest = doc[new]
                            if (src.rotation or dest.rotation or abs(src.cropbox_position) > 0.1
                                    or abs(dest.cropbox_position) > 0.1
                                    or abs(dest.rect.width-src.rect.width*scale) > 0.1
                                    or abs(dest.rect.height-src.rect.height) > 0.1):
                                continue
                            aligned[old] = new
                        marks = chapter_links(pdf, doc, fitz, aligned)
                        hits = transfer_links(fitz, pdf, doc, aligned, kind == "dual") if linked else 0
                        if not (marks or hits):
                            continue
                        doc.save(candidate, garbage=0)
                    with fitz.open(candidate) as check:
                        if len(check) != len(sequence) or check.is_repaired:
                            continue
                    candidate.replace(target)
                    if "--debug" in sys.argv:
                        print(kind, "links added", hits, "outline entries", marks, file=sys.stderr)
    except Exception:
        if "--debug" in sys.argv:
            import traceback
            traceback.print_exc(file=sys.stderr)


async def render(folder, settings, runtime, output, window=1):
    from babeldoc.format.pdf.translation_config import TranslationConfig
    from babeldoc.format.pdf.high_level import async_translate
    path, direction, ocr_mode, drawings, cover, pages, plates, candidates, references = settings
    source, target = ("zh-cn", "en") if direction == 2 else ("en", "zh-cn")
    layout, cls = runtime
    headings = direction == 1 and ocr_mode == "off" and not cover and not candidates
    translator = cls(source, target, True)
    if references or headings:
        layout = ReferenceLayout(layout, references, headings,
                                 getattr(translator, "cell_guide", None) if headings else None,
                                 getattr(translator, "decimal_guide", None) if headings else None)
    if cover:
        with translated_form(path, cover, translator) as form:
            form.save(folder / "front.pdf", garbage=3, deflate=True)
    protected = plates | ({0} if cover else set())
    remaining = pages - len(protected)
    passed = 0
    columns = set()
    if direction == 1 and candidates and remaining > 0:
        columns = render_numbered(path, folder, runtime[0], candidates, translator, remaining)
        protected |= columns
        passed = int(96 * len(columns) / remaining)
    if len(protected) == pages:
        for kind in ("dual", "mono"):
            if output in (kind, "both"):
                attach_fixed(path, folder, kind, pages, protected, columns=columns)
        return translator.translate_call_count
    # Cover fields (including OCR rechecks) and linked column fragments above
    # are sequential. Only ordinary independent layout paragraphs can overlap.
    translator.window = window
    cfg = TranslationConfig(translator=translator, input_file=str(path), lang_in=source, lang_out=target,
                            pages=translated_ranges(pages, protected) if protected else None,
                            doc_layout_model=layout, output_dir=folder, working_dir=folder / "work",
                            no_mono=output == "dual", no_dual=output == "mono", qps=20, pool_max_workers=window,
                            use_rich_pbar=False, auto_extract_glossary=False, save_auto_extracted_glossary=False,
                            disable_same_text_fallback=True, min_text_length=2, report_interval=0.25,
                            # Keep unmapped mathematical glyphs in their source font.
                            # A decoder replacement character has no safe plain-text
                            # equivalent and must not be translated or guessed.
                            # Unicode compatibility folding can silently turn
                            # 1½ into 11⁄2, or the exponent in 10⁸ into a digit.
                            # Preserve these glyphs before normalization.
                            formular_char_pattern=r"[\ufffd\u00b2\u00b3\u00b9\u00bc-\u00be\u2070-\u209c\u2150-\u215f\u2189]", ocr_mode=ocr_mode)
    last = -1
    async for event in async_translate(cfg):
        if event["type"] == "error":
            raise RuntimeError(event["error"])
        if event["type"] == "finish":
            result = event["translate_result"]
            if translator.failed or not (translator.translate_call_count or references and layout.protected):
                raise ValueError("empty")
            for kind, path_out in [("dual", result.dual_pdf_path), ("mono", result.mono_pdf_path)]:
                if output in (kind, "both"):
                    original = Path(path_out).resolve()
                    if original.parent != folder or original.suffix.lower() != ".pdf":
                        raise ValueError("result")
                    reorder = direction == 1 and ocr_mode != "off"
                    if drawings or reorder:
                        protect_drawings(original, kind, drawings, restore_order=reorder,
                                         excluded=protected | references | set(drawings))
                    if protected:
                        attach_fixed(path, folder, kind, pages, protected, original, columns)
                    else:
                        original.replace(folder / (kind + ".pdf"))
            return translator.translate_call_count
        percent = max(last, passed + int(event.get("overall_progress", 0) * (100-passed) / 100))
        if percent != last:
            emit("progress", percent=percent, stage=event.get("stage", ""))
            last = percent
    raise ValueError("result")


def main():
    runtime = None
    entries = {}
    while True:
        try:
            job = receive()
            if job["cmd"] == "exit":
                return
            folder = Path(job["folder"]).resolve()
            if job["cmd"] == "analyze":
                stamp = source_stamp(job["file"])
                entries[folder] = (preflight(job, folder), job["file"], stamp, job["pages"])
            elif job["cmd"] == "render":
                settings, source, stamp, selection = entries.pop(folder)
                path, _, _, _, _, pages, plates, _, _ = settings
                if len(plates) == pages:
                    for kind in ("dual", "mono"):
                        if job["output"] in (kind, "both"):
                            attach_fixed(path, folder, kind, pages, plates)
                    count = 0
                else:
                    if runtime is None:
                        runtime = engine()
                    window = job.get("window", 1)
                    if type(window) is not int or not 1 <= window <= 4:
                        raise ValueError("window")
                    count = asyncio.run(render(folder, settings, runtime, job["output"], window))
                restore_navigation(source, stamp, selection, folder, job["output"])
                emit("done", count=count)
            else:
                raise ValueError("command")
        except EOFError:
            return
        except Exception as error:
            if "--debug" in sys.argv:
                import traceback
                traceback.print_exc(file=sys.stderr)
            reason = str(error) if str(error) in ("locked", "pages", "ocr", "empty", "result") else "failed"
            emit("error", reason=reason)


if __name__ == "__main__":
    main()
