"""Local-only form for replaying visible, open journal article layouts.
Accept a whitelisted projection of the displayed article tree for a known
CC BY item. Never accept network requests from another origin. No file
contents, scripts, cookies, external links, forms or user data are served.
"""
import html
import argparse
import json
import re
import time
import hashlib
import unicodedata
from pathlib import Path
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.parse import parse_qs
from lxml import etree

root=Path(__file__).resolve().parent / 'lib' / '140' / 'reading-pairs'
members=json.loads((root/"set3.json").read_bytes())
target="rendered"
papers={key:json.loads((root/key/'article.json').read_bytes())for keys in members.values()for key in keys}
for key,meta in papers.items():
    if not re.fullmatch("PMC[0-9]+",key) or meta['pmcid']!=key or meta['access']['license_code']!="CC BY" or meta["access"]["is_retracted"]:
        raise ValueError("Non-fixture identifier")
tags=set("main article section header div h1 h2 h3 h4 h5 h6 p span table thead tbody tfoot tr th td caption blockquote pre ol ul li dl dt dd figure figcaption strong b i em br sub sup a aside nav footer img picture source hr small label button cite code math semantics mrow mstyle msup msub msubsup munder mover munderover mfrac msqrt mroot mi mn mo mtext ms mspace mfenced mpadded menclose mtable mtr mlabeledtr mtd maction".split())
attrs=set("id class property role data-title data-test aria-describedby aria-labelledby alt rowspan colspan open close separators selection linethickness display".split())
def project(data):
    if not isinstance(data,list) or len(data)>110000:raise ValueError("shape")
    doc=etree.Element("body")
    trail=[doc]
    for depth,tag,attr in data:
        if not isinstance(depth,int) or depth<0 or depth>100 or depth>=len(trail):raise ValueError("tree depth")
        parent=trail[depth]
        if tag=="#":
            text=str(attr)
            if len(text)>200000 or "\0"in text:raise ValueError("long text node")
            if len(parent): parent[-1].tail=(parent[-1].tail or "")+text
            else:parent.text=(parent.text or "")+text
            continue
        if tag not in tags:tag="span"
        node=etree.SubElement(parent,tag)
        for k,v in attr.items():
            if k in attrs and isinstance(v,str)and len(v)<=420:node.set(k,v)
        if tag=="img":
            # Mark image positions, without retaining image hosts or request
            # parameters. No image downloads take place during this test.
            node.set("src","https://images.example.invalid/paper/illustration-"+str(len(parent))+".png")
            node.set("width","720");node.set("height","400")
        trail[depth+1:]=[node]
    return doc
def words(value):
    return set(re.findall("[a-z0-9]{3,}",unicodedata.normalize("NFKD",value.lower())))
def save(form):
    key=form["key"]
    if key not in papers:raise ValueError("unknown paper")
    folder=root/key
    row=papers[key];host=form['host'].lower()
    if not re.fullmatch(r'[a-z0-9.-]{4,112}',host):raise ValueError("invalid host")
    doc=project(form["nodes"])
    body=' '.join(doc.itertext())
    headline=words(row["title"])
    shown=words(form.get("headline",""))
    if len(body)<4500 or not headline or len(shown&headline)/len(headline)<.68:raise ValueError("title mismatch or incomplete page")
    if len(words(body))<240:raise ValueError("not enough body text")
    payload=("<!doctype html><html><head><meta charset=utf-8><title>"+html.escape(row["title"])+"</title></head>").encode()
    payload+=etree.tostring(doc,encoding="utf-8",method="html")+b"</html>"
    output=folder/(target+".html")
    record=folder/(target+".json")
    if output.exists() or record.exists():raise ValueError("already stored")
    info=dict(kind="visible",url="https://"+host+"/",doi=row['doi'],sha=hashlib.sha256(payload).hexdigest(),
              source_id=key,bytes=len(payload),nodes=len(form["nodes"]),chars=len(body),received=int(time.time()))
    with output.open("xb") as fp:fp.write(payload)
    with record.open("x",encoding="utf8")as fp:json.dump(info,fp,ensure_ascii=False)
    return key+" "+host+" "+str(len(body))
