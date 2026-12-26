"""Compare unedited outputs from the pinned local model. No user data or external API."""
from pathlib import Path
import argparse, csv, json, time, os, socket, subprocess, secrets, sys, urllib.request, contextlib, platform, hashlib

src = Path(__file__).resolve().parent
cache = src/"lib/140"
if (cache/"test-babel").exists():
    sys.path.insert(0,str(cache/"test-babel"))
import psutil, re

parser=argparse.ArgumentParser()
parser.add_argument("--output", default="hy-raw.jsonl")
parser.add_argument("--tests",default="speed,prompts,verify")
parser.add_argument("--device",default="cpu")
parser.add_argument("--threads",type=int,default=4)
parser.add_argument("--gguf",type=Path,default=cache/"hy3.gguf")
parser.add_argument("--seed",type=int,default=42)
parser.add_argument("--fixed", type=Path)
parser.add_argument("--replay",type=Path,default=cache/"evaluate-hy.jsonl",help="Input app records for the prefix order comparison")
args=parser.parse_args()
out=cache/args.output
samples=list(csv.DictReader((src/'Validation.tsv').open(encoding="utf-8-sig"),delimiter="\t"))
contrast=list(csv.DictReader((src/'Contrast.tsv').open(encoding="utf-8-sig"),delimiter="\t"))
train=[row for row in samples if row["split"]=="tune"]
identifiers=list(csv.DictReader((src/'Identifiers.tsv').open(encoding="utf-8-sig"),delimiter="\t"))
fractions=list(csv.DictReader((src/'Numbers.tsv').open(encoding="utf-8-sig"),delimiter="\t"))
semantic=list(csv.DictReader((src/'Semantics.tsv').open(encoding="utf-8-sig"),delimiter="\t"))
ident=re.compile(r"(?<![A-Za-z0-9])(?:[A-Z]{2,}[A-Z0-9α-ω]*(?:[-–][A-Za-z0-9α-ω]+)*[⁺⁻+]?|[a-z]{1,3}RNA|Ig[GAMED][1-4]?|[a-z]{1,3}[A-Z]{2,}[\dα-ω]*|[A-Z][a-z]*[A-Z]?\d+[A-Za-z]?[⁺⁻+]?)(?![A-Za-z0-9])")
config=json.loads((src/"Catalog.json").read_text(encoding="utf-8"))[0]
assert hashlib.file_digest(args.gguf.open('rb'),'sha256').hexdigest()==config['Hash']
tests=set(args.tests.split(","))
state=dict(model=config["Hash"],runtime='b13638',system=platform.platform(),cpu=platform.processor(),logical=os.cpu_count())
urlopen=urllib.request.build_opener(urllib.request.ProxyHandler({})).open

def log(row):
    with out.open("a",encoding="utf-8") as f:
        f.write(json.dumps({**state,**row},ensure_ascii=False)+"\n")
    print(row["device"],row["threads"],row["variant"],row["id"],row["ms"],flush=True)

