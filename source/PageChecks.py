"""Compare two independent PDF outputs to their original pages, without exporting page content."""
import re
import hashlib
import unicodedata
from collections import Counter
from ClinicalPairs import amounts

def marker_summary(rows):
    """Check layout tokens by ordinal, independently of the app's C# matcher.

    The left sample covers an integer and its following full stop, the
    right sample a fractional expression with optional exponent/percent.
    Left samples can be publication years, not just split decimals.
    """
    tag=re.compile(r"\{v[0-9]+\}|</?b[0-9]+>")
    before=re.compile(r"\.[0-9]{1,16}(?![0-9])")
    after=re.compile(r"[0-9]{0,16}\.[0-9]+(?:[eE][+−-]?[0-9]+)?[%％]?")
    def neighbours(s,m):
        left=before.match(s[max(0,m.start()-18):m.start()][::-1])
        right=after.match(s,m.end())
        return left[0] if left else None,right[0] if right else None
    result=dict(rows=0,marked=0,aligned=0,formulas=0,styles=0,left=0,right=0,left_kept=0,right_kept=0)
    for row in rows:
        s,t=row["source"],row["answer"]
        result["rows"]+=1
        a,b=list(tag.finditer(s)),list(tag.finditer(t))
        if not (a or b):continue
        result["marked"]+=1
        result["formulas"]+=sum(m[0].startswith("{") for m in a)
        result["styles"]+=sum(m[0].startswith("<") for m in a)
        same=[m[0] for m in a]==[m[0] for m in b]
        result["aligned"]+=int(same)
        for i,m in enumerate(a):
            original=neighbours(s,m)
            translated=neighbours(t,b[i]) if same else (None,None)
            for key,x,y in zip(("left","right"),original,translated):
                if x is None:continue
                result[key]+=1
                result[key+"_kept"]+=int(x==y)
    return result

def render(pdf,page,width,offset=0):
    # PDF pages often have fractional point widths. Translate the coordinate
    # system before rasterizing, or the right side may gain a subpixel shift.
    frame=pdf.Rect(offset,0,offset+width,page.rect.height)
    pix=page.get_pixmap(matrix=pdf.Matrix(1,0,0,1,-offset,0),clip=frame,colorspace=pdf.csRGB,annots=False)
    return pix.width,pix.height,pix.samples

def compare(a,b):
    if a==b:return dict(identical=True,changed=0,mad=0.0)
    import numpy as np
    width=min(a[0],b[0])
    height=min(a[1],b[1])
    if width<20 or height<20 or abs(a[0]-b[0])>1 or abs(a[1]-b[1])>1:
        raise ValueError("incompatible PDF raster bounds")
    def rgb(p):
        return np.frombuffer(p[2],np.uint8).reshape(p[1],p[0],3)[:height,:width,:].astype(np.int16)
    diff=np.abs(rgb(a)-rgb(b))
    return dict(identical=False,changed=int((diff.max(axis=2)>12).sum()),mad=round(float(diff.mean()),6))

def images(page):
    # Only compare decoded raster occurrences. This intentionally excludes
    # vector diagrams, text, link annotations and marked-up regions.
    result=Counter()
    for obj in page.get_image_info(hashes=True):
        if obj.get("digest") and obj["width"]>1 and obj["height"]>1:
            box=tuple(round(v,1) for v in obj["bbox"])
            result[(obj["digest"],box)]+=1
    return result

def digits(text):
    # An OCR text layer can contain one positioned glyph per digit. Report
    # the character multiset separately, never join nearby numbers to score.
    s=unicodedata.normalize("NFKC",text)
    spans=re.findall(r"(?<![0-9])[0-9](?:[ \t]+[0-9]){2,}(?![0-9])",s)
    return Counter(re.findall("[0-9]",s)),len(spans)

