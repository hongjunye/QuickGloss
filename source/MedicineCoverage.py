"""Measure ingredient-name support against the frozen FDA snapshot, without network calls."""
import argparse, collections, csv, hashlib, json, sqlite3, zipfile
from pathlib import Path
from Medicines import split_components, src

def coverage(folder, details=None):
    raw=(src/'FDAproducts.tsv').read_bytes().replace(b'\r\n',b'\n')
    if hashlib.sha256(raw).hexdigest()!=json.loads((src/'FDAproducts.json').read_bytes())['sha256']:
        raise ValueError('FDA snapshot mismatch')
    db=sqlite3.connect(':memory:')
    with zipfile.ZipFile(folder/'Resources/Packs/QuickGloss-quick.zip') as z:
        db.deserialize(z.read('quick.db'))
    db.execute('PRAGMA query_only=ON')
    assert db.execute('PRAGMA quick_check').fetchone()==('ok',)
    results={}
    for word,gloss,origin in db.execute('SELECT word,gloss,original FROM dict'):
        if origin.endswith(' · 通用名'):status='manual'
        elif origin.endswith(' · 项目译名'):status='project'
        elif ' · 成分 · Wikidata ' in origin:status='exact_label'
        elif origin.endswith(' · 关联成分'):status='related'
        else:continue
        key=word.lower()
        if key in results:raise ValueError('Ambiguous ingredient '+key)
        results[key]=(status,gloss,origin)
    db.close()
    formulas=[split_components(line.split('\t')[1]) for line in raw.decode('utf8').splitlines()]
    if not all(formulas):raise ValueError('Empty formula')
    keys=sorted({word for row in formulas for word in row})
    items=[(key,*results.get(key,('unresolved','',''))) for key in keys]
    counts=collections.Counter(r[1] for r in items)
    if details:
        with details.open('w',encoding='utf-8-sig',newline='') as f:
            w=csv.writer(f,delimiter='\t',lineterminator='\n')
            w.writerow(['English','match','gloss','source'])
            w.writerows(items)
    return dict(ingredients=len(keys),**counts,covered=len(keys)-counts['unresolved'],
                product_ingredient_pairs=len(formulas),
                any_component=sum(any(k in results for k in row) for row in formulas),
                every_component=sum(all(k in results for k in row) for row in formulas))
if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--prior',type=Path)
    parser.add_argument('--details',type=Path)
    args=parser.parse_args()
    report={}
    if args.prior:report['prior']=coverage(args.prior)
    report['current']=coverage(src.parent,args.details)
    print(json.dumps(report,indent=2))