@contextlib.contextmanager
def running(device,threads,context=8192,batch=512,ngl=None,kv="default",ram=None):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port=sock.getsockname()[1]
    secret=secrets.token_hex(32)
    directory=src/"lib/130/llamacpu" if device=="cpu" else cache/"vulkan"
    url=f"http://127.0.0.1:{port}"
    headers={"Authorization":"Bearer "+secret,"Content-Type":"application/json"}
    layers=ngl if ngl is not None else ("0" if device=="cpu" else "all")
    cmd=[str(directory/"llama-server.exe"),"-m",str(args.gguf),"--offline","--no-webui","--no-warmup",
         "--no-mmproj","--reasoning","off","-ngl",layers,"-c",str(context),"-b",str(batch),"-ub",str(min(batch,256)),
         "-np","1","-t",str(threads),"--host","127.0.0.1","--port",str(port)]
    if ram is not None:cmd+=["--cache-ram",str(ram)]
    if kv!="default":cmd+=["--flash-attn","on","-ctk",kv,"-ctv",kv]
    t=time.perf_counter()
    error=cache/("server-"+device+"-"+str(threads)+"-"+str(context)+"-"+str(batch)+"-"+layers+"-"+kv+".log")
    with error.open("wb") as f:
        clean={k:v for k,v in os.environ.items() if not re.search(r"(TOKEN|SECRET|KEY|PASSWORD|PROXY|AUTHORIZATION|^LLAMA_ARG_)",k,re.I)}
        child=subprocess.Popen(cmd,env={**clean,"LLAMA_API_KEY":secret},cwd=directory,creationflags=subprocess.CREATE_NO_WINDOW,
            stdin=subprocess.DEVNULL,stdout=f,stderr=f)
    try:
        while child.poll() is None and time.perf_counter()-t<80:
            try:
                with urlopen(urllib.request.Request(url+"/health",headers=headers),timeout=2) as response:
                    if response.status==200:break
            except OSError:time.sleep(.07)
        else:raise RuntimeError(error)
        setup=dict(device=device,threads=threads,context=context,batch=batch,ngl=layers,kv=kv,load_ms=round((time.perf_counter()-t)*1000),pid=child.pid)
        p=psutil.Process(child.pid)
        def run(row,variant,seed,repeat,request=None):
            if request is not None:
                return query(row,variant,repeat,request)
            text=row["source"]
            reverse=row["category"]=="Chinese"
            lang="英语" if reverse else "简体中文"
            en="English" if reverse else "Simplified Chinese"
            zh=f"将以下文本翻译为{lang}，注意只需要输出翻译后的结果，不要额外解释：\n\n"
            eng=f"Translate the following text into {en}. Return the translation only, without explanation:\n\n"
            guard="保留所有数字、单位、缩写和统计符号。区分均值与中位数，保留否定、因果关系和不确定性。\n"
            short="所有阿拉伯数字、单位和缩写照原样保留，不改变统计概念、否定和可能性。\n"
            terms={'t01':'median 翻译成 中位数\nmean 翻译成 平均值','t02':'hazard ratio 翻译成 风险比\nCI 翻译成 置信区间（CI）',
                   't03':'binding affinity 翻译成 结合亲和力','t06':'选择偏倚 翻译成 selection bias',
                   't12':'血浆 翻译成 plasma\n抗体亲和力 翻译成 antibody affinity'}
            ref=("参考下面的翻译：\n"+terms[row['id']]+"\n") if row["id"] in terms else ""
            sysmsg=""
            careful="准确保留数字、单位、统计符号与缩写，区分均值和中位数，保留否定和不确定性。\n"
            if re.search(r"(?i)\b(?:intervals?|CI)\b|区间",text):
                careful+="区间包含或排除的数值是统计界值，不是人数。\n"
            if variant.startswith("time-"):
                years="区分年龄（岁）和时间长度（年），没有明确年龄信息时，years 译作年。\n"
                prompt={"time-current":"","time-ask":years,"time-hint":"参考下面的翻译：\nyears 翻译成 年\n" if row["category"]=="duration" else "",
                        "time-unit":"保留年数单位，不推断年龄。\n" if row["category"]=="duration" else "",
                        "time-tag":"〖背景信息〗\n年数指持续时间，单位为年。\n" if row["category"]=="duration" else ""}[variant]+careful+zh
            elif variant.startswith("talk-"):
                hint="保留说话人的态度和语气，用地道的口语传达习语和俚语的含义，不要逐字翻译。\n"
                pivots={"aged like milk":"很快就被打脸了","on the fence":"犹豫不决","heads-up":"提醒","heavy lifting":"关键作用","rolled it back":"回滚了","sleep on it":"考虑一晚"}
                glossary=[s+" 翻译成 "+v+"\n" for s,v in pivots.items() if s in text.lower() and row["category"]!="literal-control"]
                refs="参考下面的翻译：\n"+"".join(glossary) if glossary else ""
                prompt={"talk-current":"","talk-hint":hint,"talk-terms":refs,"talk-combo":refs+hint,"talk-role":"〖背景信息〗\n日常交流中的口语和习语，表达自然。\n"}[variant]+zh
            elif variant.startswith("n-"):
                pairs=re.findall(r"(?<![\d.,])(\d{1,6}) (?:out )?of (?:the )?(\d{1,6})(?![\d.]\d)",text)
                note="每一个分子和分母都要保留，以分数形式表达比例。\n"
                glossary="参考下面的翻译：\n"+"".join(a+" of "+b+" 翻译成 "+a+"/"+b+"\n" for a,b in pairs)
                prompt={"n-neutral":"","n-cache":"","n-input":"","n-inline":"","n-verb":"","n-pairs":glossary if pairs else "","n-guard":note,"n-greedy":note}[variant]+careful+zh
            elif variant.startswith("id-"):
                ids=list(dict.fromkeys(x.group(0) for x in ident.finditer(text)))
                keep={"id-neutral":"", "id-copy":("保留原文中的"+"、".join(ids)+"，不要展开或翻译这些缩写。\n") if ids else "",
                      "id-gloss":("参考下面的翻译：\n"+"".join(i+" 翻译成 "+i+"\n" for i in ids)) if ids else "",
                      "id-list":("以下专有名称在译文中保持原样："+", ".join(ids)+"。\n") if ids else ""}[variant]
                prompt=keep+careful+zh
            elif variant in ("guarded","guard-low","guard-term","precise"):
                if variant=="guard-term":
                    m=re.search(r"(?i)\b(confidence interval|credible interval|interval) (excluded?|excluded|included?|included|contained?|contained|did not include) (\d+|zero)\b",text)
                    if m:
                        action="不包含" if m[2].lower().startswith(("excl","did not")) else "包含"
                        ref="参考下面的翻译：\n"+m[0]+" 翻译成 "+{"confidence interval":"置信区间","credible interval":"可信区间","interval":"区间"}[m[1].lower()]+action+m[3]+"\n"
                prompt=ref+(short if variant=="precise" else careful)+zh
            elif variant=="en":prompt=eng
            elif variant=="system":sysmsg=eng.strip();prompt=""
            elif variant=="both":sysmsg=guard.strip();prompt=zh
            elif variant=="enhanced":prompt=guard+zh
            elif variant in ("terms","greedy","low","concise","context"):
                prompt=ref+(short if variant=="concise" else guard)+zh
                if variant=="context" and row['category'] in ('clinical','statistics','antibody','cells','medicine','research'):
                    prompt="〖背景信息〗\n临床研究结果摘要\n"+prompt
            elif variant=="brief":prompt=short+zh
            else:prompt=zh
            if variant in ("n-input","n-inline","n-verb"):
                fraction=r"(?<![\d.,])(\d{1,6}) (?:out )?of (?:the )?(\d{1,6})(?![\d.]\d)"
                if variant=="n-input":text=re.sub(fraction,r"\1/\2",text)
                if variant=="n-inline":text=re.sub(fraction,r"\1 out of \2",text)
                if variant=="n-verb":text=re.sub(fraction,r"\1 in \2",text)
            msgs=([{"role":"system","content":sysmsg}] if sysmsg else [])+[{"role":"user","content":prompt+text}]
            body=dict(messages=msgs,temperature=0 if variant=="n-greedy" else .2 if variant.startswith(("id-","n-","time-")) else {"greedy":0,"low":.2,"guard-low":.2,"guard-term":.2,"precise":.2}.get(variant,.7),top_k=20,top_p=.6,repeat_penalty=1.05,
                      seed=seed,stream=True,stream_options={"include_usage":True},max_tokens=min(4096,128+len(text)*(3 if reverse else 2)),
                      cache_prompt=variant=="n-cache")
            return query(row,variant,repeat,body)
        def query(row,variant,repeat,body):
            t=time.perf_counter()
            first=None; result=""; usage={}; finish=None; timing={}
            with urlopen(urllib.request.Request(url+"/v1/chat/completions",data=json.dumps(body).encode(),headers=headers),timeout=300) as stream:
                for b in stream:
                    if not b.startswith(b"data: "):continue
                    if b[6:].strip()==b"[DONE]":break
                    item=json.loads(b[6:]); choices=item.get("choices")
                    if choices:
                        c=choices[0]
                        word=c.get("delta",{}).get("content","") or ""
                        if word and first is None:first=round(1000*(time.perf_counter()-t))
                        result+=word
                        finish=c.get("finish_reason") or finish
                    if item.get("usage"):usage=item["usage"]
                    if item.get("timings"):timing=item["timings"]
            ms=round(1000*(time.perf_counter()-t))
            info=p.memory_info()
            log({**setup,**row,"repeat":repeat,"variant":variant,"request":body,"raw":result,"finish":finish,"ms":ms,"first_ms":first,"rss":info.rss,
                 "peak_rss":info.peak_wset,"usage":usage,"timing":timing})
        yield run
    finally:
        if child.poll() is None:child.terminate()
        child.wait(timeout=15)

