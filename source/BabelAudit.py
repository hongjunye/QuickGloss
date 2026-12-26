"""Verify the pinned PDF dependencies and generate a readable source/notice index."""
from pathlib import Path
import json, hashlib, zipfile, re
src = Path(__file__).resolve().parent
cache = src / "lib" / "140"
files = json.loads((src / "Babel.lock.json").read_text(encoding="utf-8"))
import struct
def fontinfo(path):
 with path.open('rb') as f:
  ver,cnt,a,b,c=struct.unpack('>IHHHH',f.read(12))
  tables=[struct.unpack(">4sIII",f.read(16)) for _ in range(cnt)]
  name=next(r for r in tables if r[0]==b'name')
  f.seek(name[2])
  fmt,n,start=struct.unpack('>HHH',f.read(6))
  entries=[struct.unpack('>HHHHHH',f.read(12)) for _ in range(n)]
  ans={}
  for platform,enc,lang,key,length,offset in entries:
   if platform!=3 or key not in (0,1,13,14) or key in ans: continue
   f.seek(name[2]+start+offset)
   ans[key]=f.read(length).decode('utf-16-be','replace').strip()
  return ans

def verify(item, path):
    with path.open('rb') as f:
        assert hashlib.file_digest(f, 'sha256').hexdigest() == item["Hash"], path
    assert path.stat().st_size == item["Bytes"], path

lines = ["""# 文档组件原始资源与许可核对

QuickGloss 2.0.0-beta3 的可选运行环境面向 Windows x64。构建脚本核对的是此版本固定的下载内容。表中许可简称用于导航，具体权利义务以原包、各文件附带的声明和上游条款为准。所有文件的源地址、候选镜像、字节数和 SHA-256 见 [Babel.lock.json](Babel.lock.json)。

## 主要来源与边界

- [BabelDOC 0.8.2](https://github.com/funstory-ai/BabelDOC/releases/tag/v0.8.2) 与 [AGPL 3.0 许可](https://github.com/funstory-ai/BabelDOC/blob/main/LICENSE)。独立的 pdf_stdio.py 以 AGPL-3.0-only 提供可编辑源文件和许可证。运行时通过本地标准流交换文本。进程边界本身不能代替法律判断。
- [PyMuPDF 和 MuPDF](https://pymupdf.readthedocs.io/en/latest/about.html#license-and-copyright) 提供 AGPL 及 Artifex 商业授权。此交付未购买或声明拥有商业授权。若另行分发运行环境，应先满足相应授权、源代码提供、声明及与其他许可的兼容要求。
- [CPython 3.12.10 Windows embeddable x64](https://www.python.org/downloads/release/python-31210/) 保留 LICENSE.txt 和第三方声明。依赖包直接从发行方下载，原样解压，保留 dist-info 与其中的许可文件。原始发布包的上游项目地址可通过下表的 PyPI 版本页面查询。
- DocLayout-YOLO DocStructBench 的 [ONNX 发布页](https://huggingface.co/wybxc/DocLayout-YOLO-DocStructBench-onnx) 和 [基础权重页](https://huggingface.co/juliozhao/DocLayout-YOLO-DocStructBench) 均标注 Apache-2.0。[上游训练代码仓库](https://github.com/opendatalab/DocLayout-YOLO) 标注 AGPL-3.0。客户端下载指定 ONNX 文件，不随主包重发训练代码或权重，单独分发权重前应核实转换来源和授权链。
- [BabelDOC-Assets](https://github.com/funstory-ai/BabelDOC-Assets) 提供字体及 CMap 的处理结果。CMap 需保留 [Adobe 原许可和版权声明](https://github.com/adobe-type-tools/cmap-resources/blob/master/LICENSE.md)。字体逐个读取内部名称表的许可记录，可查看 [SIL OFL 1.1](https://openfontlicense.org/)。再分发须保留字体声明，遵守保留名称要求及不得单独售卖等限制。
- [tiktoken 代码](https://github.com/openai/tiktoken/blob/main/LICENSE) 使用 MIT，编码表从 [OpenAI 原始地址](https://openaipublic.blob.core.windows.net/encodings/o200k_base.tiktoken) 获取。单独再分发编码表的条款未独立确认。不要据代码许可推定所有数据可自由再分发。

## Python 包

| 来源与版本 | 主要许可或声明 | 原包内可核对的文件 |
|---|---|---|"""]
fonts=[]
for item in files:
    kind=item["Kind"]
    path=cache/'py.zip' if kind=="python" else cache/"wheels"/item["Path"] if kind=="wheel" else cache/"test-babel"/".cache/babeldoc"/item["Path"]
    verify(item,path)
    if kind=="wheel":
        name,ver=item['Name'].split(' ',1)
        with zipfile.ZipFile(path) as z:
            notices=[s for s in z.namelist() if ".dist-info/" in s and re.search("(?:license|notice|copyright|copying|authors)",s,re.I) and not s.endswith("/")]
            refs=", ".join(dict.fromkeys(Path(s).name for s in notices))[:180] or "METADATA / 项目页"
        lines.append(f"| [{name} {ver}](https://pypi.org/project/{name}/{ver}/) | {item['License']} | {refs} |")
    if item["Path"].startswith("fonts/"):
        names=fontinfo(path)
        assert "Open Font License" in names[13]
        fonts.append("| "+item["Name"]+" | "+' '.join(names[0].split()).replace('|',' / ')+" |")
lines.extend(["","## 字体原始署名","", "| 文件 | 名称表中的版权字段 |","|---|---|",*fonts,""])
(src/"Babel.notices.md").write_text("\n".join(lines),encoding="utf-8",newline="\n")
print("Verified",len(files),"files,",len(fonts),"font licenses")

