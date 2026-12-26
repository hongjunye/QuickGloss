"""Generate exact dictionary overlays for the shipped NAER and Wikidata
indexes. These are QuickGloss display preferences, not corrections to the
data providers. The original definitions remain available under Sources.
"""
import argparse
from collections import Counter
from contextlib import closing
from pathlib import Path
import sqlite3

here = Path(__file__).resolve().parent
assets = here / "lib" / "130"
# Restrict productive changes to the pinned glossary rows, never a user's
# text, personal dictionary, titles, prompts or arbitrary model output.
variants = (
    ("症候群","综合征"), ("三酸甘油脂","甘油三酯"),
    ("嗜中性白血球","中性粒细胞"), ("嗜伊红白血球","嗜酸性粒细胞"),
    ("嗜酸性白血球","嗜酸性粒细胞"), ("嗜碱性白血球","嗜碱性粒细胞"),
    ("嗜中性球","中性粒细胞"), ("红血球","红细胞"), ("白血球","白细胞"),
    ("淋巴球","淋巴细胞"), ("心肌梗塞","心肌梗死"),
    ("纤维母细胞","成纤维细胞"),
    ("酵素","酶"), ("组织胺","组胺"), ("荷尔蒙","激素"),
    ("基因体","基因组"), ("基因表现","基因表达"), ("定序","测序"),
    ("生体可用率","生物利用度"), 
    ("药物交互作用","药物相互作用"),
    ("品质","质量"), ("维他命","维生素"), ("电脑断层","计算机断层"),
    ("发炎反应","炎症反应"), ("发炎性","炎症性"), ("抗发炎","抗炎"),
    ("筛检","筛查"), ("信赖区间","置信区间"),
    ("摄护腺","前列腺"), ("子宫颈癌","宫颈癌"), ("失智症","痴呆"),
    ("阿滋海默症","阿尔茨海默病"), ("阿滋海默氏症","阿尔茨海默病"),
    ("阿斯匹林","阿司匹林"), ("磁振造影","磁共振成像"),
)
# Case and source are significant: the lowercase pharmacy headword
# "aids" means auxiliary agents and must keep its own meaning.
specific = {("medicine", "AIDS", "后天免疫不全症候群"): "获得性免疫缺陷综合征；艾滋病"}

def preferred():
    pairs={}
    for line in (here/"MainlandTerms.tsv").read_text(encoding="utf-8-sig").splitlines():
        if not line or line.startswith("#"):continue
        key,value=line.split("\t")
        if not key or not value or key in pairs or key!=key.lower():raise ValueError(key)
        pairs[key]=value
    return pairs

def create():
    terms=preferred()
    used=set()
    exact=set()
    results=[]
    for name in ("medicine","life","pharma","wiki"):
        dbpath=(assets/(name+".db")).resolve()
        with closing(sqlite3.connect(dbpath.as_uri()+"?mode=ro",uri=True)) as db:
            rows=db.execute("select word,gloss from dict order by word collate binary,gloss collate binary")
            for word,source in rows:
                key=word.lower()
                new=source
                index=(name,word,source)
                if index in specific:
                    new=specific[index]
                    exact.add(index)
                elif key in terms:
                    used.add(key)
                    new=terms[key]
                else:
                    for old,target in variants:
                        new=new.replace(old,target)
                    if new!=source:
                        new="；".join(dict.fromkeys(new.split("；")))
                if new!=source:
                    if any(cell.strip()!=cell or "\t" in cell or "\n" in cell or not cell for cell in [word,source,new]):
                        raise ValueError("unusable overlay: "+key)
                    results.append((name,word,source,new))
    if exact!=set(specific):raise ValueError("edition-specific term changed")
    if used!=set(terms):raise ValueError("unmatched headwords: "+repr(set(terms)-used))
    if len(set(row[:3] for row in results))!=len(results):raise ValueError("ambiguous entries")
    return results
def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write",action="store_true",help="refresh source/Mainland.tsv")
    args=parser.parse_args()
    text="# source\tword\tindexed gloss\tpreferred\n"
    rows=create()
    text+="".join("\t".join(row)+"\n" for row in rows)
    path=here/"Mainland.tsv"
    if args.write:path.write_text(text,encoding="utf-8",newline="\n")
    if path.read_text(encoding="utf-8-sig")!=text:raise SystemExit("Mainland.tsv differs from the verified dictionaries")
    print("Verified",len(rows),"regional preferences",Counter(row[0] for row in rows))
if __name__=="__main__":main()
