"""Cross-check a complete local delivery. No network, registry or installer actions."""
from pathlib import Path
from zipfile import ZipFile,Path as Member
import argparse,hashlib,tempfile
from Report import prefix,version,restore,render,sha,ensure,read

def file_set(root):
    win=prefix+"-Windows"
    return {k:root/name for k,name in [
        ("upgrade",win+"-Upgrade.exe"),("compact",win+"-Compact.exe"),("portable",win+".zip"),
        ("source",prefix+"-Source.zip"),("report",prefix+"-Validation.html"),("data",prefix+"-TestData.zip")]}

def match_zip(path,folder):
    with ZipFile(path) as z:
        files=z.namelist()
        ensure(len(files)==len(set(v.casefold() for v in files)) and "QuickGloss.exe" in files,"duplicate or missing file")
        for name in files:
            ensure("\\" not in name and ":" not in name and
                all(v and v not in (".","..") for v in name.split("/")),"invalid package member")
            installed=folder/name
            ensure(installed.resolve().is_relative_to(folder.resolve()),"unmatched folder")
            ensure(installed.is_file() and installed.stat().st_size==z.getinfo(name).file_size,"missing file "+name)
            with z.open(name) as f:ensure(hashlib.file_digest(f,"sha256").hexdigest()==sha(installed),"changed "+name)
        return len(files)

def check_links(z,documents):
    """Check local Markdown targets relative to each document inside its ZIP."""
    from urllib.parse import unquote,urlsplit
    import posixpath,re
    files=set(z.namelist())
    count=0
    for name in documents:
        contents=z.read(name).decode("utf-8-sig")
        for dest in re.findall(r"\[[^\]\r\n]*\]\(([^)\r\n]+)\)",contents):
            address=urlsplit(dest)
            if address.scheme or address.netloc or not address.path:continue
            path=posixpath.normpath(posixpath.join(posixpath.dirname(name),unquote(address.path)))
            ensure(path in files and not path.startswith(("../","/")),"missing local link in "+name+": "+dest)
            count+=1
    return count

def verify_specialty(data,source,reported):
    """Replay from the ZIP without extracting or running any file in it."""
    import json
    from SpecialtyAudit import collect
    for archive in (data,source):
        names=archive.namelist()
        ensure(len(names)==len(set(name.casefold() for name in names)),"ambiguous archive entry")
    for n in ("SpecialtyRuns.json","SpecialtyCases.tsv","SpecialtyCounts.tsv"):
        ensure(data.read("cases/"+n)==source.read("source/"+n),"different test inputs: "+n)
    plan=json.loads(data.read("cases/SpecialtyRuns.json"))
    for n,digest in plan["current"].items():
        ensure(Path(n).name==n and hashlib.sha256(source.read("source/"+n)).hexdigest()==digest,
               "source file not from the measured version: "+n)
    replayed=collect(directory=Member(data))
    ensure(replayed==reported,"terminology table differs from the original model output")
    return len(replayed["entries"])

