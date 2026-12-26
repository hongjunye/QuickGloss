"""Generate original bilingual-layout regression fixtures. No network access."""
import sys
from pathlib import Path
from reportlab.pdfgen.canvas import Canvas
from reportlab.lib.utils import ImageReader
from reportlab.lib.colors import HexColor
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.platypus import Paragraph
from reportlab.pdfbase import pdfmetrics
from PIL import Image, ImageDraw, ImageFont

dest = Path(sys.argv[1])
dest.mkdir(exist_ok=True,parents=True)
ink="#213443"
styles=getSampleStyleSheet()
style=styles["BodyText"]
style.leading=15
style.fontName="Times-Roman"
style.fontSize=11

def block(x,y,w,text):
    p=Paragraph(text,style)
    height=p.wrap(w,700)[1]
    p.drawOn(c,x,y-height)
    return y-height-12

def title(heading,sub):
    c.setFillColor(HexColor("#A04217")); c.setFont("Helvetica-Bold",10)
    c.drawString(48,797,sub)
    c.setFillColor(HexColor(ink)); c.setFont("Times-Bold",20)
    c.drawString(48,763,heading)
    c.setStrokeColor(HexColor("#CFC4BC"))
    c.line(48,748,547,748)

c=Canvas(str(dest/"Layout study.pdf"),pagesize=(595,842),invariant=1)
title("Antibody binding and clinical observations","RESEARCH NOTE     /     01")
for x,heading,lines in [
 (48,"Methods",["We compared the binding affinity of two antibodies. Measurements were made in parallel by three independent teams.",
 "The primary endpoint was the change in the response rate after 12 weeks. The analysis was blinded.",
 "The mean was 18.4 mg, whereas the median was 15.2 mg. Neither group received additional treatment.",
 "The expression of BRCA1 did not increase. A higher concentration alone does not imply causality.",
 "The sample size was limited. These findings may not apply to other populations."]),
 (312,"Results",["No severe adverse events were observed in the control group. The rate fell from 24% to 12%.",
 "The 95% confidence interval was wide. The difference was not statistically significant (P = 0.08).",
 "The trial was not designed to establish superiority. Missing values were excluded from this analysis.",
 "We report the adjusted risk ratio separately, with the original units retained.",
 "The results suggest an association, but do not prove that the treatment caused the change."])]:
    y=716
    c.setFont("Helvetica-Bold",13);c.drawString(x,y,heading);y-=15
    for text in lines:y=block(x,y,231,text)
c.setFont("Helvetica-Bold",10)
c.drawString(48,340,"Table 1. Observed outcomes")
for j,row in enumerate([["Group","Patients","Response"],["Control","64","12%"],["Treatment","62","24%"]]):
    y=313-25*j
    for i,cell in enumerate(row):
        c.setFont("Helvetica-Bold" if j==0 else "Helvetica",10); c.drawString(53+79*i,y,cell)
    c.line(48,y-7,280,y-7)
c.setFillColor(HexColor("#D97432"))
c.rect(342,275,43,44,fill=1,stroke=0)
c.setFillColor(HexColor("#31566C"))
c.rect(410,275,43,65,fill=1,stroke=0)
c.line(318,275,508,275)
c.setFont("Times-Roman",11);c.drawString(312,254,"Figure 1. Response rates by group.")
c.setFont("Times-Italic",14);c.drawString(50,209,"E = mc");c.setFont("Times-Roman",9);c.drawString(95,216,"2")
c.setFont("Times-Roman",12);c.drawString(138,209,"The equation is shown for reference only.")
c.setFont("Helvetica-Bold",12);c.drawString(48,147,"References")
block(48,135,488,"1. Chen L, Ford J. Example measurements and reproducibility. Methods 8, 17-29 (2024).")
c.showPage()
title("Independent validation of the findings","RESEARCH NOTE     /     02")
block(48,705,486,"Independent reviewers assessed the data. The results were published yesterday. The mean and median were reported separately.")
block(48,624,486,"The result was not statistically significant. We cannot rule out small differences between groups.")
c.showPage()
title("A compact device for sample tracking","PATENT     /     03")
c.setFont("Helvetica-Bold",13);c.drawString(48,713,"Claims")
block(48,686,488,"1. A device comprising a reader, a display and a removable cartridge, wherein the reader is configured to store a time stamp in a local memory.")
block(48,615,488,"2. The device of claim 1, wherein the removable cartridge includes a label and an optical marker positioned adjacent to the label.")
block(48,540,488,"3. The device of claim 2, further comprising a switch that prevents the display from turning on when the cover is closed.")
c.showPage()
c.save()
img=Image.new("RGB",(1530,1980),"white")
d=ImageDraw.Draw(img)
for j,line in enumerate(["Clinical research report", "The study included 72 patients.", "No severe adverse events were observed.",
                         "The meeting will begin tomorrow.", "The control group received a placebo.",
                         "The results were published yesterday.", "The treatment did not reduce mortality."]):
    d.text((120,150+103*j),line,fill="black",font=ImageFont.truetype("C:/Windows/Fonts/arial.ttf",48 if j==0 else 42))
c=Canvas(str(dest/"Scanned.pdf"),pagesize=(612,792),invariant=1)
c.drawImage(ImageReader(img),0,0,width=612,height=792);c.showPage();c.save()

# Explicit Chinese typesetting using a PDF CJK CID font, without embedding or
# redistributing system fonts. Also exercises switching direction within a batch.
from reportlab.pdfbase.cidfonts import UnicodeCIDFont
pdfmetrics.registerFont(UnicodeCIDFont('STSong-Light'))
c=Canvas(str(dest/"中文阅读.pdf"),pagesize=(595,842),invariant=1)
c.setFillColor(HexColor("#A04217"))
c.setFont('STSong-Light',19)
c.drawString(52,754,"随访结果与观察记录")
c.setFillColor(HexColor(ink))
c.setFont('STSong-Light',13)
for k,line in enumerate([
    "研究纳入了 128 名参与者，随访时间的中位数为 18 个月。",
    "两组的平均年龄分别为 51 岁和 53 岁。",
    "研究人员没有观察到发生率升高。",
    "样本量有限，这些结果可能不适用于其他人群。",
    "图 1. 两组的随访结果",
    "会议将在明天开始。请提前十分钟到场。"]):
    c.drawString(52,695-55*k,line)
c.showPage()
c.save()
