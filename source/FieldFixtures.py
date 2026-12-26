"""Create three inert local selections with the same text for the manual field check."""
from pathlib import Path
from reportlab.pdfgen.canvas import Canvas

root=Path(__file__).resolve().parent/"lib"/"140"/"field"
root.mkdir(parents=True,exist_ok=True)
base="QuickGloss-Field-140"
lines=["affinity","The study lasted 12 weeks.","The results were published yesterday."]
html='<!doctype html><meta charset="utf-8"><title>'+base+'</title><style>body{margin:52px;background:white;color:#192734;font:24px/1.7 Arial}h1{font:bold 15px Arial;letter-spacing:2px;color:#ba5300;margin:0 0 34px}p{margin:0 0 24px}</style><h1>'+base+'</h1><p>'+lines[0]+'</p>'+lines[1]+'<br>'+lines[2]
(root/(base+".html")).write_text(html,encoding="utf8")
rtf=(r"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}\margl1080\margr1080\margt960\f0\fs24\b "+base+
     r"\b0\par\par\fs32 "+lines[0]+r"\par\par "+lines[1]+r"\line "+lines[2]+r"\par}")
(root/(base+".rtf")).write_text(rtf,encoding="ascii")
can=Canvas(str(root/(base+".pdf")),pagesize=(612,792),invariant=1)
can.setTitle(base)
can.setAuthor("QuickGloss")
can.setFont("Helvetica-Bold",14)
can.drawString(54,740,base)
can.setFont("Helvetica",21)
for value,y in zip(lines,[683,624,592]):can.drawString(54,y,value)
can.showPage()
can.save()