def compare_pages(pdf,original,translated,bilingual,pages):
    report=[]
    with pdf.open(original) as before,pdf.open(translated) as after,pdf.open(bilingual) as pair:
        if len(after)!=len(pair) or len(after)!=len(pages):raise ValueError("page count")
        for i,page in enumerate(pages):
            a,b,d=before[page-1],after[i],pair[i]
            width=d.rect.width/2
            if max(abs(a.rect.width-width),abs(b.rect.width-width),abs(a.rect.height-d.rect.height),abs(b.rect.height-d.rect.height))>0.5:
                raise ValueError("changed sheet format")
            left=compare(render(pdf,a,a.rect.width),render(pdf,d,width))
            right=compare(render(pdf,b,b.rect.width),render(pdf,d,width,width))
            x,y=images(a),images(b)
            raw=a.get_text(sort=True)
            answer=b.get_text(sort=True)
            orig,changed=amounts(raw),amounts(answer)
            u,splits_a=digits(raw)
            v,splits_b=digits(answer)
            report.append(dict(page=page,left=left,right=right,original_images=x.total(),retained=(x&y).total(),
                            original_digits=u.total(),found_digits=(u&v).total(),new_digits=(v-u).total(),
                            raw_runs=splits_a,out_runs=splits_b,
                            original_numbers=orig.total(),found=(orig&changed).total(),new_numbers=(changed-orig).total(),
                            original_han=len(re.findall("[\u3400-\u9fff]",raw)),translated_han=len(re.findall("[\u3400-\u9fff]",answer))))
    return report

def total(entries):
    return dict(pages=len(entries),left=sum(r["left"]["identical"] for r in entries),
                right=sum(r["right"]["identical"] for r in entries),
                max_mad=max(max(r["left"]["mad"],r["right"]["mad"]) for r in entries),
                **{k:sum(r[k] for r in entries) for k in ("retained","original_images","original_numbers","found","new_numbers",
                    "original_digits","found_digits","new_digits","raw_runs","out_runs")})

def publication_ids(page):
    """One visible identifier per kind and page. No external link is followed."""
    from urllib.parse import urlsplit,unquote
    text=unicodedata.normalize("NFKC", page.get_text()).lower()
    compact=re.sub(r"\s+", "", text)
    linked=set()
    for obj in page.get_links():
        uri=obj.get("uri")
        if not uri or len(uri)>2048:continue
        try:
            target=urlsplit(uri)
            if target.scheme not in ("https","http") or target.hostname not in {"doi.org","dx.doi.org","www.doi.org"}:
                continue
        except ValueError:
            continue
        key=unquote(target.path.lstrip("/")).lower()
        if re.fullmatch(r"10\.\d{4,9}/\S{1,200}",key) and key in compact:
            linked.add(key)
    # When no canonical target is embedded, prefer complete visible spans.
    # Ignore unresolved line-end hyphens or slashes in the suffix.
    plain=set()
    for m in re.finditer(r"(?<![\d.])10\.\d{4,9}/[ \t]*(?:\r?\n[ \t]*)?[-a-z0-9._:;()/+]{2,200}",text):
        key=re.sub(r"\s+","",m.group()).rstrip(".,:;")
        while key.endswith(")") and key.count("(")<key.count(")"):key=key[:-1]
        if not key or key.endswith(("-","/")) or any(k.startswith(key) for k in linked):continue
        plain.add(key)
    return dict(doi=linked|plain,pmid=set(re.findall(r"\bpmid\s*:\s*(\d{5,9})\b",text)),
                arxiv=set(re.findall(r"\barxiv\s*:\s*(\d{4}\.\d{4,5}(?:v\d+)?)",text)))


def publication_score(before,after):
    ref=publication_ids(before)
    # Use only the visible text of the output. A surviving PDF link alone
    # would not show that its printed identifier survived translation.
    text=unicodedata.normalize("NFKC", after.get_text()).lower()
    compact=re.sub(r"\s+", "", text)
    prefixes={"pmid":"pmid:", "arxiv":"arxiv:", "doi":""}
    result={}
    for kind,keys in ref.items():
        found=[key for key in keys if prefixes[kind]+key in compact]
        result[kind]=len(keys)
        result[kind+"_found"]=len(found)
    return result


def glyph_check(pdf,first,second,clip):
    """Measure actual text-layer order and origins apart from bitmap rounding."""
    from math import dist
    def letters(page):
        for block in page.get_text("rawdict",clip=clip,flags=pdf.TEXTFLAGS_TEXT)["blocks"]:
            for line in block.get("lines",[]):
                for span in line["spans"]:
                    for char in span["chars"]:
                        if not char["c"].isspace():
                            yield char["c"],char["origin"],span["font"]
    a,b=list(letters(first)),list(letters(second))
    exact=bool(a) and len(a)==len(b) and all(x[0]==y[0] for x,y in zip(a,b))
    stats=dict(letters=len(a),result_letters=len(b),exact=exact,max_pt=None,mean_pt=None,changed_fonts=None)
    if exact:
        d=[dist(x[1],y[1]) for x,y in zip(a,b)]
        stats.update(max_pt=round(max(d),6),mean_pt=round(sum(d)/len(d),6),
                     changed_fonts=sum(x[2]!=y[2] for x,y in zip(a,b)))
    return stats