def verify(root):
    bundle=file_set(root)
    digests={}
    for key,path in bundle.items():
        digest=sha(path)
        ensure(read(Path(str(path)+".sha256")).strip()==digest+"  "+path.name,"mismatched digest for "+path.name)
        digests[key]=digest
    data=restore(bundle["data"])
    ensure(not data["preview"] and data["version"]==version,"not a final release")
    for key in ("upgrade","compact","portable"):
        info=data["files"][key]
        ensure(info["sha256"]==digests[key] and info["bytes"]==bundle[key].stat().st_size,"report mismatch "+key)
    ensure(digests["source"]==data["source_sha256"],"source digest differs from report")
    with ZipFile(bundle["source"]) as z:
        ensure(z.testzip() is None and "source/Build.cmd" in z.namelist(),"source archive")
        for item in data["visuals"]["windows"].values():
            ensure(hashlib.sha256(z.read(item["source"])).hexdigest()==item["sha"],"source UI image differs")
        for name in ("Report.py","StartGuide.html","StartGuide.py","CloudReview.tsv","CloudAudit.py","FormulaCases.tsv","FormulaMore.tsv","FormulaImages.tsv","FormulaReview.tsv","RetainedRuns.json","FormulaTrials.cs","FormulaAudit.py","FormulaRuns.json","Report.html","Report.css","Report.js","ReadingReport.js","ReadingStudy.py","ReadingCredits.json","ReadingReview.json","ReadingCases.py","ReadingControls.py","ReadingScore.py","ReadingSpeed.py","ReadingReplay.py","PaperMetrics.py","PaperTrials.cs","ReaderReplay.cs","ReadingCorpus.py","ReadingPapers.json","ReadingRuns.json","DesktopRecords.json","DesktopRecords.py","SpecialtyAudit.py","SpecialtyRuns.json","VerifyDelivery.py","IndexAudit.py","IndexTrials.cs","LocalReview.html","LocalReview.js","LocalReview.py","NavigationChecks.py","SymbolChecks.py","NumericSymbols.cs","SymbolUnits.tsv","bridge/layout_only.py","CopyChecks.py","bridge/check_order.py","bridge/check_navigation.py","bridge/pdf_stdio.py"):
            ensure(z.read("source/"+name)==(Path(__file__).resolve().parent/name).read_bytes(),"report template mismatch")
        n=check_links(z,("README.md",f"RELEASE-{version}.md","source/Resources.md","source/bridge/README.md",
                         "source/BUILD-OFFLINE.md","source/Babel.notices.md","source/Evidence.md"))
    with ZipFile(bundle["portable"]) as z:
        n+=check_links(z,(f"RELEASE-{version}.md","Resources/Notices/README.md","Resources/Notices/Babel.notices.md",
                          "Resources/BabelBridge/README.md"))
    print("PASS verified",n,"local help and license links")
    from DesktopRecords import replay as desktop_replay
    with ZipFile(bundle["data"]) as z:
        import json
        flow=json.loads(z.read("checks/scan-copy.json"))
        from NavigationChecks import verify as verify_navigation
        navigation=verify_navigation(json.loads(z.read("checks/navigation.json")),data["documents"])
        ensure(navigation==data["navigation"] and navigation["adapter"]==flow["controls"]["adapter"],
               "link and outline controls do not match the measured PDF adapter")
        from SymbolChecks import verify as verify_symbols, verify_papers
        symbols=verify_symbols(z.read,navigation["adapter"])
        ensure(json.loads(z.read("checks/numeric-symbols.json"))==symbols==data["symbols"],
               "numeric symbol evidence differs")
        verify_papers(data["documents"])
        details=[d["copy_order"]for job in data["documents"]for d in job["documents"]if "copy_order"in d]
        ensure(flow==dict(controls=data["copyChecks"],comparisons=details) and len(details)==4,"copy records differ")
        with ZipFile(bundle["portable"]) as application:
            ensure(hashlib.sha256(application.read("Resources/BabelBridge/pdf_stdio.py")).hexdigest()==flow["controls"]["adapter"],
                   "measured scan adapter is not in the portable package")
        docs=check_links(z,("versions/Resources.md","versions/Babel.notices.md"))
        for k,name in (("app","LICENSE"),("dictionary","versions/ecdict.license"),
                       ("sources","versions/Resources.md"),("others","ThirdParty.txt")):
            ensure(z.read(name).decode("utf-8-sig").splitlines()==data["notices"][k].splitlines(),
                   "standalone notice differs: "+name)
        for k,f in (("CDC","mmwr"),("FLORES","flores"),("BioWMT","clinical-pairs"),("FLORES dev","wordbreaks")):
            name="checks/"+f+"-attribution.txt"
            ensure(z.read(name).decode("utf-8-sig").splitlines()==data["notices"]["corpora"][k].splitlines(),
                   "missing dataset attribution: "+name)
        with ZipFile(bundle["portable"]) as win:
            for name in ("LICENSE","ThirdParty.txt","Resources/BabelBridge/LICENSE",
                         "Resources/Notices/ecdict.license","Resources/Notices/opencc.txt",
                         "Resources/Notices/mpl.txt","Resources/Notices/sources.json"):
                other=name.replace("Resources/Notices/","versions/").replace("Resources/BabelBridge/","versions/bridge/")
                ensure(z.read(other)==win.read(name),"inconsistent bundled notice: "+name)
        print("PASS embedded notices, corpus attribution and",docs,"local evidence links")
        from ReadingStudy import replay as reading_replay
        with ZipFile(bundle["source"]) as code:
            for title in ("ReadingRuns.json","ReadingCredits.json","ReadingPapers.json","ReadingReview.json"):
                ensure(code.read("source/"+title)==z.read("reading/"+title),"reading source mismatch "+title)
        reading=reading_replay(z.read)
        ensure(reading==data["reading_study"],"paper study differs from per-row evidence")
        ensure(reading["billing"]["reserved"]*.0055+data["api"]["usd"]<20,"translation test budget")
        print("PASS checked",len(reading["after"]),"reading inputs and",len(reading["examples"]),"three-tier examples")
        count=desktop_replay(z,data["desktop"])
        print("PASS replayed",count,"desktop selection events")
        with ZipFile(bundle["source"]) as code:
            ensure(code.read("source/RetainedRuns.json")==z.read("cases/RetainedRuns.json"),"different local prompt experiment manifest")
            diagnostic=json.loads(z.read("cases/RetainedRuns.json"))
            for section,folder in (("external","flores"),("medical","biowmt")):
                tests=data[section]["release"]["diagnostic"]
                ensure(tests["id"]==diagnostic["samples"][folder]["id"] and
                       [(u["n"],u["digest"]) for u in tests["groups"]]==
                       [(len(g["variants"]),g["sha256"])for g in diagnostic["groups"]] and
                       all("requests"not in u and 0<=u["han"]<=u["n"] for u in tests["groups"]),
                       "different local prompt checks")
            from FormulaAudit import collect as formula_audit,summary as formula_summary
            for name in ("FormulaRuns.json","FormulaCases.tsv","FormulaMore.tsv","FormulaImages.tsv","FormulaReview.tsv"):
                ensure(code.read("source/"+name)==z.read("cases/"+name),"different PDF sample files")
            for name,digest in json.loads(z.read("cases/FormulaRuns.json"))["source"].items():
                ensure(Path(name).name==name and hashlib.sha256(code.read("source/"+name)).hexdigest()==digest,
                       "different PDF version: "+name)
            study=formula_audit(directory=Member(z))
            ensure(study==data["formulaStudy"] and json.loads(z.read("checks/formula-summary.json"))==
                   formula_summary(study),"different PDF sentence results")
            print("PASS replayed",len(study["entries"]),"pairs of marked sentences")
            from CloudAudit import audit as cloud_audit,controls as cloud_controls
            ensure(z.read("cases/CloudReview.tsv")==code.read("source/CloudReview.tsv"),"different OpenAI review tables")
            raw,notes,comparisons=cloud_audit(Member(z),data)
            print("PASS replayed",comparisons["responses"],"OpenAI replies and",cloud_controls(raw,notes),"negative controls")
            n=verify_specialty(z,code,data["specialty"])
            print("PASS replayed",n,"terminology and instruction cases")
            from IndexAudit import collect as recheck_timings,read as timing_file
            timings=recheck_timings(Member(z))
            ensure(timings==data["indexTiming"],"lookup timings in report do not match")
            evidence=timing_file(Member(z)/"checks/index-plan.json")
            for name,digest in evidence["source"].items():
                ensure(hashlib.sha256(code.read("source/"+name)).hexdigest()==digest,
                       "program source differs from timing test: "+name)
            print("PASS recomputed",timings["queries"],"individual dictionary timings")
    count=match_zip(bundle["portable"],bundle["portable"].with_suffix(""))
    ensure(data["files"]["portable"]["entries"]==count,"release member count changed")
    with tempfile.TemporaryDirectory() as tmp:
        replay=Path(tmp)/"Validation.html"
        render(data,replay)
        ensure(sha(replay)==digests["report"],"report does not reproduce")
    print("PASS verified six deliveries, report replay, checksums, program and",count,"installed files")
    return data,digests

