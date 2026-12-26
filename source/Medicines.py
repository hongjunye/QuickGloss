"""Build a factual product-name snapshot separately from translation glosses."""
from pathlib import Path
import csv, hashlib, json, re, zipfile
from collections import defaultdict
src=Path(__file__).resolve().parent
digest="f96ca64661edb19972a4f521977d36abd20a652e1169dbcc45ee37b4019c1b53"

def extract():
    archive=src/'lib/130/drugsatfda.zip'
    if hashlib.sha256(archive.read_bytes()).hexdigest()!=digest:
        raise ValueError("Different Drugs@FDA snapshot. Verify data definitions before refreshing.")
    fda=zipfile.ZipFile(archive)
    def read(name):
        return csv.DictReader(fda.read(name+'.txt').decode('cp1252').splitlines(),delimiter='\t',quoting=csv.QUOTE_NONE)
    def key(row):return row['ApplNo'],row['ProductNo']
    active={key(r) for r in read("MarketingStatus") if r["MarketingStatusID"] in ("1","2")}
    found=set()
    index=defaultdict(set)
    for row in read('Products'):
        if key(row) not in active:continue
        found.add(key(row))
        name=' '.join(row['DrugName'].lower().split())
        ingredient=' '.join(row['ActiveIngredient'].lower().split())
        if name and ingredient: index[name,ingredient].add(row['ApplNo'])
    snapshot=src/'FDAproducts.tsv'
    snapshot.write_bytes(''.join(f'{n}\t{i}\t{",".join(sorted(a))}\n' for (n,i),a in sorted(index.items())).encode())
    metadata=dict(source='https://www.fda.gov/drugs/drug-approvals-and-databases/drugsfda-data-files',
        url='https://www.fda.gov/media/89850/download?attachment',archiveSha256=digest,
        productsFileDate='-'.join(map(str,fda.getinfo('Products.txt').date_time[:3])),
        statuses=[1,2],join=['ApplNo','ProductNo'],matched=len(found),unmatched=len(active-found),
        productNames=len({n for n,i in index}),pairs=len(index),snapshot=snapshot.name,
        sha256=hashlib.sha256(snapshot.read_bytes()).hexdigest())
    (src/'FDAproducts.json').write_bytes((json.dumps(metadata,indent=2)+'\n').encode())
    print(metadata)

def split_components(text):
    return [s.strip() for s in re.split(r';(?![^()]*\))',text) if s.strip()]

# Only describe the relation. These are not official generic-name translations.
# Exclude ester/complex suffixes (e.g. acetate, phosphate), multi-salt qualifiers,
# and names for which the underlying INN is ambiguous.
forms={
    'hydrochloride':'盐酸盐','hydrobromide':'氢溴酸盐','dihydrochloride':'二盐酸盐',
    'sodium':'钠盐','potassium':'钾盐','disodium':'二钠盐','calcium':'钙盐',
    'mesylate':'甲磺酸盐','maleate':'马来酸盐','fumarate':'富马酸盐',
    'tartrate':'酒石酸盐','tosylate':'甲苯磺酸盐','citrate':'枸橼酸盐',
    'besylate':'苯磺酸盐','succinate':'琥珀酸盐','bitartrate':'酒石酸氢盐'
}
def resolve(word,manual,wiki):
    def exact(term):
        if term in manual and manual[term][2]=='generic':return manual[term][1],'QuickGloss'
        if len(wiki.get(term,()))==1:
            zh,q=next(iter(wiki[term]))
            return zh,'Wikidata '+q
        return None,''
    if word in manual and manual[word][2]=='core':return manual[word][1],'QuickGloss','核心名'
    zh,src=exact(word)
    if zh:return zh,src,''
    if re.fullmatch(r'[a-z]+(?:mab|cept|stim|ase|tide)-[a-z]{4}',word):
        stem=word[:-5]
        zh,src=exact(stem)
        if zh:return zh,src,'核心名'
    stem,_,ending=word.rpartition(' ')
    if ending in forms and re.fullmatch('[a-z]{5,}',stem):
        zh,src=exact(stem)
        if zh and not re.search('盐|酯|钠$|钾$|钙$|镁$|酸盐',zh):return zh,src,forms[ending]
    return None,'',''