def page():
    rows=[]
    for k,v in papers.items():
        source="原站"if (root/k/"original.html").exists()else("可见页面"if(root/k/(target+".html")).exists()else"待核对")
        rows.append('<tr><td>'+html.escape(v["group"])+'</td><td>'+k+'</td><td><a href="https://doi.org/'+html.escape(v["doi"],quote=True)+'">'+html.escape(v["title"])+'</a></td><td>'+source+'</td></tr>')
    return """<!doctype html><html lang="zh"><meta charset="utf-8"><title>QuickGloss · 网页阅读测试</title>
<style>body{margin:2rem auto;max-width:1120px;background:#fbf9f6;color:#2e2725;font:16px/1.6 system-ui}h1{font-size:25px}textarea{width:90%;height:54px}button{color:white;background:#b1430b;border:0;padding:.7rem 1rem;border-radius:8px}td,th{padding:.45rem;border-bottom:1px solid #e5dcd5;text-align:left}a{color:#834019}tr td:first-child{color:#975036}table{margin-top:20px}</style>
<h1>QuickGloss · 网页阅读测试</h1><p>仅限当前开放论文集。用可见正文、段落和图表的结构测试读取，原文只在开发机留存。</p>
<form action="/submit" method="post" target="receipt"><label>文章结构<br><textarea name="content" spellcheck="false"></textarea></label><button type=submit>保存样本</button></form><iframe title="记录" name="receipt" height=48 width="95%"></iframe>
<table><thead><tr><th>出版机构</th><th>编号</th><th>论文</th><th>网页</th></tr></thead><tbody>"""+''.join(rows)+"</tbody></table></html>"
class Board(BaseHTTPRequestHandler):
    def log_message(self, *args):pass
    def send(self,body,code=200,kind="text/plain"):
        b=body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type",kind+"; charset=utf-8")
        self.send_header("Cache-Control","no-store")
        self.send_header("Content-Security-Policy","default-src 'none'; script-src 'none'; style-src 'unsafe-inline'; frame-src 'self'; form-action 'self'; frame-ancestors 'self'")
        self.send_header("X-Content-Type-Options","nosniff")
        self.send_header("Content-Length",str(len(b)))
        self.end_headers()
        self.wfile.write(b)
    def do_GET(self):
        if self.headers.get("Host")!=self.server.address or self.path!="/":return self.send("Unavailable",404)
        self.send(page(),kind="text/html")
    def do_POST(self):
        if self.headers.get("Host")!=self.server.address or self.headers.get("Origin")!="http://"+self.server.address or self.path!="/submit":
            return self.send("Forbidden",403)
        try:
            n=int(self.headers.get("Content-Length","0"))
            if n<=0 or n>5800000:raise ValueError("out of bounds")
            payload=parse_qs(self.rfile.read(n).decode("utf8"),max_num_fields=1)
            result=save(json.loads(payload["content"][0]))
        except Exception as e:
            return self.send("检查失败 "+(str(e)[:50]if type(e)is ValueError else type(e).__name__),400)
        self.send("已保存 "+result)
if __name__=="__main__":
 parser=argparse.ArgumentParser(description=__doc__)
 parser.add_argument("--expanded",action="store_true",help="Keep a separate after-expansion capture")
 parser.add_argument("--group",choices=sorted(members))
 args=parser.parse_args()
 if args.expanded:target="exposed"
 if args.group:papers={k:v for k,v in papers.items() if k in members[args.group]}
    with HTTPServer(("127.0.0.1",0),Board)as srv:
        srv.address="127.0.0.1:"+str(srv.server_port)
        # Stop accepting input after the interactive QA window.
        end=time.monotonic()+3*3600
        srv.timeout=.5
        print("http://"+srv.address+"/",flush=True)
        while time.monotonic()<end and not(root/'board.done').exists():srv.handle_request()