def local_symbol_links(home, data, pdf_link):
    """Attach only local, checked lab fixtures to the private reading guide."""
    rows = ["","自制样页可对照检查带分数、科学计数法和上下标。初测组另附修订前的输出，只用于比较显示错误。",""]
    runs = data["symbols"]["runs"]
    for key,title in (("initial","初测组"),("extra","追加组"),("replication","复核组")):
        group = [r for r in runs if r["group"]==key and r["phase"]=="current"]
        ensure(len(group)==2 and {r["engine"] for r in group}=={"mozilla","hy3"},"missing local fixture")
        folder = home/"140"/group[0]["run"]
        links = [pdf_link("原文",folder/"numeric-symbols.pdf",group[0]["pdf"])]
        for r in group:
            ensure(r["pdf"]==group[0]["pdf"] and r["run"]==group[0]["run"],"mismatched test input")
            engine = "极速" if r["engine"]=="mozilla" else "均衡"
            links.append(pdf_link(engine+"双语",folder/r["engine"]/"numeric-symbols · 双语对照.pdf",r["dual"]))
        rows.append("- "+title+"（"+str(len(group[0]["rows"]))+" 行）　"+" · ".join(links))
        if key=="initial":
            prior = [r for r in runs if r["group"]==key and r["phase"]=="old"]
            ensure(len(prior)==2 and all(r["pdf"]==group[0]["pdf"] for r in prior),"missing original symbol trial")
            prior_links = [pdf_link("原极速" if r["engine"]=="mozilla" else "原均衡",
                            home/"140"/r["run"]/r["engine"]/"numeric-symbols · 双语对照.pdf",r["dual"]) for r in prior]
            rows.append("- 修订前的初测组（含错误）　"+" · ".join(prior_links))
    return rows