if "speed" in tests:
    probe={"id":"probe","split":"speed","category":"clinical","source":" ".join(x["source"] for x in (train[0],train[1],train[2],train[7]))}
    for d,t,c,b,n in [('cpu',2,4096,256,"0"),('cpu',4,4096,256,"0"),('cpu',6,4096,256,"0"),('cpu',8,4096,256,"0"),
                      ('cpu',4,8192,512,"0"),('cpu',6,8192,512,"0"),('cpu',4,8192,128,"0"),
                      ('vulkan',4,8192,512,'all'),('vulkan',4,8192,256,'12'),('vulkan',6,4096,256,'all')]:
        try:
            with running(d,t,c,b,n) as run:
                for repeat in range(3):run(probe,"enhanced",args.seed,repeat)
        except Exception as err:print(d,t,c,b,n,type(err).__name__,str(err)[:95],flush=True)
if "memory" in tests:
    probe={"id":"probe","split":"memory","category":"clinical","source":" ".join(x["source"] for x in (train[0],train[1],train[2],train[7]))}
    for c,kv in [(8192,"default"),(8192,"q8_0"),(8192,"f16"),(4096,"default"),(6144,"default"),(6144,"q8_0")]:
        try:
            with running("cpu",4,c,512,"0",kv) as run:
                for repeat in range(3):run(probe,"enhanced",args.seed,repeat)
                for sample in [r for r in samples if r["id"] in ("v02","v06","v15","v18")]:
                    run(sample,"guard-low",args.seed,0)
        except Exception as err:
            print("memory",c,kv,type(err).__name__,str(err)[:95],flush=True)
