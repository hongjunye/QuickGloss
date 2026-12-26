"""Create an optional local fixture for 'Build.cmd test quiet figures'.

Requires reportlab only for testing. No customer file is used. Normalized
expectations describe the painted borders, not the reader's proposed crops.
"""
from pathlib import Path
import sys
from reportlab.pdfgen import canvas
from reportlab.lib.utils import ImageReader
from PIL import Image, ImageDraw


def create(folder):
    folder.mkdir(exist_ok=True, parents=True)
    pdf = canvas.Canvas(str(folder/'layouts.pdf'), pagesize=(800,500),invariant=True)
    expected = []
    def outline(page,left,top,right,bottom):
        expected.append([f'1-{page}-1',left,top,right,bottom,{3:'next',5:'inline'}.get(page,'caption')])
    # A test bitmap with nonwhite marks reaching all four edges.
    tile=Image.new('RGB',(500,160),'#e6edf0')
    draw=ImageDraw.Draw(tile)
    draw.rectangle((0,0,499,159),outline='#123456',width=5)
    for x in range(15,485,15):
        draw.line([(x,135),(x,25+x%90)],fill='#316676',width=8)
    raster=ImageReader(tile)
    def text(x,y,value):
        pdf.setFillColorRGB(.15,.15,.15)
        pdf.setFont('Helvetica',11)
        pdf.drawString(x,y,value)
    def bars(x,y,w,h):
        pdf.setStrokeColorRGB(.2,.35,.55)
        pdf.rect(x,y,w,h)
        for i in range(1,81):
            pdf.line(x+i*w/82,y+10,x+i*w/82,y+h*(.22+.7*(i%10)/10))
    # A centred label, then a body reference. The publisher badge on page
    # two should not produce another figure.
    pdf.drawImage(raster,110,235,580,215)
    text(382,209,'Fig. 1')
    text(80,190,'A panoramic graphic spanning both columns of a landscape document.')
    outline(1,.1375,.10,.8625,.53)
    pdf.showPage()
    pdf.drawImage(raster,36,453,80,22)
    text(70,310,'Figure 1 shows the annual changes described earlier in the document.')
    pdf.showPage()
    # Entirely vector drawing with no text operators on this page.
    bars(110,58,580,380)
    bars(150,160,370,150)
    outline(3,.1375,.124,.8625,.884)
    pdf.showPage()
    text(70,444,'Figure 2. The preceding page has a vector chart.')
    text(70,420,'A caption on a new page should remain in the original reading order.')
    pdf.showPage()
    text(55,440,'This paragraph appears before a figure with no number or caption.')
    pdf.drawImage(raster,126,176,548,200)
    text(55,100,'This paragraph appears after the figure and should remain in the text flow.')
    outline(5,.1575,.248,.8425,.648)
    pdf.showPage()
    # A narrow legend next to a chart.
    bars(64,158,418,257)
    text(507,407,'Figure 3. Distances')
    text(507,393,'The chart occupies the left column.')
    text(64,95,'The following text must not be included inside the graphical region.')
    outline(6,.08,.17,.6025,.684)
    pdf.showPage()
    pdf.save()
    (folder/'bounds.tsv').write_text(''.join('\t'.join(map(str,r))+'\n' for r in expected),encoding='utf-8')


if __name__ == '__main__':
    create(Path(sys.argv[1]))