def reference_pages(pdf,original,before,after,predictions):
    """Independently inspect identifiers in rendered output PDFs and compare
    reference-column pixels against a run preceding fixed-region handling.
    """
    zones={x["page"]:x["regions"] for x in predictions}
    previous=[]
    current=[]
    details=[]
    with pdf.open(original) as doc, pdf.open(before) as pre, pdf.open(after) as post:
        if len(doc)!=len(pre) or len(doc)!=len(post):
            raise ValueError("wrong PDF reference comparison")
        for number,(source,old,new) in enumerate(zip(doc,pre,post),1):
            previous.append(publication_score(source,old))
            current.append(publication_score(source,new))
            for xyxy in zones.get(number,[]):
                clip=pdf.Rect(xyxy)
                if not source.rect.contains(clip) or clip.width<10 or clip.height<10:
                    raise ValueError("outside column bounds")
                def region(page):
                    pix=page.get_pixmap(clip=clip,colorspace=pdf.csRGB,annots=False)
                    return (pix.width,pix.height,pix.samples)
                a=region(source)
                details.append(dict(page=number,bounds=xyxy,pixels=a[0]*a[1],
                                    before_chars=glyph_check(pdf,source,old,clip),
                                    after_chars=glyph_check(pdf,source,new,clip),
                                    before=compare(a,region(old)),after=compare(a,region(new))))
    def counts(group):
        return {key:sum(row[key] for row in group) for key in group[0]}
    return dict(columns=details,before=counts(previous),after=counts(current),
                pages=[dict(page=i+1,before=p,after=q) for i,(p,q) in enumerate(zip(previous,current)) if sum(p.values())])

# Fixture-specific measurement windows in points (72 dpi). They are QA
# expectations only and are never available to the app or rendering process.
# The layout engine sometimes treats just the middle of a decimal as a
# formula. Keep the normal inventory unchanged. This supplementary check
# inspects the actual exported page, including the reconstructed number.
def decimal_page(pdf,original,translated,page,output_page=None):
    with pdf.open(original) as src,pdf.open(translated) as dst:
        a=src[page-1].get_text()
        b=dst[(output_page or page)-1].get_text()
    def tokens(s,join):
        text=unicodedata.normalize("NFKC",s)
        if join:
            text=re.sub(r"(?<=\d\.)[ \t]*\r?\n[ \t]*(?=\d)","",text)
        return Counter(re.findall(r"(?<!\d)\d+\.\d+(?!\d)",text))
    x=tokens(a,True)
    y=tokens(b,True)
    consecutive=tokens(b,False)
    # Only explicit p/P relations with decimal values. Do not match a
    # neighbouring numeral after a second decimal point or a second value.
    def adjacent(s):
        text=unicodedata.normalize("NFKC",s)
        return Counter((m[1],m[2]) for m in re.finditer(r"(?<![A-Za-z0-9])[pP]\s*([=<>≤≥])\s*(\d+\.\d+)(?!\d)",text))
    p,q=adjacent(a),adjacent(b)
    return dict(page=page,expected=x.total(),unbroken=(x&consecutive).total(),retained=(x&y).total(),extra=(y-x).total(),
                comparisons=p.total(),preserved=(p&q).total())

def drawing_checks(pdf,original,translated):
    import numpy as np
    windows={"US20190162215A1":[270]+[120]*5,"US4869529":[585]+[120]*4}
    start=windows[original.stem]
    def gray(page):
        g=page.get_pixmap(colorspace=pdf.csGRAY,annots=False)
        return np.frombuffer(g.samples,np.uint8).reshape(g.height,g.width)
    outcome=[]
    with pdf.open(original) as before,pdf.open(translated) as after:
        if len(before)!=len(after):raise ValueError("patent page count")
        for i in range(len(before)):
            drawing=i<len(start)
            y=start[i] if drawing else 0
            old,new=gray(before[i])[y:],gray(after[i])[y:]
            if old.shape!=new.shape:raise ValueError("patent page dimensions")
            n=int((old<170).sum())
            cleared=int(((old<170)&(new>240)).sum())
            outcome.append(dict(page=i+1,drawing=drawing,top=y,dark=n,cleared=cleared,
                                fraction=round(cleared/max(1,n),6),changed=int((old!=new).sum())))
    return outcome