def local_samples(root,data):
    """Link only the public inputs and matching test outputs from this checkout.
    None of the article texts, translated pages or developer paths go in the ZIP.
    """
    import json,re
    from urllib.parse import quote
    src=Path(__file__).resolve().parent
    home=src/"lib"
    traces=home/"140"/"results"
    fixtures=json.loads(read(src/"PaperFixtures.json"))
    names={"compbiol":"PLOS Computational Biology","plosbio":"PLOS Biology",
           "frontiers":"Frontiers in Immunology","attention":"Attention Is All You Need",
           "US20190162215A1":"美国专利申请 US20190162215A1","US4869529":"美国专利 US4869529"}
    jobs={"articlepdf":"论文 · 极速","articlehyfull":"论文 · 均衡",
          "patentpdf":"专利 · 极速","patenthy":"专利 · 均衡"}
    def pdf_link(caption,path,digest):
        resolved=path.resolve(strict=True)
        ensure(resolved.is_relative_to(root) and resolved.is_relative_to(home) and
               sha(resolved)==digest,"local test file moved or changed")
        return "["+caption+"]("+quote(resolved.relative_to(root).as_posix())+")"
    runs={}
    items={}
    for task in data["documents"]:
        label=task["label"]
        if label not in jobs:continue
        info=task["fragments"]
        ensure(info["positions_sha"] and info["raw_sha"],"need both raw and layout traces")
        files=[p.parent for p in traces.glob(label+"-????????-??????/positions.jsonl")
               if re.fullmatch(label+r"-\d{8}-\d{6}",p.parent.name)
               and p.resolve().is_relative_to(traces) and sha(p)==info["positions_sha"]
               and sha(p.with_name("raw-model.jsonl"))==info["raw_sha"]
               and sha(p.with_name("review.jsonl"))==info["hash"]]
        ensure(files,"missing local output for "+label)
        folder=next((f for f in sorted(files,reverse=True)
                    if all(doc["name"] in names and (f/(doc["name"]+" · 译文.pdf")).is_file() and
                    sha(f/(doc["name"]+" · 译文.pdf"))==doc["single"]["sha"] for doc in task["documents"])),None)
        ensure(folder,"local PDF output differs from report")
        runs[label]=[pdf_link(s,folder/file,info[key]) for s,file,key in
            (("模型回复","raw-model.jsonl","raw_sha"),("段落核对","review.jsonl","hash"),("布局标记","positions.jsonl","positions_sha"))]
        for doc in task["documents"]:
            key=doc["name"]
            ensure(key in names,"unexpected local sample")
            papers=items.setdefault(key,dict(pages=doc["pages"]))
            ensure(papers["pages"]==doc["pages"],"inconsistent local page count")
            pair=pdf_link("双语",folder/(key+" · 双语对照.pdf"),doc["dual"]["sha"])
            mono=pdf_link("译文",folder/(key+" · 译文.pdf"),doc["single"]["sha"])
            papers[label]=pair+" · "+mono
    ensure(set(runs)==set(jobs) and set(items)==set(names),"incomplete sample directory")
    rows=["## 这台电脑的 PDF 实测样本","",
          "以下链接指向本机开发目录中的测试文件。已与报告逐份校验。移动缓存或单独复制本清单后，链接可能失效。论文、专利和相应机器译文仅供本机核对，未放入安装包和测试数据包。","",
          "| 文献或专利 | 页数 | 均衡 | 极速 |","| --- | ---: | --- | --- |"]
    for key,caption in names.items():
        doc=items[key]
        a,b=("patenthy","patentpdf") if key.startswith("US") else ("articlehyfull","articlepdf")
        original=pdf_link(caption,home/"130"/"names5"/(key+".pdf"),fixtures[key]["sha256"])
        rows.append(f'| {original} | {doc["pages"]} | {doc[a]} | {doc[b]} |')
    rows+=local_symbol_links(home,data,pdf_link)
    rows+=["","如需核查翻译过程，下面的 JSONL 文件可以用文本编辑器打开。每行一条记录，模型回复包含重试。正式程序不会采集这些中间记录。",""]
    for label,caption in jobs.items():rows.append("- "+caption+"　"+" · ".join(runs[label]))
    return "\n".join(rows)+"\n\n"

