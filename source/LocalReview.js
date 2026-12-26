'use strict';
(()=>{
const el=id=>document.getElementById(id);
const {entries,files}=JSON.parse(el('results').textContent);
const marked=new Set(),shuffled=new Map();
const selectors=['dataset','direction','filter','query'].map(el);
const engines=['mozilla','hy3'];
const key=r=>r.key+'-'+r.d+'-'+r.id;
const name=t=>t==='mozilla'?'极速':'均衡';
const format=x=>Number.isFinite(x)?x.toLocaleString('zh-CN',{maximumFractionDigits:1})+' 毫秒':'未记录';
const number=x=>x.toLocaleString('zh-CN');
const val=x=>JSON.stringify(x,null,2);
const dom=(t,c,...value)=>{
    const e=document.createElement(t);
    if(c)e.className=c;
    for(const v of value)if(v!==null&&v!==undefined)e.append(v);
    return e;
};
const text=(c,s)=>dom('p',c,s);
const details=(caption,...children)=>dom('details','',dom('summary','',caption),...children);
const tag=(s,cls)=>dom('span','tag '+(cls||''),s);
const group=(...items)=>dom('div','row',...items);
const lab=r=>r.key==='medical'?'BioWMT 临床':'FLORES 通用';
const language=r=>r.d===1?'英译中':'中译英';
const hasEcho=r=>Boolean(r.hy3.echo?.some(Boolean));
let visible=[],idx=0,blind=false,historyOn=false;
function tags(r){
    const flags=[];
    if(r.error)flags.push(tag('出错','bad'));
    if(r.changed)flags.push(tag('译文有变化','blue'));
    if(r.numbers)flags.push(tag('数字字面不同'));
    if(r.carry)flags.push(tag(r.fused?'中英文相连':'核对原文片段'));
    if(r.echo){
        if(r.echo[0])flags.push(tag('上轮含指令'));
        if(r.echo[1])flags.push(tag('本轮回复含指令'));
        if(r.echo[2])flags.push(tag('最终仍含指令','bad'));
        else if(r.echo[1])flags.push(tag('最终未检出指令','green'));
    }
    return flags;
}
function panel(r,t,i){
    const sample=r[t],flags=tags(sample);
    const title=blind?'译文 '+(i?'B':'A'):name(t);
    const head=dom('div','between',dom('h2',t==='mozilla'?'mo':'hy',title));
    if(!blind)head.append(dom('span','small','用时 '+format(sample.ms)));
    const card=dom('section',blind?'box':'box tier-'+t,head);
    if(!blind&&flags.length)card.append(group(...flags));
    card.append(text('answer',sample.answer||'没有收到译文'));
    if(blind)return card;
    if(sample.error)card.append(text('error',sample.error));
    if(sample.review)card.append(text('flag',sample.review));
    if(historyOn){
        const earlier=dom('div','details history',dom('b','label','上轮译文'),
            text(sample.changed?'translation':'hint',sample.changed?sample.previous||'没有收到译文':'与本轮文字一致'));
        card.append(earlier);
    }
    const raw=details('查看模型返回与实际输入',
        text('hint','首次输出 '+format(sample.first_ms)+'　·　完成 '+format(sample.ms)),
        dom('pre','model',val(sample.model_outputs)),
        dom('b','label','本轮程序记录的 raw 字段'),text('translation',sample.raw||'空'),
        dom('b','label','模型输入与参数'),dom('pre','prompts',val(sample.prompts)));
    card.append(raw);
    if(sample.probes){
        const examples=details('本地试验 · 查看 16 份原始回复',
            text('hint','针对同一句比较提示。短输出试验的上限是 45 个输出 Token。只用于判断词义，有些回复会截断。'),
            ...sample.probes.map(g=>details(g.name+' · '+g.n+' 次',
                ...g.requests.map(m=>dom('section','subbox experiment',
                    group(tag(m.variant,'blue'),tag(format(m.ms)),m.finish==='length'?tag('达到输出上限','bad'):null),
                    text('translation',m.raw),details('输入、参数与结束原因',dom('pre','',val(m))))))));
        if(el('filter').value==='trial')examples.open=true;
        card.append(examples);
    }
    return card;
}
function draw(){
    const r=visible[idx],total=visible.length;
    const mark=r&&marked.has(key(r));
    el('position').textContent=(total?number(idx+1):'0')+' / '+number(total);
    el('hits').replaceChildren(dom('span','hit',number(total)),' 条匹配，共 '+number(entries.length)+' 条');
    el('previous').disabled=!r||idx===0;
    el('next').disabled=!r||idx+1===total;
    el('mark').disabled=!r;
    el('mark').textContent=mark?'取消标记':'标记待查';
    el('mark').setAttribute('aria-pressed',String(!!mark));
    el('markCount').textContent=marked.size?'已标记 '+number(marked.size)+' 条':'';
    el('empty').hidden=!!r;
    const place=el('record');
    place.replaceChildren();
    place.dataset.item=r?key(r):'';
    if(!r)return;
    const header=dom('div','sourceline',tag(lab(r),'blue'),tag(language(r)),dom('b','','#'+r.id));
    if(r.key==='medical')header.append(dom('span','hint','语料原行 '+r.line));
    const source=dom('section','box',header,text('source',r.text));
    const reference=details('查看配对参考句与来源',text('translation',r.reference));
    if(r.meta)reference.append(text('hint',r.meta[1]+' · '+r.meta[2]),text('meta small',r.meta[0]));
    else reference.append(text('hint','BioWMT20_zh2en　原始行号 '+r.line));
    source.append(reference);
    if(blind&&!shuffled.has(key(r)))shuffled.set(key(r),Math.random()<.5);
    const order=shuffled.get(key(r))?engines.slice().reverse():engines;
    const cards=dom('div','two compare'+(blind?' blind':''),...order.map((t,n)=>panel(r,t,n)));
    place.append(source,cards);
}
function choose(keep=false){
    const [dataset,language,kind,query]=selectors.map(e=>e.value);
    const find=query.trim().toLowerCase();
    const exact=/^#\d+$/.test(find)?Number(find.slice(1)):null;
    const previous=visible[idx];
    visible=entries.filter(r=>{
        if(dataset!=='all'&&r.key!==dataset||language!=='all'&&r.d!==Number(language))return false;
        if(kind==='marked'&&!marked.has(key(r)))return false;
        if(kind==='flag'&&!engines.some(k=>r[k].review||r[k].error))return false;
        if(kind==='changed'&&!engines.some(k=>r[k].changed))return false;
        if((kind==='numbers'||kind==='carry')&&!engines.some(k=>r[k][kind]))return false;
        if(kind==='echo'&&!hasEcho(r))return false;
        if(kind==='trial'&&!r.hy3.probes)return false;
        if(exact!==null)return r.id===exact;
        return !find||[r.text,r.reference,r.hy3.answer,r.mozilla.answer].some(s=>s.toLowerCase().includes(find));
    });
    const at=keep?visible.indexOf(previous):-1;
    idx=at>=0?at:keep?Math.min(idx,Math.max(0,visible.length-1)):0;
    const tip={
        echo:'检查均衡档中译英，列出上轮最终译文、本轮逐次返回或最终译文中检出提示词的样本。即使不再含有提示词，也需要核对意思和数字。',
        numbers:'只比较原文和本轮译文中的数字字面及出现次数。不同单位的等值换算也可能被列出，符号、数字归属及增减方向需要另行核对。',
        trial:'两条中译英样本各测 16 种本机处理。请展开均衡档的本地试验，核对原意、语气和术语。应用未采用这些试验译文。',
        carry:'中译英筛出含汉字的本轮译文。英译中筛出连续保留四个及以上原文英文单词的译文。专名、引语和作品标题可能需要保留，请结合上下文判断是否漏译。',
        changed:'至少有一档的最终译文与上轮不同，包含空格和标点变化。点「显示上轮译文」可逐项核对。',
        flag:'至少有一档触发了程序的核对提示或未正常返回。提示可能误报，未提示的句子也可能有错译。',
        marked:'这里只显示本次标记的条目，重置搜索条件会保留标记。'
    }[kind]||'';
    el('match-info').hidden=!tip&&!blind;
    el('match-info').textContent=blind?'两份译文的排列按条目随机。点「显示档位」揭示本条对应的引擎。':tip;
    draw();
}
function modes(){
    el('blind').textContent=blind?'显示档位':'隐藏档位';
    el('blind').setAttribute('aria-pressed',String(blind));
    el('history').disabled=blind;
    el('history').textContent=historyOn&&!blind?'收起上轮译文':'显示上轮译文';
    el('history').setAttribute('aria-pressed',String(historyOn&&!blind));
}
function move(amount){
    if(idx+amount<0||idx+amount>=visible.length)return;
    idx+=amount;
    draw();
    if(el('record').getBoundingClientRect().top<0)el('criteria').scrollIntoView({block:'start'});
}
function reset(){
    for(const s of selectors.slice(0,3))s.value='all';
    el('query').value='';
    choose();
}
for(const s of selectors.slice(0,3))s.addEventListener('change',()=>choose());
el('query').addEventListener('input',e=>{if(!e.isComposing)choose();});
el('query').addEventListener('compositionend',()=>choose());
el('next').addEventListener('click',()=>move(1));
el('previous').addEventListener('click',()=>move(-1));
el('reset').addEventListener('click',reset);
el('blind').addEventListener('click',()=>{blind=!blind;modes();choose(true);});
el('history').addEventListener('click',()=>{historyOn=!historyOn;modes();draw();});
el('mark').addEventListener('click',()=>{
    const r=visible[idx];
    if(!r)return;
    const k=key(r);
    if(marked.has(k))marked.delete(k);else marked.add(k);
    choose(true);
});
document.addEventListener('keydown',e=>{
    if(e.defaultPrevented||e.isComposing||e.ctrlKey||e.metaKey||e.altKey||e.shiftKey||
       /^(INPUT|TEXTAREA|SELECT)$/.test(e.target.tagName)||!window.getSelection().isCollapsed)return;
    if(e.key==='ArrowLeft'||e.key==='ArrowRight'){
        e.preventDefault();
        move(e.key==='ArrowLeft'?-1:1);
    }
});
if(['#echo','#carry','#trial'].includes(location.hash)){
    el('filter').value=location.hash.slice(1);
    historyOn=true;
}
el('checksums').textContent=val(files);
modes();
choose();
})();
