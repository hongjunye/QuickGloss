"""Fetch only the published regression samples, never application documents."""
import hashlib, json, subprocess
from pathlib import Path
src=Path(__file__).resolve().parent
folder=src/'lib/130/names5'
folder.mkdir(exist_ok=True,parents=True)
for name,entry in json.loads((src/'PaperFixtures.json').read_text(encoding='utf8')).items():
    dest=folder/(name+'.pdf')
    if dest.is_file() and hashlib.sha256(dest.read_bytes()).hexdigest()==entry['sha256']:
        print(name,'cached')
        continue
    pdf=subprocess.check_output(['curl.exe','-fsSL','--proto','=https','--max-time','90',
                                 '--max-filesize','16000000',entry['url']])
    if not pdf.startswith(b'%PDF-') or hashlib.sha256(pdf).hexdigest()!=entry['sha256']:
        raise ValueError(name+': upstream content changed. Review pagination and figure labels before refreshing.')
    dest.write_bytes(pdf)
    print(name,'verified')
