"""Offline verification of bookmarks and links on selected and translated pages.

The controls use ReportLab and an independent pypdf reader. The comparison
uses pinned PDF sources and pairs of real renders with and without navigation.
Only counts, names and hashes are included in the distributable report.
"""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
from threading import Timer
import unicodedata

from ReferenceChecks import src, cache, papers, bridge, runtime, main_papers, original, digest

CASES = (("", (0,1,2,3), "both"), ("1,3", (0,2), "both"), ("2-3", (1,2), "dual"), ("4", (3,), "mono"))
SIZES = ((360,472), (369,526), (401,343), (343,499))
URL = "https://example.org/cite?id=1&n=2"


def check(ok, what):
    if not ok:
        raise ValueError("PDF navigation: " + what)


def make_nav_sample(path):
    from reportlab.pdfgen import canvas
    pdf = canvas.Canvas(str(path), pagesize=SIZES[0], invariant=True, pageCompression=0)
    for pos, (w,h) in enumerate(SIZES, 1):
        pdf.setPageSize((w,h))
        pdf.bookmarkPage("chapter"+str(pos), fit="XYZ", left=60+pos, top=h-(70+pos*10), zoom=0)
        pdf.addOutlineEntry("Chapter "+str(pos), "chapter"+str(pos), 0)
        pdf.drawString(38, h-60, "Chapter %d.  Study notes and follow-up." % pos)
        prompt = "See the summary [12] or reference [34]."
        pdf.drawString(47, h-98, prompt)
        for label, ref in (("12",1), ("34",3)):
            x = 47 + pdf.stringWidth(prompt[:prompt.index(label)])
            pdf.linkAbsolute("", "chapter"+str(ref), Rect=(x,h-100,x+pdf.stringWidth(label),h-88), thickness=0)
        pdf.drawString(46,h-162,URL)
        pdf.linkURL(URL,(46,h-164,46+pdf.stringWidth(URL),h-152),thickness=0)
        pdf.drawString(46,h-193,"Contact the editor.")
        pdf.linkURL("mailto:editor@example.org",(46,h-196,155,h-183),thickness=0)
        pdf.showPage()
    pdf.save()


def verify_control(path, selected, kind):
    from pypdf import PdfReader
    with PdfReader(str(path)) as doc:
        copies = 2 if kind == "dual" else 1
        check(len(doc.pages) == len(doc.outline) == len(selected), "selection length")
        links = 0
        for out, old in enumerate(selected):
            page = doc.pages[out]
            w, h = SIZES[old]
            check(page.mediabox.width == copies*w and page.mediabox.height == h, "page size")
            mark = doc.outline[out]
            check(doc.get_destination_page_number(mark) == out and mark.title == "Chapter "+str(old+1)
                  and mark.left == 61+old and mark.top == h-80-old*10, "bookmark position")
            expected = Counter()
            for half in range(copies):
                expected[half, URL] += 1
                for p in (0,2):
                    if p in selected:
                        expected[half,p] += 1
            for ref in page["/Annots"]:
                item = ref.get_object()
                check(item["/Subtype"] == "/Link" and "/AA" not in item, "unexpected annotation")
                action = item["/A"]
                x, y, r, b = item["/Rect"]
                half = int(x >= w)
                check(x < r <= (half+1)*w and 0 <= y < b <= h and "/Next" not in action, "active rectangle")
                if action["/S"] == "/URI":
                    check(action["/URI"] == URL and abs(x-half*w-46)<4 and abs(y-h+164)<5, "web target")
                    expected[half, URL] -= 1
                else:
                    check(action["/S"] == "/GoTo", "unsupported action")
                    target, method, left, top, _ = action["/D"]
                    q = next(i for i, p in enumerate(doc.pages) if p.indirect_reference.idnum == target.idnum)
                    p = selected[q]
                    check(method == "/XYZ" and left == half*SIZES[p][0]+61+p and top == SIZES[p][1]-80-p*10,
                          "remapped citation destination")
                    check(abs(x-half*w-(147.704 if p==0 else 239.084))<1 and abs(y-h+100)<6,
                          "citation number position")
                    expected[half,p] -= 1
                links += 1
            check(not any(expected.values()), "missing, repeated or dangling citation")
        return dict(kind=kind, pages=len(selected), links=links, bookmarks=len(doc.outline), sha256=digest(path))