if "long-memory" in tests:
    probe={"id":"fixed","split":"memory-long","category":"clinical","source":args.fixed.read_text(encoding="utf-8-sig")}
    for c,kv in [(8192,"default"),(8192,"q8_0"),(6144,"q8_0"),(4096,"default")]:
        try:
            with running("cpu",4,c,512,"0",kv) as run:
                run(probe,"guard-low",args.seed,0)
        except Exception as err:print("long-memory",c,kv,type(err).__name__,str(err)[:95],flush=True)
if "prefix" in tests:
    # Same app prompts, same seed. Reverse order and alternate which block
    # runs first. Only the single-slot prefix reuse flag varies between arms.
    cases=[json.loads(line) for line in args.replay.read_text(encoding="utf-8-sig").splitlines() if line]
    cases=[r for r in cases if r["engine"]=="hy3" and len(r["prompts"])==1 and r["prompts"][0]["cache_prompt"]]
    if not cases or len({r["id"] for r in cases})!=len(cases):raise ValueError("Expected unique app records with prefix reuse")
    if out.exists():raise FileExistsError("Choose another output file")
    for repeat,ordered in enumerate([cases,list(reversed(cases))]):
        for reuse in ((True,False) if not repeat else (False,True)):
            with running("cpu",4,ram=0) as run:
                for case in ordered:
                    source={k:case[k] for k in ("id","source","category","split","required","forbidden")}
                    request=dict(case["prompts"][0],cache_prompt=reuse,stream_options={"include_usage":True})
                    run(dict(source,ram_cache_mib=0),"prefix-on" if reuse else "prefix-off",args.seed,repeat,request)
