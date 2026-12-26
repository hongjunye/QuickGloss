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
call_lock = threading.Lock()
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


class ReferenceLayout:
    """Delegate layout detection, protecting only complete numbered columns."""
    def __init__(self, model, candidates):
        self.model = model
        self.candidates = candidates
        self.protected = 0

    def handle_document(self, pages, source, config, save_image):
        for page, pred in self.model.handle_document(pages, source, config, save_image):
            if page.page_number in self.candidates:
                try:
                    with self.model.lock:
                        p = source[page.page_number]
                        if not p.rotation and len(pred.boxes) <= 160:
                            self.protect(p, pred)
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
        text = page.get_text()
        page_blocks = len(page.get_text("blocks"))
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
                text = doc[0].get_text()
                page_blocks = len(doc[0].get_text("blocks"))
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
                    text = drawing[0].get_text()
                    page_blocks = len(drawing[0].get_text("blocks"))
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

        def do_llm_translate(self, *args, **kwargs):
            raise NotImplementedError

        def translate(self, text, *args, **kwargs):
            return self.do_translate(text)

        def do_translate(self, text, rate_limit_params=None):
            if not text or not text.strip():
                return text
            with call_lock:
                if self.failed:
                    raise RuntimeError("text")
                self.translate_call_count += 1
                emit("translate", text=text, rechecked=isinstance(text, CheckedTitle))
                response = receive()
                if not isinstance(response.get("text"), str) or not response["text"].strip():
                    self.failed = True
                    raise RuntimeError("text")
                return response["text"]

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


def figure_regions(text, boxes, fitz):
    labels = r"(?P<supp>Supplementary|Suppl\.?|补充|附)?(?:(?P<f>Figs?\.?|Figures?|图)|(?P<t>Tables?|Tab\.?|表)|Eqs?\.?|Equations?|公式|方程)"
    suffix = r"(?P<id>S?\d{1,4}(?:[A-Z](?:[-,][A-Z]){0,8})?)(?!\d)"
    for m in re.finditer(labels + suffix, text):
        key = ("figure" if m["f"] else "table" if m["t"] else "equation", bool(m["supp"]), m["id"])
        bounds = continuous_box(boxes, m.start(), len(m[0]), fitz)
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


def page_text_regions(page, fitz, offset):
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
    for key, start, rect in figure_regions(text, boxes, fitz):
        groups.setdefault(key, []).append((start, rect))
    return text, boxes, groups


def region_indices(boxes, region):
    return [i for i, rect in enumerate(boxes) if region.x0 <= (rect.x0+rect.x1)/2 <= region.x1
            and region.y0 <= (rect.y0+rect.y1)/2 <= region.y1]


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
                or following != second[at[-1]+1:at[-1]+17]):
            return
    return fitz.Rect(location)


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
            if not target:
                continue
            if dual:
                dest.insert_link({**target, "from": hit})
                changed += 1
            if original is None:
                original = page_text_regions(src, fitz, 0)
                translated = page_text_regions(dest, fitz, shift)
            other = translated_region(fitz, area, hit, original, translated, target.get("uri"))
            if other is not None:
                if dual and "page" in target:
                    target["to"] = target["to"] + fitz.Point(doc[target["page"]].rect.width/2, 0)
                dest.insert_link({**target, "from": other + (shift, 0, shift, 0)})
                changed += 1
    return changed


def chapter_links(pdf, doc, fitz, sequence):
    """Keep resolved local chapters, including distinct headings on one page."""
    source = pdf.get_toc(simple=False)
    if not source:
        return 0
    current = doc.get_toc()
    if current and (len(sequence) != len(pdf) or current != [item[:3] for item in source]):
        return 0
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


async def render(folder, settings, runtime, output):
    from babeldoc.format.pdf.translation_config import TranslationConfig
    from babeldoc.format.pdf.high_level import async_translate
    path, direction, ocr_mode, drawings, cover, pages, plates, candidates, references = settings
    source, target = ("zh-cn", "en") if direction == 2 else ("en", "zh-cn")
    layout, cls = runtime
    if references:
        layout = ReferenceLayout(layout, references)
    translator = cls(source, target, True)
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
    cfg = TranslationConfig(translator=translator, input_file=str(path), lang_in=source, lang_out=target,
                            pages=translated_ranges(pages, protected) if protected else None,
                            doc_layout_model=layout, output_dir=folder, working_dir=folder / "work",
                            no_mono=output == "dual", no_dual=output == "mono", qps=20, pool_max_workers=1,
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
                    count = asyncio.run(render(folder, settings, runtime, job["output"]))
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