def controls(work):
    work.mkdir(exist_ok=False, parents=True)
    source = work / "paper.pdf"
    make_nav_sample(source)
    rows = []
    with (work/"render.log").open("xb") as log, subprocess.Popen(
            [str(runtime/"python.exe"),"-I","-B","-u",str(bridge),"--debug"], cwd=work, stdin=subprocess.PIPE,
            stdout=subprocess.PIPE, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW) as proc:
        def send(**msg):
            proc.stdin.write((json.dumps(msg,ensure_ascii=True)+"\n").encode("utf8"))
            proc.stdin.flush()

        def until(ev):
            for row in iter(proc.stdout.readline,b""):
                msg = json.loads(row)
                if msg["event"] == "translate":
                    send(text=msg["text"].replace("Study notes","研究记录"))
                elif msg["event"] == ev:
                    return msg
                elif msg["event"] == "error":
                    raise ValueError(msg)
            raise ValueError("adapter ended early")

        timeout = Timer(390, proc.kill)
        timeout.start()
        try:
            for step, (selection, offsets, product) in enumerate(CASES):
                home = work / str(step)
                home.mkdir()
                send(cmd="analyze", file=str(source), folder=str(home), ocr=str(src.parent/"Resources"/"Ocr"),
                     pages=selection,direction=1)
                check(until("estimate")["pages"] == len(offsets), "page estimate")
                send(cmd="render", folder=str(home), output=product)
                check(until("done")["count"] > 0, "translation pass")
                for name in ("dual","mono"):
                    path = home/(name+".pdf")
                    if product in (name,"both"):
                        rows.append(dict(selection=selection, **verify_control(path, offsets, name)))
                    else:
                        check(not path.exists(), "unrequested PDF")
            send(cmd="exit")
            check(proc.wait(timeout=20) == 0, "shutdown")
        finally:
            timeout.cancel()
            if proc.poll() is None:
                proc.kill()
    return rows



def glyphs(fitz, page):
    raw = page.get_text("rawdict", flags=fitz.TEXTFLAGS_RAWDICT & ~fitz.TEXT_PRESERVE_IMAGES)
    for block in raw["blocks"]:
        for line in block.get("lines", ()):
            for run in line["spans"]:
                for item in run["chars"]:
                    x, y, r, b = item["bbox"]
                    if r > x and b > y:
                        yield (x+r)/2, (y+b)/2, item["c"]


def caption(chars, box):
    text = "".join(c for x,y,c in chars if box.x0 <= x <= box.x1 and box.y0 <= y <= box.y1)
    text = re.sub("[\\s\u200b\xad]", "", unicodedata.normalize("NFKC",text)).replace("−","-").replace("–","-")
    # Compare the identifier independently of the label language.
    match = re.fullmatch(r"(Supplementary|Suppl\.?|补充|附)?(Figs?\.?|Figures?|图|Tables?|Tab\.?|表|[Ee]qs?\.?|[Ee]quations?|公式|方程式?|式)"
                         r"(S?\d{1,4}(?:[A-Z](?:[-,][A-Z])*)?)[.,;:。]?",text)
    if not match:
        return text
    category = "F" if match[2].startswith(("F","图")) else "T" if match[2].startswith(("T","表")) else "E"
    return ("S" if match[1] else "") + category + match[3]


def destination(fitz, pdf, item, right=False):
    if item["kind"] == fitz.LINK_URI:
        check(re.match(r"^https?://",item["uri"],re.I), "non-web URI")
        return item["uri"], 0, 0
    if "nameddest" in item:
        p, x, y = pdf.resolve_link("#nameddest="+item["nameddest"])
        check(p == item["page"], "named destination")
    else:
        check(item["kind"] == fitz.LINK_GOTO, "non-local action")
        p = item["page"]
        x, y = item["to"]
    check(0 <= p < len(pdf), "invalid page number")
    frame = pdf[p].rect
    if right:
        x -= frame.width/2
    check(0 <= x <= frame.width and 0 <= y <= frame.height, "out-of-bounds destination")
    return p, x, y


def near(a,b):
    return len(a) == len(b) and all(abs(u-v)<.05 for u,v in zip(a,b))


