"""Re-run a fixed 537-word passage with both local engines. Uses no API.

Prepare the two test models as described in BUILD-OFFLINE.md.
  python source/Replay537.py --round a
  python source/Replay537.py --round b --against a
  python source/Replay537.py --round own-a --sample path/to/537.txt
Inputs, prompts, translations, timings and the comparison stay under source/lib/140.
"""
import argparse
import hashlib
from html import escape as esc
import json
import math
import os
from pathlib import Path
import platform
import re
from statistics import median
from CheckBuild import check
from Report import cache, compare, dump, ensure, read, safe_text, sha, src, version

engines={"mozilla":"极速","hy3":"均衡"}
def folder(name):
    ensure(re.fullmatch("[A-Za-z0-9_-]{1,40}",name),"Use 1 to 40 ASCII letters, digits, underscores or hyphens")
    return cache/("replay537-"+name)

def plain(path):
    ensure(path.is_file() and path.stat().st_size<=120000,"Choose a small UTF-8 text file")
    sample=safe_text(read(path).strip())
    ensure(0<len(sample)<=30000 and len(sample.split())==537 and "\0" not in sample,
           "Expected exactly 537 whitespace-delimited words")
    return sample

def identity(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()

def environment():
    cpu=platform.processor()
    if os.name=="nt":
        import winreg
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,r"HARDWARE\DESCRIPTION\System\CentralProcessor\0") as k:
            cpu=winreg.QueryValueEx(k,"ProcessorNameString")[0].strip()
    fixed=["Build.cmd","BaseAssets.json","Catalog.json","Expressions.tsv","DictionaryErrata.tsv","WordSenses.tsv","Mainland.tsv"]
    paths=sorted([*src.glob("*.cs"),*(src/n for n in fixed)])
    models={item["Id"]:item["Hash"] for p in ["BaseAssets.json","Catalog.json"]
            for item in json.loads(read(src/p)) if item["Id"] in {"mozilla","cpu","hy3"}}
    return dict(version=version,os=platform.platform(),processor=cpu,logical=os.cpu_count(),models=models,
                source_manifest=identity(dump({f.name:sha(f) for f in paths})),base_assets=sha(src/"BaseAssets.json"))

def inspect_run(root,expected):
    info=json.loads(read(root/"run.json"))
    ensure(info["sha256"]==expected==sha(root/"input.txt") and info["format"]==1,"Only the same passage can be compared")
    ensure(1<=info["count"]<=7,"Unexpected number of repetitions")
    for name in ["suite.jsonl","replay537.jsonl","replay537.log","replay537-lookup.json"]:
        ensure(info["files"][name]==sha(root/name),"A recorded file has changed")
    test=json.loads(read(root/"suite.jsonl"))
    ensure(test["name"]=="replay537" and test["code"]==0 and
           "PASS both local modes isolated from API transport" in read(root/"replay537.log"),"Missing offline test")
    sample=plain(root/"input.txt")
    rows=[json.loads(x) for x in read(root/"replay537.jsonl").split("\n") if x]
    selected={}
    count=info["count"]
    ensure(len(rows)==2*(count+1),"Missing fixed-sample output")
    for engine in engines:
        group=[x for x in rows if x["engine"]==engine]
        ensure(len(group)==count+1 and group[0]["cold"] and group[0]["id"]=="warm","Missing separate warm-up")
        for n,r in enumerate(group[1:],1):
            ensure(r["id"]=="sample-"+str(n) and r["source"]==sample and not r["cold"] and
                   0<=r["first_ms"]<=r["ms"] and math.isfinite(r["ms"]) and
                   len(r["prompts"])==len(r["model_outputs"])>0 and r["answer"].strip(),
                   "Unexpected passage, time or output")
        selected[engine]=group
    return dict(name=root.name,info=info,rows=selected)

def panel(data):
    return "<pre>"+esc(data if isinstance(data,str) else json.dumps(data,ensure_ascii=False,indent=2))+"</pre>"

def section(title,content):
    return "<details><summary>"+esc(title)+"</summary>"+content+"</details>"

def table(head,items):
    def cells(tag,fields):
        return "<tr>"+"".join("<"+tag+">"+esc(str(x))+"</"+tag+">" for x in fields)+"</tr>"
    return '<div class="scroll"><table><thead>'+cells("th",head)+"</thead><tbody>"+"".join(cells("td",row) for row in items)+"</tbody></table></div>"

