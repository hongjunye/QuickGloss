"""Prepare two independent public CDC vaccine effectiveness passages (local test only).

The 2025 MMWR articles are not the missing historical CDC source. Each slice
starts and ends at sentence boundaries in contiguous body paragraphs. Only
the headings are omitted. Convert rendered HTML whitespace to single spaces
and keep the paragraph boundaries. Normalized SHA-256 is mandatory.
"""
import argparse
import hashlib
from itertools import groupby
from pathlib import Path
import re
import subprocess
import tempfile

base=Path(__file__).resolve().parent/"lib"/"140"/"mmwr"
publications=[
    dict(code="mm7406a1",start=23,stop=38,title="新冠疫苗 · 方法与结果",
         by="Link-Gelles R et al. MMWR 2025, 74, 73–82",digest="8f3b9f8675670f4ec6a54b85eedca27b12826b4e61b0c395dc7ec59268dbb31b"),
    dict(code="mm7406a2",start=29,stop=48,title="流感疫苗 · 结果与讨论",
         by="Frutos AM et al. MMWR 2025, 74, 83–90",digest="ff0d1b7bae2224fb050b12dfce13a770a788d1e9253caefbe050fe9eaf30c194")]
for entry in publications:
    entry["url"]="https://www.cdc.gov/mmwr/volumes/74/wr/"+entry["code"]+".htm"
    entry["doi"]="10.15585/mmwr."+entry["code"]
notice="""Source: Centers for Disease Control and Prevention (CDC), MMWR, vol. 74, issue 6, 2025.
This independent software test and its machine translations are not reviewed by CDC.
References to CDC publications and links do not imply that CDC, ATSDR, HHS or the
United States Government endorses QuickGloss, this test or its results.
These excerpts are for translation assessment only and are not medical advice.
https://www.cdc.gov/mmwr/about.html
https://www.cdc.gov/other/agencymaterials.html
"""

def validate(text,entry):
    if len(text.split())!=537 or hashlib.sha256(text.encode("utf8")).hexdigest()!=entry["digest"]:
        raise ValueError("Unexpected source. Review upstream changes before replacing "+entry["code"])

def extract(path,entry):
    import lxml.html
    doc=lxml.html.fromstring(path.read_text(encoding="utf-8"))
    if entry["doi"] not in doc.xpath('//*[@id="suggestedcitation"]')[0].text_content():
        raise ValueError("Unexpected article")
    sentences=[]
    include=False
    para=0
    for elt in doc.xpath("//h2|//p"):
        if elt.tag=="h2":
            if elt.text_content().strip()=="Abstract":include=True
            continue
        if not include or elt.get("class")=="text-right":continue
        text=" ".join(elt.text_content().split())
        if len(text)<30:continue
        sentences.extend((para,t) for t in re.split(r"(?<!U\.S\.)(?<=[.?!])\s+(?=[A-Z0-9])",text))
        para+=1
        if len(sentences)>=entry["stop"]:break
    selected=sentences[entry["start"]:entry["stop"]]
    result="\n\n".join(" ".join(s for _,s in group) for _,group in groupby(selected,lambda v:v[0]))
    validate(result,entry)
    return result

def prepare():
    base.mkdir(parents=True,exist_ok=True)
    refs=notice
    for entry in publications:
        code=entry["code"]
        dest=base/(code+".txt")
        original=base/(code+".htm")
        if dest.exists():
            result=dest.read_text(encoding="utf8")
            validate(result,entry)
        else:
            if not original.is_file():
                with tempfile.TemporaryDirectory(dir=base) as temp:
                    path=Path(temp)/original.name
                    subprocess.run(["curl.exe","-fsSL","--proto","=https","--max-time","60","--max-filesize","3000000",
                                    "--output",str(path),entry["url"]],check=True)
                    extract(path,entry)
                    path.rename(original)
            result=extract(original,entry)
            with dest.open("x",encoding="utf8",newline="\n") as f:f.write(result)
        refs+="\n"+entry["by"]+"\n"+entry["url"]+"\n"+entry["digest"]+"\n"
        print(code,"words",len(result.split()),"paragraphs",result.count("\n\n")+1,"sha256",entry["digest"])
    (base/"ATTRIBUTION.txt").write_text(refs,encoding="utf8")

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--prepare",action="store_true",required=True)
    ap.parse_args()
    prepare()