def patent_fields(pdf,original,translated):
    """Measure masthead and drawing pixels independently of layout detection."""
    import numpy as np
    cut,plates={"US20190162215A1":(114,5),"US4869529":(99,4)}[original.stem]
    def top(p):
        x=p.get_pixmap(colorspace=pdf.csRGB,annots=False,clip=pdf.Rect(0,0,p.rect.width,cut))
        return np.frombuffer(x.samples,np.uint8).reshape(x.height,x.width,3)
    with pdf.open(original) as before,pdf.open(translated) as after:
        a,b=top(before[0]),top(after[0])
        if a.shape!=b.shape:raise ValueError("Changed form size")
        changed=int((a!=b).any(axis=2).sum())
        def check(i):
            return before[i].get_pixmap(annots=False).samples==after[i].get_pixmap(annots=False).samples
        x,y=amounts(before[0].get_text(sort=True)),amounts(after[0].get_text(sort=True))
        return dict(cut=cut,changed=changed,matched=(x&y).total(),numbers=x.total(),extra=(y-x).total(),
                    sheets=plates,identical=sum(check(i+1) for i in range(plates)))

def patent_body_ids(pdf,original,baseline,current,sheets):
    """Measure copyable body-page IDs, independently from cover artwork.

    The older fixture prints the grant number only. On the other fixture
    the country and publication kind must also be present. Do not remove
    translated words, or a year marker could cause a false match.
    """
    target=original.stem
    if not re.fullmatch(r"[A-Z]{2}[0-9]+(?:[A-Z][0-9]?)?",target):
        raise ValueError("unrecognized publication key")
    if target[2:].isdigit():target=target[2:]
    def matches(p,offset=0):
        # Same crop on a single page and each half of a bilingual sheet.
        area=pdf.Rect(offset,0,p.rect.width if not offset else offset*2,96)
        return target in re.sub(r"[,\s/]", "",p.get_text(clip=area))
    def one(directory):
        with pdf.open(directory/(original.stem+" · 译文.pdf")) as single, \
                pdf.open(directory/(original.stem+" · 双语对照.pdf")) as dual:
            if len(single)!=count or len(dual)!=count:raise ValueError("incomplete patent PDF")
            return dict(single=[i+1 for i in pages if matches(single[i])],
                        dual=[i+1 for i in pages if matches(dual[i],dual[i].rect.width/2)])
    with pdf.open(original) as src:
        count=len(src)
        pages=list(range(1+sheets,count))
        if not pages or not all(matches(src[i]) for i in pages):
            raise ValueError("patent ID unavailable in source")
    return dict(pages=[i+1 for i in pages],before=one(baseline),current=one(current))

def adjacent_labels(rows):
    """Count compact alphabetic labels by occurrence, independent of slot splitting.

    Match neighbors at the same placeholder position. A second occurrence
    elsewhere in the translation cannot repair a broken adjacency here.
    These metrics test letter order and case only, never biomedical meaning.
    """
    marker=re.compile(r"\{v[0-9]+\}")
    stem=re.compile(r"(?<![A-Z0-9])[A-Z][A-Z0-9]{0,6}[-‐‑–]$|(?<![A-Za-z0-9])(?:[a-z][-‐‑–])?[A-Za-z]$")
    tail=re.compile(r"(?:[A-Z]{1,2}[0-9]{0,2}|[b-z]|[A-Z][a-z](?=\{v\d+\}))(?![A-Za-z0-9])(?:[-‐‑–][A-Za-z]?[0-9]{1,3}(?![a-zA-Z0-9]))?")
    out={"two":0,"two_kept":0,"single":0,"single_kept":0,"joined":0,"joined_kept":0,"rows":0}
    for r in rows:
        a,b=r["source"],r["answer"]
        left,right=list(marker.finditer(a)),list(marker.finditer(b))
        if [m.group() for m in left]!=[m.group() for m in right]:
            raise ValueError("formula order mismatch")
        used=False
        for p,q in zip(left,right,strict=True):
            m=stem.search(a[max(0,p.start()-15):p.start()])
            if not m:continue
            lead=m.group()
            end=tail.match(a[p.end():p.end()+28])
            if end:
                key="two"
                following=end.group()
            elif lead in ("A","I") and re.match(r"(?:[a-z]{2}|[.,:;)])",a[p.end():p.end()+2]) and (
                    p.start()<2 or a[p.start()-2]!="."):
                key="joined"
                following=""
            elif re.fullmatch("[b-zB-HJ-Z]",lead) and (p.start()<2 or a[p.start()-2]!="."):
                key="single"
                following=""
            else:continue
            out[key]+=1
            out[key+"_kept"]+=int(b[:q.start()].endswith(lead) and b[q.end():].startswith(following))
            used=True
        out["rows"]+=int(used)
    return out

