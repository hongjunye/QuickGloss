"""Build QuickGloss's standalone Chinese validation report and evidence archive.

Compile from local QA runs with --build. Re-render on any platform offline
using --from-zip <TestData.zip>. Never scans user profiles or live API logs.
Only the explicit synthetic/public test runs below are eligible for inclusion.
"""
from pathlib import Path
from collections import Counter,defaultdict
from datetime import datetime, timezone
from decimal import Decimal
from statistics import mean, median
from zipfile import ZipFile, ZIP_DEFLATED
import argparse,base64,csv,hashlib,io,json,math,re,sys,tempfile,unicodedata

src=Path(__file__).resolve().parent
repo=src.parent
cache=src/"lib"/"140"
legacy=src/"lib"/"130"
version="1.40.0"
prefix="QuickGloss-"+version
app_runs="fastbaseline fastcheck-batch fastcheck-notation fastcheck-marks fastcheck-year0 fastcheck-year1 fastcheck-year2 fastcheck-role fastcheck-percent fastcheck-r16 fastcheck-r17 fastcheck-r18 fastcheck-r19 fastcheck hycheck accuracy-before-counts accuracy-counts accuracy-everyday accuracy-semantics accuracy-independent accuracy-domain accuracy-replication accuracy-compare evaluate-fast-r21 evaluate-fast-r22 evaluate-fast evaluate-hy accuracy-prefix accuracy-dense accuracy-scoped accuracy".split()
hy_runs=["hy-"+s for s in "v1 v2 holdout contrast ids fractions ratios long memory memory-long semantics".split()]
oa_runs=["cloud-oa-"+s for s in "probe ab refine holdout stable release semantics duration document".split()]
datasets="Validation Contrast Identifiers Numbers Everyday Semantics Independent Replication".split()

def ensure(test,context):
    if not test:raise ValueError(context)
def sha(path):
    with path.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()
def read(path):
    return path.read_text(encoding="utf-8-sig")
def records(path):
    # U+2028 and U+2029 can occur inside JSON strings. Only LF separates records.
    return [json.loads(line) for line in read(path).split("\n") if line]
def tab(path):
    return list(csv.DictReader(io.StringIO(read(path)),delimiter="\t"))
def dump(value):
    return json.dumps(value,ensure_ascii=False,allow_nan=False,separators=(",",":"))
def midi(a):
    return round(median(a),3) if a else None
def p95(a):
    return round(sorted(a)[math.ceil(.95*len(a))-1],3) if a else None
def field(label,log):
    m=re.search(label,log)
    if not m:raise ValueError("Missing evidence: "+label)
    return int(m[1])
def safe_text(s):
    # Keep credentials, machine-local folders and full journal pages out of
    # a shareable report. Do not redact a model answer to force a pass.
    # Ignore only the four authored fixtures, including the joined stop
    # from the old Mozilla output. Keep the raw source and replies intact.
    checked=s
    if "@" in checked:
        checked=re.sub(r"(?<![a-zA-Z0-9+._-])(?:test@example\.net(?:\.The\b)?|office\+notice@example\.org(?:\.We\b)?|"
                       r"help-desk@example\.com(?:\.Do\b)?|(?:newsletter|邮与地廷新闻简报)-team@example\.edu)(?![A-Za-z0-9-]|\.[A-Za-z])","",s)
    if re.search(r"(?i)\bsk-[a-z\d_-]{14,}|Authorization\s*:|Bearer\s+[a-z0-9_-]{12,}|[A-Z]:[\\/]+Users[\\/]|\\\\AppData\\\\|[\w.-]+@[\w.-]+\.[a-z]{2,}",checked):
        raise ValueError("Unexpected private field in test data")
    return s

def number_tokens(s):
    t=unicodedata.normalize("NFKC",s)
    t=re.sub(r"(?<=\d),(?=\d{3}(?!\d))","",t)
    return Counter(re.findall(r"\d+(?:\.\d+)?",t))
def unit_tokens(s):
    t=unicodedata.normalize("NFKC",s).replace("μ","u").replace("µ","u")
    for old,new in (("毫克","mg"),("微克","ug"),("千克","kg"),("公斤","kg"),("毫升","mL"),("摄氏度","°C"),("小时","hour"),("分钟","minute"),("天","day"),("个月","month"),("周","week"),("岁","year"),("年","year")):
        t=re.sub(r"(?<=\d)\s*"+old,r" "+new,t)
    t=re.sub(r"(?<=%)(?=[a-zA-Z])"," ",t)
    units=re.findall(r"(?i)(?<=\d)\s*(%|°C|(?:[mnpuk]?g|[mu]?mol|[mdnu]?L|mm|cm|nm|[num]?M|IU|Hz|kDa)(?:/(?:[dmu]?L|kg))?|(?:hour|minute|day|month|week|year)s?)(?![a-z])",t)
    return Counter(s.rstrip("s") for s in units)
def compare(source,answer):
    scores=[]
    for func in [number_tokens,unit_tokens]:
        a,b=func(source),func(answer)
        scores.extend([sum((a&b).values()),sum(a.values()),sum((b-a).values())])
    return scores
def missing(r,answer):
    req=r.get("required") or ""
    ban=r.get("forbidden") or ""
    return ([x for x in req.split(";") if x and not re.search(x,answer,re.I)]
         +["排除 "+x for x in ban.split(";") if x and re.search(x,answer,re.I)])
def profile(rows):
    known=[r for r in rows if r.get("required")]
    timings=[r["ms"] for r in rows]
    first=[r["first_ms"] for r in rows if r.get("first_ms",-1)>=0]
    additions=[compare(r["source"],r.get("answer",r["raw"])) for r in rows]
    return dict(n=len(rows),checks=len(known),pass_count=sum(not missing(r,r.get("answer",r["raw"])) for r in known),
        warnings=sum(bool(r.get("review")) for r in rows),ms=midi(timings),p95=p95(timings),first=midi(first),
        tokens=sum(r.get("input",0)+r.get("output",0) for r in rows if r.get("provider")),
        usd=round(sum(r.get("usd",0) for r in rows),8),marks=list(map(sum,zip(*additions))) if rows else [0]*6)
def policies():
    return {r["id"]:r for name in datasets for r in tab(src/(name+".tsv"))}
def app_data(raw,policy):
    rows=raw["accuracy"]
    expected=set(policy)|{"fixed"}
    ensure(len(rows)==len(expected)*2,"incomplete app comparison")
    ensure(len(read(src/"Regression537.txt").split())==537,"fixed surrogate length")
    groups=[]
    for engine in ("mozilla","hy3"):
        a=[r for r in rows if r["engine"]==engine]
        ensure({r["id"] for r in a}==expected,"unexpected test id")
        for row in a:
            ensure(row["answer"].strip() and not re.search(r"\[QG\d+\]|ZXQ\d+XZ|\ufffd",row["answer"]),"incomplete answer "+row["id"])
            if row["id"]!="fixed":ensure(row["source"]==policy[row["id"]]["source"],"mismatched input")
            row["miss"]=missing(row,row["answer"])
            row["marks"]=compare(row["source"],row["answer"])
        long=next(r for r in a if r["id"]=="fixed")
        warm=[r for r in a if not r["cold"] and r!=long]
        groups.append(dict(engine=engine,all=profile([r for r in a if r!=long]),independent=profile([r for r in a if r["split"]=="independent"]),
           replication=profile([r for r in a if r["split"]=="replication"]),warm=profile(warm),long=profile([long]),cold=profile([a[0]]),peak=max(r["peak_bytes"] for r in a),host=max(r["app_bytes"] for r in a),
           long_parts=long["parts"]))
    return groups
def experiments(raw,policy):
    # Some prompt families have different-sized follow-up subsets. Compare
    # only the intersection of IDs inside a single named experiment.
    summary=[]
    for name in hy_runs+oa_runs:
        group=defaultdict(list)
        for r in raw[name]:
            if r["split"] in ("speed","memory") if "split" in r else False:continue
            if name=="hy-memory" or name=="hy-memory-long":continue
            sub=r["variant"].split("-")[0] if name=="hy-semantics" else ""
            group[sub].append(r)
        for sub,rows in group.items():
            by=defaultdict(list)
            for row in rows:by[row["variant"]].append(row)
            common=set.intersection(*[{r["id"] for r in part} for part in by.values()])
            if len(by)>1 and common:
                variants=[]
                for key,part in by.items():
                    use=[r for r in part if r["id"] in common]
                    variants.append(dict(name=key,**profile(use)))
                summary.append(dict(name=name+(" / "+sub if sub else ""),variants=variants))
    speeds=[]
    by=defaultdict(list)
    for r in raw["hy-v1"]:
        if r["split"]=="speed":by[r["device"],r["threads"],r["context"],r["batch"],r["ngl"]].append(r)
    for (device,threads,context,batch,ngl),part in by.items():
        ensure(len(part)==3,"incomplete speed repeats")
        speeds.append(dict(device=device,threads=threads,context=context,batch=batch,ngl=ngl,
            ms=round(mean(r["ms"] for r in part)),median=midi([r["ms"] for r in part]),
            load=part[0]["load_ms"],first=midi([r["first_ms"] for r in part]),
            rate=round(mean(r["timing"]["predicted_per_second"] for r in part),1),
            rss=max(r["rss"] for r in part)))
    return summary,speeds

def cloud_digest(records):
    material=[(key,{k:row.get(k) for k in ("id","provider","model","source","prompt","raw","utc")})
              for key,row in sorted(records.items())]
    return hashlib.sha256(json.dumps(material,ensure_ascii=False,separators=(",",":")).encode("utf-8")).hexdigest()


def common_cloud_samples(raw,notes=None):
    # Pair the complete source, not just the short ID. Preserve each prompt,
    # including responses that did not satisfy the keyword rule.
    if notes is None:notes=read(src/"CloudReview.tsv")
    local=defaultdict(dict)
    for row in raw["accuracy"]:
        key=(row["id"],row["source"])
        ensure(row["engine"] not in local[key],"duplicate local translation")
        local[key][row["engine"]]=row
    ensure(all(sorted(v)==["hy3","mozilla"] for v in local.values()),"ambiguous local translation pair")
    pairs=defaultdict(dict)
    tokens=0
    for name in oa_runs:
        if name=="cloud-oa-document":continue
        for row in raw[name]:
            key=(row["id"],row["source"])
            ensure(key in local and row["raw"].strip(),"OpenAI and local test sources differ")
            choice=name.removeprefix("cloud-oa-")+"/"+row["variant"]
            entry=pairs[row["id"]]
            ensure(choice not in entry,"duplicate OpenAI comparison record")
            entry[choice]=row
            tokens+=row["input"]+row["output"]
    styles=[v for v in pairs.values() if {"holdout/literal","holdout/natural"}<=v.keys()]
    count=sum(map(len,pairs.values()))
    ensure((len(pairs),count,len(styles),len(raw["cloud-oa-document"]))==(110,289,18,29),
           "incomplete OpenAI sample coverage")
    labels=("保留","措辞","偏差")
    checks={k:dict(hit=0,miss=0) for k in labels}
    annotations={}
    for item in csv.DictReader(io.StringIO(notes),delimiter="\t"):
        ident=item["id"]
        ensure(ident not in annotations and ident in pairs,"unmatched cloud review")
        results=pairs[ident]
        ensure(item["sha256"]==cloud_digest(results) and item["comment"].strip(),"different reviewed cloud request or reply: "+ident)
        grades={}
        for mark in item["grades"].split():
            trial,label=mark.split("=")
            ensure(trial not in grades and trial in results and label in labels,"unexpected cloud trial: "+mark)
            reply=results[trial]
            reference=local[(ident,reply["source"])]["mozilla"]
            problems=missing(dict(reply,forbidden=reference.get("forbidden")),reply["raw"])
            ensure(reply.get("miss",problems)==problems,"cloud keyword results differ: "+ident)
            checks[label]["miss" if problems else "hit"]+=1
            grades[trial]=label
        ensure(grades.keys()==results.keys(),"incomplete grades: "+ident)
        annotations[ident]=dict(grades=grades,comment=item["comment"])
    ensure(annotations.keys()==pairs.keys(),"missing cloud review")
    changed=sum(v["holdout/literal"]["raw"]!=v["holdout/natural"]["raw"] for v in styles)
    return dict(samples=len(pairs),responses=count,styles=len(styles),tokens=tokens,
                changed=changed,checks=checks,reviews=annotations)


def api_summary(raw):
    data=[r for f in oa_runs for r in raw[f]]
    calls=(cache/"cloud-requests.log").stat().st_size
    cost=sum(Decimal(str(r["usd"])) for r in data)
    ensure(len(data)<=calls<=320 and cost<20,"unexpected paid requests")
    ensure(all(r["model"]=="gpt-6-luna" and r["provider"]=="OpenAI" and
          Decimal(str(r["usd"]))==(r["input"]+5*r["output"])*Decimal(".0000001") for r in data),"token price mismatch")
    return dict(common=common_cloud_samples(raw),attempts=calls,count=len(data),usd=str(cost),input=sum(r["input"] for r in data),output=sum(r["output"] for r in data),
      tokens=sum(r["input"]+r["output"] for r in data),first=midi([r["first_ms"] for r in data if "first_ms" in r]),
      provider=data[0]["provider"],model=data[0]["model"],runs=[dict(name=name,**profile(raw[name])) for name in oa_runs])



def long_repeats(archive,preview):
    # Only include these two project runs after checking the exact frozen
    # synthetic input. User-defined file names are never enumerated.
    import Replay537 as replay
    names=("base74","series74")
    fixed=read(src/"Regression537.txt").strip()
    digest=replay.identity(fixed)
    ensure(digest=="b0f37daa2895092eb4eb37309c9c3a7576ef6c2eaa9000158d3318a439cbb905","unexpected fixed passage")
    if preview and any(not (replay.folder(n)/"index.html").exists() for n in names):return None
    runs=[]
    figures=[]
    for name,count in zip(names,(1,3)):
        folder=replay.folder(name)
        run=replay.inspect_run(folder,digest)
        ensure(run["info"]["count"]==count,"wrong repetition count")
        runs.append(run)
        html=replay.render(runs,fixed)
        ensure(html==read(folder/"index.html"),"replay report changed")
        for n in ["input.txt","run.json","replay537.jsonl","index.html","replay537-lookup.json","replay537.log"]:
            archive.add("checks/"+folder.name+"/"+n,folder/n)
        for engine,group in run["rows"].items():
            ensure(group[0]["source"]=="The committee read both reports and discussed the results.","unexpected warm-up input")
            items=group[1:]
            figures.append(dict(engine=engine,name=name,warm=group[0]["ms"],
                first=midi([x["first_ms"] for x in items]),time=midi([x["ms"] for x in items]),
                all_times=[x["ms"] for x in items],peak=max(x["peak_bytes"] for x in items),
                words=[compare(fixed,x["answer"]) for x in items],hashes=[replay.identity(x["answer"]) for x in items]))
    ensure(runs[0]["info"]["environment"]==runs[1]["info"]["environment"],"benchmark environment changed")
    integrity=cache/"replay-integrity74.log"
    checks=read(integrity).splitlines()
    ensure(len(checks)==19 and all(c.startswith("PASS ") for c in checks),"fixed sample audit incomplete")
    archive.add("checks/replay-integrity.log",integrity)
    return dict(scores=figures,sha=digest,environment=runs[0]["info"]["environment"],integrity=checks)

def chat_directions(archive,marked,session):
    """Reconstruct the paired local experiment without considering test outcomes as quality ratings."""
    manifest=src/"CompatibleSamples.tsv"
    cases=tab(manifest)
    batch={row["id"]:row for row in cases}
    ensure(len(cases)==len(batch)==len({row["source"] for row in cases})==36,"expected 36 unique prompts")
    original=marked(cache/"compat-49b"/"compat-session.log","CHAT ")
    ensure(len(original)==3 and [r["source"] for r in original]==[r["source"] for r in session],
           "mismatched custom session prompts")
    def complies(s,target):
        han=len(re.findall(r"[\u3400-\u9fff]",s))
        latin=len(re.findall("[A-Za-z]",s))
        return han>=2 and han*3>latin if target=="zh" else han==0 and latin>=3
    raw=[]
    scores=[]
    for split,folder,name,n in (("dev","direction-dev49","compat-dev",6),("heldout","direction-val49","compat-holdout",12)):
        rows=marked(cache/folder/(name+".log"),"TRIAL ")
        chosen=[r for r in cases if r["split"]==split]
        ensure(len(rows)==4*n and len(chosen)==n*2,"missing direction samples")
        for i,s in enumerate(chosen):
            answers=rows[2*i:2*i+2]
            ensure([a["variant"] for a in answers]==(["direct","auto"] if i%2 else ["auto","direct"]),"unexpected order")
            for item in answers:
                ensure(all(item[k]==v for k,v in s.items()) and len(item)==len(s)+8 and
                    item["seed"]==14049 and item["temperature"]==0 and item["raw"].strip() and
                    0<=item["first_ms"]<=item["ms"] and item["chunks"]>=1,"missing chat output")
                item["script"]=complies(item["raw"],s["target"])
            a,b=sorted(answers,key=lambda x:x["variant"])
            ensure(a["prompt"].startswith("Translate Chinese to English, others to Simplified Chinese. Follow the main language.") and
                b["prompt"].startswith("Translate into "+("English." if s["target"]=="en" else "Simplified Chinese.")),
                "direction prompt changed")
            ensure(a["prompt"].partition("Follow the main language.")[2]==b["prompt"].partition(".")[2],
                   "other prompt fields changed")
            if split=="dev" and i<3:
                ensure(original[i]["prompt"]==a["prompt"] and session[i]["prompt"]==b["prompt"] and
                       complies(session[i]["answer"],s["target"]),"actual request differs from candidate")
        raw.extend(rows)
        for lang in ("zh","en"):
            group=[i for i in rows if i["target"]==lang]
            ensure(len(group)==2*n,"unbalanced directions")
            scores.append(dict(split=split,target=lang,n=n,**{method:sum(r["script"] for r in group if r["variant"]==method)
                                     for method in ("auto","direct")}))
    result=dict(scores=scores,initial=original,trials=raw)
    archive.add("cases/CompatibleSamples.tsv",manifest)
    archive.write("checks/compatibility-ab.json",dump(result))
    return result

def protocol_runs(archive,release,folder,preview):
    """Package worker results and custom Chat Completions are distinct tests.
    No environment, credential, port or HTTP header is persisted.
    """
    def marked(log,prefix):
        return [json.loads(line[len(prefix):]) for line in read(log).splitlines() if line.startswith(prefix)]
    session=cache/folder/"compat-session.log"
    chat=[]
    directions=None
    if not preview or (session.exists() and (session.parent/"suite.jsonl").exists()):
        chat=marked(session,"CHAT ")
        ensure([x["mode"] for x in chat]==["Literal","Auto","Extended"] and
            all(set(x)=={"source","mode","prompt","raw","answer","chunks","first_ms","elapsed_ms"}
                and x["chunks"]>=2 and 0<=x["first_ms"]<=x["elapsed_ms"]
                and all(x[t].strip() for t in ("source","prompt","raw","answer")) for x in chat),
            "incomplete custom chat session")
        archive.write("checks/compatible-server.json",dump(chat))
        directions=chat_directions(archive,marked,chat)
    workers={}
    for method in ("compact","portable","upgrade"):
        log=cache/release/method/"packaged.log"
        if not log.exists() and preview:continue
        rows=marked(log,"WORKER ")
        if not rows and preview:continue
        ensure([row["direction"] for row in rows]==["en-zh","zh-en"] and
               all(len(set(row["input"]))==len(set(row["output"]))==2 for row in rows),
               "missing worker run for "+method)
        if workers:ensure(rows==workers["compact"],"different in-package worker results")
        workers[method]=rows
    if workers:archive.write("checks/release-workers.json",dump(workers))
    return dict(custom=chat,workers=workers,directions=directions)

def startup(prefix="cold"):
    data=[]
    for i in range(1,6):
        log=read(cache/f"{prefix}-{i}"/"startup.log")
        data.append(dict(launch=field(r"Launch-to-views (\d+)ms",log),
            views=field(r"Views (\d+)ms",log),index=field(r"Index warm (\d+)ms",log),
            rss=field(r"Idle host working_set_bytes=(\d+)",log),
            commit=field(r"Idle host working_set_bytes=\d+ private_commit_bytes=(\d+)",log)))
    return dict(rows=data,**{k:midi([r[k] for r in data]) for k in data[0]})

def lookup_summary(o):
    ensure(len(o["ms"])==o["samples"] and o["samples"]>800,"insufficient lookup counts")
    return dict(entries=o.get("entries",[]),samples=o["samples"],attempts=o["attempts"],words=o["word_count"],
        first=round(o["first_ms"],3),median=round(median(o["ms"]),4),p95=round(sorted(o["ms"])[math.ceil(.95*o["samples"])-1],4))

def release_stats():
    rows=[]
    for engine,suffix in (("mozilla",""),("hy3","hy")):
        out=read(cache/("cooldown"+suffix+".log"))
        ensure("PASS lazy restart after actual idle timeout with zero provider calls" in out,"idle check")
        rows.append(dict(engine=engine,release=field(r"released at (\d+)ms",out),
                         bytes=field(r"Worker resident bytes (\d+)",out)))
    return rows