def local_benchmarks(root,data,archive):
    """Link only the known QA cases in this version, never user-supplied texts."""
    from urllib.parse import quote
    cache=Path(__file__).resolve().parent/"lib"/"140"

    def link(caption,name,digest):
        path=(cache/name).resolve(strict=True)
        ensure(path.is_relative_to(cache) and path.is_relative_to(root) and sha(path)==digest,
               "local benchmark differs from the report: "+name)
        return "["+caption+"]("+quote(path.relative_to(root).as_posix())+")"

    def in_zip(caption,name,entry,z):
        return link(caption,name,hashlib.sha256(z.read(entry)).hexdigest())

    def corpus(key,folder,prefix):
        release=data[key]["release"]
        evidence=release["metrics"]["hashes"]
        if release.get("group")=="confirmed":folder=folder.replace("-latest","-confirmed")
        def engine(caption,model):
            name=prefix+"-"+model+".jsonl"
            return link(caption,folder+"/"+name,evidence[name])
        return engine("极速","mozilla")+" · "+engine("均衡","hy3")

    with ZipFile(archive) as z:
        accuracy=in_zip("两档逐条记录","quality-74/accuracy.jsonl","raw/accuracy.jsonl",z)
        def wording(caption,group):
            item="terminology-74/scope-"+group+".jsonl"
            return in_zip(caption,item,"raw/terminology/"+item,z)
        terminology=" · ".join(wording(label,key) for label,key in (
            ("首组","terms"),("第二组","check"),("计数","counts"),("中译英","hy3")))
        series="replay537-series74/"
        fixed=in_zip("四次结果对照",series+"index.html","checks/"+series+"index.html",z)
    cdc=link("两篇节选的原始记录","clinical-release74.jsonl",data["clinical"]["log_sha"])
    papers=link("六篇摘要的原始记录","journals-release74.jsonl",data["journals"]["release_sha"])
    all_text=corpus("external","flores-latest","flores")
    medical=corpus("medical","biowmt-latest","paired")
    return f"""## 这台电脑的翻译测试原始记录

测试报告和数据 ZIP 可以单独使用。下列链接另指向本机的公开样本和自编测试记录。请保留开发目录。这些第三方文献和语料的完整内容请在本机核对。

| 样本 | 本机查看 |
| --- | --- |
| 自编 537 词回归样本 | {fixed} |
| CDC 的两篇研究，各取 537 词 | {cdc} |
| Nature、Science、Cell 期刊摘要 | {papers} |
| 173 条应用抽查 | {accuracy} |
| 192 条科室、方法和指令测试 | {terminology} |
| BioWMT 临床双向测试 | {medical} |
| FLORES 通用双向测试 | {all_text} |

除第一行的网页外，链接指向 UTF-8 编码的 JSONL 文件，可用文本编辑器打开。每行包含一条记录。`source` 为输入，`prompts` 为实际提示，`model_outputs` 为逐次返回，`answer` 为应用完成处理后显示的译文。直出或词典命中时部分字段可能为空。预热行不计入比较。历史测试用的那份 CDC 原文缺失，表中两篇真实文章另行选取。

"""