def greek_runs(pdf,original,before,after):
    """A separate check on PDF text with actual Greek glyphs, after typesetting."""
    label=re.compile(r"(?:(?<![A-Z0-9])[A-Z][A-Z0-9]{0,6}[-‐‑–]|(?<![A-Za-z0-9])[A-Z])[Α-Ωα-ω](?:[A-Z][a-z]?|[a-z])(?![A-Za-z])")
    def text(page,pair=False):
        area=page.rect
        if pair:area=pdf.Rect(area.width/2,0,area.width,area.height)
        blocks=page.get_text("rawdict",clip=area,flags=pdf.TEXTFLAGS_TEXT)["blocks"]
        return "".join(c["c"] for b in blocks for line in b.get("lines",[]) for span in line["spans"] for c in span["chars"])
    targets={}
    with pdf.open(original) as doc:
        for i,page in enumerate(doc):
            words=Counter(label.findall(text(page)))
            if words:targets[i]=words
    if not targets:return None
    def test(directory,pair):
        name=original.stem+(" · 双语对照.pdf" if pair else " · 译文.pdf")
        values=[]
        with pdf.open(directory/name) as doc:
            for i,words in targets.items():
                t=text(doc[i],pair)
                got=sum(min(n,t.count(w))for w,n in words.items())
                values.append(dict(page=i+1,total=words.total(),kept=got))
        return dict(pages=values,total=sum(r["total"]for r in values),kept=sum(r["kept"]for r in values))
    def both(folder):return dict(single=test(folder,False),dual=test(folder,True))
    return dict(before=both(before),current=both(after))

def unmapped_math(pdf,original,before,after):
    """Count each source-font glyph lacking reliable Unicode on its page.

    Font name and internal glyph number refer to a particular embedded
    typeface. Compare embedded font bytes, too, to rule out a reused number
    from a different font. Ignore the original half of bilingual sheets.
    """
    def counters(path,pair):
        data=[]
        with pdf.open(path) as doc:
            fonts={}
            for page in doc:
                symbols=Counter()
                for run in page.get_texttrace():
                    for code,gid,point,_ in run["chars"]:
                        if code!=0xfffd or gid<=0 or pair and point[0]<page.rect.width/2:continue
                        name=run["font"]
                        matches={entry[0] for entry in page.get_fonts() if entry[3].split("+")[-1]==name}
                        for ref in matches:
                            if ref not in fonts:
                                font=doc.extract_font(ref)[-1]
                                fonts[ref]=hashlib.sha256(font).hexdigest() if font else None
                        hashes={fonts[k] for k in matches if fonts[k]}
                        if len(hashes)!=1:raise ValueError("Unidentified embedded font")
                        symbols[(name,gid,next(iter(hashes)))]+=1
                data.append(symbols)
        return data
    source=counters(original,False)
    if not any(source):return []
    variations={}
    for stage,folder in (("before",before),("after",after)):
        for tag,pair in (("mono",False),("dual",True)):
            path=folder/(original.stem+(" · 双语对照.pdf" if pair else " · 译文.pdf"))
            result=counters(path,pair)
            if len(result)!=len(source):raise ValueError("Page count changed")
            variations[stage+"_"+tag]=result
    return [dict(name=original.stem,page=i+1,total=target.total(),
                 glyphs=[dict(font=f,id=g,sha=h,n=n) for (f,g,h),n in sorted(target.items())],
                 **{k:(target&r[i]).total() for k,r in variations.items()})
            for i,target in enumerate(source)if target]