def render(records,sample):
    expected=identity(sample)
    own="随源码提供的自编回归样本" if expected==identity(plain(src/"Regression537.txt")) else "本机指定的复测样本"
    ensure(all(r["info"]["sha256"]==expected for r in records),"Input mismatch")
    header="""<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>QuickGloss · 537 词本地复测</title>
<style>
*{box-sizing:border-box}body{margin:28px auto;padding:0 16px 80px;max-width:1080px;background:#fcf9f4;color:#362a20;font:15px/1.7 'Segoe UI','Microsoft YaHei',sans-serif;overflow-wrap:anywhere}
article{margin:16px 0;padding:18px 22px;border:1px solid #ece1d4;border-radius:16px;background:white}h1,h2{line-height:1.4;margin:.45em 0}h1{font-size:28px}h2{font-size:19px}p{margin:8px 0}
b,summary{color:#9b420d}summary{cursor:pointer;padding:8px 0}pre{white-space:pre-wrap;overflow-wrap:anywhere;margin:0;background:#fcf9f4;padding:12px;border-radius:8px;font:14px/1.65 'Segoe UI','Microsoft YaHei',sans-serif}code{font:13px Consolas,monospace}
.scroll{overflow:auto}table{border-collapse:collapse;width:100%;white-space:nowrap;font-variant-numeric:tabular-nums}td,th{text-align:right;padding:8px 10px;border-bottom:1px solid #ece1d4}td:first-child,th:first-child{text-align:left}th{background:#fff3e6}
.bar{background:#f3ece1;border-radius:6px;margin:6px 0 12px;height:12px}.bar i{display:block;background:#cd611c;height:100%;border-radius:6px}.bar i.hy3{background:#187267}
</style><main><b>QuickGloss　/　离线回归</b><h1>同一篇 537 词的本地翻译</h1>"""
    out=[header,"<p>"+own+"　·　两档分别预热　·　零云端请求</p><code>SHA-256　"+expected+"</code>",
         section("展开原文",panel(sample)),
         "<article><h2>整篇翻译用时</h2><p>每次测试先译一个独立短句。计时从该篇第一次提交到最后一段处理完，包含分段翻译与本机校验。预热时间单列。首段为第一次回传非空内容。</p>"]
    rows=[]
    for rec in records:
        for e in engines:
            group=rec["rows"][e]
            times=group[1:]
            elapsed=median(x["ms"] for x in times)/1000
            first=median(x["first_ms"] for x in times)
            peak=max(x["peak_bytes"] for x in times)/1048576
            rows.append([rec["name"],engines[e],len(times),round(group[0]["ms"]),round(first),round(elapsed,3),round(peak,1)])
    out.append(table(["轮次","档位","次数","预热 ms","首段中位 ms","整篇中位 s","进程峰值 MiB"],rows))
    top=max(max(x[-2] for x in rows),.001)
    for name,label,_,_,_,value,_ in rows:
        color="hy3" if label==engines["hy3"] else "mozilla"
        out.append(f'<p>{esc(name)}　{label}　<b>{value:.3f} s</b></p><div class="bar"><i class="{color}" style="width:{value/top*100:.4f}%"></i></div>')
    out.append("<p>每一轮均写明机器、版本、资源及源码摘要。输入相同也可能有硬件与后台负载差异。</p></article>")
    for rec in records:
        out.append("<article><h2>"+esc(rec["name"])+"</h2>"+section("版本、设备与摘要",panel(rec["info"])))
        metrics=[]
        groups=[]
        for e,label in engines.items():
            for j,item in enumerate(rec["rows"][e][1:],1):
                n,total,extra,u,units,more=compare(sample,item["answer"])
                title=label+" · 第 "+str(j)+" 次"
                metrics.append([title,round(item["first_ms"]),round(item["ms"]),f"{n}/{total}",extra,f"{u}/{units}",more,item.get("review") or "—"])
                groups.append(section(title+"　译文与原始记录",panel(item["answer"])+section("原始请求、回复与指标",panel(item))))
        out.append(table(["档位与次数","首段 ms","整篇 ms","数字","额外数字","单位","额外单位","核对提示"],metrics))
        out.append("<p>按出现次数统计可识别的数字和单位。未检查正负号、组别、因果、否定与结论，数值相同也可能错译。请对照原文核实。</p>")
        out.extend(groups)
        out.append("</article>")
    out.append("</main></html>\n")
    return "".join(out)

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--round",required=True,help="new local run identifier")
    ap.add_argument("--sample",type=Path,default=src/"Regression537.txt")
    ap.add_argument("--against",help="previous run identifier, same input required")
    ap.add_argument("--repeat",type=int,choices=range(1,8),default=3)
    args=ap.parse_args()
    target=folder(args.round)
    if target.exists():ap.error("Choose an unused round name")
    sample=plain(args.sample)
    key=identity(sample)
    previous=[inspect_run(folder(args.against),key)] if args.against else []
    info=environment()
    target.mkdir(parents=True)
    (target/"input.txt").write_bytes(sample.encode("utf-8"))
    print("SHA-256",key,flush=True)
    if check("replay537",target,env={"QG_REPLAY_NAME":target.name,"QG_REPLAY_COUNT":str(args.repeat),"QG_REPLAY_SHA":key}):
        raise SystemExit("See the test log in "+target.name)
    ensure(info==environment(),"Source or environment changed during the run")
    checks={name:sha(target/name) for name in ["suite.jsonl","replay537.jsonl","replay537.log","replay537-lookup.json"]}
    payload=dict(format=1,sha256=key,count=args.repeat,files=checks,environment=info)
    (target/"run.json").write_text(dump(payload)+"\n",encoding="utf-8",newline="\n")
    current=inspect_run(target,key)
    report=target/"index.html"
    report.write_text(render([*previous,current],sample),encoding="utf-8",newline="\n")
    print("Verified",2*args.repeat,"translations,",2,"warm-ups and",len(previous),"baseline")
    print(report)
if __name__=="__main__":main()
