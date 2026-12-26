"""Local, deterministic inputs for split-row tests. No paper download.

Run with an output directory, then use split.pdf with the figures test
(QG_LAYOUT_DIAGNOSTICS=1 and QG_JOIN=1). Use --check on its output.
With --images, supply the 6x4, 26x4 and 15x2 raster fixtures in this order
to also build the image-only scan.pdf used by TableTests.cs.
"""
import argparse
from pathlib import Path


def check(folder):
    files = sorted(folder.glob("1-1-*.joined"))
    assert len(files) == 1, files
    table = files[0].read_text(encoding="utf-8-sig").splitlines()
    assert len(table) == 25
    rows = [row.split("\t") for row in table[1:]]
    assert rows[0] == ["Record", "Description", "Count"]
    assert [r[0] for r in rows[1:]] == [str(i) for i in range(1, 24)]
    assert rows[19][1:] == ["Average annual precipitation during the winter period.", "35"]
    assert rows[21][1:] == ["The response was measured after the first review.", "45"]
    assert not list(folder.glob("1-6-*.joined"))
    print("PASS one header, two split cells and all record IDs")
    merged = (folder / "1-7-table1.joined").read_text(encoding="utf-8-sig").splitlines()
    assert merged[0] == "Table 3: Comparison of two yearly summaries.", merged[:2]
    assert merged[1:3] == ["Region\tYear A\tYear B", "Count\tMean\tCount\tMean"], merged[:4]
    assert merged[3:] == [f"Area {i}\t0\t{i + 4}\t{i * 10}\t00{i}" for i in range(1, 10)], merged[3:]
    print("PASS last-page caption, two-level header, invisible zero and visible leading zeros")
    ocr = (folder / "1-10.tsv").read_text(encoding="utf-8-sig")
    assert "Account 0007" in ocr and "0012" in ocr, ocr[:200]
    assert not list(folder.glob("1-10-*.cells"))
    print("PASS OCR-only digits and prose pointer without a surrounding table")
    ordered = (folder / "1-11.tsv").read_text(encoding="utf-8-sig").split("\n")
    for kind in ("RUN", "ROW"):
        text = " ".join(line for line in ordered if line.startswith(kind + "\t"))
        locations = [text.index(word) for word in ("Heading", "Upper left", "Upper right", "Lower left", "Lower right")]
        assert locations == sorted(locations), (kind, locations)
    print("PASS two-column callout precedes the lower columns in both paragraph and selection order")


def create(base, images):
    base.mkdir(exist_ok=True, parents=True)
    from reportlab.pdfgen.canvas import Canvas
    from reportlab.lib.pagesizes import letter
    f=base/'split.pdf'
    c=Canvas(str(f),pagesize=letter)
    def sheet(title,rows,headers=['Record','Description','Count'],y=720):
     c.setFont('Helvetica-Bold',11);c.drawString(58,746,title)
     xs=[58,156,455,553]
     c.setLineWidth(.7)
     for j,values in enumerate([headers]+rows):
      c.line(xs[0],y,xs[-1],y)
      c.setFont('Helvetica',10)
      for x,text in zip(xs,values):c.drawString(x+6,y-18,text)
      y-=29
     c.line(xs[0],y,xs[-1],y)
     for x in xs:c.line(x,720,x,y)
     c.showPage()
    a=[[str(i),'Sample record '+str(i),str(10+i)]for i in range(1,19)]
    sheet('Table 1. Station records.',a+[['19','Average annual precipita-','35']])
    sheet('Table 1 (Continued)',[['','tion during the winter period.',''],['20','Daily temperature in the north','12'],['21','The response was measured','45']])
    sheet('Table 1 (Continued)',[['','after the first review.',''],['22','Daily observations','32'],['23','Yearly average','42']])
    sheet('Table 2 (Continued)',[['','with lower temperatures.',''],['24','New project.','77'],['25','End.','33']])
    sheet('Table 2 (Continued)',[['','totals','88'],['26','New project.','13'],['27','End.','37']])
    sheet('Table 2 (Continued)',[['','not the same headings',''],['3','A different table','8'],['4','End','9']],['Region','Location','Mean'])
    # Each sheet repeats the header, but only the last has a title.
    for part in range(3):
        c.setFillGray(.92)
        c.rect(60, 518, 488, 147, fill=1, stroke=0)
        c.setFillGray(0)
        c.setLineWidth(.4)
        c.line(60, 665, 548, 665)
        c.setFont("Helvetica-Bold", 9)
        lefts = [69, 188, 270, 361, 448]
        for i, name in ((0, "Region"), (1, "Year A"), (3, "Year B")):
            c.drawString(lefts[i], 651, name)
        c.line(188, 647, 337, 647)
        c.line(361, 647, 541, 647)
        c.setFont("Helvetica", 9)
        for i, name in enumerate(("Count", "Mean", "Count", "Mean"), 1):
            c.drawString(lefts[i], 636, name)
        for a, b in zip((66, *lefts[1:]), (*lefts[1:], 542)):
            c.line(a, 630, b, 630)
        if part:
            c.drawString(69, 617, "(Continued from previous page)")
        for row in range(3):
            i = part * 3 + row + 1
            y = 600 - row * 18
            c.drawString(lefts[0], y, "Area " + str(i))
            # Non-rendering alignment digit immediately before a printed zero.
            t = c.beginText(lefts[1], y)
            t.setTextRenderMode(3)
            t.textOut("0")
            t.setTextRenderMode(0)
            t.textOut("0")
            c.drawText(t)
            c.drawString(lefts[2], y, str(i + 4))
            c.drawString(lefts[3], y, str(i * 10))
            c.drawString(lefts[4], y, "00" + str(i))
        if part == 2:
            c.line(66, 545, 542, 545)
            c.drawString(69, 532, "Table 3: Comparison of two yearly summaries.")
        else:
            c.drawRightString(540, 532, "(Table 3 continues on next page)")
        c.showPage()

    # Imitate a scan with a searchable text layer.
    text=c.beginText(65, 630)
    text.setTextRenderMode(3)
    text.setFont("Helvetica", 11)
    text.textLine("Account 0007 is listed on receipt 0012 for reference.")
    text.textLine("(Table 4 continues on next page)")
    text.setTextRenderMode(0)
    c.drawText(text)
    c.showPage()
    c.setFillGray(.90)
    c.rect(62, 490, 510, 172, fill=1, stroke=0)
    c.setFillGray(0)
    c.setFont("Helvetica-Bold", 11)
    c.drawString(72, 639, "Heading for a boxed note")
    c.setFont("Helvetica", 9)
    for y, level in ((617, "Upper"), (468, "Lower")):
        for x, side in ((72, "left"), (318, "right")):
            for line in range(8):
                c.drawString(x, y - 14*line, f"{level} {side} contains regional station readings for year {2000+line}.")
    c.showPage()
    c.save()
    if images:
        from PIL import Image
        c = Canvas(str(base / "scan.pdf"), pagesize=letter)
        for path in images:
            with Image.open(path) as image:
                w, h = image.size
            c.drawImage(str(path), 45, 735-h*520/w, 520, h*520/w)
            c.showPage()
        c.save()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--images", type=Path, nargs=3)
    args = parser.parse_args()
    if args.check:
        check(args.folder)
    else:
        create(args.folder, args.images)