def check_links(fitz, original_pdf, current, index, dual):
    source = original_pdf[index]
    printed = current[index]
    width = source.rect.width
    links = source.get_links()
    counters = Counter(total=len(links))
    chars = list(glyphs(fitz, source)) if links else []
    active = []
    for item in links:
        if item["from"].is_empty:
            counters["empty"] += 1
        elif item.get("nameddest") and "page" not in item:
            check(original_pdf.resolve_link("#nameddest="+item["nameddest"])[0] < 0, "unresolved status")
            counters["unresolved"] += 1
        elif item.get("uri","").lower().startswith("mailto:"):
            counters["email"] += 1
        else:
            rect = item["from"]
            active.append((destination(fitz, original_pdf, item), tuple(rect), caption(chars,rect)))
    counters["eligible"] = len(active)
    unused = [set(range(len(active))) for _ in range(2)]
    target = list(glyphs(fitz, printed)) if active else []
    geometry = []
    hits = []
    for loc in printed.get_links():
        check(loc["kind"] in (fitz.LINK_GOTO,fitz.LINK_URI), "unexpected link action")
        box = loc["from"]
        check(not box.is_empty and printed.rect.contains(box), "outside printable area")
        right = bool(dual and box.x0 >= width)
        translated = right or not dual
        check((right or box.x1 <= width+.05), "link crosses gutter")
        dest = destination(fitz,current,loc,right)
        label = caption(target, box) if translated else None
        rect = tuple(box - (width,0,width,0)) if right else tuple(box)
        slot = unused[int(translated)]
        match = next((j for j in slot if active[j][0][0] == dest[0] and near(active[j][0][1:],dest[1:])
                      and (label and active[j][2] == label if translated else near(active[j][1],rect))),None)
        check(match is not None, f"unmatched destination or label on page {index+1} in {current.name}")
        slot.remove(match)
        if translated:
            for other, prev in geometry:
                if (box & other).get_area() <= .1*min(box.get_area(),other.get_area()):
                    continue
                # A paper can have two superimposed annotations for the same
                # badge. Allow this only at the original pair of rectangles.
                check(active[prev][0] == active[match][0] and active[prev][2] == active[match][2]
                      and near(active[prev][1],tuple(other - (width,0,width,0)) if right else tuple(other))
                      and near(active[match][1],rect), "new or conflicting translated links overlap")
                counters["duplicate"] += 1
            geometry.append((box,match))
            hits.append((match,rect))
            counters["web" if isinstance(dest[0],str) else "internal"] += 1
        else:
            counters["left"] += 1
    check(not dual or not unused[0], "missing original links")
    return counters, sorted(hits)


def check_outline(fitz, source, output):
    expected, actual = source.get_toc(simple=False), output.get_toc(simple=False)
    check(len(expected) == len(actual), "chapter count")
    for a,b in zip(expected,actual):
        x = destination(fitz,source,a[3])
        y = destination(fitz,output,b[3])
        check(a[:3] == b[:3] and x[0] == y[0] and near(x[1:],y[1:]),"changed chapter destination")
    return len(expected)


def image(page):
    pix = page.get_pixmap(dpi=100,alpha=False)
    return hashlib.sha256(pix.samples_mv).digest()


def compare(fitz, reference, after, label, paper):
    original_pdf = papers / (paper + ".pdf")
    check(original[paper]["sha256"] == digest(original_pdf), "source digest "+paper)
    def records(where):
        lines = (where/"positions.jsonl").read_text("utf-8-sig").split("\n")
        return Counter((r["source"], r["answer"]) for row in lines if row
                       for r in [json.loads(row)] if r["name"] == paper)
    before = records(reference)
    check(before and records(after) == before, "translation segment change "+paper)
    outputs = {}
    matches = []
    single = Counter()
    with fitz.open(original_pdf) as input_pdf:
        for dual in (False, True):
            suffix = "双语对照" if dual else "译文"
            filename = paper+" · "+suffix+".pdf"
            totals = Counter()
            pixels = hashlib.sha256()
            with fitz.open(reference/filename) as prior, fitz.open(after/filename) as out:
                check(len(input_pdf) == len(out) == len(prior), "number of pages")
                bookmarks = check_outline(fitz,input_pdf,out)
                for index, page in enumerate(out):
                    previous = prior[index]
                    check(not previous.first_link, "links present in baseline")
                    check(previous.rect == page.rect and previous.get_text() == page.get_text(),"extracted text")
                    rendered = image(page)
                    check(rendered == image(previous), "page appearance "+filename+" "+str(index+1))
                    pixels.update(rendered)
                    counts, links = check_links(fitz,input_pdf,out,index,dual)
                    if dual:
                        check(len(matches[index]) == len(links) and all(i == j and near(a,b)
                              for (i,a),(j,b) in zip(matches[index],links)), "translated link disagreement")
                    else:
                        matches.append(links)
                    totals.update(counts)
                key = "dual" if dual else "single"
                outputs[key] = dict(sha256=digest(after/filename), previous=digest(reference/filename),
                                    compared=len(out), pixels=pixels.hexdigest())
                if dual:
                    check(single == totals-Counter(left=totals["left"]), "output count mismatch")
                else:
                    single = +totals
        return dict(label=label, paper=paper, pages=len(input_pdf),source=digest(original_pdf),
                    answers=before.total(), bookmarks=bookmarks, outputs=outputs,
                    **{k: totals[k] for k in ("total","unresolved","email","empty","eligible","left","internal","web","duplicate")})