if "dense" in tests:
    # A separate, sentence-level trial on public clinical prose. No changes
    # to the source data, no online translator and no selection from users.
    from Clinical import publications,validate,base
    if out.exists():raise FileExistsError("Choose another output file")
    cases=[]
    for pub in publications:
        value=(base/(pub["code"]+".txt")).read_text(encoding="utf8")
        validate(value,pub)
        for i,text in enumerate(re.split(r"(?<!U\.S\.)(?<=[.?!§])\s+(?=[A-Z0-9])",value)):
            if len(re.findall(r"\d+(?:\.\d+)?", text))<3:continue
            cases.append(dict(id=pub["code"]+"-"+str(i+1),category="clinical",source=text,split="dense"))
    with running("cpu",4,ram=0) as run:
        for row in cases:
            text=row["source"]
            main="将以下文本翻译为简体中文，注意只需要输出翻译后的结果，不要额外解释：\n\n"
            usual="准确保留数字、单位、统计符号与缩写，区分均值和中位数，保留否定和不确定性。\n"
            if re.search(r"(?i)\b(?:intervals?|CI)\b",text):
                usual+="区间包含或排除的数值是统计界值，不是人数。\n"
            faithful="括号里的百分比、各组人数和区间均须逐一保留。照录英文缩写、数值、单位和符号，保留否定和不确定性。\n"
            preserve=list(dict.fromkeys(re.findall(r"(?<![a-zA-Z0-9])[A-Z]{2,}(?:/[A-Z]{2,})*(?:-\d+)?(?![A-Za-z0-9])",text)))[:8]
            short="参考下面的翻译：\n"+"".join(s+" 翻译成 "+s+"\n" for s in preserve) if preserve else ""
            for variant,instruction in [("dense-base",usual),("dense-pct",faithful),("dense-term",short+faithful),("dense-zero",short+faithful)]:
                req=dict(messages=[dict(role="user",content=instruction+main+text)],temperature=0 if variant=="dense-zero" else .2,
                         top_p=.6,top_k=20,repeat_penalty=1.05,seed=args.seed,stream=True,stream_options={"include_usage":True},
                         cache_prompt=False,max_tokens=min(4096,128+len(text)*2))
                run(dict(row,ram_cache_mib=0),variant,args.seed,0,req)
if tests-{"dense","speed","memory","long-memory","prefix"}:
    with running(args.device,args.threads) as run:
        for test,variants,rows in [
            ("temporal",["time-current","time-ask","time-hint","time-unit","time-tag"],[r for r in semantic if r["id"].startswith("m")]),
            ("speech",["talk-current","talk-hint","talk-terms","talk-combo","talk-role"],[r for r in semantic if r["id"].startswith("s")]),
            ("ratios",["n-input","n-inline","n-verb"],fractions+[r for r in contrast if r["id"]=="e05"]),
            ("fractions",["n-cache","n-neutral","n-guard","n-pairs","n-greedy"],fractions+[r for r in contrast if r["id"]=="e05"]),
            ("ids",["id-neutral","id-copy","id-gloss","id-list"],[r for r in identifiers if r["split"]=="tune"]+[r for r in samples+contrast if r["id"] in ["v04","v05","v15","j02","c12","e05"]]),
            ("ids-check",["id-neutral","id-copy","id-gloss","id-list"],[r for r in identifiers if r["split"]=="confirm"]),
            ("prompts",["zh","en","system","both","enhanced","terms","concise","low","greedy","context"],train),
            ("contrast",["zh","enhanced","guarded","guard-low","guard-term","precise"],[r for r in contrast if r['split']=="tune"]+[r for r in samples if r["id"]=="v13"]),
            ("confirm",["zh","enhanced","guard-low","guard-term"],[r for r in contrast if r['split']=="confirm"]),
            ("verify",["zh","enhanced","brief","low","greedy"],[r for r in samples if r["split"]!="tune"]),
            ("fixed",["zh","enhanced","brief","greedy"],[{"id":"fixed","category":"regression","split":"fixed","source":args.fixed.read_text(encoding="utf-8-sig")}] if args.fixed else [])]:
            if test not in tests:continue
            for row in rows:
                for variant in variants:
                    try:run(row,variant,args.seed,0)
                    except Exception as err:print(row['id'],variant,type(err).__name__,str(err)[:95],flush=True)