def soak_data(filename,preview):
    rows=records(filename)
    ensure(rows and all(r["step"]==i and r["state"] in ("ok","cancel") and r["hits"]>=6 for i,r in enumerate(rows)),
        "unexpected soak sequence or failure")
    span=rows[-1]["elapsed"]
    ensure(preview or len(rows)>=480,"fewer than 480 stability checks")
    ensure(preview or span>=3594000,"one-hour run incomplete")
    summary=dict(file=filename.name,elapsed=span,calls=len(rows),lookup=sum(r["hits"] for r in rows),
        max_gap=max([rows[0]["elapsed"]]+[b["elapsed"]-a["elapsed"] for a,b in zip(rows,rows[1:])]),
        cancels=sum(r["state"]=="cancel" for r in rows),transitions=sum(r["transition"] for r in rows),
        flags=sum(bool(r["flag"]) for r in rows),max_host=max(r["host_bytes"] for r in rows),
        max_worker=max(r["worker_bytes"] for r in rows),machines=[],series=[])
    for engine in ("mozilla","hy3"):
        a=[r for r in rows if r["engine"]==engine and r["state"]=="ok"]
        if a:
            times=[r["ms"] for r in a if not r["transition"]]
            summary["machines"].append(dict(engine=engine,count=len(a),ms=midi(times),p95=p95(times),
                first=midi([r["first_ms"] for r in a if not r["transition"] and r["first_ms"]>=0]),
                peak=max(r["worker_bytes"] for r in a)))
    for i in range(0,len(rows),6):
        a=rows[i:i+6]
        summary["series"].append([a[-1]["elapsed"],round(median([r["host_bytes"] for r in a])),
            max(r["worker_bytes"] for r in a),max(r["commit"] for r in a)])
    return summary

def checks(folder,preview,archive):
    suites=[]
    for run,group in folder:
        path=cache/run/"suite.jsonl"
        if not path.is_file() and preview:continue
        archive.add("checks/"+run+"/suite.jsonl",path)
        for obj in records(path):
            log=read(path.with_name(obj["name"]+".log"))
            passed=[s.removeprefix("PASS ") for s in log.splitlines() if s.startswith("PASS ") and
                    "input desktop" not in s and "isolated desktop" not in s]
            ensure(obj["checks"]==len(passed),"check count mismatch")
            # Only include portable assertion names. Some runtime-generated
            # checks mention the build directory. Do not copy entire logs.
            for i,line in enumerate(passed):
                if re.search(r"(?i)(?:\w:[\\/]|https?://|\\\\[^\\]+\\)",line):passed[i]="路径或 URL 断言"
            ensure(preview or obj["code"]==0,group+" "+obj["name"])
            if obj["name"]=="challenge":
                score=re.findall(r"Phrase and value checks (\d+)/(\d+)",log)
                ensure(len(score)==1 and score[0][0]==score[0][1],"incomplete phrase review")
                passed.append("短语与数值 "+"/".join(score[0]))
            suites.append(dict(**obj,group=group,assertions=passed))
    return suites

def paired(archive):
    entries=[]
    fields=("pdf-check","web-check","live-check")
    for label in fields:
        log=read(cache/"paired-24"/(label+".log"))
        ensure("PASS input desktop remained separate at shutdown" in log,label+" did not complete")
        checks=[s[5:] for s in log.splitlines() if s.startswith("PASS ") and "desktop" not in s]
        archive.write("checks/paired/"+label+".txt",safe_text("\n".join(checks)))
        entries.append(len(checks))
    data=re.findall(r"^(\w+) (\d+) figures, (\d+) web images, (\d+) table images",read(cache/"paired-24.log"),re.M)
    ensure(len(data)==5 and min(entries)>0,"five paired sources required")
    return dict(counts=entries,rows=[[f,int(a),int(b),int(c)] for f,a,b,c in data])

def document_load(archive,label,folder):
    path=folder/("profile-"+label+".jsonl")
    if not path.exists() and folder.name in ("longdoc","patent-final"):path=cache/path.name
    if not path.exists():return None
    raw=records(path)
    roles=("host","layout","hy3")
    full=[r for r in raw if set(roles)<=r.keys()]
    ensure(len(full)>1 and all(y["elapsed"]>x["elapsed"] for x,y in zip(full,full[1:])),"invalid PDF measurement series")
    archive.add("checks/"+path.name,path)
    roles_data=[]
    for role in roles:
        a=[q[role] for q in full]
        ensure(all(r["peak"]>=r["rss"]>0 for r in a),"invalid memory data")
        roles_data.append(dict(role=role,rss=max(q["rss"] for q in a),peak=max(q["peak"] for q in a),
            private=max(q["private"] for q in a),cpu=max(q["cpu"] for q in a)))
    series=[[round(q["elapsed"]*1000)]+[q[k]["rss"] for k in roles]+[sum(q[k]["rss"] for k in roles)] for q in full]
    return dict(rows=roles_data,count=len(series),from_ms=series[0][0],until_ms=series[-1][0],
                total=max(x[-1] for x in series),series=series)

def word_forms(archive,preview,final="forms-words-56"):
    if preview and not (cache/final/"wordforms.log").exists():return None
    source=src/"WordForms.tsv"
    ensure(hashlib.sha256(read(source).encode()).hexdigest()=="ec525739b7641f44af57d99218daece3b1991cdb0e0a677f651bd8903d8742ac",
           "changed word or personal term input")
    entries=tab(source)
    archive.add("cases/WordForms.tsv",source)
    totals=Counter(uppercase=49,restricted=31,quick=20,irregular=40,verbs=30)
    ensure(Counter(t["group"] for t in entries)==totals and len({t["id"] for t in entries})==170,"word form categories")
    tests={}
    for tag,batch in (("before","form-probe-52"),("after",final)):
        log=cache/batch/"wordforms.log"
        name=re.search(r"Word form record (words-\d{8}-\d{6}\.jsonl)",read(log))
        ensure(name and "PASS word and phrase routes for all three tiers recorded" in read(log),"missing word form trial")
        path=cache/name[1]
        tests[tag]=records(path)
        archive.add("checks/form-"+tag+".jsonl",path)
        for q,r in zip(entries,tests[tag],strict=True):
            ensure(all(r[k]==q[k] for k in q) and r["ms"]>=0 and len(r["local"])==3 and
                   len(r["terms"])==(0 if q["group"] in ("uppercase","restricted") else 3),"word form routes")
            if q["group"] in ("verbs","irregular"):
                ensure(r["expected"].startswith("自定义"),"unexpected personal term")
            ref=r["expected"].split("；")[0]
            r["card"]=bool(ref) and r["answer"].split("；")[0]==ref and r["word"]==r["input"] and r["local"]==[r["answer"]]*3
            r["prose"]=None if not r["terms"] else r["terms"]==[ref]*3
    results=[]
    for k,n in totals.items():
        pair=[[r for r in sample if r["group"]==k] for sample in tests.values()]
        lead=k=="restricted"
        for a,b in zip(*pair,strict=True):
            if lead:
                ensure(all(a[v]==b[v]for v in ("word","answer","expected","local")),"protected identifier changed "+a["input"])
            else:
                ensure(a["expected"].split("；")[0]==b["expected"].split("；")[0],"changed reference lemma "+a["lemma"])
                ensure(b["card"] and b["prose"] is not False,"word form regression "+a["id"])
        results.append(dict(kind=k,total=n,cards=[sum(r["card"]for r in group) for group in pair],
                            prose=[sum(bool(r["prose"]) for r in group) for group in pair] if pair[0][0]["terms"] else []))
    archive.write("checks/word-forms.json",dump(results))
    return dict(groups=results,details=tests)


def word_breaks(archive):
    # These are controlled perturbations of English tokens, not a model
    # quality grade. Keep the first observation for every newly added set.
    columns="raw stable words joined dashed compounds closed removed ms".split()
    order=["flores","biowmt","prose","dev"]
    rounds=[]
    for number,count in ((43,2),(44,3),(45,4),(56,4)):
        path=cache/("words-"+str(number))/"wordbreaks.log"
        seq=[]
        for line in read(path).splitlines():
            if not line.startswith("BREAK "):continue
            record=dict(field.split("=",1) for field in line.split()[1:])
            label=record.pop("dataset")
            ensure(list(record)==columns and label==order[len(seq)],"unexpected line break columns")
            r={k:int(v) for k,v in record.items()}
            ensure(r["stable"]==r["raw"] and r["joined"]+r["dashed"]<=r["words"] and
                   r["removed"]+r["closed"]<=r["compounds"],"invalid line break counts")
            if number==56:ensure(not r["removed"],"valid hyphen removed")
            seq.append(dict(dataset=label,**r))
        ensure(len(seq)==count,"missing word break checks")
        archive.add(f"checks/wordbreaks-{number}.log",path)
        rounds.append(seq)
    final=rounds[-1]
    for seq in rounds:
        for i,r in enumerate(seq):
            ensure(all(r[k]==final[i][k] for k in ("raw","words","compounds")),"word break inputs changed")
    totals={k:sum(x[k] for x in final) for k in columns if k!="ms"}
    ensure([totals[k] for k in ("raw","words","compounds")]==[2144,5672,207],"unstable input count")
    result=dict(totals=totals,rounds=rounds)
    archive.write("checks/wordbreaks.json",dump(result))
    archive.add("checks/wordbreaks-attribution.txt",cache/"flores"/"ATTRIBUTION-dev.txt")
    return result