def runs(label, group):
    logs = (cache/group/(label+".log")).read_text("utf-8-sig")
    ids = set(re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]", logs))
    check(len(ids) == 1, "ambiguous PDF history: "+group)
    return cache/"results"/ids.pop()


def guards(work):
    from reportlab.pdfgen import canvas
    alt = work/"alternate.pdf"
    pdf = canvas.Canvas(str(alt),pagesize=SIZES[0],invariant=True,pageCompression=0)
    for text, y in (("See the summary [13].",98),("See the summary [12] and [12].",98),
                    ("See the summary 12.",98),("See the summary [12].",330)):
        pdf.drawString(47,472-y,text)
        pdf.showPage()
    pdf.save()
    test = bridge.with_name("check_navigation.py")
    import os
    process = subprocess.run([sys.executable, str(test), str(work/"paper.pdf"), str(alt)],
        check=True, capture_output=True, timeout=60, creationflags=subprocess.CREATE_NO_WINDOW,
        env={**os.environ,"PYTHONPATH":str(cache/"test-babel")})
    return json.loads(process.stdout)


def layout_reference(after, work, selection=main_papers):
    """A/B the final postprocessing step on the same recorded translations."""
    from collections import defaultdict, deque
    rows = [json.loads(t) for t in (after/"positions.jsonl").read_text("utf-8-sig").split("\n") if t]
    work.mkdir(exist_ok=False,parents=True)
    script = bridge.with_name("layout_only.py")
    with (work/"layout.log").open("xb") as log, (work/"positions.jsonl").open("x", encoding="utf8") as saved, \
            subprocess.Popen([str(runtime/"python.exe"),"-I","-B","-u",str(script)],cwd=work,stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE,stderr=log,creationflags=subprocess.CREATE_NO_WINDOW) as proc:
        def send(**data):
            proc.stdin.write((json.dumps(data,ensure_ascii=True)+"\n").encode("utf8"))
            proc.stdin.flush()

        def until(event):
            for line in iter(proc.stdout.readline,b''):
                msg = json.loads(line)
                if msg["event"] == "translate":
                    pending = replies[msg["text"]]
                    check(pending, "missing reference response for "+paper)
                    entry = pending.popleft()
                    saved.write(json.dumps(entry,ensure_ascii=False)+"\n")
                    send(text=entry["answer"])
                elif msg["event"] == event:
                    return msg
                elif msg["event"] == "error":
                    raise ValueError(msg)
            raise ValueError("reference adapter exited early")

        timeout = Timer(900,proc.kill)
        timeout.start()
        try:
            for paper in selection:
                origin = papers/(paper+".pdf")
                check(paper in main_papers and digest(origin)==original[paper]["sha256"],"unknown replay input")
                replies = defaultdict(deque)
                for row in rows:
                    if row["name"] == paper:
                        replies[row["source"]].append(row)
                folder = work/paper
                folder.mkdir()
                send(cmd="analyze", file=str(origin), folder=str(folder), ocr=str(src.parent/"Resources"/"Ocr"),
                     pages="",direction=1)
                until("estimate")
                send(cmd="render",folder=str(folder),output="both")
                until("done")
                check(replies and not any(replies.values()), "incomplete reference render "+paper)
                for name, suffix in (("mono","译文"),("dual","双语对照")):
                    (folder/(name+".pdf")).rename(work/(paper+" · "+suffix+".pdf"))
                print("Rendered comparison without annotations",paper,flush=True)
            send(cmd="exit")
            check(proc.wait(timeout=20) == 0, "reference shutdown")
        finally:
            timeout.cancel()
            if proc.poll() is None:
                proc.kill()
    return work


