"""Deterministic local PDF layout tests, no external paper or network needed.

Generate with TableFixtures.py <directory>. Set QG_FIGURE_TEST_INPUTS to
tables.pdf, QG_FIGURE_TEST_OUTPUT to <output>, QG_LAYOUT_DIAGNOSTICS=1 and
run Build.cmd test quiet figures. Check using TableFixtures.py --check <output>.
"""
from pathlib import Path
import sys

HEADINGS = ("City", "Year", "Count")
ROWS = [HEADINGS, ("East", "2022", "550"), ("West", "2023", "340"), ("North", "2024", "480")]


def create(folder):
    from reportlab.pdfgen import canvas
    from reportlab.lib.utils import ImageReader
    from PIL import Image, ImageDraw

    folder.mkdir(exist_ok=True, parents=True)
    pdf = canvas.Canvas(str(folder/'tables.pdf'), pagesize=(600, 800), invariant=True)

    def text(x, y, s):
        pdf.setFont('Helvetica', 11)
        pdf.drawString(x, y, s)

    for layout in ('above', 'below', 'booktabs', 'untitled'):
        if layout in ('above', 'booktabs'):
            text(60, 673, 'Table 1. Annual counts')
        if layout == 'below':
            text(60, 486, 'Table 1. Annual counts')
        x = 120 if layout == 'booktabs' else 60
        for i in range(5):
            if layout != 'booktabs' or i in (0, 1, 4):
                pdf.line(x, 650-36*i, x+360, 650-36*i)
        if layout != 'booktabs':
            for i in range(4):
                pdf.line(x+i*120, 506, x+i*120, 650)
        for i, row in enumerate(ROWS):
            for j, value in enumerate(row):
                text(x+j*120+10, 627-36*i, value)
        text(60, 405, 'This independent paragraph must remain outside the grid.')
        pdf.showPage()

    text(60, 705, 'Table 1 shows the data in an earlier section.')
    text(60, 580, 'The quick brown fox jumps over')
    # Two separately painted words, with extra space glyphs overlapping the next word.
    text(60, 530, 'quality  ')
    text(60+pdf.stringWidth('quality ', 'Helvetica', 11), 530, 'checkpoints')
    pdf.showPage()

    image = Image.new('RGB', (1200, 1600), 'white')
    ink = ImageDraw.Draw(image)
    ink.rectangle((100, 32, 320, 80), fill='#445566')
    ink.rectangle((120, 320, 1080, 820), outline='#263845', width=8)
    for i in range(1, 13):
        ink.rectangle((128+72*i, 580-i*15, 155+72*i, 790), fill='#388599')
    pdf.drawImage(ImageReader(image), 0, 0, 600, 800)
    text(60, 710, 'This paragraph sits between a publisher logo and the following chart.')
    text(60, 366, 'Figure 1. Counts across the months of one year.')
    pdf.showPage()
    pdf.save()
    (folder/'bounds.tsv').write_text('1-6-1\t0.10\t0.20\t0.90\t0.5125\tcaption\n', encoding='utf-8')


def check(folder):
    tables = sorted(folder.glob('*.cells'))
    assert [f.name for f in tables] == [f'1-{i}-table1.cells' for i in range(1, 5)], tables
    for i, f in enumerate(tables, 1):
        lines = f.read_text(encoding='utf-8-sig').splitlines()
        assert lines == [f'{r}\t{c}\t1\t1\t{v}' for r, row in enumerate(ROWS)
                         for c, v in enumerate(row)], (f, lines)
        assert 'ROW\tThis independent paragraph' in (folder/f'1-{i}.tsv').read_text(encoding='utf-8-sig')
    assert 'RUN\tquality checkpoints' in (folder/'1-5.tsv').read_text(encoding='utf-8-sig')
    assert (folder/'1-6-1.png').exists()
    print('PASS four grids, 48 cells, outside text, reference, overlapping spaces and full-background chart')


if __name__ == '__main__':
    if sys.argv[1] == '--check':
        check(Path(sys.argv[2]))
    else:
        create(Path(sys.argv[1]))