def local_kit(root,kit):
    """Validate the existing movable folder before linking it in a private guide."""
    from urllib.parse import quote
    from TestInputs import inputs,verified
    kit=kit.resolve(strict=True)
    ensure(kit.is_dir() and kit.is_relative_to(root),"choose a media folder inside the delivery tree")
    expected={r["Hash"].lower():r for r,_ in inputs(False)}
    index=kit/(prefix+".qgsources")
    ensure({p.name for p in kit.iterdir()}=={"Data",index.name},"unexpected items in offline media root")
    entries=read(index).splitlines()
    ensure(entries[0]=="QuickGloss local components 1" and len(entries)==len(expected)+1 and
           set(entries[1:])=={h+"\tData/"+h for h in expected},"wrong media index")
    files=kit/"Data"
    ensure({p.name for p in files.iterdir()}==set(expected),"extra or missing offline media")
    for h,r in expected.items():
        path=files/h
        ensure(path.resolve().is_relative_to(kit) and verified(path,r),"media integrity "+h[:12])
    count=len(expected)
    total=sum(r["Bytes"] for r in expected.values())
    link=quote(kit.relative_to(root).as_posix())+"/"
    print("PASS verified optional media",count,total)
    cache_index=root/(prefix+".qgsources")
    if cache_index.exists():
        links=read(cache_index).splitlines()
        originals=list(inputs(False))
        ensure(links[0]=="QuickGloss local components 1" and len(links)==len(expected)+1 and
               set(links[1:])=={r["Hash"].lower()+"\t"+f.resolve().relative_to(root).as_posix() for r,f in originals},
               "delivery index differs from the developer archives")
        for record,local in originals:
            ensure(verified(local,record),"local cache differs from the manifest")
        print("PASS verified adjacent component cache",len(originals))
    cpu_link=""
    for r,path in inputs(False):
        if r.get("Id")!="cpu" or not path.is_file():continue
        path=path.resolve()
        if not path.is_relative_to(root):continue
        ensure(verified(path,r),"CPU zip differs from embedded manifest")
        url=quote(path.relative_to(root).as_posix())
        cpu_link=(f"\n若另一台电脑无法连接 GitHub 下载服务器，可只复制 [llama.cpp CPU 运行库 ZIP]({url})"
                  f"（{r['Bytes']/2**20:.2f} MiB），在均衡档安装窗口选取原 ZIP，无需解压。"
                  "若还没有 Hy-MT3 模型，需另行下载或导入 GGUF。此 ZIP 和完整离线目录任选其一即可提供运行库。\n"
                  f"\n本机保存的 `cpu.zip` 对应 [上游的 b13638 Windows CPU 发行文件]({r['Url']})。"
                  f"SHA-256 为 `{r['Hash'].lower()}`。\n")
        break
    return (f"\n如需转到自己的另一台电脑，可另行复制[已校验的离线组件目录]({link})。"
            f"请将索引和 Data 文件夹一起复制，内含 {count} 个组件文件，共约 {total/(1024**3):.2f} GiB。"
            "这些文件独立存放，不计入主安装包。仅供本机或个人设备使用，公开分发前请另行核对上游条款。\n"+cpu_link)