def entries(converter):
    snapshot=(src/'FDAproducts.tsv').read_bytes().replace(b'\r\n',b'\n')
    if hashlib.sha256(snapshot).hexdigest()!=json.loads((src/'FDAproducts.json').read_bytes())['sha256']:
        raise ValueError('Product snapshot mismatch')
    manual={}
    for line in (src/'DrugNames.tsv').read_text(encoding='utf-8').splitlines():
        if not line or line[0]=='#':continue
        en,zh,kind,*links=line.split('\t')
        if en.lower() in manual:raise ValueError(en)
        manual[en.lower()]=(en,zh,kind,links)
    products=defaultdict(set)
    ids=defaultdict(set)
    generic=set()
    for line in snapshot.decode().splitlines():
        brand,drug,apps=line.split('\t')
        products[brand].add(drug)
        ids[brand].add(apps.split(',')[0])
        for item in split_components(drug):
            item=item.strip()
            if item:
                generic.add(item)
                ids[item].add(apps.split(',')[0])
    refs={}
    for filename,company in [('DrugTerms.tsv',False),('PharmaCompanies.tsv',True)]:
        for line in (src/filename).read_text(encoding='utf8').splitlines():
            en,zh,tag=line.split('\t')
            key=en.lower()
            if not en.strip() or not re.search('[一-龥]',zh) or key in manual:raise ValueError(en)
            if company and (key in products or key in generic):raise ValueError('Ambiguous company '+en)
            if not company and key not in generic:raise ValueError('Outside FDA snapshot '+en)
            kind='company' if company else 'generic'
            if tag=='core':
                if company or not re.search('-[a-z]{4}$',key):raise ValueError(en)
                kind='core'
            elif tag=='QG':pass
            elif re.fullmatch(r'Q\d+',tag):refs[key]='Wikidata '+tag
            elif re.fullmatch(r'ChP[23]-\d+',tag):refs[key]='中文名核对 · 药典2025 '+tag[3:]
            elif re.fullmatch(r'R\d+-\d+-\d+',tag):refs[key]='参比制剂目录 '+tag.split('-',1)[1]
            else:raise ValueError(tag)
            manual[key]=(en,zh,kind,[])
            if kind=='generic':refs.setdefault(key,'QuickGloss')
    brands={}
    for line in (src/'DrugBrands.tsv').read_text(encoding='utf8').splitlines():
        en,zh=line.split('\t')
        key=en.lower()
        if key in brands or key in manual or key in generic or key not in products or not zh:raise ValueError(en)
        brands[key]=(en,zh)
    # Bilingual formulation facts are separate from the FDA ingredient denominator.
    # A brand present in both sources retains its US product/ingredient links.
    for line in (src/'ReferenceNames.tsv').read_text(encoding='utf8').splitlines():
        en,zh,kind,tag=line.split('\t')
        key=en.lower()
        if key in manual or key in generic or key in refs or not re.fullmatch(r'R[1-9]-\d+-\d+',tag):
            raise ValueError(en)
        if kind not in ('brand','form') or not re.search('[一-龥]',zh):raise ValueError(en)
        if kind=='brand' and key in products:
            if key in brands and brands[key][1]!=zh:raise ValueError('Conflicting brand '+en)
            brands[key]=(en,zh)
        elif key not in products:
            manual[key]=(en,zh,'form' if kind=='form' else 'localbrand',[])
        else:raise ValueError(en)
        refs[key]='参比制剂目录 '+tag.split('-',1)[1]
    wiki=defaultdict(set)
    for raw in (src/'Wikidata.tsv').read_text(encoding='utf-8').splitlines():
        q,en,zh,props=raw.split('\t')
        if set(props.split(',')) & {'P715','P2275','P267'} and re.fullmatch('[一-龥]{3,14}',zh):
            wiki[en.lower()].add((converter.convert(zh),q))
    for word in sorted(set(manual)|generic|set(products)):
        if len(word)<3 or word in ('unknown','none','n/a','other','air','ella','heather','nix','sojourn','soma','emend','pre-op','talc','alcohol','oxygen','helium','copper','nitrogen','plan b'):continue
        origin='Drugs@FDA · '+min(ids[word]) if ids[word] else 'QuickGloss'
        if word in refs:origin+=' · '+refs[word]
        if word in manual and manual[word][2]!='core':
            name,zh,kind,links=manual[word]
            gloss=zh
            if kind=='brand':
                drug=links[0]
                if manual[drug][2]!='generic':raise ValueError('Not a generic: '+drug)
                cn=manual[drug][1]
                gloss=zh+'（'+(cn+'，' if cn!=zh else '')+drug+'）'
            yield name,'quick',gloss,'','',origin+' · '+{'generic':('项目译名' if word in refs else '通用名'),'brand':'商品名','company':'药企','localbrand':'商品名','form':'制剂名'}[kind]
        elif word in generic or word in products[word]:
            zh,ref,kind=resolve(word,manual,wiki)
            if zh and kind:
                gloss=zh+'（'+kind+'，'+word+'）'
                yield word,'quick',gloss,'','',origin+' · '+ref+' · 关联成分'
            elif zh:
                yield word,'quick',zh,'','',origin+' · 成分 · '+ref
            else:
                yield word,'quick',word+'（药品成分）','','',origin+' · 成分'
        else:
            names=[]
            for item in sorted(products[word]):
                components=[]
                for drug in split_components(item):
                    if not drug: continue
                    cn,ref,form=resolve(drug,manual,wiki)
                    if cn:
                        components.append(cn+'（'+(form+'，' if form else '')+drug+'）')
                        if ref.startswith('Wikidata ') and ref not in origin:origin+=' · '+ref
                    else:components.append(drug)
                names.append(' + '.join(components))
            if word in brands:
                name,zh=brands[word]
                yield name,'quick',zh+'（'+name+'） · '+' / '.join(names),'','',origin+' · 中文名参考 · 商品名'
            elif names:yield word,'quick','药品名，活性成分为'+' / '.join(names),'','',origin+' · 产品'
if __name__=='__main__':extract()
