"""Make the local start page from the same checked contents as the delivery list."""
from html import escape
from pathlib import Path
import hashlib
import re
from string import Template
from urllib.parse import urlsplit, unquote

template=Path(__file__).with_name("StartGuide.html")
sections={
    "安装可选组件":("options","可选组件"),
    "说明与验证":("files","交付文件"),
    "从报告里找什么":("topics","报告索引"),
    "两档译文逐句对照":("compare","逐句对照"),
    "这台电脑的翻译测试原始记录":("traces","翻译记录"),
    "这台电脑的 PDF 实测样本":("pdf","PDF 样本"),
    "SHA-256":("hashes","完整性校验")
}


def render(markdown, versions, verify):
    """Only the small set of structures emitted by VerifyDelivery.guide."""
    folder,report,version=versions

    def anchor(text,url):
        external=url.startswith("https://github.com/ggml-org/llama.cpp/releases/download/")
        parsed=urlsplit(url)
        path=unquote(parsed.path)
        if not external:
            if (parsed.scheme or parsed.netloc or parsed.query or not path or path.startswith("/") or
                    any(x in path for x in ("\\",":","\x00")) or ".." in path.split("/")):
                raise ValueError("unsafe guide link")
            verify(path)
        label=' class="external" rel="noreferrer"' if external else ""
        return '<a'+label+' href="'+escape(url)+'">'+escape(text)+'</a>'

    def inline(line):
        chunks=[]
        start=0
        for m in re.finditer(r"\[([^\]]+)\]\(([^)\n]+)\)|\x60([^\x60\n]+)\x60",line):
            chunks.append(escape(line[start:m.start()]))
            if m[3] is None:
                chunks.append(anchor(m[1],m[2]))
            else:
                chunks.append("<code>"+escape(m[3])+"</code>")
            start=m.end()
        return "".join(chunks)+escape(line[start:])

    def body(text):
        result=[]
        for part in text.strip("\n").split("\n\n"):
            lines=part.splitlines()
            if not lines:continue
            if all(s.startswith("|") and s.endswith("|") for s in lines):
                rows=[[v.strip() for v in line[1:-1].split("|")]for line in lines]
                headers=rows[0]
                if len(rows)<3 or any(len(row)!=len(headers)for row in rows):
                    raise ValueError("invalid guide table")
                result.append("<table><thead><tr>"+"".join("<th>"+escape(h)+"</th>"for h in headers)+"</tr></thead><tbody>")
                for row in rows[2:]:
                    result.append("<tr>"+"".join('<td data-label="'+escape(h)+'">'+inline(cell)+"</td>"
                                                  for h,cell in zip(headers,row,strict=True))+"</tr>")
                result.append("</tbody></table>")
            elif all(s.startswith("- ") for s in lines):
                result.append("<ul>"+"".join("<li>"+inline(s[2:])+"</li>"for s in lines)+"</ul>")
            elif all(s.startswith("    ")for s in lines):
                result.append("<pre>"+escape("\n".join(s[4:] for s in lines))+"</pre>")
            else:
                result.append("<p>"+inline(part)+"</p>")
        return "".join(result)

    verify(folder+"/")
    verify(folder+"/QuickGloss.exe")
    verify(report)
    chapters=re.split(r"(?m)^## ",markdown)
    introduction=chapters[0].strip()
    cards=[]
    for line in introduction.splitlines():
        match=re.fullmatch(r"\| ([^|]+?) \| \[([^\]]+)\]\(([^)]+)\) · ([0-9.]+ [KM]iB) \|",line)
        if not match:continue
        use,label,file,size=match.groups()
        cards.append('<article><div class="topline"><h3>'+escape(label)+'</h3><strong>'+escape(size)+
                     '</strong></div><div>'+escape(use)+'</div><div>'+anchor("查看文件",file)+
                     '</div><code>'+escape(file)+'</code></article>')
    if len(cards)!=3:raise ValueError("missing verified package options")
    nav=['<a href="#install">安装选择</a>']
    content=[]
    ids=set()
    for chapter in chapters[1:]:
        title,raw=chapter.split("\n",1)
        ident,label=sections[title]
        if ident in ids:raise ValueError("duplicate chapter")
        ids.add(ident)
        nav.append('<a href="#'+ident+'">'+label+'</a>')
        inner=body(raw)
        if ident=="hashes":
            inner="<details><summary>展开六份交付文件的 SHA-256</summary>"+inner+"</details>"
        content.append('<section id="'+ident+'"><h2>'+escape(title)+'</h2>'+inner+"</section>")
    if not {"options","files","topics","hashes"}<=ids:
        raise ValueError("incomplete delivery guide")
    return Template(template.read_text(encoding="utf-8-sig")).substitute(
        folder=escape(folder),report=escape(report),version=escape(version),nav="".join(nav),
        artifacts="\n".join(cards),upgrade=inline(introduction.split("\n\n")[-1]),details="\n".join(content))


def save(root,markdown,files,version):
    root=root.resolve()
    targets=set()
    def verify(name):
        path=(root/name).resolve(strict=True)
        if not path.is_relative_to(root) or path.is_dir()!=name.endswith("/"):
            raise ValueError("guide link outside the delivery directory or wrong type")
        targets.add(path)
    page=render(markdown,(files["portable"].stem, files["report"].name,version),verify)
    out=root/("QuickGloss-"+version+"-Start.html")
    payload=page.encode("utf8")
    digest=hashlib.sha256(payload).hexdigest()
    for path,blob in [(out,payload),(out.with_name(out.name+".sha256"),(digest+"  "+out.name+"\n").encode("ascii"))]:
        if not path.exists():
            with path.open("xb") as f:f.write(blob)
        if path.read_bytes()!=blob:raise ValueError("existing start page differs")
    print("Verified",out.name,len(targets),"distinct local targets,",len(payload),"bytes")