def document_segments(root,label,files):
    # Public paper traces are local-only. Aggregate in memory without
    # including any fragments, raw answers or user data in the archive.
    from ClinicalPairs import amounts
    from FragmentEvidence import audit
    from PageChecks import marker_summary
    log=read(root/(label+".log"))
    name=re.search(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",log)
    if not name:return None
    trace=cache/"results"/name[1]/"review.jsonl"
    if not trace.exists():return None
    allrows=[json.loads(line) for line in read(trace).split("\n") if line]
    if not any(x["reason"] is None for x in allrows):return None
    ensure(set(files)=={x["name"] for x in allrows},"missing PDF trace input")
    breakdown=[]
    # Record all local attempts before output repair, including retries.
    # A hyphen repair is counted once per normalized input. It can contain
    # more than one break. No verbatim third-party material is exported.
    raw_file=trace.with_name("raw-model.jsonl")
    repair_file=trace.with_name("wordbreaks.jsonl")
    def events(path):
        if not path.exists():return []
        result=[json.loads(line) for line in read(path).split("\n") if line]
        ensure(all(r["name"] in files for r in result),"unexpected PDF event")
        return result
    raw,repairs=events(raw_file),events(repair_file)
    positions=trace.with_name("positions.jsonl")
    layout=events(positions)
    if layout:
        ensure(set(files)=={r["name"] for r in layout},"missing PDF layout input")
    ensure(all(r["source"]!=r["normalized"] for r in repairs),"unchanged PDF repair")
    ensure(all(isinstance(r["payload"],dict) and isinstance(r["actual"],str) for r in raw),"missing local model output")
    ref_file=trace.with_name("citations.jsonl")
    cited=records(ref_file) if ref_file.exists() else []
    ensure(all(r["name"] in files and len(r["text"])>=85 for r in cited),"reference trace mismatch")
    for base in files:
        rows=[r for r in allrows if r["name"]==base]
        warnings=field(r"PUBLIC stage="+base+r" pages=[\w-]+ warnings=(\d+) status=ok",log)
        ensure(warnings==sum(bool(r["reason"]) for r in rows),"PDF warnings inconsistent")
        kinds=Counter()
        language_checks=Counter()
        n=kept=extra=missed=missed_warn=echo=0
        for row in rows:
            s,t,why=row["source"],row["answer"],row["reason"]
            if why:
                kinds["notation" if any(w in why for w in ("数字","数值","符号","数量级")) else
                      "logic" if any(w in why for w in ("否定","不确定","组别","关系","因果")) else "other"]+=1
            a,b=amounts(s),amounts(t)
            n+=a.total()
            kept+=(a&b).total()
            extra+=(b-a).total()
            if a-b:
                missed+=1
                missed_warn+=int(bool(why))
            echo+=int(s.strip()==t.strip())
            language_checks.update(audit(s,t))
        references=[r["text"] for r in cited if r["name"]==base]
        model=[r for r in raw if r["name"]==base]
        changes=[r for r in repairs if r["name"]==base]
        markers=marker_summary([r for r in layout if r["name"]==base]) if layout else None
        if markers:
            ensure(markers["aligned"]==markers["marked"] and markers["left"]==markers["left_kept"]
                   and markers["right"]==markers["right_kept"],"PDF token boundaries "+base)
        breakdown.append(dict(name=base,markers=markers,pieces=len(rows),chars=sum(len(r["source"]) for r in rows),
            raw_count=len(model) if raw else None,repairs=len(changes) if raw else None,
            removed_chars=sum(len(r["source"])-len(r["normalized"]) for r in changes) if raw else None,
            raw_markers=sum(audit("",r["actual"])["instruction"] for r in model) if raw else None,
            citations=len(references),ref_chars=sum(len(s) for s in references),
            warnings=warnings,by_type=kinds,echo=echo,numbers=n,found=kept,extra=extra,
            differing=missed,alerted=missed_warn,language_checks=dict(language_checks)))
    return dict(label=label,ms=field(r"Document run (\d+)ms",log),hash=sha(trace),files=breakdown,
                positions_sha=sha(positions) if layout else None,
                raw_sha=sha(raw_file) if raw else None,repair_sha=sha(repair_file) if repairs else None,
                refs_hash=sha(ref_file) if ref_file.exists() else None)

def layout_groups(archive,folder,outputs,preview):
    path=cache/folder/"references.json"
    if not path.exists() and preview:return None
    data=json.loads(read(path))
    fixtures=json.loads(read(src/"ReferenceFixtures.json"))
    originals=json.loads(read(src/"PaperFixtures.json"))
    training={name:originals[name] for name in ("compbiol","plosbio","frontiers","attention")}
    ensure(data["bridge"]==sha(src/"bridge"/"pdf_stdio.py"),"bibliography adapter has changed")
    tests=data["controls"]
    ensure(len(tests)==len({t["name"] for t in tests})==21 and sum(t["protected"] for t in tests)==4,
           "incomplete reference controls")
    main=data["papers"]
    ensure(len(main)==10 and len({r["name"] for r in main})==10 and
           {t["name"] for t in main if t["sample"]}==set(fixtures) and
           {t["name"] for t in main if not t["sample"]}==set(training),"reference samples")
    for doc in main:
        item=(fixtures if doc["sample"] else training)[doc["name"]]
        ensure(doc["sha256"]==item["sha256"] and all(t["page"] in doc["candidates"] for t in doc["groups"]),
               "unexpected reference source")
        doc["url"]=item["url"]
    rendered=cache/outputs/"render.json"
    if not preview or rendered.exists():
        report=json.loads(read(rendered))
        ensure(report["inputs"]==sha(path) and report["bridge"]==data["bridge"],"unexpected reference render source")
        runs=report["results"]
        ensure([r["name"] for r in runs]==["prisma20","meals","attention"] and
               [len(r["pages"]) for r in runs]==[4,3,1] and runs[2]["calls"]==0 and
               all(r["pages"][0]["headers"]==2 and r["pmid_requests"]==0 for r in runs[:2]),"reference heading transfer")
        for run in runs:
            q=run["pages"]
            for page in q:
                ensure(all(c["chars"]["exact"] and c["chars"]["max_pt"]<.5 and c["review"]==(c["mad"]>1)
                           for c in page["geometry"]),"glyph evidence missing")
                ids=page["identifiers"]
                ensure(all(ids[k]==ids[k+"_found"] for k in ("doi","pmid","arxiv")),"missing printed reference IDs")
        data["render"]=runs
        archive.add("checks/reference-render.json",rendered)
    archive.add("checks/reference-layout.json",path)
    archive.add("checks/reference-samples.json",src/"ReferenceFixtures.json")
    return data


def reference_results(archive,layout,jobs,qa,paper,preview):
    if not layout:return
    from PageChecks import reference_pages
    import pymupdf as fitz
    for label,old,new in [("articlepdf","acceptance-48",qa),("articlehyfull","longdoc-48",paper)]:
        job=next((t for t in jobs if t["label"]==label),None)
        if preview and (not job or old==new):continue
        def folder(name):
            line=read(cache/name/(label+".log"))
            locations=re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",line)
            ensure(len(locations)==1,"missing exact bibliography output folder")
            return cache/"results"/locations[0]
        first,last=folder(old),folder(new)
        job["text_refs"]=document_segments(cache/old,label,[t["name"] for t in job["documents"]])
        ensure(job["text_refs"]["refs_hash"],"earlier citation grouping not recorded")
        for record in job["documents"]:
            key=record["name"]
            meta=next(d for d in layout["papers"] if d["name"]==key and not d["sample"])
            origin=cache.parent/"130"/"names5"/(key+".pdf")
            filename=key+" · 译文.pdf"
            ensure(sha(origin)==meta["sha256"] and sha(last/filename)==record["single"]["sha"],"reference PDF mismatch")
            info=reference_pages(fitz,origin,first/filename,last/filename,meta["groups"])
            info["prior_sha"]=sha(first/filename)
            ensure(all(info["before"][k]==info["after"][k] for k in ("doi","pmid","arxiv")),
                   "changed identifier count")
            record["reference_audit"]=info
        if not preview:
            regions=[c for r in job["documents"] for c in r["reference_audit"]["columns"]]
            # Keep the one-level RGB review threshold visible. Re-embedded
            # PDF fonts can shift even with the same code points and order.
            ensure(len(regions)==13 and all(r["after_chars"]["exact"] and r["after_chars"]["max_pt"]<.5
                                              for r in regions),"verify rendered reference glyphs")
            spot=next(r for r in job["documents"] if r["name"]=="frontiers")
            row=next(p for p in spot["reference_audit"]["pages"] if p["page"]==11)
            ensure(row["after"]["doi"]==row["after"]["doi_found"]==29 and row["before"]["doi_found"]==21,
                   "missing identifiers in two-column case")
    summary={j["label"]:{t["name"]:t["reference_audit"] for t in j["documents"] if "reference_audit" in t}
             for j in jobs if "text_refs" in j}
    if summary:archive.write("checks/reference-columns.json",dump(summary))


def paper_flow(folder,preview):
    # Retain only totals and digests from the locally rendered articles.
    label="articlehyfull"
    observed=read(cache/"longdoc-76"/(label+".log"))
    ids=set(re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",observed))
    ensure(len(ids)==1,"missing pre-context PDF data")
    first=cache/"results"/ids.pop()
    if first==folder and preview:return None
    docs=[]
    for path in (first,folder):
        positions=path/"positions.jsonl"
        raw=path/"raw-model.jsonl"
        traces=records(positions)
        ensure(len(traces)==511 and all(re.findall(r"\{v\d+\}|</?b\d+>",v["source"])==
            re.findall(r"\{v\d+\}|</?b\d+>",v["answer"]) for v in traces),"PDF formula order changed")
        ensure(not any(re.search(r"QZ[A-Z]",v["answer"]) and not re.search(r"QZ[A-Z]",v["source"]) for v in traces),
               "model placeholder visible in paper")
        docs.append((traces,records(raw),dict(positions=sha(positions),raw=sha(raw))))
    from SymbolChecks import normalize_fraction
    before=Counter((r["name"],r["source"]) for r in docs[0][0])
    after=Counter((r["name"],r["source"]) for r in docs[1][0])
    folded=Counter((r["name"],normalize_fraction(r["source"])) for r in docs[0][0])
    ensure(folded==after or preview and before==after,"context replay uses different inputs")
    rows=[]
    for name in sorted(set(v["name"] for v in docs[0][0])):
        included=[]
        by_paper=[]
        for traces,calls,digests in docs:
            units=[v for v in traces if v["name"]==name]
            included.append(Counter((x["source"],x["answer"])for x in units))
            flagged=[x for x in units if re.search(r"…|\.{3}",x["answer"]) and not re.search(r"…|\.{3}",x["source"])]
            by_paper.append(dict(extra=len(flagged),slots=sum("{v" in z["source"] for z in flagged),
                                 calls=sum(c["name"]==name for c in calls)))
        rows.append(dict(name=name,n=included[0].total(),changed=sum((included[0]-included[1]).values()),
                         before=by_paper[0],after=by_paper[1]))
    ensure(sum(r["before"]["extra"] for r in rows)==23,"different PDF comparison group")
    if not preview:
        ensure(sum(r["changed"] for r in rows)>0 and sum(r["after"]["extra"] for r in rows)<23,
               "no improvement on added PDF ellipses")
    return dict(rows=rows,sha=[v[-1] for v in docs])


def formula_labels(pdf,label,folder,preview):
    """Compare labels before drawing, then recheck the output PDFs independently."""
    from PageChecks import adjacent_labels,greek_runs,unmapped_math
    key="acceptance-60" if label=="articlepdf" else "longdoc-60"
    path=cache/key/(label+".log")
    if preview and not path.exists():return None
    ids=re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",read(path))
    ensure(len(set(ids))==1,"missing previous label test")
    baseline=cache/"results"/ids[0]
    previous=baseline/"positions.jsonl"
    current=folder/"positions.jsonl"
    if preview and not (previous.exists() and current.exists()):return None
    a,b=records(previous),records(current)
    # One unreadable operator and nine encoded fractions now travel with
    # their formulas. No other wording or change of tag order is expected.
    from SymbolChecks import normalize_fraction
    source=lambda rows:Counter((r["name"],r["source"])for r in rows)
    folded=Counter((r["name"],re.sub(r"(?<=\})\ufffd(?=[a-zA-Z]\{v[0-9]+\})","",r["source"]))for r in a)
    protected=Counter((name,normalize_fraction(text)) for name,text in folded.elements())
    same=source(a)==source(b)
    ensure(len(a)==len(b)==511 and (protected==source(b) or preview and (same or folded==source(b))),"layout input changed")
    before=adjacent_labels(a)
    after=adjacent_labels(b)
    ensure((before["two"],before["single"],before["joined"],before["rows"])==(75,68,38,46) and
           (after["two"],after["single"],after["joined"],after["rows"])==
           ((75,68,38,46) if same else (76,67,38,46)),"check formula label fixtures")
    if not preview:
        ensure(not same and all(after[k]==after[k+"_kept"] for k in ("two","single","joined")),
               "left or right formula letters changed")
    glyphs=[]
    final=[]
    for name in sorted({r["name"]for r in a}):
        original=cache.parent/"130"/"names5"/(name+".pdf")
        glyphs.extend(unmapped_math(pdf,original,baseline,folder))
        value=greek_runs(pdf,original,baseline,folder)
        if value:
            value.update(name=name,prior_sha=sha(baseline/(name+" · 译文.pdf")),
                         prior_dual_sha=sha(baseline/(name+" · 双语对照.pdf")))
            final.append(value)
    if not preview:
        ensure(len(final)==1 and all(final[0]["current"][mode]["total"]==58 and
            final[0]["current"][mode]["kept"]>=final[0]["before"][mode]["kept"]
            for mode in ("single","dual")),"rendered Greek-label regression")
    if not preview:
        ensure(sum(r["total"] for r in glyphs)==6 and all(r["after_mono"]==r["after_dual"]==r["total"]
               for r in glyphs),"missing original glyphs in output")
    return dict(before=before,after=after,rendered=final,unmapped=glyphs,prior_sha=sha(previous),current_sha=sha(current))

def document_results(accept,archive,paper,preview,patents,patent_fast):
    # Use the exact local runtime, no Internet fetch. Open synthetic QA PDFs
    # and pinned research outputs locally. Only the synthetic files are copied.
    sys.path.insert(0,str(cache/"test-babel"))
    import pymupdf as fitz
    from PageChecks import compare_pages,total,drawing_checks,patent_fields,patent_body_ids,decimal_page
    inputs={"Layout study":3,"Scanned":1,"中文阅读":1}
    for label in inputs:archive.add("pdf/input/"+label+".pdf",cache/"pdf"/(label+".pdf"))
    table=[]
    for label,files in (("docs",inputs),("docshy",{"Layout study":2}),("docslive",{"Layout study":1}),
                      ("articlepdf",{"compbiol":3,"plosbio":11,"frontiers":11,"attention":15}),
                      ("articlehy",{"plosbio":2}),
                      ("articlehyfull",{"compbiol":3,"plosbio":11,"frontiers":11,"attention":15}),
                      ("patentpdf",{"US20190162215A1":9,"US4869529":8}),
                      ("patenthy",{"US20190162215A1":9,"US4869529":8})):
        patent=label.startswith("patent")
        root=cache if label=="docslive" else cache/(patent_fast if label=="patentpdf" else patents if patent else paper if label=="articlehyfull" else accept)
        if preview and (label=="articlehyfull" or patent):
            if not (root/"suite.jsonl").is_file() or label not in [q["name"] for q in records(root/"suite.jsonl") if q["code"]==0]:continue
        log=read(root/(label+".log"))
        # Take the path written by this run where available. Public article
        # runs do not emit the destination. Pick their timestamped directory.
        published=label.startswith("article") or patent
        matches=re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",log)
        location=cache/"results"/matches[0] if matches else sorted((cache/"results").glob(label+"-*"))[-1]
        paths=sorted(location.glob("*.pdf"))
        ensure(len(paths)==2*len(files),"PDF file count "+label)
        row=dict(label=label,files=len(files),pages=sum(files.values()),outputs=len(paths),
            warnings=sum(int(n) for n in re.findall(r"warnings=(\d+) status=ok",log) if n) if published else
                     sum(int(n) for n in re.findall(r"100% 已完成[^\n]*?(\d+) 段建议核对",log)),
            ms=field(r"elapsed_ms=(\d+)" if label=="docslive" else r"Document run (\d+)ms",log),
            documents=[])
        if label=="docslive":
            for name,pattern in (("estimate",r"Estimate input=(\d+) output=(\d+) USD=([0-9.]+)"),
                                 ("actual",r"Measured calls=\d+ input=(\d+) output=(\d+) USD=([0-9.]+)")):
                a,b,c=re.search(pattern,log).groups()
                row[name]=dict(input=int(a),output=int(b),usd=float(c))
            row["calls"]=field(r"Measured calls=(\d+)",log)
        last=0
        for base,count in files.items():
            facts=dict(name=base,pages=count)
            if published:
                ended=field(r"elapsed=(\d+) "+base+r"\.pdf 100%",log)
                facts["ms"]=ended-last
                last=ended
                facts.update(warnings=field(r"PUBLIC stage="+base+r" pages=[\w-]+ warnings=(\d+) status=ok",log))
            sizes=[]
            for kind in ("译文","双语对照"):
                path=location/(base+" · "+kind+".pdf")
                if not published:archive.add("pdf/"+label+"/"+path.name,path)
                with fitz.open(str(path)) as pdf:
                    ensure(len(pdf)==count and not pdf.needs_pass,"PDF count or encryption "+path.name)
                    sizes.append([(p.rect.width,p.rect.height) for p in pdf])
                    for i,page in enumerate(pdf):
                        value=unicodedata.normalize("NFKC",re.sub(r"\s+","",page.get_text(sort=True)))
                        ensure(not re.search(r"(?:\[QG\d+\]|ZXQ\d+XZ|\{v\d+(?:\w{0,3})\})",value),"PDF leaked placeholder "+path.name)
                        if published or i!=0 or kind!="译文":continue
                        marks=["18.4","15.2","BRCA1","95%","24%","12%","0.08","64","62","E=mc2"] if base=="Layout study" else (
                              ["患者","72","对照组"] if base=="Scanned" else ["128","18","participants"])
                        ensure(all(t in value for t in marks),"PDF anchor missing "+label+" "+base+" "+str([t for t in marks if t not in value]))
                        facts["marks"]=marks
                    facts["dual" if kind=="双语对照" else "single"]=dict(sha=sha(path),bytes=path.stat().st_size)
            ensure(all(abs(c-2*a)<3 and abs(d-b)<3 for (a,b),(c,d) in zip(*sizes)),"unexpected page width "+base)
            original=(cache.parent/"130"/"names5" if published else cache/"pdf")/(base+".pdf")
            marks=compare_pages(fitz,original,location/(base+" · 译文.pdf"),location/(base+" · 双语对照.pdf"),
                                [1,3] if label=="docshy" else list(range(1,count+1)))
            if base=="frontiers":
                prior=cache/"results"/("articlepdf-20261224-041536" if label=="articlepdf" else "articlehyfull-20261224-043225")
                if location!=prior:
                    check=lambda folder:decimal_page(fitz,original,folder/(base+" · 译文.pdf"),5)
                    earlier=check(prior)
                    current=check(location)
                    facts["decimal"]={"before":earlier,"after":current,
                        "baseline_sha256":sha(prior/(base+" · 译文.pdf"))}
                    ensure(earlier["expected"]==24 and earlier["preserved"]==0 and earlier["comparisons"]==1,"decimal validation fixture changed")
                    ensure(preview or current["preserved"]==1,"split PDF decimal changed value or was moved")
            if patent:
                assess=lambda where:drawing_checks(fitz,original,where/(base+" · 译文.pdf"))
                facts["scan"]=assess(location)
                prior=cache/"results"/("patentpdf-20261224-033724" if label=="patentpdf" else "patenthy-20261224-031804")
                if prior!=location:
                    ref=lambda folder:patent_fields(fitz,original,folder/(base+" · 译文.pdf"))
                    facts["initial_fields"],facts["fields"]=ref(prior),ref(location)
                    f=facts["fields"]
                    ensure(f["changed"]==0 and f["identical"]==f["sheets"],"protected patent fields changed")
                elif not preview:raise ValueError("corresponding patent cover baseline required")
                baseline_run="patent-60" if label=="patentpdf" else "balanced-patents-60"
                trace_path=cache/baseline_run/(label+".log")
                if not preview or (trace_path.exists() and "fields" in facts):
                    ids=re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",read(trace_path))
                    ensure(len(set(ids))==1,"prior body masthead test not found")
                    ref=cache/"results"/ids[0]
                    old=ref/(base+" · 译文.pdf")
                    pairs=patent_body_ids(fitz,original,ref,location,facts["fields"]["sheets"])
                    pairs["prior_sha"]=sha(old)
                    pairs["prior_dual_sha"]=sha(ref/(base+" · 双语对照.pdf"))
                    facts["body_ids"]=pairs
                    from CopyChecks import previous as copy_baseline, compare as copy_order
                    first=copy_baseline(label)
                    if not preview or first!=location:
                        facts["copy_order"]=copy_order(fitz,first,location,base,pairs["pages"])
                    ensure(len(pairs["pages"])==3 and
                           (preview or all(items==pairs["pages"]for items in pairs["current"].values())),
                           "patent number unreadable in text extraction")
                ensure(all(x["dark"]>1000 and (x["fraction"]<.02 if x["drawing"] else x["fraction"]>.25)
                           for x in facts["scan"]),"drawing erased or translation overlaid on original "+label+" "+base)
                if label=="patentpdf":
                    for previous,folder in (("overlay","patentpdf-20261224-021032"),("mask","patentpdf-20261224-021400")):
                        facts[previous]=assess(cache/"results"/folder)
            facts["layout"]=total(marks)
            facts["page_checks"]=marks
            ensure(all(p[side]["mad"]<1.0 for p in marks for side in ("left","right")),"unexpected bilingual image difference "+base)
            if base=="Scanned" and not preview:
                ensure(marks[0]["left"]["identical"] and marks[0]["retained"]==1,"scan pixels lost")
            row["documents"].append(facts)
        if label in ("articlepdf","articlehyfull"):
            row["neighbours"]=formula_labels(fitz,label,location,preview)
            if not preview or (cache/"symbols-replication101"/"hy3"/"info.json").is_file() and root.name.endswith("-101"):
                from SymbolChecks import paper_symbols
                row["symbols"]=paper_symbols(fitz,label,location)
            if label=="articlehyfull":row["context"]=paper_flow(location,preview)
        if label in ("articlehyfull","patenthy"):
            row["memory"]=document_load(archive,label,root)
            ensure(preview or row["memory"],"missing per-process paper timeline")
        if label in ("articlehyfull","articlepdf","patenthy","patentpdf"):
            row["fragments"]=document_segments(root,label,files)
            if label=="articlepdf" and not row["fragments"] and preview:
                row["fragments"]=document_segments(cache/"trace-fast",label,files)
            ensure(preview or row["fragments"],"missing public PDF trace "+label)
            if not preview:
                ensure(row["fragments"]["raw_sha"] and row["fragments"]["positions_sha"] and all(t["raw_count"] for t in row["fragments"]["files"]),
                       "missing PDF inference events "+label)
            if label=="articlehyfull" and root!=cache/"longdoc-final":
                row["before_prompts"]=document_segments(cache/"longdoc-final",label,files)
                if not preview:
                    initial=row["before_prompts"]
                    ensure(initial and sum(t["language_checks"]["instruction"] for t in initial["files"])==9 and
                           not sum(t["language_checks"]["instruction"] for t in row["fragments"]["files"]),
                           "prompt leak detected or wrong baseline")
            if label in ("articlepdf","articlehyfull"):
                earlier=cache/("trace-fast" if label=="articlepdf" else "longdoc")
                if earlier!=root and row["fragments"] and (earlier/(label+".log")).exists():
                    initial=document_segments(earlier,label,files)
                    if initial and initial["hash"]!=row["fragments"]["hash"]:
                        row["before_refs"]=initial
                if not preview:ensure("before_refs" in row,"missing bibliography comparison")
        row["layout"]=total([p for f in row["documents"] for p in f["page_checks"]])
        table.append(row)
    return table



class Archive:
    def __init__(self,path):
        self.z=ZipFile(path,"w",compression=ZIP_DEFLATED,compresslevel=9)
        self.hashes={}
    def put(self,name,data):
        ensure(name not in self.hashes and "\\" not in name and ":" not in name and ".." not in name and not name.startswith("/"),name)
        if not name.endswith(".pdf"):safe_text(data.decode("utf-8-sig"))
        self.z.writestr(name,data)
        self.hashes[name]=hashlib.sha256(data).hexdigest()
    def write(self,name,text):
        self.put(name,text.encode("utf-8"))
    def add(self,name,path):
        self.put(name,path.read_bytes())
    def close(self):
        self.write("SHA256SUMS.txt","".join(value+"  "+key+"\n" for key,value in sorted(self.hashes.items())))
        self.z.close()

def blind_data(archive,path):
    for key in ("metrics","blind-300","blind-key"):
        archive.add("blind/"+key+".tsv",path/(key+".tsv"))
    rows=tab(path/"blind-300.tsv")
    keys=tab(path/"blind-key.tsv")
    metrics=tab(path/"metrics.tsv")
    ensure(len(rows)==len(keys)==300 and len(metrics)==20,"missing blind data")
    for label in ("results-mozilla","results-hy3","engine-mozilla","engine-hy3"):
        tsv=path/(label+".tsv")
        if tsv.exists():
            archive.add("blind/"+tsv.name,tsv)
            for item,r,k in zip(tab(tsv),rows,keys,strict=True):
                col=next(j for j in "ABCD" if k[j]==label)
                ensure(item["input"]==r["原文"] and item["translation"]==r["译文"+col],"blind keys inconsistent")
        elif path.parent.name!="blind-final":
            raise ValueError("missing source "+str(tsv))
    return dict(metrics=metrics,rows=[dict(id=i+1,category=r["类别"],direction=r["方向"],source=r["原文"],
        answers=[r["译文"+j] for j in "ABCD"],key=[k[j] for j in "ABCD"]) for i,(r,k) in enumerate(zip(rows,keys))])

def latest_quality(archive,raw,reviewed):
    """Keep the previous ratings with the exact outputs those ratings used."""
    before=cache/"quality-58"
    tables={}
    for label in ("Review.tsv","ReviewSupplement.tsv"):
        f=before/label
        archive.add("cases/prior/"+label,f)
        for r in tab(f):
            ensure(r["id"] not in tables,"duplicate previous rating")
            tables[r["id"]]=r
    current={r["id"]:r for r in reviewed}
    ensure(len(tables)==len(current)==173 and set(current)==set(tables),"different review sets")
    archive.add("raw/accuracy-prior.jsonl",before/"accuracy.jsonl")
    archive.add("raw/accuracy-prior-lookup.json",before/"accuracy-lookup.json")
    prior=records(before/"accuracy.jsonl")
    ensure(len(prior)==len(raw)==348,"baseline incomplete")
    result=dict(changes=[],fixed=[],ratings={})
    for engine in ("mozilla","hy3"):
        result["ratings"][engine]=dict(previous=dict(Counter(t[engine]for t in tables.values())),
                                       current=dict(Counter(t[engine]for t in current.values())))
    for old,new in zip(prior,raw,strict=True):
        ensure(all(old[field]==new[field]for field in ("id","source","split","engine","category")),"different benchmark input")
        key,engine=old["id"],old["engine"]
        original=hashlib.sha256(old["answer"].encode()).hexdigest()
        updated=hashlib.sha256(new["answer"].encode()).hexdigest()
        if key=="fixed":
            result["fixed"].append(dict(engine=engine,before=original,after=updated))
            continue
        a,b=tables[key],current[key]
        ensure(a[engine+"_sha256"]==original and a["focus"]==b["focus"],"obsolete earlier review "+key)
        if original==updated:
            ensure(a[engine]==b[engine],"rating changed without new output "+key)
            continue
        result["changes"].append(dict(id=key,engine=engine,source=old["source"],previous=old["answer"],answer=new["answer"],
                                     old=a[engine],current=b[engine],focus=b["focus"],earlier=a["comment"],comment=b["comment"]))
    ensure(len(result["fixed"])==2,"no long-form comparison")
    archive.write("checks/quality-revision.json",dump(result))
    return result

def quality_runs(archive,preview):
    raw={}
    policy=policies()
    for name in datasets+["Samples","Challenge"]:
        archive.add("cases/"+name+".tsv",src/(name+".tsv"))
    archive.add("cases/Regression537.txt",src/"Regression537.txt")
    for name in app_runs+hy_runs+oa_runs:
        path=cache/(name+".jsonl")
        archive.add("raw/"+path.name,path)
        raw[name]=records(path)
        if name in app_runs:
            look=cache/(name+"-lookup.json")
            if look.exists():archive.add("raw/"+look.name,look)
        for r in raw[name]:
            # Use only matching, published probes and never manufacture a
            # reference translation for a prompt or earlier development run.
            if r.get("id") in policy and policy[r["id"]]["source"]==r["source"]:
                for key in ("required","forbidden"):
                    if key not in r:r[key]=policy[r["id"]].get(key) or ""
            if r.get("required"):r["miss"]=missing(r,r.get("answer",r["raw"]))
            if name.startswith("accuracy") and "answer" in r:
                r["marks"]=compare(r["source"],r["answer"])
    if preview and not any(r["split"]=="replication" for r in raw["accuracy"]):
        policy={k:v for k,v in policy.items() if v["split"]!="replication"}
    local=app_data(raw,policy)
    for table in ("Review.tsv","ReviewSupplement.tsv"):
        archive.add("cases/"+table,src/table)
    reviewed=tab(src/"Review.tsv")+tab(src/"ReviewSupplement.tsv")
    reviewed_ids={item["id"] for item in reviewed}
    ensure(len(reviewed_ids)==len(reviewed) and {k for k,v in policy.items() if v["split"] in ("independent","replication")}<=reviewed_ids,
           "missing semantic note")
    answers={(r["id"],r["engine"]):r["answer"] for r in raw["accuracy"]}
    ensure(len(reviewed)==173 and reviewed_ids=={k[0]for k in answers if k[0]!="fixed"},"not all measured inputs were read")
    for item in reviewed:
        for engine in ("mozilla","hy3"):
            ensure(item[engine] in ("保留","偏差","措辞","待上下文"),"bad review label")
            expected=item[engine+"_sha256"]
            value=answers[item["id"],engine]
            ensure(preview or hashlib.sha256(value.encode("utf8")).hexdigest()==expected,
                   "review no longer corresponds to output "+item["id"]+"/"+engine)
            del item[engine+"_sha256"]
    for entry in local:
        engine=entry["engine"]
        entry["before"]=profile([r for r in raw["accuracy-independent"] if r["engine"]==engine and r["split"]=="independent"])
        entry["beforeB"]=profile([r for r in raw["accuracy-replication"] if r["engine"]==engine and r["split"]=="replication"])
        ensure(entry["before"]["n"]==entry["beforeB"]["n"]==24,"missing independent first pass")
    history=[]
    for name in app_runs:
        for engine in ("mozilla","hy3"):
            part=[r for r in raw[name] if r["engine"]==engine]
            if not part:continue
            long=[r for r in part if r["id"]=="fixed"]
            common=[r for r in part if r["id"]!="fixed" and r["id"] in policy and policy[r["id"]]["split"] not in ("independent","replication")
                   and r["id"][0] in ("t","v","j","c","e")]
            history.append(dict(name=name,engine=engine,count=len(part),
                common=profile(common) if common else None,long=profile(long) if long else None))
    variants,speeds=experiments(raw,policy)
    archive.add("cases/CloudReview.tsv",src/"CloudReview.tsv")
    api=api_summary(raw)
    lookup=lookup_summary(json.loads(read(cache/"accuracy-lookup.json")))
    return dict(raw=raw,local=local,reviewed=reviewed,experiments=variants,speeds=speeds,history=history,api=api,lookup=lookup,
                runs=app_runs+hy_runs+oa_runs,families=dict(app=app_runs,hy=hy_runs,oa=oa_runs))

def logic_pairs(archive,raw,preview,first=False):
    name="logic-first" if first else "logicpairs"
    path=cache/(name+".jsonl")
    rubric=src/("PairFirst.tsv" if first else "PairReview.tsv")
    if preview and (not path.is_file() or not rubric.is_file()):return None
    rows=records(path)
    corpus=src/"LogicPairs.tsv"
    ensure(hashlib.sha256(read(corpus).encode("utf8")).hexdigest()=="19e8992ce40b970877dc6098309c4b0f348ad21d90c41e9305148021748b2e5a",
        "logic evaluation corpus no longer matches pre-run criteria")
    items=tab(corpus)
    notes=tab(rubric)
    ensure(len(notes)==15 and len(rows)==60 and len(items)==30,"incomplete minimal pairs")
    if not first:archive.add("cases/LogicPairs.tsv",corpus)
    archive.add("cases/"+rubric.name,rubric)
    archive.add("raw/"+path.name,path)
    raw[name]=rows
    results=[]
    for i,note in enumerate(notes):
        key="p%02d"%(i+1)
        a,b=items[2*i:2*i+2]
        ensure(note["id"]==key and a["id"]==key+"a" and b["id"]==key+"b" and a["focus"]==b["focus"],"pair order changed")
        result=dict(id=key,focus=a["focus"],criterion=[a["criterion"],b["criterion"]],comment=note["comment"])
        for engine in ("mozilla","hy3"):
            pair=[r for r in rows if r["engine"]==engine and r["id"] in (a["id"],b["id"])]
            ensure(len(pair)==2 and [r["source"] for r in pair]==[a["source"],b["source"]],"input changed")
            for case,r in zip((a,b),pair):
                ensure(r["answer"] and r["model_outputs"] and case["criterion"] not in dump(r["prompts"]),"unexpected prompt")
            digest=hashlib.sha256(dump([r["answer"] for r in pair]).encode("utf8")).hexdigest()
            ensure(digest==note[engine+"_sha256"],"update review first "+key+" "+engine)
            ensure(note[engine] in ("保留","部分偏差","双句偏差","待核"),"unrecognized pair rating")
            result[engine]=note[engine]
        results.append(result)
    return results

def amount_results(archive,raw,preview):
    # Independent Python evaluator. The exact decimal totals and currency
    # labels are separate from the application and never enter a prompt.
    from decimal import Decimal
    cases=tab(src/"Amounts.tsv")
    keys=tab(src/"AmountReference.tsv")
    ensure([c["id"] for c in cases]==[k["id"] for k in keys] and len(cases)==32,"scaled quantity reference")
    ensure(hashlib.sha256(read(src/"Amounts.tsv").encode("utf8")).hexdigest()=="1398fd5ffb33e4eca7372c383c3af60843c9a6c68be3543052794fb1ce75f01b","changed quantity text")
    for name in ("Amounts","AmountReference"):archive.add("cases/"+name+".tsv",src/(name+".tsv"))
    scale={"thousand":3,"million":6,"billion":9,"trillion":12,"万亿":12,"亿":8,"万":4}
    currencies={"CNY":"元|yuan|CNY|RMB","USD":"美元|US dollars?|USD|\\$","GBP":"英镑|pounds?|GBP|£","EUR":"欧元|euros?|EUR|€","JPY":"日元|yen|JPY"}
    labels={v.lower():code for code,choices in currencies.items() for v in choices.replace("dollars?","dollars|US dollar").replace("euros?","euros|euro").replace("pounds?","pounds|pound").replace("\\$","$").split("|")}
    money="|".join(currencies.values())
    units="|".join(scale)
    amount=re.compile(rf"(?P<sign>-?)(?P<head>{money})?\s*(?P<number>\d+(?:\.\d+)?)\s*(?P<factor>{units})?\s*(?P<tail>{money})?",re.I)
    def values(text):
        t=re.sub(r"(?<=\d),(?=\d{3}(?!\d))","",unicodedata.normalize("NFKC",text).replace("−","-"))
        result=Counter()
        for m in amount.finditer(t):
            unit=labels.get((m["tail"] or m["head"] or "").lower(),"count")
            exponent=scale.get((m["factor"] or "").lower(),0)
            n=Decimal(m["sign"]+m["number"])*Decimal(10)**exponent
            result[unit,n]+=1
        return result
    def expected(row):
        return Counter((row["unit"],Decimal(x)) for x in row["amounts"].split())
    ensure(all(not (expected(k)-values(c["source"])) for k,c in zip(keys,cases)),"missing amount in original sample")
    summary=[]
    for name in ("amounts-before","amounts-first","amounts-protected","amounts"):
        data=records(cache/(name+".jsonl"))
        n=20 if name=="amounts-before" else 32
        ensure(len(data)==2*n,"incomplete currency/magnitude test")
        raw[name]=data
        archive.add("raw/"+name+".jsonl",cache/(name+".jsonl"))
        archive.add("raw/"+name+"-lookup.json",cache/(name+"-lookup.json"))
        for engine in ("mozilla","hy3"):
            rows=[r for r in data if r["engine"]==engine]
            ensure([(r["id"],r["source"]) for r in rows]==[(r["id"],r["source"]) for r in cases[:n]],"amount alignment")
            for r,k in zip(rows,keys):
                r["scaleReference"]=k
                r["amountMatch"]=not bool(expected(k)-values(r["answer"]))
            for split in ("scale","fresh"):
                batch=[r for r in rows if r["split"]==split]
                if not batch:continue
                summary.append(dict(name=name,engine=engine,split=split,n=len(batch),ok=sum(r["amountMatch"] for r in batch),
                    misses=[r["id"] for r in batch if not r["amountMatch"]]))
    return summary

def dense_results(archive,raw,preview):
    path=cache/"dense-check.jsonl"
    if preview and (not path.is_file() or len(records(path))!=64):return []
    items=src/"Dense.tsv"
    ensure(hashlib.sha256(read(items).encode("utf8")).hexdigest()=="a3de5995a0899115f26a67ffd38db1d0e2b59d9c8aa2315a7dcff9389d9622a5",
           "changed measurement sample")
    archive.add("cases/Dense.tsv",items)
    cohort=tab(items)
    result=[]
    def markers(s):
        text=unicodedata.normalize("NFKC",s)
        text=re.sub(r"(?<=\d),(?=\d{3}(?:\D|$))","",text)
        text=re.sub(r"(?<![\d%])[-−]\s*(?=\d)","−",text)
        return Counter(re.sub(r"\s+","",x) for x in re.findall(r"(?:[≤≥<>]=?|±|−)\s*\d+(?:\.\d+)?\s*%?|\d+(?:\.\d+)?\s*%",text))
    for name in ("dense-before","dense-holdout","dense-check"):
        file=cache/(name+".jsonl")
        rows=records(file)
        cases=cohort[:16] if name=="dense-before" else cohort
        ensure(len(rows)==len(cases)*2 and all(r["answer"].strip() and r["model_outputs"] for r in rows),"missing quantitative result")
        archive.add("raw/"+file.name,file)
        archive.add("raw/"+name+"-lookup.json",cache/(name+"-lookup.json"))
        for r in rows:
            r["marks"]=compare(r["source"],r["answer"])
        raw[name]=rows
        for engine in ("mozilla","hy3"):
            subset=[r for r in rows if r["engine"]==engine]
            ensure([(r["id"],r["source"],r["split"]) for r in subset]==[(c["id"],c["source"],c["split"]) for c in cases],"different quantitative inputs")
            for split in ("regression","holdout"):
                part=[r for r in subset if r["split"]==split]
                if not part:continue
                source=[markers(r["source"]) for r in part]
                outputs=[markers(r["answer"]) for r in part]
                result.append(dict(name=name,engine=engine,split=split,n=len(part),
                    marks=[sum(col) for col in zip(*(r["marks"] for r in part))],
                    retained=sum(sum((a&b).values()) for a,b in zip(source,outputs)),total=sum(sum(a.values()) for a in source),
                    extra=sum(sum((b-a).values()) for a,b in zip(source,outputs)),
                    warn=sum(bool(r["review"]) for r in part),median=midi([r["ms"] for r in part]),
                    check=[r["id"] for r,a,b in zip(part,source,outputs) if a!=b or r["marks"][0]!=r["marks"][1] or r["marks"][2]]))
    return result

def passage_review(archive,raw,preview):
    """Check the selected claims against the exact inputs, including two split paragraphs."""
    logs=(cache/"clinical-release74.jsonl",cache/"journals-release74.jsonl")
    file=src/"PassageReview.tsv"
    if preview and (not file.is_file() or not all(p.exists() for p in logs)):return None
    counts={"fixed":8,"mm7406a1":5,"mm7406a2":6,
            "40804514":1,"39558077":1,"39913578":1,"37995235":1,"37657418":1,"36516855":1}
    joined={"fixed":7,"mm7406a2":5}
    rows=tab(file)
    indexed={e["id"]:e for e in rows}
    expected={f"{key}.{n}"for key,total in counts.items()for n in range(1,total+1)}
    ensure(set(indexed)==expected and len(rows)==len(expected),"missing or repeated paragraph reference")
    pairs=set()
    def digest(s):return hashlib.sha256(s.encode("utf8")).hexdigest()
    def sections(t):return [s.strip() for s in t.splitlines() if s.strip()]
    for entry in [*raw,*records(logs[0]),*records(logs[1])]:
        key,engine=entry["id"],entry["engine"]
        if key not in counts:continue
        ensure(engine in ("mozilla","hy3") and (key,engine) not in pairs,"duplicate passage")
        pairs.add((key,engine))
        sources=sections(entry["source"])
        answers=sections(entry["answer"])
        if key in joined:
            pos=joined[key]-1
            answers[pos:pos+2]=["\n".join(answers[pos:pos+2])]
        ensure(len(sources)==len(answers)==counts[key],"paragraph count changed for "+key)
        for n,(original,answer) in enumerate(zip(sources,answers,strict=True),1):
            review=indexed[f"{key}.{n}"]
            ensure(review["source_sha256"]==digest(original) and review[engine+"_sha256"]==digest(answer)
                   and review["focus"] and review["comment"] and review[engine] in ("保留","措辞","偏差"),
                   "passage text or rating changed "+key+" "+engine+" "+str(n))
    ensure(len(pairs)==len(counts)*2,"missing passage")
    archive.add("cases/PassageReview.tsv",file)
    return dict(rows=rows,joined=joined,sha=sha(file))

def clinical_results(archive,preview):
    import Clinical as c
    path=cache/"clinical-release74.jsonl"
    before_notes=cache/"clinical-release58.jsonl"
    initial=cache/"clinical-initial.jsonl"
    dense=cache/"hy-dense.jsonl"
    if preview and (not path.exists() or len(records(path))!=6):return None
    runs={"first":records(initial),"previous":records(cache/"clinical.jsonl"),
          "unlinked":records(before_notes),"current":records(path)}
    for rows in runs.values():
        ensure([r["id"] for r in rows]==["warm","mm7406a1","mm7406a2"]*2,"incomplete clinical comparison")
    releases=[]
    def percent(s):
        text=unicodedata.normalize("NFKC",s)
        text=re.sub(r"(?<![\d%])[-−]\s*(?=\d)","−",text)
        return Counter(re.findall(r"−?\d+(?:\.\d+)?%",re.sub(r"\s+%","%",text)))
    def acronym(s):
        return Counter(re.findall(r"(?<![A-Za-z])[A-Z]{2,}(?![A-Za-z])",s))
    def preserved(key,x,y):
        a=key(x)
        b=key(y)
        return dict(retained=sum((a&b).values()),n=sum(a.values()),extra=sum((b-a).values()))
    for entry in c.publications:
        text=read(c.base/(entry["code"]+".txt"))
        c.validate(text,entry)
        output=[]
        for phase,rows in runs.items():
          for engine in ("mozilla","hy3"):
            r=next(row for row in rows if row["id"]==entry["code"] and row["engine"]==engine)
            ensure(r["source"]==text and r["answer"].strip() and not r["cold"] and r["model_outputs"] and
                   r["ms"]>=r["first_ms"]>=0 and r["worker_bytes"]>0,"clinical source or run missing")
            a=r["answer"]
            ensure(not re.search(r"\[QG\d+\]|ZXQ\d+XZ|\ufffd",a),"damaged clinical passage")
            output.append(dict(engine=engine,phase=phase,answer_sha=hashlib.sha256(a.encode("utf8")).hexdigest(),
                    first=r["first_ms"],ms=r["ms"],parts=r["parts"],invocations=len(r["model_outputs"]),review=bool(r["review"]),
                    marks=compare(text,a),percent=preserved(percent,text,a),codes=preserved(acronym,text,a)))
        releases.append(dict(**entry,words=len(text.split()),paragraphs=text.count("\n\n")+1,output=output))
    trials=[]
    records_dense=records(dense)
    ensure(len(records_dense)==108,"four dense strategies")
    base=[(r["id"],r["source"]) for r in records_dense if r["variant"]=="dense-base"]
    ensure(len(base)==27 and all(r["finish"]=="stop" and r["request"]["cache_prompt"]==False and r["ram_cache_mib"]==0 for r in records_dense),"dense trial input or cache")
    for v in ("dense-base","dense-pct","dense-term","dense-zero"):
        group=[r for r in records_dense if r["variant"]==v]
        ensure([(r["id"],r["source"]) for r in group]==base,"same dense sentences")
        def matched(fn):
            value=[preserved(fn,r["source"],r["raw"]) for r in group]
            return {k:sum(item[k] for item in value) for k in value[0]}
        def literal(s):
            return Counter(re.findall(r"(?<![A-Za-z0-9])[A-Z]{2,}(?:/[A-Z]{2,})*(?:-\d+)?(?![A-Za-z0-9])",s))
        trials.append(dict(id=v,n=len(group),temp=group[0]["request"]["temperature"],numbers=matched(number_tokens),
                           percent=matched(percent),symbols=matched(literal),median=midi([r["ms"] for r in group])))
    metrics=dict(passages=releases,first_sha=sha(initial),previous_sha=sha(cache/"clinical.jsonl"),pre_ref_sha=sha(before_notes),log_sha=sha(path),trials=trials,trial_sha=sha(dense))
    # Manual read-through observations apply only to this exact pair.
    seen=[r["answer_sha"] for r in releases[1]["output"] if r["phase"]=="unlinked"]
    if seen==["560d8aed928fa174ad2d477cf11c7d5244352352c3b91697656e960a5ec2c184",
              "b98f2aaa31134439d61bc517b3f465d7b3d1bc7d6dc868710b6b7177f00028a5"]:
        checks=[]
        for phase in ("unlinked","current"):
            for row in runs[phase]:
                if row["id"]!="mm7406a2":continue
                urls=re.findall(r"https://stacks\.cdc\.gov/[A-Za-z0-9/.:_-]+",row["source"])
                ensure(len(urls)==1,"CDC source link changed")
                marker=re.findall(r"(?:补充表|附表)\s*2[，, ]+\s*"+re.escape(urls[0]),row['answer'])
                checks.append(dict(engine=row["engine"],phase=phase,linked=len(marker)==1))
        metrics["linkedTable"]=checks
        metrics["note"]=("引文调整前，流感研究的两档译文都能按出现次数配齐原文的 122 个数字。"
                         "逐处复核发现，极速将月份和 2 个拼写数词改为数字，同时漏了补充表 2，净增 2 个数字。"
                         "均衡档多出的 4 个数字来自月份和 3 个拼写数词。")
        metrics["note"]+="本轮复查补充表编号与原链接，"+("两档都能匹配。" if all(x["linked"] for x in checks[-2:]) else "仍有差异，详见下方校验值。")
    archive.add("checks/mmwr-attribution.txt",c.base/"ATTRIBUTION.txt")
    archive.write("checks/mmwr.json",dump(metrics))
    return metrics

def retained_text(source,answer,direction):
    """A review aid for the paired corpora, independent of program warnings.

    Literal quotations, titles and names can be intentional. Require adjacent
    English words, so four isolated abbreviations do not trigger a match.
    """
    if direction==2:
        return bool(re.search(r"[\u3400-\u9fff]",answer))
    def spans(text):
        tokens=re.findall(r"[a-z]+(?:['’-][a-z]+)*|[^\s]",text.casefold())
        return {tuple(tokens[i:i+4]) for i in range(len(tokens)-3)
                if all("a"<=word[0]<="z" for word in tokens[i:i+4])}
    output=spans(answer)
    return bool(output and output.intersection(spans(source)))


def retained_probes(folder,replies,want_text=False):
    """Only aggregate data and the trial manifest go to the public archive."""
    plan=json.loads(read(src/"RetainedRuns.json"))
    focus=plan["samples"][folder]
    target=next(r for r in replies if r["direction"]==2 and r["id"]==focus["id"])
    tests=[]
    for step in plan["groups"]:
        batch=step["batch"]
        log=cache/batch/"trial.jsonl"
        ensure(Path(batch).name==batch and log.resolve(strict=True).is_relative_to(cache.resolve()) and
               sha(log)==step["sha256"],"changed local diagnostic replies")
        replies=[r for r in records(log)if r["id"]==focus["subset"]]
        ensure([r["variant"]for r in replies]==step["variants"] and all(
               r["source"]==target["source"] and r["request"]["cache_prompt"] is False and
               r["raw"] and r["device"]=="cpu" and r["threads"]==4 and r["context"]==8192 and
               r["finish"]in ("stop","length")for r in replies),"incomplete local diagnostic inputs")
        result=dict(name=step["title"],n=len(replies),han=sum(retained_text("",r["raw"],2)for r in replies),
                    truncated=sum(r["finish"]=="length"for r in replies),digest=step["sha256"])
        if want_text:
            result["requests"]=[{k:r[k] for k in ("variant","request","raw","finish","ms","first_ms")}for r in replies]
        tests.append(result)
    ensure(sum(g["n"]for g in tests)==16,"incorrect number of local prompt runs")
    return dict(id=focus["id"],groups=tests)


def confirmed_pairs(base,metrics,rows,clinical):
    """Check the final program against the preceding measurements, row for row."""
    last=base.with_name(base.name+"-latest")
    before=json.loads(read(last/"scores.json"))
    keys=["sha256","scorer","metric","signature","dataset"]+(["ids","id_sha256","seed","repeats"] if clinical else ["split"])
    ensure(all(before[k]==metrics[k]for k in keys),"inconsistent local repeat scoring")
    prefix="paired-"if clinical else "flores-"
    for k,h in before["hashes"].items():
        if k.endswith(".jsonl"):
            ensure(Path(k).name==k and sha(last/k)==h,"different interim results")
        else:ensure(metrics["hashes"][k]==h,"different interim inputs")
    status=[]
    for engine in ("mozilla","hy3"):
        name=prefix+engine+".jsonl"
        first=records(last/name)
        second=rows[engine]
        ensure(before["hashes"][name] and len(first)==len(second) and all(
            (a["source"],a["direction"],a["id"],a["engine"])==(b["source"],b["direction"],b["id"],b["engine"])
            and not a["error"] and not b["error"] and "passageReview" in b and type(b["fused"]) is bool and type(b["statement"]) is bool
            for a,b in zip(first,second,strict=True)),"changed release replay order, missing review or failure")
        for d in (1,2):
            pairs=[(a,b)for a,b in zip(first,second,strict=True)if a["direction"]==d]
            def changes(field):
                return [a["id"]for a,b in pairs if a[field]!=b[field]]
            status.append(dict(engine=engine,direction=d,n=len(pairs),changed=changes("answer"),
                               requests=changes("prompts"),raw=changes("model_outputs"),
                               passage=sum(bool(b["passageReview"])for a,b in pairs),
                               fused=[b["id"]for a,b in pairs if b["fused"]],
                               statement=[b["id"]for a,b in pairs if b["statement"]],
                               warned=[b["id"]for a,b in pairs if b["fused"] and b["passageReview"]],
                               before=sum(a["ms"] for a,b in pairs),after=sum(b["ms"]for a,b in pairs)))
    return dict(rows=status,original=before["hashes"])


def release_comparison(archive,base,reference,clinical,preview,phase="latest"):
    """Check input order and aligned results without publishing external text."""
    group=phase
    if phase=="latest" and (base.with_name(base.name+"-confirmed")/"scores.json").is_file():
        group="confirmed"
    folder=base.with_name(base.name+"-"+group)
    path=folder/"scores.json"
    if preview and phase=="latest" and not path.is_file():
        return release_comparison(archive,base,reference,clinical,preview,"final")
    if preview and not path.is_file():return None
    checked=json.loads(read(path))
    keys=["sha256","scorer","metric","signature","dataset"]
    keys+=["ids","id_sha256","seed","repeats"] if clinical else ["split"]
    ensure(all(checked[k]==reference[k]for k in keys),"corpus or evaluation changed")
    previous={k:v for k,v in reference["hashes"].items() if not k.endswith(".jsonl")}
    for k,h in checked["hashes"].items():
        ensure(Path(k).name==k and sha(folder/(k+".txt" if clinical and k in ("en","zh") else k))==h,"invalid replay file")
    ensure(all(checked["hashes"][k]==v for k,v in previous.items()),"changed replay inputs")
    if clinical:
        ensure(checked["id_sha256"]==sha(folder/"row_ids.txt"),"new clinical set order")
    count=127 if clinical else 1012
    file_prefix="paired" if clinical else "flores"
    measured={}
    summary=[]
    for engine in ("mozilla","hy3"):
        name=f"{file_prefix}-{engine}.jsonl"
        before,after=records(base/name),records(folder/name)
        measured[engine]=after
        ensure(len(before)==len(after)==2*count,"incomplete corpus replay")
        ensure(all(a["engine"]==b["engine"]==engine and a["source"]==b["source"] and
                   a["direction"]==b["direction"] and a["id"]==b["id"] for a,b in zip(before,after,strict=True)),
               "translation ordering differs")
        for direction in (1,2):
            def one(result):
                matches=[r for r in result["results"] if r["engine"]==engine and r["direction"]==direction
                         and r.get("domain","all")=="all"]
                ensure(len(matches)==1 and matches[0]["n"]==count,"invalid replay summary")
                return matches[0]
            old,new=one(reference),one(checked)
            pair=[(a,b)for a,b in zip(before,after,strict=True) if a["direction"]==direction]
            ensure(len(pair)==count and sum(bool(b["error"])for a,b in pair)==new["failed"] and
                   0<=new["score"]<=100 and sum(bool(b["review"])for a,b in pair)==new["flagged"],"corpus completeness")
            summary.append(dict(engine=engine,direction=direction,n=count,previous=old["score"],score=new["score"],
                                changed=[a["id"] for a,b in pair if a["answer"]!=b["answer"]],
                                review=new["flagged"],failed=new["failed"],median=new["median_ms"],p95=new["p95_ms"],
                                seconds=new["seconds"]))
    output=dict(results=summary,metrics=checked)
    output["phase"]=phase
    output["group"]=group
    if group=="confirmed":
        output["confirmation"]=confirmed_pairs(base,checked,measured,clinical)
    if phase=="latest":
        output["diagnostic"]=retained_probes(base.name,measured["hy3"])
        if clinical:archive.add("cases/RetainedRuns.json",src/"RetainedRuns.json")
    if phase in ("final","latest"):
        previous_phase="final" if phase=="latest" else "release"
        prior=release_comparison(archive,base,reference,clinical,preview,previous_phase)
        if prior:
            output["prior"]=prior
            for r in summary:
                name=file_prefix+"-"+r["engine"]+".jsonl"
                p=base.with_name(base.name+"-"+previous_phase)
                first,second=records(p/name),records(folder/name)
                r["sincePrior"]=[a["id"] for a,b in zip(first,second,strict=True) if a["direction"]==r["direction"]
                                 and a["answer"]!=b["answer"]]
                if phase=="latest":
                    def carry(rows):
                        return [s["id"]for s in rows if s["direction"]==r["direction"] and
                                retained_text(s["source"],s["answer"],s["direction"])]
                    r["carry"]={"prior":carry(first),"current":carry(second)}
                if phase=="latest" and r["engine"]=="hy3" and r["direction"]==2:
                    from SpecialtyAudit import echo
                    def instruction_check(rows):
                        subset=[s for s in rows if s["direction"]==2]
                        return dict(raw=[s["id"]for s in subset if any(echo(msg)for msg in s["model_outputs"])],
                                    shown=[s["id"]for s in subset if echo(s["answer"])],
                                    retries=[s["id"]for s in subset if len(s["model_outputs"])>1])
                    output["echo"]={"prior":instruction_check(first),"current":instruction_check(second)}
                    ensure(not output["echo"]["current"]["shown"],"inspect translated instructions in "+file_prefix)
        suffix="-earlier" if phase=="final" and not preview else "-"+phase
        archive.write("checks/"+file_prefix+suffix+".json",dump(output))
        if phase=="latest":archive.write("checks/"+file_prefix+"-release.json",dump(output))
    else:
        archive.write("checks/"+file_prefix+"-prior.json",dump(output))
    return output


def external_scores(archive,preview):
    base=cache/"flores"
    file=base/"scores.json"
    if preview and not file.exists():return None
    metrics=json.loads(read(file))
    from Flores import sha as digest
    ensure(metrics["sha256"]==digest and metrics["metric"]=="chrF2++","incorrect external source")
    for k,v in metrics["hashes"].items():
        ensure(Path(k).name==k and v==sha(base/k),"FLORES data changed")
    for engine in ("mozilla","hy3"):
        for direction in (1,2):
            rows=[r for r in metrics["results"] if r["engine"]==engine and r["direction"]==direction]
            complete=[r for r in rows if r["domain"]=="all"]
            ensure(len(rows)==4 and len(complete)==1 and complete[0]["n"]==1012 and
                sum(r["n"] for r in rows)==2024 and all(0<=r["score"]<=100 for r in rows),"invalid FLORES metrics")
    archive.add("checks/flores.json",file)
    archive.add("checks/flores-attribution.txt",base/"ATTRIBUTION.txt")
    metrics["release"]=release_comparison(archive,base,metrics,False,preview)
    return metrics

def paired_reading(c,preview,archive):
    import BlindClinical as blind
    path=blind.folder/"ratings.json"
    if preview and not path.is_file():return None
    d=json.loads(read(path))
    ensure(d["seed"]==blind.seed and d["sample"]==blind.count and d["rubric"]==blind.rubric and
           d["trial_sha"]==sha(c.base/"scores.json"),"mismatched clinical review")
    sides=json.loads(blind.readfile("order.json"))
    ensure(d["review_sha"]==blind.digest(blind.readfile("review.jsonl"))==blind.digest(blind.blinded(sides)) and
           d["notes_sha"]==blind.digest(blind.readfile("notes.tsv")),"clinical rating inputs changed")
    trials={}
    for engine in blind.engines:
        rows=[json.loads(s) for s in c.lines("paired-"+engine+".jsonl")]
        trials[engine]={(r["direction"],r["id"]):bool(r["review"]) for r in rows}
    ids=list(map(int,c.read("row_ids.txt").split(",")))
    ensure(len(d["items"])==2*blind.count==len(set(x["row"] for x in d["items"])),"clinical rating sample")
    notes=blind.readfile("notes.tsv").splitlines()
    for i,(item,key) in enumerate(zip(d["items"],blind.item_ids())):
        num,g,h,note=notes[i].split("\t")
        a,b=blind.engines[sides[i]],blind.engines[1-sides[i]]
        ensure(int(num)==item["id"]==i+1 and item["row"]==ids[key[1]-1] and item["direction"]==key[0]
               and item["first"]==a and item[a]==blind.grade(g) and item[b]==blind.grade(h) and item["note"]==note,
               "clinical reading alignment")
        for engine in blind.engines:
            item[engine]["flagged"]=trials[engine][key]
    for row in d["counts"]:
        group=[r[row["engine"]] for r in d["items"] if r["direction"]==row["direction"]]
        ensure(len(group)==blind.count,"clinical review count")
        for k in ("meaning","fluency"):
            ensure(row[k]==[sum(t[k]==j for t in group) for j in range(3)],"clinical review totals")
        row["alerts"]=sum(t["flagged"] for t in group)
        row["major_alerts"]=sum(t["flagged"] and t["meaning"]==0 for t in group)
    archive.write("checks/clinical-reading.json",dump(d))
    return d

def medical_data(archive,preview):
    import ClinicalPairs as c
    file=c.base/"scores.json"
    if preview and not file.exists():return None
    d=json.loads(read(file))
    ensure(d["sha256"]==sha(c.base/"test.parquet")==c.sha and d["id_sha256"]==sha(c.base/"row_ids.txt")==c.id_hash,"clinical sample changed")
    ensure(sorted(d["ids"])==d["ids"] and len(set(d["ids"]))==len(d["ids"])==127 and
           ",".join(map(str,d["ids"]))==c.read("row_ids.txt"),"clinical row IDs")
    for k,v in d["hashes"].items():
        ensure(Path(k).name==k and sha(c.base/(k+".txt" if k in c.hashes else k))==v,"changed paired data")
    ensure(len(d["results"])==4 and {(r["engine"],r["direction"]) for r in d["results"]}==
           {(e,n) for e in ("mozilla","hy3") for n in (1,2)} and all(r["n"]==127 and 0<=r["score"]<=100 and
            r["failed"]==0 and 0<=r["found"]<=r["total"] for r in d["results"]),"paired clinical scores")
    ensure(len(d["differences"])==2 and d["repeats"]==2000 and all(a["low"]<=a["high"] for a in d["differences"]),"paired resampling")
    archive.add("checks/clinical-pairs.json",file)
    archive.add("checks/clinical-pairs-attribution.txt",c.base/"ATTRIBUTION.txt")
    d["release"]=release_comparison(archive,c.base,d,True,preview)
    d["reading"]=paired_reading(c,preview,archive)
    replay=c.base.with_name("biowmt-repeat")
    results=replay/"scores.json"
    if not preview or results.exists():
        new=json.loads(read(results))
        for key in ("ids","id_sha256","sha256","metric","signature","seed","repeats"):
            ensure(d[key]==new[key],"changed medical scoring parameters")
        ensure(sha(replay/"row_ids.txt")==c.id_hash,"clinical replay IDs")
        for k,v in new["hashes"].items():
            ensure(Path(k).name==k and sha(replay/(k+".txt" if k in c.hashes else k))==v,"changed replay data")
        for k,v in c.hashes.items():ensure(new["hashes"][k]==v,"clinical replay source mismatch")
        changed=[]
        ensure(len(new["results"])==4,"replay row count")
        for a,b in zip(d["results"],new["results"]):
            engine,direction=b["engine"],b["direction"]
            ensure(b["failed"]==0 and b["n"]==127 and a["engine"]==engine and a["direction"]==direction,"incomplete clinical replay")
            filename="paired-"+engine+".jsonl"
            def rows(folder):
                return [x for line in read(folder/filename).split("\n") if line and (x:=json.loads(line))["direction"]==direction]
            old,latest=rows(c.base),rows(replay)
            ensure(len(old)==len(latest)==127 and all(before["id"]==after["id"]==i+1 and
                before["source"]==after["source"] and before["engine"]==after["engine"]==engine and not after["error"]
                for i,(before,after) in enumerate(zip(old,latest))),"changed clinical replay inputs")
            different=[before["id"] for before,after in zip(old,latest) if before["answer"]!=after["answer"]]
            changed.append(dict(engine=engine,direction=direction,answers=different))
        d["repeat"]=dict(scores=new,changed=changed)
        archive.write("checks/clinical-repeat.json",dump(d["repeat"]))
    return d

web_scales=[100,110,125,135,145,150,160,175]

def wrap_trials(archive):
    result=dict(samples=[],zoom=[])
    for name in ("web-plain","web-back","web-zoom"):
        def example(batch):
            log=read(cache/batch/(name+".log"))
            source=re.search(r"^Original +\[(.*)\]$",log,re.M)[1]
            current=re.search(r"^Current +\[(.*)\]$",log,re.M)[1]
            return source,current
        old=example("reverse-format")
        new=example("reverse-2")
        ensure(old[0]==new[0] and len(new[1])==74,"unexpected selection")
        result["samples"].append(dict(name=name,uia=new[0],before=old[1],after=new[1]))
    ensure(len({r["after"] for r in result["samples"]})==1 and result["samples"][-1]["before"]!=result["samples"][-1]["after"],"browser regression output")
    for scale in web_scales:
        folder=cache/("scales-a-"+str(scale))
        log=read(folder/"web-zoom.log")
        ensure(field(r"Browser zoom parameter (\d+)",log)==scale and "PASS isolated CPU translation of exact fixture" in log,"zoom test mismatch")
        uia,after,target=map(int,re.search(r"Fixture characters UIA=(\d+) after=(\d+) expected=(\d+)",log).groups())
        ensure(after==target,"changed selection")
        result["zoom"].append(dict(scale=scale,uia=uia,after=after,target=target))
    archive.write("checks/selection.json",dump(result))
    return result

def evidence_images(archive):
    # Only synthetic sample PDFs already in the archive and committed WPF
    # fixtures are eligible. Neither desktop screenshots nor user files.
    import pymupdf as fitz
    images={"windows":{},"pages":[]}
    def image(png,name,origin):
        ensure(png.startswith(b"\x89PNG\r\n\x1a\n") and len(png)<1100000,"invalid test image")
        w,h=[int.from_bytes(png[k:k+4],"big") for k in (16,20)]
        ensure(200<=w<=1900 and 180<=h<=2000,"unexpected sample dimensions")
        return dict(source=name,source_sha=origin,w=w,h=h,sha=hashlib.sha256(png).hexdigest(),
                    png=base64.b64encode(png).decode("ascii"))
    for key in ("word","expanded","local","dictionaries","models","local-install",
                "document-queue","document-confirm","document-review-many"):
        path=repo/"docs"/"images"/("140-"+key+".png")
        live=legacy/"renders"/(("download-local" if key=="local-install" else key)+".png")
        ensure(sha(path)==sha(live),"refresh application fixture "+key)
        images["windows"][key]=image(path.read_bytes(),path.relative_to(repo).as_posix(),sha(path))
    for doc,number,sides in (("Layout study",1,{"docs":1,"docshy":1,"docslive":1}),
                             ("Layout study",2,{"docs":2}),("Layout study",3,{"docs":3,"docshy":2}),
                             ("Scanned",1,{"docs":1}),("中文阅读",1,{"docs":1})):
        sample=dict(name=doc,page=number,views={})
        for column,page in {"input":number,**sides}.items():
            path="pdf/"+column+"/"+doc+(".pdf" if column=="input" else " · 译文.pdf")
            blob=archive.z.read(path)
            with fitz.open(stream=blob,filetype="pdf") as pdf:
                pix=pdf[page-1].get_pixmap(matrix=fitz.Matrix(1.75,1.75),alpha=False,annots=False)
            sample["views"][column]=dict(image(pix.tobytes("png"),path,archive.hashes[path]),page=page)
        ensure(len({(v["w"],v["h"]) for v in sample["views"].values()})==1,"unpaired page previews")
        images["pages"].append(sample)
    return images

def validate_images(data,checksums):
    images=data.get("visuals")
    if images is None:return
    pages=images["pages"]
    ensure(len(images["windows"])==9 and len(pages)==5,"incomplete evidence images")
    for sample in list(images["windows"].values())+[v for p in pages for v in p["views"].values()]:
        png=base64.b64decode(sample["png"],validate=True)
        ensure(png.startswith(b"\x89PNG\r\n\x1a\n") and hashlib.sha256(png).hexdigest()==sample["sha"],"altered preview")
        expected=sample["sha"] if sample["source"].startswith("docs/images/") else checksums.get(sample["source"])
        ensure(expected==sample["source_sha"],"changed original for preview")

def document_timing(archive,preview):
    from LayoutPerf import summarize
    expected=next(rec["ScriptHash"] for rec in json.loads(read(src/"Catalog.json")) if rec["Id"]=="bridge")
    evidence=json.loads(read(src/"PaperFixtures.json"))
    result={}
    for key,folder,order,count in (
            ("panel","layout-panel-52","stock q4 q6 q8 s6 s8 q0 s0 stock",12),
            ("background","layout-lower-52","stock q4 q6 s6 q8 s8 q0 s0 stock",2),
            ("full","layout-full-101","stock release release stock",44)):
        base=None
        series=[]
        for j,scenario in enumerate(order.split()):
            path=cache/folder/f"{j:02d}-{scenario}.json"
            if preview and not path.is_file():return None
            data=json.loads(read(path))
            if base is None:base=data
            tests=data["tests"]
            ensure(data["order"]==j and data["scenario"]==scenario and data["background"]==(key=="background")
                   and len(tests)==count and len(set((t["name"],t["page"]) for t in tests))==count and
                   all(t["sha"]==evidence[t["name"]]["sha256"] and t["ms"]>0 and t["cpu_ms"]>0 for t in tests)
                   and data["peak"]>=data["live"]>0,"invalid layout test "+folder)
            if key=="full":
                ensure(data["script"]==expected and data["mode"]=="full" and
                       (scenario!="release" or data["threads"]==min(6,(data["logical"]+1)//2)),
                       "wrong production layout adapter")
            row=summarize(base,data)
            ensure(row["identical"]==count and row["max_offset"]==row["max_conf"]==0 and row["boxes"]>0,
                   "changed layout output")
            series.append(row)
            archive.add("raw/layout/"+folder+"/"+path.name,path)
        result[key]=series
        if key=="full":
            # The smaller thread sweeps are historical; the production
            # comparison must use this release's exact adapter. Test all 44
            # pages against the earlier version too, separately from timing.
            old=cache/"layout-full-52/01-release.json"
            ref=json.loads(read(old))
            ensure(ref["script"]=="8ed400017dd3363686cf528aad6b4bba57dae13fe847ab37e050e5590c17fa64" and
                   ref["mode"]=="full" and ref["scenario"]=="release","wrong earlier adapter or mode")
            from LayoutPerf import compare
            prior=compare(ref,base)
            ensure(prior["identical"]==count and prior["boxes"]==series[0]["boxes"] and
                   prior["max_offset"]==prior["max_conf"]==0,"layout boxes changed since previous adapter")
            archive.add("raw/layout/layout-full-52/"+old.name,old)
            result.update(ort=base["ort"],model=base["model"],script=expected,logical=base["logical"],
                          prior=dict(script=ref["script"],**prior))
    archive.write("checks/layout-timing.json",dump(result))
    return result


def column_results(archive,folder,fast,balanced,preview):
    from ColumnChecks import inputs,model,stats,main
    import pymupdf as fitz
    proof=cache/folder/"columns.json"
    if preview and not proof.exists():return
    data=json.loads(read(proof))
    ensure(sha(src/"bridge"/"pdf_stdio.py")==data["bridge"] and data["model"]==model and
           len(set(data["controls"]))>=72,"column processing changed")
    docs=list(inputs())
    ensure([x["name"] for x in data["files"]]==[r[0] for r in docs],"missing scan geometry checks")
    for item,(name,path,spec) in zip(data["files"],docs):
        ensure(item["sha256"]==spec["sha256"] and
               set(item["used"])<=set(item["candidates"]),"unexpected input or route "+name)
        if name==main:ensure(item["used"]==[6,7,8],"missing main text")
        if not item["candidates"]:continue
        ensure([r["ratio"] for r in item["tests"]]==[.44,.58],"missing density trial")
        for example in item["tests"]:
            marks=example["glyphs"]
            ensure(example["outer_changes"]==0 and example["calls"]<=example["segments"] and
                   (not item["used"] and not example["chars"] or item["used"] and
                    marks["han"]>0 and not any(marks[k] for k in ("off","absent","tiny","repeat","collision"))),
                   "check rejected, lost or overlapping text "+name)
    ensure(sum(len(x["used"]) for x in data["files"])>=14 and
           any(set(x["candidates"])-set(x["used"]) for x in data["files"]),"unverified layout checks")
    titles=[entry for f in data["files"] for entry in f["titles"]]
    fixed=[r for r in titles if r["changed"]]
    ensure(len(titles)>=17 and len(fixed)>=4 and all(
        (r["before"]!=r["after"])==r["changed"]==(r["letters"]+r["spaces"]>0) and
        0<=r["letters"]<=1 and 0<=r["spaces"]<=2 for r in titles),"unchecked title repair")
    expected=next(f["titles"] for f in data["files"] if f["name"]==main)
    ensure([r["role"] for r in expected]==["cover","grant"] and len({r["after"] for r in expected})==1,
           "cover/body title mismatch")
    archive.add("checks/columns.json",proof)
    real=[]
    for label,baseline,current in (("patentpdf","patent-49",fast),("patenthy","balanced-patents-49",balanced)):
        if preview and (current==baseline or not (cache/current/(label+".log")).exists()):continue
        def locate(round_id,name):
            logs=read(cache/round_id/(label+".log"))
            paths=re.findall(r"results[\\/]("+label+r"-\d{8}-\d{6})[\\/]",logs)
            ensure(len(paths)==1,"scan layout output mismatch")
            return cache/"results"/paths[0]/(name+" · 译文.pdf")
        for name,numbers in [(main,[6,7,8]),("US20190162215A1",[7,8,9])]:
            first=locate(baseline,name)
            final=locate(current,name)
            with fitz.open(first) as a,fitz.open(final) as b:
                before,after=stats(a,numbers),stats(b,numbers)
            row=dict(name=name,label=label,pages=numbers,before=before,after=after,
                     baseline_sha=sha(first),sha=sha(final))
            if name==main:
                def check_trace(log):
                    return [json.loads(line) for line in read(final.parent/log).splitlines() if line.strip()]
                reviewed=[r for r in check_trace("review.jsonl") if r["name"]==main and
                          (r.get("reason") or "").startswith("扫描题名已用本地 OCR")]
                ensure(len(reviewed)==2 and all(
                    hashlib.sha256(r["source"].encode()).hexdigest()==expected[0]["after"] for r in reviewed) and
                    len({r["answer"] for r in reviewed})==1,"missing title flags or inconsistent title translation")
                row["rechecked"]=len(reviewed)
            if not preview:
                if name==main:ensure(before["collision"]>0 and before["tiny"]>0,"missing older column case")
                ensure(all(after[k]==0 for k in ("off","absent","tiny","collision","repeat")),
                       "inspect printed Han on "+name+" "+label)
            real.append(row)
    if real:archive.write("checks/column-output.json",dump(real))
    data["real"]=real
    return data

def form_results(archive,round_name):
    data=json.loads(read(cache/round_name/"forms.json"))
    inputs=json.loads(read(src/"FormFixtures.json"))
    ensure(sha(src/"bridge"/"pdf_stdio.py")==data["bridge"] and data["controls"]>=3,"scan routing changed")
    ensure([r["name"] for r in data["files"]]==list(inputs["items"]) and len(data["files"])==16,"missing patent scan")
    for r in data["files"]:
        f=inputs["items"][r["name"]]
        ensure(f["sha256"]==sha(cache/"patent-review"/(r["name"]+".pdf")) and r["pages"]==f["pages"] and
               f["split"]==r["split"] and f["cover"]==r["cover"] and f.get("initial_cover")==r["initial_cover"] and
               f.get("initial_plates")==r["initial_plates"],"patent sample changed")
        ensure(r["expected"]==list(range(f["start"],f["end"]+1)) and set(r["plates"])<=set(r["expected"]) and
               len(r["plates"])==r.get("original_match",0) and (not r["form"] or r["cover"] and r["top_identical"]),
               "incorrect page type or changed original drawing pixels")
    archive.add("checks/forms.json",cache/round_name/"forms.json")
    archive.add("checks/form-sources.json",src/"FormFixtures.json")
    return data

def statistical_results(archive,all_runs,preview):
    from RelationChecks import assess,inputs,run
    manifest=src/"StatRuns.tsv"
    label=src/"StatReview.tsv"
    if preview and not manifest.exists():return None,[]
    rows=tab(manifest)
    ensure(len(rows)>=2 and rows[0]["stage"]=="base" and rows[-1]["stage"]=="final" and
           all(x["stage"]=="dev" for x in rows[1:-1]),"statistical run order")
    prefix="relations-"
    tests=inputs()
    files=[]
    names=[]
    for i,row in enumerate(rows):
        stage=row["stage"]
        name=prefix+(stage+str(i) if stage=="dev" else stage)
        ensure(re.fullmatch(prefix+stage+r"-\d{8}-\d{6}\.jsonl",row["file"]),"invalid statistical file")
        path=cache/row["file"]
        ensure(sha(path)==row["sha256"] and path not in files,"changed statistical trial")
        ensure(re.fullmatch(r"[a-z0-9-]+",row["batch"]),"invalid batch name")
        log=cache/row["batch"]/(prefix+stage+".log")
        ensure("Record "+path.name in read(log) and "PASS both local modes isolated from API transport" in read(log)
               and "PASS two outputs per statistical case" in read(log),"incomplete statistical trial")
        archive.add("raw/"+path.name,path)
        if stage=="dev":
            all_runs[name]=list(run(path,tests,True).values())
        names.append(name)
        files.append(path)
    metrics,pair=assess(files[0],files[-1])
    for name,data in zip((names[0],names[-1]),pair):
        all_runs[name]=list(data.values())
    for p in (manifest,label,src/"StatRelations.tsv"):
        archive.add("cases/"+p.name,p)
    metrics["cases"]=list(tests.values())
    metrics["trials"]=names
    archive.write("checks/statistical-relations.json",dump(metrics))
    return metrics,names


def format_results(archive,all_runs,preview):
    from FormatChecks import evaluate,studies
    if preview and any(not (cache/k/"punctuation.log").exists() for k in studies.values()):
        return None,[]
    scores,raw=evaluate(None,archive)
    all_runs.update(raw)
    archive.write("checks/format/summary.json",dump(scores))
    return scores,list(raw)


def subject_results(archive,all_runs,preview):
    import SubjectChecks as sc
    names=("SubjectPlan.json","SubjectCases.tsv","SubjectRuns.tsv","SubjectReview.tsv",
           "SubjectFinalRuns.tsv","SubjectFinalReview.tsv","SubjectFinalPlan.json")
    if preview and not all((src/p).is_file() for p in names):return None,[]
    metrics,manifest,groups=sc.collect()
    revised,final_logs,latest=sc.replay()
    for i,(rec,role) in enumerate(zip(manifest+final_logs,sc.roles+sc.post_roles,strict=True)):
        log=read(cache/rec["batch"]/("relations-"+role+".log"))
        ensure("Record "+rec["file"] in log and "PASS both local modes isolated from API transport" in log and
               "PASS two outputs per statistical case" in log,"incomplete retest")
        archive.add("raw/"+rec["file"],cache/rec["file"])
        dataset=latest if i>=len(manifest) else groups[0 if i==0 else 1]
        j=i if i<len(manifest) else i-len(manifest)+1
        split=sc.splits[j]
        subset=[r for r in dataset.values() if r["split"]==split or split=="development" and r["split"]=="validation"]
        ensure(len(subset)==(64,64,128,160,192)[j],"incomplete subject cases")
        all_runs[rec["name"]]=subset
    for name in names:archive.add("cases/"+name,src/name)
    archive.write("checks/subjects.json",dump(metrics))
    archive.write("checks/subjects-final.json",dump(revised))
    metrics["release"]=revised
    return metrics,metrics["trials"]+revised["trials"]


def contextual_results(archive,all_runs,preview):
    from FieldChecks import collect,roles
    names=("FieldSenses.tsv","FieldRuns.tsv","FieldPlan.json","FieldReview.tsv")
    if preview and not all((src/p).is_file() for p in names):return None,[]
    metrics,manifest,trials=collect()
    for i,row in enumerate(manifest):
        log=read(cache/row["batch"]/("relations-"+roles[i]+".log"))
        ensure("Record "+row["file"] in log and "PASS both local modes isolated from API transport" in log and
               "PASS two outputs per statistical case" in log,"partial field-sense run")
        archive.add("raw/"+row["file"],cache/row["file"])
        split=("transfer","fields",None)[i%3]
        runs=[r for r in trials[i//3].values()
              if (r["split"]==split if split else r["split"] in ("development","validation"))]
        ensure(len(runs)==(160,128,192)[i%3],"unexpected field-sense sample count")
        all_runs[row["name"]]=runs
    for name in names:archive.add("cases/"+name,src/name)
    archive.write("checks/field-senses.json",dump(metrics))
    return metrics,metrics["trials"]


def statistical_followup(archive,all_runs,preview):
    from TransferChecks import candidates,collect
    records=("StatTransferPlan.json","StatTransfer.tsv","StatTransferRuns.tsv","StatTransferReview.tsv")
    if preview and not all((src/p).is_file() for p in records):return None,[]
    metrics,manifest,pair=collect()
    names=metrics["trials"][1:]
    ensure(len(names)==3 and "relations-final" in all_runs,"missing initial statistical assessment")
    metrics["sourceChanges"]=candidates()
    for i,row in enumerate(manifest[1:]):
        name=names[i]
        log=read(cache/row["batch"]/(name+".log"))
        ensure("Record "+row["file"] in log and "PASS both local modes isolated from API transport" in log and
               "PASS two outputs per statistical case" in log,"incomplete follow-up trial")
        archive.add("raw/"+row["file"],cache/row["file"])
        all_runs[name]=[r for r in pair[0 if i==0 else 1].values() if (r["split"]=="transfer")==bool(i<2)]
        ensure(len(all_runs[name])==(192 if i==2 else 160),"incorrect split in transfer")
    for name in records:
        archive.add("cases/"+name,src/name)
    archive.write("checks/statistics-followup.json",dump(metrics))
    return metrics,names


def scan_repeats(archive,preview):
    # Keep only the exception type and returned public event. Tracebacks
    # include the local source path and are intentionally excluded.
    failed=cache/"scan-52.log"
    batch=cache/"scan-loop-52"
    if preview and not (batch/"scans.json").is_file():return None
    lines=read(failed).strip().splitlines()
    ensure(lines[-1]=="RuntimeError: {'event': 'error', 'reason': 'failed'}" and
           any("render_mixed" in line for line in lines),"unknown OCR failure")
    report=dict(initial=dict(stage="render_mixed",error=lines[-1],logSha256=sha(failed)),batches=[])
    history=[cache/("scan-52"+r) for r in "bcde"]+[batch]
    previous="8ed400017dd3363686cf528aad6b4bba57dae13fe847ab37e050e5590c17fa64"
    current=sha(src/"bridge"/"pdf_stdio.py")
    recent=[cache/"scan-101",cache/"scan-loop-101"]
    for folder in history+recent:
        if preview and not (folder/"scans.json").is_file():continue
        path=folder/"scans.json"
        data=json.loads(read(path))
        ensure(data["filter"]==(previous if folder in history else current) and len(data["pages"])==9,"OCR sanity checks")
        passes=[data["render"]]
        if folder in (batch,recent[-1]):
            proof=folder/"repeats.jsonl"
            passes=[json.loads(r) for r in read(proof).splitlines()]
            ensure(len(passes)==data["repeats"]==12 and passes[0]==data["render"],"OCR loop incomplete")
            archive.add("checks/scan-loop/"+("repeats.jsonl" if folder==batch else "current.jsonl"),proof)
        for entry in passes:
            ensure(entry["requests"]>0 and [p["page"] for p in entry["pages"]]==[1,2,3] and
                   all(p["detected"] and p["cleared"]>0.15 for p in entry["pages"]),"scanned page regression")
        archive.add("checks/scan-loop/"+folder.name+".json",path)
        report["batches"].append(dict(name=folder.name,passes=len(passes),ms=data["ms"],current=folder in recent,
                                      requests=sum(entry["requests"] for entry in passes)))
    report["passed"]=sum(b["passes"] for b in report["batches"])
    report["current"]=sum(b["passes"] for b in report["batches"]if b["current"])
    ensure(preview or (report["current"]==13 and report["passed"]==29),"incomplete OCR rechecks")
    archive.write("checks/scan-loop/index.json",dump(report))
    return report


def procedure_tests(archive,all_runs,preview):
    from DictionaryAudit import base_amendments
    names=("procedures-before","procedures")
    if preview and not (cache/"procedures.jsonl").is_file():return None
    source=src/"Procedures.tsv"
    ensure(hashlib.sha256(read(source).encode()).hexdigest()=="f7e836d9128e216cd4870438a9050ade8ca6b918a922b6eb402dcda06799339e","changed terminology probe")
    cases=tab(source)
    ensure(Counter(r["split"] for r in cases)=={"development":16,"validation":20,"control":12},"surgical samples")
    archive.add("cases/Procedures.tsv",source)
    for name in names:
        trial=cache/(name+".jsonl")
        archive.add("raw/"+trial.name,trial)
        data=all_runs[name]=records(trial)
        ensure(len(data)==96 and all(r["answer"] and r["required"]=="" and
               len(r["prompts"])==len(r["model_outputs"])>0 for r in data),"missing procedure outputs")
        ensure(len({(r["id"],r["engine"]) for r in data})==96,"duplicate procedure measurements")
    indexed=[{(r["id"],r["engine"]):r for r in all_runs[name]} for name in names]
    def matches(answer,rules):
        return all((re.search(rule.lstrip("!"),answer) is not None)!=rule.startswith("!") for rule in rules.split(";"))
    result=[]
    for example in cases:
        test=example["checks"]
        for engine in ("mozilla","hy3"):
            key=example["id"],engine
            a,b=[r[key] for r in indexed]
            ensure(a["source"]==b["source"]==example["text"] and a["split"]==b["split"]==example["split"],"changed test input")
            identical=a["answer"]==b["answer"]
            result.append(dict(id=key[0],engine=engine,split=example["split"],check=test,identical=identical,
                before=matches(a["answer"],test) if test!="=" else None,
                after=matches(b["answer"],test) if test!="=" else identical))
    stats=dict(cases=result,rows=base_amendments(legacy/"test"/"Models"/"extended.db"),
               samples=sha(source),labels=120)
    ensure(all(r["after"] for r in result if r["split"]=="control"),"unexpected change to non-medical terminology controls")
    archive.write("checks/procedure-terms.json",dump(stats))
    return stats

def journal_data(archive,preview):
    folder=cache/"journals"
    file=folder/"scores.json"
    if preview and not file.exists():return None
    import Journals
    value=json.loads(read(file))
    ensure(value==Journals.score() and len(value["rows"])==6,"journal grading or answer changed")
    ensure(all(set(r["runs"][0]["grades"]+r["runs"][1]["grades"])<={"0","1","2"} and
               r["url"]=="https://pubmed.ncbi.nlm.nih.gov/"+r["id"]+"/" and 0<len(r["note"])<=420 for r in value["rows"]),"unverified journal ratings")
    replay=Journals.replay()
    ensure(sum(replay["counts"].values())==46120 and sorted(replay["verified"])==[3251,3252,3255,4792,5933,10573,30500] and
           all(c["final_counts"][0]==0 and c["final_counts"][1]>0 for r in replay["rows"] for c in r["changes"]) and
           all(r["identical"] for r in replay["rows"] if not r["changes"]),"unverified dictionary amendment or unplanned translation changes")
    value["replay"]=replay
    if not preview or (cache/"journals-release74.jsonl").is_file():
        previous=Journals.translations("journals-checked")
        unlinked=Journals.translations("journals-release58")
        latest=Journals.translations("journals-release74")
        outputs=[]
        for pid in previous:
            for old,prior,now in zip(previous[pid],unlinked[pid],latest[pid],strict=True):
                ensure(prior["source"]==old["source"] and prior["engine"]==old["engine"],"bad before-citations sample")
                ensure(old["source"]==now["source"] and old["engine"]==now["engine"] and now["mode"]==old["mode"]
                       and now["answer"].strip() and now["model_outputs"] and now["ms"]>=now["first_ms"]>=0,
                       "missing final journal sample")
                outputs.append(dict(id=pid,engine=now["engine"],changed=old["answer"]!=now["answer"],
                                    pre_ref_sha=Journals.digest(prior["answer"]),pre_ref_marks=compare(prior["source"],prior["answer"]),
                                    inline_before="[1,2]" in prior["answer"].replace("，",",").replace(" ",""),
                                    inline_now="[1,2]" in now["answer"].replace("，",",").replace(" ",""),
                                    answer_sha=Journals.digest(now["answer"]),model_sha=Journals.digest(json.dumps(now["model_outputs"])),
                                    first_ms=now["first_ms"],ms=now["ms"],marks=compare(now["source"],now["answer"]),
                                    glossary_changed=old["glossary"]!=now["glossary"],flag=bool(now["review"])))
        ensure(len(outputs)==12,"missing journal item")
        value["release"]=outputs
        value["release_sha"]=sha(cache/"journals-release74.jsonl")
        archive.write("checks/journals-release.json",dump(outputs))
    archive.write("checks/errata-replay.json",dump(replay))
    archive.add("cases/DictionaryErrata.tsv",src/"DictionaryErrata.tsv")
    archive.add("checks/journals.json",file)
    archive.add("cases/JournalStudies.tsv",src/"JournalStudies.tsv")
    return value

def interaction(archive,group):
    log=read(cache/group/"integration.log")
    match=re.search(r"Hot lookup median/P95 ([\d.,]+)/([\d.,]+) ms, with offscreen layout ([\d.,]+)/([\d.,]+) ms",log)
    ensure(match and "PASS warm dictionary card" in log,"missing word card test")
    hot,high,card,upper=[float(x.replace(",",".")) for x in match.groups()]
    ensure(0<=hot<=high<=upper and hot<=card<=upper,"invalid card timing")
    data=dict(word="binding affinity",n=100,warmup=5,lookup=hot,p95=high,card=card,card95=upper,
         speech="PASS offline en-US speech rendered to memory" in log,
         cached_pdf_ms=field(r"Cached PDF open and first layout (\d+)ms",log))
    archive.write("checks/card.json",dump(data))
    return data

def component_data(archive,options):
    # Background HTTP runs include transient failures. Keep their codes and
    # timings distinct from all-green release checks, including any recovery.
    path=cache/options.local_parts/"localparts.log"
    if options.preview and not path.is_file():return None
    installed=[]
    for key,size,duration in re.findall(r"^Local installation (\w+) (\d+) bytes (\d+) ms",read(path),re.M):
        installed.append(dict(id=key,bytes=int(size),ms=int(duration)))
    ensure([v["id"] for v in installed]==["hy3","extra","babel"] and sum(v["bytes"] for v in installed)==1999747608,"incomplete local installs")
    archive.add("checks/local-install.log",path)
    media=[]
    relocated=cache/options.media/"localparts.log"
    if not options.preview or relocated.exists():
        for key,size,duration in re.findall(r"^Local installation (\w+) (\d+) bytes (\d+) ms",read(relocated),re.M):
            media.append(dict(id=key,bytes=int(size),ms=int(duration)))
        ensure([(v["id"],v["bytes"]) for v in media]==[(v["id"],v["bytes"]) for v in installed],"incomplete media verification")
        archive.add("checks/media-install.log",relocated)
        adjacent=cache/"delivery-index-105"/"localparts.log"
        lines=read(adjacent).splitlines()
        ensure("PASS local list covers all 232 pinned inputs" in lines and
               "PASS uninstall does not remove local source" in lines and
               all("PASS local install with disabled URLs "+item in lines for item in ("hy3","extra","babel")),
               "failed delivery index test")
        archive.add("checks/adjacent-install.log",adjacent)
    direct=cache/"official-49"/"directparts.log"
    raw=[s for s in read(direct).splitlines() if s.startswith("PASS ")]
    ensure(len(raw)==12 and "balanced mode becomes available" in raw[9] and
           "local ZIP installed" in raw[10] and "all three input files" in raw[-1],"direct file check incomplete")
    archive.add("checks/direct-files.log",direct)
    network=[]
    for batch in dict.fromkeys(["component-final","local-wip","network-28","component-30",options.local_parts,"wire51-api","wire-51","wire-52","wire-53","wire-59"]+options.wire):
        if not (cache/batch/"suite.jsonl").exists() and options.preview:continue
        for row in records(cache/batch/"suite.jsonl"):
            if row["name"] not in ("transfer","transfer-python","fetch-document","wire-extra","wire-hy3","wire-cpu"):continue
            log=read(cache/batch/(row["name"]+".log"))
            resumable=re.search(r"Resuming from (\d+) of (\d+)",log)
            r=dict(batch=batch,**row)
            if resumable:r.update(resumed=int(resumable[1]),size=int(resumable[2]))
            if row["name"]=="fetch-document":
                progress=re.findall(r"^babel (\d+)/(\d+) in (\d+)ms",log,re.M)
                if progress:
                    r.update(received=int(progress[-1][0]),size=int(progress[-1][1]),download=int(progress[-1][2]))
            if row["name"] in ("wire-extra","wire-hy3","wire-cpu"):
                origin=re.search(r"^Download start (\w+) (\d+) (\d+)$",log,re.M)
                finish=re.search(r"^Received (\w+) (\d+) (\d+)ms$",log,re.M)
                urls=re.findall(r"^Asset route ([a-z0-9.-]+) (\d+)$",log,re.M)
                ensure(origin and urls and row["name"]=="wire-"+origin[1],"missing resource route")
                r.update(resumed=int(origin[2]),size=int(origin[3]),routes=[dict(host=h,start=int(n)) for h,n in urls])
                if row["code"]==0:
                    item=next(x for x in json.loads(read(src/"Catalog.json")) if x["Id"]==origin[1])
                    ensure(finish and finish[1]==origin[1] and int(finish[2])==r["size"]-r["resumed"] and
                           r["size"]==item["Bytes"] and "PASS verified HTTPS file and SHA-256" in log,
                           "unconfirmed component transfer")
                    if origin[1]=="extra":
                        ensure("PASS verified extracted dictionary" in log and "PASS query newly downloaded index" in log,
                               "missing extracted database checks")
                    r.update(received=int(finish[2]),download=int(finish[3]))
            # Archive only resource byte counts and assertion lines.
            r["log"]=[line for line in log.splitlines() if line.startswith(("PASS ","Resuming from ","Transfer state ","babel ","System.Exception: Integration ---> System.Exception: FAILED:"))]
            network.append(r)
    ensure(options.preview or any(r["name"]=="fetch-document" and r["code"]==0 and r.get("received")==406785353 for r in network),"complete runtime download missing")
    network.sort(key=lambda r:r["utc"])
    if not options.preview:
        ensure(all(any(r["name"]==name and r["code"]==0 for r in network) for name in ("wire-extra","wire-hy3")),
               "missing component mirror checks")
    value=dict(installed=installed,network=network,media=media,direct=raw)
    archive.write("checks/network-attempts.json",dump(value))
    return value

def reopen_timings(archive):
    runs=[]
    for tag in ("warm-reader-before","warm-reader-lazy","warm-reader-cache"):
        log=cache/tag/"readingperf.log"
        check,=records(log.parent/"suite.jsonl")[:1]
        ensure(check["code"]==0 and check["name"]=="readingperf" and check["checks"]>=21,"reader perf checks failed")
        times=[]
        for line in read(log).splitlines():
            if line.startswith("REOPEN "):
                row={k:float(v) for k,v in (col.split("=") for col in line.split()[1:])}
                ensure(row["n"]==320 and 0<row["load"] and row["remaining"]>=0,"missing cache measurement")
                row["first"]=round(row["load"]+row["visible"],3)
                row["all"]=round(row["first"]+row["remaining"],3)
                times.append(row)
        ensure(len(times)==5,"incomplete cache timing series")
        runs.append(dict(utc=check["utc"],times=times,medians={key:midi([x[key] for x in times]) for key in times[0]}))
        archive.add("checks/"+tag+".log",log)
        archive.add("checks/"+tag+".jsonl",log.parent/"suite.jsonl")
    archive.write("checks/reader-reopen.json",dump(runs))
    return runs

def direction_switch(archive,group,preview):
    path=cache/group/"switchfast.log"
    if preview and not path.exists():path=cache/"switch1"/"switchfast.log"
    if not path.exists() and preview:return None
    log=read(path)
    name=re.search(r"Switch test (switch-\d{8}-\d{6}\.jsonl)",log)[1]
    rows=records(cache/name)
    archive.add("checks/"+name,cache/name)
    result=dict(expiry=field(r"Spare ended after (\d+)ms",log),pairs=[])
    for mode in (False,True):
        part=[r for r in rows if r["enabled"]==mode]
        ensure(len(part)==16 and all(r["seq"]==i and r["workers"]==(1+int(mode and i>0))
            for i,r in enumerate(part)),"wrong worker count")
        times=[r["ms"] for r in part[2:]]
        result["pairs"].append(dict(enabled=mode,ms=midi(times),p95=p95(times),n=len(times),
                peak=max(r["bytes"] for r in part),total=sum(times)))
    ensure(all(a["source"]==b["source"] and a["answer"]==b["answer"] for a,b in zip(rows[:16],rows[16:],strict=True)),
           "changed result in direction comparison")
    return result

def memory_trials(archive,raw,preview):
    result=dict(app=[],prefix=[],series=[],longrun=None)
    selected=lambda n:[r for r in raw[n] if r["engine"]=="hy3"]
    ref=selected("accuracy-compare")
    assert len(ref)==174
    for name in ("accuracy-compare","evaluate-hy","accuracy-prefix","accuracy"):
        part=selected(name)
        if preview and (len(part)!=len(ref) or (name=="accuracy" and "ram_cache_mib" not in part[0])):continue
        ensure([(r["id"],r["source"]) for r in part]==[(r["id"],r["source"]) for r in ref],"unaligned memory comparison")
        ensure(name=="accuracy-compare" or all(r["ram_cache_mib"]==0 for r in part),"RAM settings")
        if name=="evaluate-hy":ensure(all(a["prompts"]==b["prompts"] for a,b in zip(ref,part)),"changed prompts in memory-only arm")
        result["app"].append(dict(name=name,n=len(part),first=part[0]["worker_bytes"],last=part[-1]["worker_bytes"],
            peak=max(r["peak_bytes"] for r in part),changed=sum(a["answer"]!=b["answer"] for a,b in zip(ref,part)),
            hits=profile(part[:-1]),reuse=sum(bool(p.get("cache_prompt")) for r in part for p in r["prompts"])))
    prefix=cache/"hy-prefix.jsonl"
    if prefix.is_file():
        data=records(prefix)
        expected=[r for r in ref if len(r["prompts"])==1 and r["prompts"][0]["cache_prompt"]]
        codes=[r["id"] for r in expected]
        if len(data)==4*len(expected):
            archive.add("raw/hy-prefix.jsonl",prefix)
            for row in data:
                row["miss"]=missing(row,row["raw"])
            raw["hy-prefix"]=data
            for on in (True,False):
                seq=[r for r in data if r["variant"]==("prefix-on" if on else "prefix-off")]
                a=[r for r in seq if r["repeat"]==0]
                b=[r for r in seq if r["repeat"]==1][::-1]
                ensure([r["id"] for r in a]==codes==[r["id"] for r in b],"prefix trial order")
                for r,s,x in zip(a,b,expected):
                    body=dict(x["prompts"][0],stream_options={"include_usage":True},cache_prompt=on)
                    ensure(r["request"]==s["request"]==body and r["raw"] and s["raw"] and r["finish"]==s["finish"]=="stop","incomplete prefix comparison")
                result["prefix"].append(dict(reuse=on,n=len(a),stable=sum(r["raw"]==s["raw"] for r,s in zip(a,b)),
                    delta=[r["id"] for r,s in zip(a,b) if r["raw"]!=s["raw"]],forward=profile(a),reverse=profile(b),average=profile(seq)))
    ensure(preview or len(result["prefix"])==2,"prefix trial incomplete")
    base=cache/"flores"
    previous=base/"scores-before-cache.json"
    if previous.is_file() and (base/"scores.json").is_file():
        metrics=json.loads(read(previous))
        before_path=base/"flores-hy3-before-cache.jsonl"
        ensure(metrics["hashes"]["flores-hy3.jsonl"]==sha(before_path),"old score for different run")
        before=records(before_path)
        after=records(base/"flores-hy3.jsonl")
        ids=lambda rows:[(r["id"],r["direction"],r["source"]) for r in rows]
        ensure(len(before)==2024 and ids(before)==ids(after) and all(r["worker_bytes"]>0 for r in after),"incomplete public samples")
        obs=records(base/"before-cache.jsonl")
        ensure(len(obs)>10 and all(1<=r["n"]<=len(before) for r in obs),"live usage samples")
        series=[[r["n"],r["rss"],after[r["n"]-1]["worker_bytes"]] for r in obs]
        changed=sum(a["answer"]!=b["answer"] for a,b in zip(before,after))
        result.update(series=series,longrun=dict(peak=max(r["worker_peak"] for r in after),n=len(after),changed=changed,
             prevPeak=max(r["peak"] for r in obs),prior=[r["score"] for r in metrics["results"] if r["engine"]=="hy3" and r["domain"]=="all"]))
        archive.add("checks/flores-before-cache.json",previous)
        archive.add("stability/before-cache.jsonl",base/"before-cache.jsonl")
        archive.write("stability/after-cache.jsonl","".join(dump(dict(n=i+1,rss=r["worker_bytes"],peak=r["worker_peak"],time=r["utc"]))+"\n" for i,r in enumerate(after)))
    ensure(preview or result["longrun"],"missing public memory trial")
    return result

def edge_trials(archive):
    attempts=[]
    for path in ("acceptance","edges-24-1","edges-24-2","edges-24-3"):
        log=read(cache/path/"figures.log")
        m=re.search(r"^PIXELS 1-3-1 ([0-9. ]+)",log,re.M)
        coords=[float(v) for v in m[1].split()]
        passed="PASS original bounds and legend location 1-3-1" in log
        ensure(passed==(path!="acceptance"),"invalid edge log")
        attempts.append(dict(passed=passed,top=round(.124-coords[1],5),bottom=round(coords[3]-.884,5)))
        archive.write("checks/figures/"+path+".txt","\n".join(s for s in log.splitlines() if s.startswith(("CROP ","PIXELS ","PASS ","System.IO.InvalidDataException: Unexpected figure edge")))+"\n")
    return attempts


def model_extraction(archive,rows):
    folder=cache/"model-size-78"
    prior=cache/"model-size-55/model-storage.json"
    inputs=cache/"trial14"/(prefix+"-Windows.zip")
    proof=json.loads(read(folder/"same-input.json"))
    old=json.loads(read(prior))
    phases=("before","after")
    ensure(proof["weights"]["before"]=="3e10cce6cb394e8c698d42f1673356f75d7fd67f7e8d4ac6145fc901c479a11c" and
           proof["weights"]["after"]==sha(src/"WeightGroups.py") and proof["decoder"]==sha(src/"Setup/Weights.cs"),
           "model build comparison has different sources")
    ensure(proof["input"]==sha(inputs)=="34c8b3486255da123eabde63cbdfbb8694fccd4954a1a83d5280c67ea58721ae",
           "unexpected portable input for model comparison")
    from Compact import unpack_source
    manifest={n:hashlib.sha256(b).hexdigest() for n,b in unpack_source(inputs)}
    ensure(proof["files"]==len(manifest)==42 and proof["hashes"]==manifest,"comparison file hash mismatch")
    for r,earlier in zip(rows,old,strict=True):
        n="Resources/Mozilla/"+r["language"]+"-model.bin"
        ensure(all(r[k]==earlier[k] for k in ("language","original","sha","checks","ordinary")) and
               r["sha"]==manifest[n] and r["grouped"]<earlier["grouped"],"different input or restored model")
    savings=sum(a["grouped"]-b["grouped"] for a,b in zip(old,rows,strict=True))
    ensure(0<proof["size"]["before"]-proof["size"]["after"] and
           abs(proof["size"]["before"]-proof["size"]["after"]-savings)<512,"installer alignment changed")
    ensure([r["phase"] for r in proof["runs"]]==[phases[i] for i in (0,1,1,0,1,0,0,1)] and
           all(r["count"]==42 and 0<r["seconds"]<150 for r in proof["runs"]),"installer comparison order")
    times={}
    for phase,phase_rows in zip(phases,(old,rows)):
        logfile=folder/(phase+".log")
        logs=read(logfile).splitlines()
        ensure(logs[-1]==f'{phase}.exe {proof["size"][phase]} {proof["installer"][phase]}' and
               re.fullmatch("[a-f0-9]{64}",proof["installer"][phase]) and
               "Verified compact extraction 42 files" in logs and
               all(f'Byte-exact weights Resources/Mozilla/{r["language"]}-model.bin {r["original"]} {r["grouped"]}' in logs
                   for r in phase_rows),"model installer log does not match")
        times[phase]=median(q["seconds"] for q in proof["runs"] if q["phase"]==phase)
        archive.add("checks/model-extract/"+logfile.name,logfile)
    archive.add("checks/model-extract/previous.json",prior)
    archive.add("checks/model-extract/same-input.json",folder/"same-input.json")
    return dict(previous=old,proof=proof,median=times)


def ocr_storage(archive,artifacts,preview):
    folder=cache/"ocr-size-62"
    stats=folder/"ocr-storage.json"
    timings=folder/"same-input.json"
    if preview and not (stats.is_file() and timings.is_file()):return None
    info=json.loads(read(stats))
    proof=json.loads(read(timings))
    ensure(len(info["tests"])==32 and len(set(info["tests"]))==32 and
           all(t.startswith("PASS ") for t in info["tests"]) and
           info["decoder"]==sha(src/"Setup"/"RestoreData.cs"),"OCR decoder checks differ")
    ensure([r["name"] for r in info["files"]]==["chi_sim.traineddata","eng.traineddata"],"missing word graph")
    for r in info["files"]:
        name="Resources/Ocr/"+r["name"]
        ensure((repo/name).stat().st_size==r["original"] and sha(repo/name)==r["sha"] and
               0<=r["restore_ms"] and r["before"]-r["after"]==r["saved"]>0,"incorrect OCR file")
        if not preview:
            expected="Lossless prefilter "+name+" "+str(r["before"])+" "+str(r["after"])
            ensure(expected in read(cache/(artifacts+".log")).splitlines(),"final OCR storage differs")
    ensure(proof["files"]==42 and proof["input"]=="d83fc067d162f0e93b67dfe9c973e17af00c3f57fbf748853bce2c32cf0154e9" and
           re.fullmatch("[0-9a-f]{64}",proof["file_map"]) and
           0<proof["bytes"]["before"]-proof["bytes"]["after"]<=sum(r["saved"] for r in info["files"]),
           "OCR comparison requires the same program")
    ensure([r["phase"] for r in proof["runs"]]==["before","after","after","before","after","before","before","after"] and
           all(0<r["seconds"]<120 for r in proof["runs"]),"missing extraction sequence")
    for phase in ("before","after"):
        ensure(re.fullmatch("[a-f0-9]{64}",proof["sha"][phase]) and
            median(r["seconds"] for r in proof["runs"] if r["phase"]==phase)==proof["medians"][phase],
            "incorrect extraction statistics")
    archive.add("checks/ocr-storage.json",stats)
    archive.add("checks/ocr-extract.json",timings)
    return dict(info=info,proof=proof)

def compare_rebuild(archive):
    labels={}
    for basename in ("InlineRuns.tsv","ContextRuns.tsv"):
        for row in tab(src/basename)[-2:]:
            key=row.get("round",row.get("set"))[0].lower()
            ensure(key not in labels,"duplicate retest key")
            labels[key]=row
    meta=[]
    for key in "rybg":
        category="punctuation" if key in "ry" else "relations-check"
        row=labels[key]
        logfile=cache/("repeat-62-"+key)/(category+".log")
        names=re.findall(r"^Record ("+category+r"-\d{8}-\d{6}\.jsonl)\s*$",read(logfile),re.M)
        ensure(len(names)==1,"ambiguous repeat file "+key)
        trial=cache/names[0]
        prior=cache/row["file"]
        ensure(sha(prior)==row["sha256"],"changed baseline file "+key)
        a,b=records(prior),records(trial)
        ensure(len(a)==len(b)==(48 if key in "ry" else 128),"incomplete output "+key)
        ensure(all(u[k]==v[k] for u,v in zip(a,b) for k in ("id","engine","source","mode")),
               "different input to rebuild "+key)
        changes={k:[x["engine"]+"-"+x["id"] for x,y in zip(a,b) if x.get(k)!=y.get(k)]
                 for k in ("glossary","prompts","model_outputs","raw","answer","review")}
        flags=sum(bool(x["review"])!=bool(y["review"]) for x,y in zip(a,b))
        ensure(not flags and not any(v for k,v in changes.items() if k!="review"),"output diverged "+key)
        meta.append(dict(name=key,prior=prior.name,before_sha=sha(prior),file=trial.name,after_sha=sha(trial),
                         count=len(a),flags=flags,changes=changes))
        archive.add("raw/recompiled-"+key+".jsonl",trial)
        final_log=cache/("repeat-63-"+key)/(category+".log")
        final_names=re.findall(r"^Record ("+category+r"-\d{8}-\d{6}\.jsonl)\s*$",read(final_log),re.M)
        ensure(len(final_names)==1 and final_names[0]!=trial.name,"missing additional retest")
        current=cache/final_names[0]
        match_keys=("id","source","mode","engine","glossary","prompts","model_outputs","raw","answer","review")
        actual=records(current)
        ensure(all(left[field]==right[field] for left,right in zip(b,actual,strict=True) for field in match_keys if field!="review"),
               "term audit changed an earlier translation "+key)
        notes=[dict(id=x["id"],before=x["review"],after=y["review"],input=x["source"],answer=x["answer"])
               for x,y in zip(b,actual) if x["review"]!=y["review"]]
        ensure(all(bool(x["before"])==bool(x["after"]) and "重复词组" in x["after"] for x in notes),"unexplained change in repeat check")
        meta[-1]["final"]=dict(file=current.name,sha=sha(current),equal=list(match_keys[:-1]),notes=notes)
        archive.add("raw/rechecked-"+key+".jsonl",current)
    archive.write("checks/recompiled.json",dump(meta))
    return meta

def interrupted_stability(archive):
    # Preserve the non-passing run independently of the release suites.
    folder=cache/"hour-58"
    stamp=records(folder/"suite.jsonl")
    path=cache/"soak-20261224-061743.jsonl"
    ensure(len(stamp)==1 and stamp[0]["name"]=="soak" and stamp[0]["code"]==1 and
           "FAILED: one hour with both engines" in read(folder/"soak.log"),"missing unsuccessful stability run")
    rows=records(path)
    profile=soak_data(path,True)
    gaps=[v["elapsed"]-u["elapsed"] for u,v in zip(rows,rows[1:])]
    pos=1+gaps.index(max(gaps))
    log=json.loads(read(folder/"standby-times.json"))
    ensure(all(set(e)=={"utc","id"} and e["id"] in (506,507) for e in log),"unexpected standby metadata")
    ensure(log[0]["id"]==506 and log[-1]["id"]==507 and
           log[0]["utc"]<rows[pos-1]["utc"]<log[-1]["utc"]<rows[pos]["utc"],"power events out of range")
    ensure(profile["calls"]==478 and profile["calls"]<480 and max(gaps)>1200000,"unexpected interruption details")
    result=dict(file=path.name,code=stamp[0]["code"],duration=stamp[0]["seconds"],minimum=480,
                calls=len(rows),hits=profile["lookup"],cancels=profile["cancels"],gap=max(gaps),
                previous=rows[pos-1]["utc"],next=rows[pos]["utc"],after=len(rows)-pos,
                first=rows[pos]["ms"],second=rows[pos+1]["ms"],events=log)
    for f in (folder/"suite.jsonl",folder/"soak.log",folder/"standby-times.json",path):
        archive.add("stability/interrupted/"+f.name,f)
    archive.write("checks/standby.json",dump(result))
    return result

def payload(archive,options):
    preview=options.preview
    qa=options.suite
    verify=options.artifacts+"-checks"
    blind=options.blind
    result=quality_runs(archive,preview)
    result["recheck"]=latest_quality(archive,result["raw"]["accuracy"],result["reviewed"])
    result.update(version=version,preview=preview,generated=datetime.now(timezone.utc).isoformat(timespec="seconds"),
        startup=startup(options.start),release=release_stats(),paired=paired(archive),
        files=json.loads(read(cache/verify/"artifacts.json")),
        delivery=[r for r in json.loads(read(src/"BaseAssets.json")) if r["Count"]],
        optional=[{k:r[k] for k in ("Id","Name","Bytes","Hash")} for r in json.loads(read(src/"Catalog.json"))],
        environment=dict(system="Windows 10 LTSC · 19044 · x64",cpu="Intel Core 5 210H",ram="32 GB",
             logical=12,gpu="Intel 集成显卡 · Vulkan",dpi="200%",runtime=".NET Framework 4.8"))
    result["fixed_repeats"]=long_repeats(archive,preview)
    result["protocol"]=protocol_runs(archive,verify,options.compat,preview)
    result["interaction"]=interaction(archive,qa)
    from DesktopRecords import collect as collect_desktop
    result["desktop"]=collect_desktop(archive)
    from ReadingStudy import collect as collect_reading
    result["reading_study"]=collect_reading(archive)
    result["blind"]=blind_data(archive,cache/blind/"compare")
    result["documents"]=document_results(qa,archive,options.longdoc,preview,options.patents,options.fast_patents)
    result["ref_layout"]=layout_groups(archive,options.reference_layout,options.reference_output,preview)
    reference_results(archive,result["ref_layout"],result["documents"],qa,options.longdoc,preview)
    if not preview or sum("symbols" in r for r in result["documents"])==2:
        from SymbolChecks import collect as collect_symbols, verify_papers
        result["symbols"]=collect_symbols(archive)
        verify_papers(result["documents"])
        archive.write("checks/numeric-symbols.json",dump(result["symbols"]))
    navigation=cache/options.navigation/"navigation.json"
    if not preview or navigation.is_file():
        from NavigationChecks import verify as verify_navigation
        result["navigation"]=verify_navigation(json.loads(read(navigation)),result["documents"])
        archive.write("checks/navigation.json",dump(result["navigation"]))
    copies=[d["copy_order"] for r in result["documents"] for d in r["documents"] if "copy_order" in d]
    if not preview or len(copies)==4:
        from CopyChecks import controls as check_order_controls
        ensure(len(copies)==4 and sum(d["outputs"]["single"]["before"]["singletons"]>300 for d in copies)==2,
               "measure both an interleaved document and an unaffected control in both tiers")
        result["copyChecks"]=check_order_controls()
        archive.write("checks/scan-copy.json",dump(dict(controls=result["copyChecks"],comparisons=copies)))
    archive.write("checks/pdf-layout.json",dump(result["documents"]))
    from NotationChecks import collect as notation
    result["notation"]=notation(archive=archive)
    from MarkerChecks import collect as warnings
    result["markerExamples"]=warnings(archive=archive)
    result["recompiled"]=compare_rebuild(archive)
    scans=json.loads(read(cache/options.scan/"scans.json"))
    ensure(scans["filter"]==sha(src/"bridge"/"pdf_stdio.py") and len(scans["pages"])==9 and len(scans["render"]["pages"])==3,"scan test missing or obsolete")
    archive.add("checks/ocr-mixed.json",cache/options.scan/"scans.json")
    archive.add("checks/ocr-mixed.log",cache/(options.scan+".log"))
    earlier=cache/"results"/"docs-20261224-003523"/"Scanned · 双语对照.pdf"
    result["visuals"]=evidence_images(archive)
    result["forms"]=form_results(archive,options.forms)
    result["layout_timing"]=document_timing(archive,preview)
    result["columns"]=column_results(archive,options.columns,options.fast_patents,options.patents,preview)
    result["scan"]=dict(pages=scans["pages"],render=scans["render"],ms=scans["ms"],before=earlier.stat().st_size,sha=sha(earlier))
    result["scan"]["rechecks"]=scan_repeats(archive,preview)
    archive.add("pdf/before/Scanned · 双语对照.pdf",earlier)
    result["pairs"]=logic_pairs(archive,result["raw"],preview)
    extra=[]
    if result["pairs"]:
        result["firstPairs"]=logic_pairs(archive,result["raw"],preview,True)
        second=cache/"logic-second.jsonl"
        archive.add("raw/logic-second.jsonl",second)
        result["raw"]["logic-second"]=records(second)
        ensure(len(result["raw"]["logic-second"])==60,"intermediate pair trial")
        extra+=["logic-first","logic-second","logicpairs"]
    result["dense"]=dense_results(archive,result["raw"],preview)
    if result["dense"]:extra+=["dense-before","dense-holdout","dense-check"]
    result["amounts"]=amount_results(archive,result["raw"],preview)
    extra+=["amounts-before","amounts-first","amounts-protected","amounts"]
    result["statistics"],stat_names=statistical_results(archive,result["raw"],preview)
    extra+=stat_names
    result["followup"],extra_names=statistical_followup(archive,result["raw"],preview)
    extra+=extra_names
    result["fields"],fields_names=contextual_results(archive,result["raw"],preview)
    extra+=fields_names
    result["subjects"],subject_names=subject_results(archive,result["raw"],preview)
    extra+=subject_names
    result["format"],format_names=format_results(archive,result["raw"],preview)
    extra+=format_names
    from InlineChecks import collect as inline_trials
    result["inlineNotes"],notes=inline_trials(archive=archive)
    result["raw"].update(notes)
    extra+=list(notes)
    archive.write("checks/inline-notes.json",dump(result["inlineNotes"]))
    from ContextChecks import collect as context_trials
    result["contextStudy"],notes=context_trials(archive=archive)
    result["raw"].update(notes)
    extra+=list(notes)
    archive.write("checks/context.json",dump(result["contextStudy"]))
    from DiagnosisAudit import collect as collect_diagnoses
    result["diagnoses"]=collect_diagnoses(archive=archive)
    from FileAudit import compare as verify_filenames
    result["fileNames"]=verify_filenames(archive=archive)
    if not preview or (src/"FormulaRuns.json").is_file():
        from FormulaAudit import collect as formula_trials
        result["formulaStudy"]=formula_trials(archive=archive)
    if not preview or (src/"SpecialtyRuns.json").is_file():
        from SpecialtyAudit import collect as specialty_trials
        result["specialty"]=specialty_trials(archive=archive)
    if not preview or (cache/"index-75/indexperf.json").is_file():
        from IndexAudit import collect as index_timing
        result["indexTiming"]=index_timing(archive=archive)
    result["procedures"]=procedure_tests(archive,result["raw"],preview)
    if result["procedures"]:extra+=["procedures-before","procedures"]
    result["families"]["app"]=app_runs+extra
    result["runs"]+=extra
    result["clinical"]=clinical_results(archive,preview)
    result["external"]=external_scores(archive,preview)
    result["medical"]=medical_data(archive,preview)
    result["journals"]=journal_data(archive,preview)
    result["passages"]=passage_review(archive,result["raw"]["accuracy"],preview)
    if not preview or (cache/options.fragments/"suite.jsonl").exists():
        from FragmentEvidence import controls
        result["fragment_checks"]=controls("fragments-before",options.fragments,archive)
    result["components"]=component_data(archive,options)
    result["breaks"]=word_breaks(archive)
    result["wordForms"]=word_forms(archive,preview)
    result["wraps"]=wrap_trials(archive)
    result["ram"]=memory_trials(archive,result["raw"],preview)
    if result["ram"]["prefix"]:
        result["families"]["hy"]=hy_runs+["hy-prefix"]
        result["runs"].append("hy-prefix")
    result["edges"]=edge_trials(archive)
    result["reopen"]=reopen_timings(archive)
    result["direction"]=direction_switch(archive,options.switch,preview)
    sessions=options.soak or (["soak-20261223-142640.jsonl"] if preview else ["soak-20261223-142640.jsonl","soak-20261223-153128.jsonl","soak-20261223-163141.jsonl","soak-20261223-173212.jsonl"])
    for endurance in dict.fromkeys(("hour-58-retry",options.endurance)) if not options.soak else []:
        if preview and not (cache/endurance/"suite.jsonl").exists():continue
        stamp=records(cache/endurance/"suite.jsonl")
        ensure(len(stamp)==1 and stamp[0]["name"]=="soak" and stamp[0]["code"]==0,"incomplete release stability trial")
        begin=datetime.fromisoformat(stamp[0]["utc"]).astimezone(timezone.utc).replace(tzinfo=None)
        refs=[f.name for f in cache.glob("soak-????????-??????.jsonl") if re.fullmatch(r"soak-\d{8}-\d{6}\.jsonl",f.name) and
              -1<=(datetime.strptime(f.stem,"soak-%Y%m%d-%H%M%S")-begin).total_seconds()<=90]
        ensure(len(refs)==1,"ambiguous stability artifact")
        if refs[0] not in sessions:sessions.append(refs[0])
    result["soak"]=[]
    for filename in sessions:
        ensure(re.fullmatch(r"soak-\d{8}-\d{6}\.jsonl",filename),"unsafe session name")
        result["soak"].append(soak_data(cache/filename,preview))
        archive.add("stability/"+filename,cache/filename)
    groups=[(qa,"应用验收"),(blind,"双向盲评样本"),(verify+"/compact","自解压包"),(verify+"/portable","便携 ZIP"),
            (options.installer,"安装界面"),(options.update,"更新包"),(options.deps,"组件与断点续传"),(options.quality,"本地质量"),("quality-58","本地质量 · 引文和语境调整前"),
            ]
    if result["fixed_repeats"]:groups.extend([("replay537-base74","固定长文 · 预热后单次"),("replay537-series74","固定长文 · 连续三次")])
    if result["protocol"]["custom"]:
        groups.extend([("compat-49b","兼容接口 · 调整前"),(options.compat,"兼容接口 · 本机复测"),
                       ("direction-dev49","兼容提示 · 开发组"),("direction-val49","兼容提示 · 验证组")])
    if result["pairs"]:groups.extend([("logic-final","关键关系 · 首测"),("logic-26","关键关系 · 中间轮"),("logic-27","关键关系 · 复测")])
    if result["clinical"]:groups.extend([("clinical-final","公开疫苗研究 · 首测"),("clinical-26","公开疫苗研究 · 复测")])
    if result["dense"]:groups.extend([("decimal-before","数值样本 · 首测"),("numeric-final","数值样本 · 扩展"),("numeric-26","数值样本 · 复测")])
    groups.extend([("amounts-initial","数量级 · 首测"),("scale-final","数量级 · 扩展"),("scale-2","数量级 · 替换"),("scale-26","数量级 · 复测")])
    if result["direction"]:groups.append((options.switch,"极速方向切换"))
    if "upgrade" in result["files"]:
        f=result["files"]
        ensure(f["upgrade"]["entries"]==f["portable"]["entries"]==f["compact"]["entries"] and
               (f["upgrade"]["extracted"]==f["compact"]["extracted"] and f["upgrade"]["failures_checked"]==10 and
                f["upgrade"].get("patches")==4 and f["upgrade"]["reused"]==29 or
                preview and f["upgrade"]["reused"]==22 and f["upgrade"]["failures_checked"] in (5,7)) and
               f["protected_existing"] and f["rejected_changed_model"],"release chain mismatch")
        groups+=[(verify+"/upgrade","离线升级包"),(options.upgrade_ui,"升级界面")]
    elif not preview:
        raise ValueError("upgrade validation missing")
    if any(r["label"]=="articlehyfull" for r in result["documents"]):groups.append((options.longdoc,"均衡 · 公开论文全文"))
    if any(r["label"]=="patentpdf" for r in result["documents"]):
        groups.append((options.patents,"公开专利 · 隐藏文字层"))
        if options.patents!="balanced-patents-60":groups.append(("balanced-patents-60","公开号保护前 · 均衡"))
        if options.fast_patents!="patent-60":groups.append(("patent-60","公开号保护前 · 极速"))
        if options.fast_patents!=options.patents:groups.append((options.fast_patents,"公开专利 · 极速复测"))
        archive.add("checks/paper-sources.json",src/"PaperFixtures.json")
    groups.extend([("scales-a-"+str(n),"网页缩放 · "+str(n)+"%") for n in web_scales])
    controls=cache/options.citations/"citations.log"
    if not preview or controls.exists():
        ensure("Merged reference controls total=6794 skipped=0" in read(controls) and "PASS six journal abstracts" in read(controls),"reference controls failed")
        groups.append((options.citations,"成组引文 · 正文对照"))
        archive.add("checks/citation-controls.log",controls)
        result["citation_controls"]=6802
    groups.append(("warm-reader-cache","重开混合文体缓存"))
    groups.append(("words-56","阅读断词与复合词"))
    if result.get("symbols"):
        groups.extend([("symbols-primary101","PDF 分数与上下标 · 初测组复测"),
                       ("symbols-extra101","PDF 分数与上下标 · 追加组复测"),
                       ("symbols-replication101","PDF 分数与上下标 · 第三组复测"),
                       ("measures-101","单数量短句 · 分段、整句与保护检查复测")])
    if result["clinical"]:groups.extend([("clinical-58","CDC 引文调整前"),("clinical-74","CDC 长文复测")])
    if result["wordForms"]:groups.extend([("form-probe-52","单词变体 · 首测"),("forms-words-56","单词变体 · 复测")])
    if result.get("formulaStudy"):groups.extend([("formula-82","均衡 · 公式两侧的句意"),("formula-84","本地 · 公式、网址与多义词"),("formula-86","本地 · 文件类型、网址与公式复测"),("formula-88","文档复测 · 语气提示"),("formula-101","分数与上下标保护后的公式和网址复测")])
    if result.get("fragment_checks"):groups.append((options.fragments,"图表符号与标题"))
    if result["medical"] and result["medical"].get("repeat"):groups.append(("medical-48","临床语料 · 更新后双向复测"))
    if result["procedures"]:groups.extend([("proc-early","术式词汇 · 首测"),("proc-48","术式词汇 · 复测")])
    if result["journals"]:groups.extend([(options.journals,"独立期刊摘要"),("journal-checked","期刊摘要 · 勘误复测")])
    if result["journals"] and result["journals"].get("release"):groups.extend([("journal-58","期刊摘要 · 引文调整前"),("journal-74","期刊摘要 · 本轮复测")])
    if result["components"] and result["components"].get("media"):
        groups.extend([(options.media,"离线组件目录迁移"),("delivery-index-105","交付目录 · 本机索引")])
    if result["medical"]:groups.append((options.medical,"临床文本 · 独立配对"))
    if result["external"] and result["external"].get("release"):groups.extend([("external-58","FLORES · 引文调整前"),("external-60","FLORES · 术语更新前")])
    for source,label,batch in (("medical","BioWMT","medical-74"),("external","FLORES","external-74")):
        if result[source] and (result[source].get("release") or {}).get("phase")=="latest":
            groups.append((batch,label+" · 术语调整后双向复测"))
            if result[source]["release"].get("confirmation"):
                groups.append((source+"-87",label+" · 最终代码双向复测"))
    if result.get("copyChecks"):
        groups.extend([("patent-74","整理文字层之前 · 极速"),("balanced-patents-74","整理文字层之前 · 均衡")])
    if result.get("indexTiming"):groups.append(("index-75","内置和扩展词典 · 索引及延迟"))
    if result.get("specialty"):
        groups.extend([("scope-start-70","科室与方法 · 首轮"),("scope-stop-70","专业词条与语境"),
                       ("scope-counted-71","量词试验"),("scope-rechecked-71","量词复核"),
                       ("terminology-74","科室、方法和翻译指令 · 发布复测")])
    if result["medical"] and result["medical"].get("release"):groups.extend([("medical-58","BioWMT · 引文调整前"),("medical-60","BioWMT · 术语更新前")])
    groups.extend(("repeat-62-"+r["name"],"重新编译复测 · "+r["name"].upper()) for r in result["recompiled"])
    groups.extend(("repeat-63-"+r["name"],"病名与重复调整后 · "+r["name"].upper()) for r in result["recompiled"])
    if result["markerExamples"]:
        groups.extend([("marks-62a","核对位置 · 此前"),("marks-62c","核对位置 · 修订"),
                       ("marks-62replay","核对位置 · 重放"),("isolated-62","核对位置 · 专项检查")])
    if result["notation"]:
        groups.extend((job,"核对提示 · "+job.split("-")[-1]) for job in result["notation"]["data"])
    groups.extend((job,"病名 · "+job.removeprefix("diagnoses-")) for job in result["diagnoses"]["jobs"])
    groups.extend([("term-guards-63n","病名与重复 · 边界检查"),("echoes-63n","重复词组 · 双向原始记录")])
    groups.extend((job,"文件名复测 · "+job) for job in result["fileNames"]["batches"])
    groups.append(("name-guards-64c","文件名 · 后缀与边界"))
    if result["contextStudy"]:
        for r in tab(src/"ContextRuns.tsv"):
            phase={"base":"改动前","proposed":"第一轮","interim":"修订复测","final":"提示调整后"}[r["stage"]]
            groups.append((r["batch"],"上下文 · "+("调试组" if r["set"]=="B" else "第二组")+" · "+phase))
    if result["inlineNotes"]:
        groups.extend([(r["batch"],"句内图表和引文 · "+r["round"]) for r in tab(src/"InlineRuns.tsv")])
    if result["subjects"]:
        groups.extend([("relation-release-55","词义复测 · 第三轮前"),("lex-56b","词义复测 · 第三轮"),
                       ("context-55","新编词义 · 调整前"),("context-56","新编词义 · 调整后"),
                       ("subject-56","随访和界值 · 调整前"),("subject-57","随访和界值 · 初次调整"),
                       ("context-57b","词义复测 · 第四轮"),("relation-release-57","统计复测 · 第四轮"),
                       ("subject-58b","随访和界值 · 修订后"),("context-58b","词义复测 · 修订后"),
                       ("relation-final-58","统计复测 · 修订后")])
    if result["components"]:
        groups.extend([("component-30","本机安装与网络续传"),("official-49","直接选择原始组件文件")])
        if options.local_parts!="component-30":groups.append((options.local_parts,"本机索引 · 复测"))
    if result["external"]:groups+=[(options.external,"公开基准 · 早期极速与均衡"),(options.external_final,"公开基准 · 极速复测")]
    if not preview:
        groups+=[("hour-final","稳定性 · 缓存改动前"),("hour-cache","稳定性 · 关闭前缀复用"),("hour-27","稳定性 · 先前运行"),
                 ("hour-58-retry","稳定性 · 调整前重新运行"),(options.endurance,"稳定性 · 最近一次复测"),
                 ("memory-24","均衡 · 关闭历史快照"),("external-cache","公开基准 · 均衡复测")]
    groups+=[(options.start+"-"+str(i+1),"初始化 "+str(i+1)) for i in range(5)]
    suites=checks(groups,preview,archive)
    if not preview:
        from CheckBuild import full
        ensure(set(r["name"] for r in suites if r["group"]=="应用验收")==set(full.split()),"missing full acceptance suite")
        ensure(len(result["soak"])>=2 and len({r["file"] for r in result["soak"]})==len(result["soak"]),"final soak missing")
        ensure({"replay537","compat-dev","compat-holdout","compat-session","directparts","readingperf","wordbreaks","fragments","journals","citations","components","transfer","localparts","transfer-python","paired-mozilla","paired-hy3","installer","bundle","accuracy","soak","articlehyfull","patentpdf","patenthy","switchfast","flores-hy3","flores-mozilla"}<={r["name"] for r in suites},"missing release checks")
        from SourceBundle import comparable_program
        source_log=read(cache/"source-distribution.log")
        ensure("PASS clean build" in source_log,"clean build missing")
        normalized=comparable_program((repo.parent/(prefix+"-Windows")/"QuickGloss.exe").read_bytes())
        ensure("PASS normalized executable SHA-256 "+normalized in source_log,"recompiled application check failed")
        result["normalized_program"]=normalized
        for label,filename in (("compact","-Compact.exe"),("portable",".zip"),("upgrade","-Upgrade.exe")):
            ensure(sha(repo.parent/(prefix+"-Windows"+filename))==result["files"][label]["sha256"],"package changed "+label)
        result["source_sha256"]=sha(repo.parent/(prefix+"-Source.zip"))
        archive.write("checks/clean-build.txt",safe_text("\n".join(
            line for line in read(cache/"source-distribution.log").splitlines()
            if line.startswith(("QuickGloss-1.40.0-Source.zip ","PASS clean build","PASS normalized executable","Downloading ","Built QuickGloss")))+"\n"))
    result["ocr_storage"]=ocr_storage(archive,options.artifacts,preview)
    log=cache/"filters-62.log"
    if not preview or log.exists():
        checks_ok=[r[5:] for r in read(log).splitlines() if r.startswith("PASS ")]
        ensure(len(checks_ok)==22 and "overlapping operands and arbitrary bytes" in checks_ok,"incomplete installer decoder checks")
        archive.add("checks/installer-filters.log",log)
        result["decoder"]=checks_ok
    profile_group={"trial12":"profile-check-49b","trial13":"profile-check-61","trial14":"profile-check-62"}.get(options.artifacts,"profile-final") if preview else "profile-final"
    profiles=cache/profile_group/"profile-roundtrip.json"
    if profiles.is_file() or not preview:
        data=json.loads(read(profiles))
        ensure(data["profiles"]==36 and len(data["checks"])==18 and
               all(sum(s.startswith("PASS "+phase+" ") for s in data["checks"])==6 for phase in ("write","upgrade","rollback")) and
               data["baseline"]=="0922eb56ca8d267191136041d3b1d1f9c39f81c7dc00a453a627f972825fec7e" and
               data["prior"]=="051652b48c9f54d15095a6e6af0dc752e9f5a6b04d196851c1060df86207a7c1" and
               data["archive"]==result["files"]["portable"]["sha256"] and data["test"]==sha(src/"Setup"/"ProfileChecks.cs"),
               "profile evidence missing or inconsistent")
        if not preview:ensure(data["current"]==sha(repo.parent/(prefix+"-Windows")/"QuickGloss.exe"),"profile test used a different executable")
        archive.add("checks/profile-roundtrip.json",profiles)
        result["profiles"]=data
    models=cache/"model-size-78"/"model-storage.json"
    if models.is_file() or not preview:
        rows=json.loads(read(models))
        ensure([r["language"] for r in rows]==["en-zh","zh-en"],"model storage results missing")
        output=read(cache/(options.artifacts+".log"))
        for r in rows:
            name="Resources/Mozilla/"+r["language"]+"-model.bin"
            ensure(len(r["checks"])==9 and all(line.startswith("PASS ") for line in r["checks"]) and
                   r["ordinary"]-r["grouped"]==r["saved"]>0 and
                   (repo/name).stat().st_size==r["original"] and sha(repo/name)==r["sha"],"model bytes changed")
            if not preview:ensure("Byte-exact weights "+name+" "+str(r["original"])+" "+str(r["grouped"]) in output,
                                  "confirmation of grouped storage missing")
        archive.add("checks/model-storage.json",models)
        result["storage"]=rows
        result["modelComparison"]=model_extraction(archive,rows)
    dictionary=cache/"db-size-74"/"dictionary-storage.json"
    if dictionary.is_file() or not preview:
        rows=json.loads(read(dictionary))
        ensure(len(rows)==8 and rows[0]["name"]=="synthetic" and rows[0]["primary"]>0,"missing index edge tests")
        ensure(len({r["name"] for r in rows})==8 and all(
            r["checks"][0]=="PASS all bytes identical" and len(r["checks"])>=10 and
            all(line.startswith("PASS ") for line in r["checks"]) for r in rows),"incomplete dictionary decoder checks")
        output=read(cache/(options.artifacts+".log"))
        for r in rows[1:]:
            item="Resources/Packs/QuickGloss-"+r["name"]
            with ZipFile(repo/(item[:-3]+".zip")) as pack:
                raw=pack.read(r["name"])
            ensure(len(raw)==r["original"] and hashlib.sha256(raw).hexdigest()==r["sha"] and
                   r["before"]-r["after"]==r["saved"]>0 and 0<=r["reverse"]<=r["primary"],
                   "dictionary source changed")
            if not preview:ensure(re.search("Lossless prefilter "+re.escape(item)+r" \d+ "+str(r["after"])+r"\b",output),
                                  "final dictionary encoding missing from build")
        archive.add("checks/dictionary-storage.json",dictionary)
        result["dictionary_storage"]=rows
    result["suites"]=suites
    # This development run completed its application assertions but the
    # original batch file was edited while the command interpreter was
    # reading it. Retain the exit code. It is not a passing release suite.
    early=cache/"hour2"
    result["development"]=records(early/"suite.jsonl")[0]
    result["interrupted"]=interrupted_stability(archive)
    archive.add("stability/early-suite.jsonl",early/"suite.jsonl")
    archive.add("stability/early-run.log",early/"soak.log")
    # An HTML report or evidence ZIP may be read without the program next to it.
    notices=repo/"Resources/Notices"
    for name,source in (("LICENSE",repo/"LICENSE"),("ThirdParty.txt",repo/"ThirdParty.txt"),
                        ("versions/bridge/LICENSE",src/"bridge/LICENSE"),
                        ("versions/sources.json",src/"Offline.lock.json")):
        archive.add(name,source)
    for name in ("ecdict.license","opencc.txt","mpl.txt"):
        archive.add("versions/"+name,notices/name)
    result["notices"]={"app":read(repo/"LICENSE"),"dictionary":read(notices/"ecdict.license"),
                       "sources":read(src/"Resources.md"),"others":read(repo/"ThirdParty.txt"),
                       "corpora":{k:read(cache/f) for k,f in (
                           ("CDC","mmwr/ATTRIBUTION.txt"),("BioWMT","biowmt/ATTRIBUTION.txt"),
                           ("FLORES","flores/ATTRIBUTION.txt"),("FLORES dev","flores/ATTRIBUTION-dev.txt"))
                                  if (cache/f).is_file()}}
    archive.write("summary.json",dump({k:v for k,v in result.items() if k not in {"raw","blind","suites","visuals"}}))
    for file in ("Catalog.json","BaseAssets.json","Babel.lock.json","Babel.notices.md","Resources.md"):
        archive.add("versions/"+file,src/file)
    archive.add("checks/packages.json",cache/verify/"artifacts.json")
    archive.add("checks/cooldown.log",cache/"cooldown.log")
    archive.add("checks/cooldownhy.log",cache/"cooldownhy.log")
    for i in range(1,6):
        archive.add(f"checks/startup-{i}.txt",cache/(options.start+"-"+str(i))/"startup.log")
    archive.write("README.txt",read(src/"Evidence.md"))
    archive.write("report-data.json",dump(result))
    return result

def restore(archive):
    with ZipFile(archive) as z:
        ensure(z.testzip() is None and len(z.namelist())==len(set(z.namelist())),"invalid data archive")
        listing=z.read("SHA256SUMS.txt").decode("utf-8").splitlines()
        known={row.split("  ",1)[1]:row.split("  ",1)[0] for row in listing}
        ensure(set(known)==set(z.namelist())-{"SHA256SUMS.txt"},"member list changed")
        for name,value in known.items():
            ensure(hashlib.sha256(z.read(name)).hexdigest()==value,"hash mismatch "+name)
        data=json.loads(z.read("report-data.json"))
        ensure(data["version"]==version,"use the matching report generator")
        validate_images(data,known)
        return data

def render(data,dest):
    html=read(src/"Report.html")
    ensure(all(html.count("<!--"+key+"-->")==1 for key in ("STYLE","SCRIPT","DATA")),"template markers")
    # Encode HTML-sensitive characters, including closing script tags. The
    # front end uses DOM text nodes for every answer, prompt and file name.
    doc=safe_text(dump(data)).replace("<",r"\u003c").replace(">",r"\u003e").replace("&",r"\u0026")
    script=read(src/"Report.js")
    ensure(script.count("/*READING-COMPARISON*/")==1,"missing reading report marker")
    script=script.replace("/*READING-COMPARISON*/",read(src/"ReadingReport.js"))
    html=html.replace("<!--STYLE-->",read(src/"Report.css")).replace("<!--SCRIPT-->",script).replace("<!--DATA-->",doc)
    html=html.replace("<!--LOGO-->",base64.b64encode((repo/"docs"/"images"/"logo.png").read_bytes()).decode("ascii"))
    dest.write_text(html,encoding="utf-8",newline="\n")

def publish(file,destination,preview):
    target=destination/file.name
    if target.exists() and not preview and sha(target)!=sha(file):raise FileExistsError(str(target))
    file.replace(target)
    info=sha(target)+"  "+target.name+"\n"
    Path(str(target)+".sha256").write_text(info,encoding="ascii")
    print(target.name,target.stat().st_size,info.split()[0],flush=True)

def main():
    p=argparse.ArgumentParser(description=__doc__)
    mode=p.add_mutually_exclusive_group(required=True)
    mode.add_argument("--from-zip",type=Path)
    mode.add_argument("--build",action="store_true")
    p.add_argument("--output",type=Path)
    p.add_argument("--preview",action="store_true")
    p.add_argument("--suite",default="acceptance-101")
    p.add_argument("--media",default="media-105")
    p.add_argument("--journals",default="journal-final")
    p.add_argument("--fragments",default="fragments-47")
    p.add_argument("--artifacts",default="distribution")
    p.add_argument("--start",default="cold-74")
    p.add_argument("--blind",default="blind-74")
    p.add_argument("--installer",default="setup-final")
    p.add_argument("--update",default="update-final")
    p.add_argument("--upgrade-ui",default="upgrade-ui-final")
    p.add_argument("--deps",default="component-final")
    p.add_argument("--local-parts",default="cache-105")
    p.add_argument("--wire",action="append",default=[])
    p.add_argument("--medical",default="medical-28")
    p.add_argument("--compat",default="compat-49c")
    p.add_argument("--quality",default="quality-74")
    p.add_argument("--endurance",default="hour-74")
    p.add_argument("--navigation",default="navigation-101")
    p.add_argument("--longdoc",default="longdoc-101")
    p.add_argument("--citations",default="reader-48")
    p.add_argument("--fast-patents",default="patent-101")
    p.add_argument("--switch",default="switch-74")
    p.add_argument("--scan",default="scan-101")
    p.add_argument("--reference-layout",default="references-101")
    p.add_argument("--reference-output",default="render-reference-101")
    p.add_argument("--forms",default="forms-101")
    p.add_argument("--columns",default="columns-101")
    p.add_argument("--patents",default="balanced-patents-101")
    p.add_argument("--external",default="external")
    p.add_argument("--external-final",default="external-27")
    p.add_argument("--soak",nargs="+")
    a=p.parse_args()
    destination=a.output or (cache/"preview" if a.preview else repo.parent)
    destination.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=destination,prefix="report-") as tmp:
        tmp=Path(tmp)
        if a.build:
            path=tmp/(prefix+"-TestData.zip")
            ar=Archive(path)
            try: data=payload(ar,a)
            finally: ar.close()
            ensure(restore(path)==data,"roundtrip report data mismatch")
        else:
            data=restore(a.from_zip)
        target=tmp/(prefix+"-Validation.html")
        render(data,target)
        print("local",len(data["raw"]["accuracy"]),"recorded API responses",data["api"]["count"],
              "checks",sum(r["checks"] for r in data["suites"]),"suites",len(data["suites"]))
        if a.build:publish(path,destination,a.preview)
        publish(target,destination,a.preview)
if __name__=="__main__":main()