def guide(root,digests,examples="",kit=""):
    files=file_set(root)
    directory=files["portable"].stem
    def link(key,caption):
        f=files[key]
        n=f.stat().st_size
        amount=("%.1f KiB"%(n/1024) if n<2**20 else "%.2f MiB"%(n/2**20))
        return f"[{caption}]({f.name}) · {amount}"
    index=root/(prefix+".qgsources")
    local=("[本机组件索引]("+index.name+")" if index.is_file() else "配套本机组件索引")
    info=f"""# QuickGloss {version}　Windows x64

本地验收版，未签名。首次启动使用极速档，可离线查词和双向翻译。需要 .NET Framework 4.8。

| 使用场景 | 选择一项即可 |
| --- | --- |
| 在这台电脑直接运行 | [打开 QuickGloss]({directory}/QuickGloss.exe) |
| 保留了 1.30.1 r15 原始 ZIP 或目录 | {link("upgrade","离线升级包")} |
| 在另一台 Windows 电脑完整安装 | {link("compact","紧凑自解压包")} |
| 希望自己解压 | {link("portable","便携 ZIP")} |

先从托盘退出旧版。升级包校验 r15 后，只向新目录写入。旧程序已更新或说明文件有改动时可选择原始 r15 ZIP。打开新版后如已启用登录启动或 PDF 右键菜单，点「保存设置」更新原有入口。请保留程序旁边的 Resources 目录。

## 安装可选组件

在设置的「组件管理」中按需选择。均衡档使用 Hy-MT3 及 CPU 推理库，GPU 暂不可用。专业文献全文建议先试均衡。使用文档翻译还需要 BabelDOC，默认生成双语对照 PDF。切到云端前请核对 API 服务商和模型。

{local}仅记录相对路径与摘要。若安装窗口没有自动识别，可将它拖入窗口，再点「本机安装」。保留原缓存和索引的位置关系。单独复制索引到另一台电脑无法安装。也可以联网下载。没有索引时，均衡与扩展词典可单独选取原始 ZIP 或 GGUF，文件清单与上游链接见更新说明。
{kit}
## 说明与验证

- [更新说明]({directory}/RELEASE-{version}.md) · [使用手册]({directory}/README.txt) · [离线资源许可]({directory}/Resources/Notices/README.md) · [测试材料来源与许可]({files["report"].name}#checks/rights)
- {link("report","离线交互测试报告")}。浏览器打开即可查看用时、费用和限制。可直接比较[三档译文]({files["report"].name}#samples//cloud)或[直译和自然意译]({files["report"].name}#samples//styles)。
- {link("data","测试数据")}。只包含可随包提供的测试材料。公开论文的测试原件与逐段译文留在本机。
- {link("source","程序源码")}。参阅 source/BUILD-OFFLINE.md，配套使用便携 ZIP 还原大型资源。
- 自动核对无法识别所有错译，涉及数字、组别和结论时请对照原文。对外发布前需核对第三方授权、源码提供与署名要求。

## 从报告里找什么

| 要核对的内容 | 打开对应页 |
| --- | --- |
| 数值、统计结论、否定和不确定性 | [短句原文与译文]({files["report"].name}#review) · [长文逐段复核]({files["report"].name}#external/passage-review) |
| 专业词典与普通表达的相互影响 | [科室、方法名和翻译指令]({files["report"].name}#external/specialty) |
| 提示词、速度和云端测试成本 | [提示词比较]({files["report"].name}#experiments) · [速度与费用]({files["report"].name}#speed) |
| PDF 图文排版与字形保留 | [书签与引用跳转]({files["report"].name}#docs/pdf-navigation) · [分数、上下标和单位]({files["report"].name}#docs/numeric-symbols) · [扫描件查找和复制]({files["report"].name}#docs/scan-copy) · [公式旁的字母与符号]({files["report"].name}#docs/formula-labels) · [公式两侧的译文]({files["report"].name}#docs/formula-context) |
| 长时间运行与应用兼容性 | [稳定性]({files["report"].name}#stability) · [验收记录和局限]({files["report"].name}#checks) |

{examples}## SHA-256

用于核对传输完整性。文件旁有同名 .sha256 文件。数据和摘要通过相同途径提供，不能单独证明发布者身份。

"""
    return info+"".join("    "+digests[k]+"  "+f.name+"\n" for k,f in files.items())

if __name__=="__main__":
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("directory",type=Path)
    ap.add_argument("--write-guide",action="store_true",help="Write the local Chinese delivery guide to a new file")
    ap.add_argument("--local-samples",action="store_true",help="Include verified local paper and patent links in the guide")
    ap.add_argument("--local-kit",type=Path,help="Verify the self-contained offline media and link it from the local guide")
    args=ap.parse_args()
    root=args.directory.resolve()
    data,digests=verify(root)
    kit_text=local_kit(root,args.local_kit) if args.local_kit else ""
    if args.write_guide:
        dest=root/(prefix+"-交付清单.md")
        examples=""
        if args.local_samples:
            from LocalReview import local_review
            examples=local_benchmarks(root,data,file_set(root)["data"])+local_samples(root,data)
            examples=local_review(root,data)+examples
        text=guide(root,digests,examples,kit_text)
        if dest.exists():
            ensure(read(dest)==text,"an existing guide differs")
        else:
            with dest.open("x",encoding="utf-8-sig",newline="\n") as f:f.write(text)
        print("Verified",dest.name)
        from StartGuide import save as save_guide
        save_guide(root,text,file_set(root),version)

