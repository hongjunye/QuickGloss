"""Build a private, offline comparison from the two pinned QA corpora only.

This file is source code. The resulting page belongs in lib/140 on the local
test machine. Never include that page or its benchmark text in a release.
"""
from pathlib import Path
import base64
import hashlib
from urllib.parse import quote

from Report import (cache, dump, ensure, number_tokens, prefix, read, records,
                    repo, retained_probes, retained_text, safe_text, sha, src)
from SpecialtyAudit import echo

templates=Path(__file__).resolve().parent
models=("mozilla","hy3")
studies=(("medical","biowmt","paired",127),("external","flores","flores",1012))
fields=("answer","raw","model_outputs","prompts","review","error","ms","first_ms")


def lines(path):
    value=read(path)
    ensure(value.endswith("\n"),"truncated input")
    # A paragraph separator in the clinical corpus belongs to a sentence.
    return value[:-1].split("\n")


def detail(row,previous):
    result={k:row[k] for k in fields}
    result["numbers"]=number_tokens(row["answer"])!=number_tokens(row["source"])
    if "passageReview" in row:
        result["baseReview"]=result["review"]
        result["review"]=row["passageReview"]
        result["fused"]=row["fused"]
    result["carry"]=retained_text(row["source"],row["answer"],row["direction"])
    result["previous"]=previous["answer"]
    result["changed"]=row["answer"]!=previous["answer"]
    if row["engine"]=="hy3" and row["direction"]==2:
        result["echo"]=[bool(echo(previous["answer"])),any(echo(m) for m in row["model_outputs"]),
                        bool(echo(row["answer"]))]
    return result


def join(datasets,phase="latest",prior="final"):
    out=[]
    provenance={}
    for key,folder,label,count in studies:
        info=datasets[key]
        clinical=key=="medical"
        files={}
        def block(group,metrics):
            root=cache/(folder+"-"+group)
            ensure(root.resolve(strict=True).is_relative_to(cache.resolve()),"untrusted QA path")
            def verified(n,identifier=None):
                item=root/n
                digest=metrics["id_sha256"] if n=="row_ids.txt" else metrics["hashes"][identifier or n]
                ensure(item.resolve(strict=True).parent==root.resolve() and sha(item)==digest,"mismatch in "+n)
                files[group+"/"+n]=digest
                return item
            if clinical:
                corpus=[lines(verified(k+".txt",k))for k in ("en","zh")]
                ids=list(map(int,read(verified("row_ids.txt")).split(",")))
                ensure(ids==metrics["ids"] and len(set(ids))==count,"clinical source IDs")
                meta=[None]*count
            else:
                corpus=[lines(verified(k+".devtest"))for k in ("eng_Latn","zho_Hans")]
                ids=list(range(1,count+1))
                meta=[s.split("\t")[:3] for s in lines(verified("metadata_devtest.tsv"))[1:]]
                ensure(len(meta)==count and all(len(x)==3 for x in meta),"FLORES attribution")
            ensure([len(c)for c in corpus]==[count,count],"number of source pairs")
            results={}
            for kind in models:
                rows=records(verified(label+"-"+kind+".jsonl"))
                ensure(len(rows)==2*count,"partial results")
                for j,r in enumerate(rows):
                    d,i=divmod(j,count)
                    ensure((r["direction"],r["id"],r["engine"],r["source"])==(d+1,i+1,kind,corpus[d][i]),
                           "source, order or direction differs")
                results[kind]=rows
            return corpus,ids,meta,results
        group=info.get("group",phase)
        ensure(group in (phase,"confirmed"),"unexpected sample source")
        now=block(group,info["metrics"])
        before=block(prior,info["prior"]["metrics"])
        ensure(now[:3]==before[:3],"reference changed")
        corpus,ids,meta,results=now
        diagnostic=retained_probes(folder,results["hy3"],True)
        if "diagnostic" in info:
            ensure(info["diagnostic"]==retained_probes(folder,results["hy3"]),"local diagnostic summary differs")
        for step in diagnostic["groups"]:
            files["diagnostic/"+step["name"]]=step["digest"]
        provenance[folder]=files
        for j in range(2*count):
            d,i=divmod(j,count)
            entries={k:detail(results[k][j],before[3][k][j])for k in models}
            if d==1 and i+1==diagnostic["id"]:
                entries["hy3"]["probes"]=diagnostic["groups"]
            out.append(dict(key=key,d=d+1,id=i+1,line=ids[i],text=corpus[d][i],
                            reference=corpus[1-d][i],meta=meta[i],**entries))
        if "results" in info:
            for r in info["results"]:
                changed=[x["id"] for x in out if x["key"]==key and x["d"]==r["direction"] and x[r["engine"]]["changed"]]
                ensure(changed==r["sincePrior"],"the report uses different comparison rows")
                if "carry" in r:
                    ids=[x["id"]for x in out if x["key"]==key and x["d"]==r["direction"] and x[r["engine"]]["carry"]]
                    ensure(ids==r["carry"]["current"],"the report uses different retained spans")
    ensure(len(out)==2278,"incomplete local inspection")
    return dict(entries=out,files=provenance)


def page(data):
    markup=read(templates/"LocalReview.html")
    value=safe_text(dump(data)).replace("<",r"\u003c").replace(">",r"\u003e").replace("&",r"\u0026")
    pieces={"LOGO":base64.b64encode((repo/"docs/images/logo.png").read_bytes()).decode("ascii"),
            "STYLE":read(src/"Report.css"),"SCRIPT":read(templates/"LocalReview.js"),"DATA":value}
    for name,content in pieces.items():
        marker="<!--"+name+"-->"
        ensure(markup.count(marker)==1,"local review template "+name)
        markup=markup.replace(marker,content)
    return markup.encode("utf8")


def save(data,folder):
    folder.mkdir(exist_ok=True,parents=True)
    html=folder/(prefix+"-LocalReview.html")
    body=page(data)
    digest=hashlib.sha256(body).hexdigest()
    checksum=(digest+"  "+html.name+"\n").encode("ascii")
    parts=[(html,body),(html.with_suffix(".html.sha256"),checksum)]
    for path,content in parts:
        ensure(not path.is_symlink() and (not path.exists() or path.read_bytes()==content),"different local review already exists")
    for path,content in parts:
        if not path.exists():
            with path.open("xb")as f:f.write(content)
        ensure(path.read_bytes()==content,"local review did not round-trip")
    print("Verified private comparison",len(data["entries"]),"records",digest)
    return html


def local_review(root,report):
    """Opt-in only when generating the local guide, never during packaging."""
    folder=cache/"case-review-140"
    ensure(folder.resolve().is_relative_to(cache.resolve()) and folder.resolve().is_relative_to(root.resolve()),
           "must use the matching local test folder")
    selected={k:report[k]["release"] for k,*_ in studies}
    ensure(all(item["phase"]=="latest" and item["prior"]["phase"]=="final" for item in selected.values()),
           "need both release trials")
    path=save(join(selected),folder)
    link=quote(path.relative_to(root.resolve()).as_posix())
    return f"""## 两档译文逐句对照

[打开本机复核页]({link}) · [检查提示词混入]({link}#echo) · [检查保留的原文]({link}#carry) · [查看漏译试验]({link}#trial)

共 2,278 条双向输入。可按原文、译文、参考句或编号搜索，也可筛出有核对提示、数字不同或两轮译文有变化的样本。展开每档下的记录可以核对分句、模型原始回复和用时。复核页包含第三方语料，仅保存在本机测试目录，请留在本机使用。

"""