def verify(data, documents):
    check(data["adapter"] == digest(bridge) and data["test"] == digest(Path(__file__)), "stale measurements")
    check(data["reference"] == digest(bridge.with_name("layout_only.py")), "changed control renderer")
    tested = data["guards"]
    check(tested["adapter"] == data["adapter"] and tested["test"] == digest(bridge.with_name("check_navigation.py"))
          and tested["rejected_uri"] == 11 and len(tested["guarded"]) == len(set(tested["guarded"])) == 21,
          "invalid navigation guards")
    rows = data["controls"]
    check([(r["selection"],r["kind"],r["pages"],r["bookmarks"],r["links"]) for r in rows] ==
          [("","dual",4,4,24),("","mono",4,4,12),("1,3","dual",2,2,12),("1,3","mono",2,2,6),
           ("2-3","dual",2,2,8),("4","mono",1,1,1)], "selection controls")
    for label in ("articlepdf","articlehyfull"):
        suite = next(job for job in documents if job["label"] == label)
        samples = [r for r in data["samples"] if r["label"] == label]
        check([r["paper"] for r in samples] == list(main_papers), "paper set")
        for r in samples:
            d = next(doc for doc in suite["documents"] if doc["name"] == r["paper"])
            check(r["source"] == original[r["paper"]]["sha256"] and d["pages"] == r["pages"], "wrong input")
            check(r["total"] == r["unresolved"] + r["empty"] + r["email"] + r["eligible"]
                  and r["left"] == r["eligible"] >= r["internal"] + r["web"], "unexpected coverage")
            for k in ("single","dual"):
                info = r["outputs"][k]
                check(d[k]["sha"] == info["sha256"] and info["compared"] == r["pages"]
                      and re.fullmatch("[a-f0-9]{64}",info["pixels"]), "wrong output")
        for key, n in (("pages",40),("total",582),("eligible",562),("unresolved",16),("email",2),
                       ("empty",2),("bookmarks",45),("answers",511)):
            check(sum(r[key] for r in samples) == n, key+" coverage")
        check(sum(r["internal"]+r["web"] for r in samples) >= 400, "translated anchors")
    check(len(data["samples"]) == 8, "unexpected runs")
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--round",required=True)
    parser.add_argument("--controls-only",action="store_true",help="Use only synthetic pages, without access to historical renders")
    parser.add_argument("--fast",default="acceptance-101")
    parser.add_argument("--balanced",default="longdoc-101")
    args = parser.parse_args()
    for part in (args.round,args.fast,args.balanced):
        check(re.fullmatch("[A-Za-z0-9_-]+",part),"invalid local run label")
    sys.path.insert(0,str(cache/"test-babel"))
    import pymupdf as fitz
    import reportlab
    import pypdf
    folder = cache / args.round
    folder.mkdir(exist_ok=False)
    data = dict(adapter=digest(bridge), test=digest(Path(__file__)), reference=digest(bridge.with_name("layout_only.py")),
                dpi=100, pymupdf=fitz.VersionBind,
                pypdf=pypdf.__version__, reportlab=reportlab.Version,
                controls=controls(cache/"tmp"/"pdfs"/args.round), samples=[])
    data["guards"] = guards(cache/"tmp"/"pdfs"/args.round)
    print("Selection and fallback controls passed",flush=True)
    if args.controls_only:
        (folder/"navigation-controls.json").write_text(json.dumps(data,indent=2)+"\n",encoding="utf8")
        return
    for label, group in (("articlepdf",args.fast),("articlehyfull",args.balanced)):
        final = runs(label,group)
        before = layout_reference(final,cache/"tmp"/"pdfs"/args.round/("without-"+label))
        for paper in main_papers:
            result = compare(fitz,before,final,label,paper)
            data["samples"].append(result)
            print(label,paper,result["left"],result["internal"]+result["web"],result["bookmarks"],flush=True)
    (folder/"navigation.json").write_text(json.dumps(data,ensure_ascii=False,indent=2)+"\n",encoding="utf8")


if __name__ == "__main__":
    main()
