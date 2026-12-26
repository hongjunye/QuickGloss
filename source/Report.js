'use strict';
(function(){
const D=JSON.parse(document.getElementById('results').textContent);
const main=document.getElementById('main'),nav=document.getElementById('nav');
function node(name,cls,...children){
    const e=document.createElement(name);
    if(cls)e.className=cls;
    for(const c of children.flat())if(c!==undefined&&c!==null)e.append(c);
    return e;
}
const box=(...a)=>node('section','box',...a),sub=(...a)=>node('div','subbox',...a),title=(s)=>node('h2','',s),
    div=(cls,...a)=>node('div',cls,...a),p=(s,c='')=>node('p',c,s),hint=s=>p(s,'hint'),notice=s=>div('notice',s),
    space=()=>div('space'),tag=(s,c)=>node('span','tag '+(c||''),s),row=(...a)=>div('row',...a),
    stat=(name,value,about)=>div('stat',div('label',name),node('strong','',value),div('small',about)),
    stats=(...values)=>div('stats',...values),side=(...a)=>div('between',...a),
    code=s=>node('pre','',typeof s==='string'?s:JSON.stringify(s,null,2)),
    more=(s,...content)=>node('details','',node('summary','',s),...content),
    list=(...rows)=>node('ul','',...rows.map(t=>node('li','',t))),
    num=(n,d=0)=>n===null||n===undefined?'—':Number(n).toLocaleString('zh-CN',{maximumFractionDigits:d}),
    ms=t=>t==null?'—':t<1?num(t,4)+' ms':t<1000?num(t,1)+' ms':num(t/1000,3)+' 秒',
    money=t=>'$'+Number(t).toFixed(7).replace(/0+$/,'').replace(/\.$/,''),
    mem=t=>t==null?'—':num(t/1048576,1)+' MiB',
    rate=(a,b)=>!b?'—':num(a*100/b,1)+'%',
    marks=(v,i=0)=>!v||!v[i+1]?'—':num(v[i])+' / '+num(v[i+1]),
    rule=r=>r&&r.checks?num(r.pass_count)+' / '+num(r.checks):'—',
    engines={mozilla:'极速',hy3:'均衡',OpenAI:'OpenAI','engine-mozilla':'Mozilla 原始模型','engine-hy3':'Hy-MT3 原始模型','results-mozilla':'极速应用','results-hy3':'均衡应用'},
    lens={mozilla:'Mozilla 增强版',hy3:'Hy-MT3 · Q4_K_M',OpenAI:'OpenAI'},
    categories={shopping:'订单与折扣',order:'分类、数学与指令',center:'中心与统计语境',statistics:'医学统计',clinical:'临床',casual:'口语',Chinese:'中文原文',social:'社交',patent:'专利及反例',time:'时间',duration:'时长',mixed:'混合表达',logic:'逻辑',meaning:'语义','zh-en':'中译英',headline:'标题',advertising:'广告',age:'年龄','literal-control':'字面用法',biomed:'医学',antibody:'抗体',identifiers:'代号',genetics:'遗传学',biomarker:'标志物',cells:'细胞',medicine:'药学',research:'论文',news:'新闻',dialogue:'对话',long:'长句',uncertainty:'不确定性',immunology:'免疫学',methods:'方法学',ad:'宣传语',term:'词条',daily:'日常',data:'数据','537-word substitute':'537 词替代样本',regression:'回归',probe:'探针'},
    splits={senses:'语境调试',freshsenses:'语境第二组',tune:'调试',confirm:'复测',holdout:'验证',journal:'期刊标题',independent:'独立组 A',replication:'独立组 B',other:'长文',fixed:'长文',speed:'设备测试',memory:'内存测试','memory-long':'长文内存'},
    kind=t=>categories[t]||t||'其他',split=t=>splits[t]||t||'其他',
    unique=a=>[...new Set(a)],sum=a=>a.reduce((v,n)=>v+n,0),name=r=>engines[r.engine]||r.variant,
    local=(label)=>D.local.find(r=>r.engine===label);
function link(s,hash,cls='go'){
    const a=node('a',cls,s);a.href='#'+hash;return a;
}
function button(s,fn,cls){
    const a=node('button',cls,s);a.type='button';a.onclick=fn;return a;
}
function intro(n,h,l){
    main.append(div('intro',div('eyebrow',D.preview?'内部预览 · 尚未定版':'QUICKGLOSS  /  '+n,h==='翻译质量与性能验收'?tag('1.40.0','warn'):null),node('h1','',h),p(l,'lead')));
}
function table(header,rows,small=false,selected=-1) {
    const grid=node('table');
    grid.append(node('thead','',node('tr','',header.map(s=>node('th','',s)))));
    grid.append(node('tbody','',rows.map((a,i)=>node('tr',i===selected?'chosen':'',a.map(v=>node('td','',v==null?'—':v))))));
    return div('table'+(small?' compact':''),grid);
}
function bar(v,max,cls){
    const b=node('i',cls||'');
    b.style.width=Math.min(100,Math.max(0,100*(v||0)/Math.max(.00001,max)))+'%';
    return div('bar',b);
}
function meter(label,r,cls){
    return div('meter',side(label,node('b','',rule(r))),bar(r.pass_count,r.checks,cls));
}
function control(name,input,wide){
    return node('label','control'+(wide?' grow':''),div('label',name),input);
}
function select(options,value,fn){
    const e=node('select');
    for(const opt of options) {
        const [v,label]=Array.isArray(opt)?opt:[opt,opt];
        const o=node('option','',label);o.value=v;e.append(o);
    }
    if(value!=null&&[...e.options].some(o=>o.value===String(value)))e.value=value;
    if(fn)e.onchange=fn;
    return e;
}
function search(what){
    const e=node('input');e.type='search';e.placeholder=what;e.autocomplete='off';return e;
}
function group(label,arr,fmt){
    return [['',label],...unique(arr.filter(Boolean)).map(k=>[k,fmt(k)])];
}
function journal(){
    const links=[
        ['Nature 论文题名','https://www.nature.com/articles/s41586-025-09188-4'],
        ['Science 论文题名','https://pubmed.ncbi.nlm.nih.gov/28596308/'],
        ['Cell 论文题名','https://pubmed.ncbi.nlm.nih.gov/38723627/']];
    return row(...links.map(([label,url])=>{const a=node('a','hint',label);a.href=url;a.target='_blank';a.rel='noreferrer noopener';return a;}));
}
function overview(){
    const a=local('mozilla'),b=local('hy3'),z=D.lookup,f=D.files,soak=D.soak.at(-1);
    const minutes=Math.round(soak.elapsed/60000);
    const articles=D.reading_study, billing=articles?.billing||{usd:0,input:0,output:0,requests:0};
    intro('01','翻译质量与性能验收','测试覆盖查词、连续阅读、两档离线引擎、OpenAI 和 PDF 文档翻译。可逐条查看原文、模型输出、程序最终译文及运行参数。');
    main.append(stats(stat('紧凑安装包',num(f.compact.bytes/1048576,2)+' MiB','比同版 ZIP 小 '+rate(f.portable.bytes-f.compact.bytes,f.portable.bytes)),
        stat('重复查词中位数',num(z.median*1000,1)+' μs',num(z.samples)+' 次命中 · 首次 '+ms(z.first)),
        stat('启动至主要界面',ms(D.startup.launch),'5 次中位数 · 隔离测试进程'),
        stat('API 用量估算',money(D.api.usd+billing.usd),num(D.api.count+billing.requests)+' 次生成 · '+num(D.api.tokens+billing.input+billing.output)+' Token')));
    if(articles){
        const group=articles.after.filter(x=>x.kind==='article');
        const acc=key=>sum(group.map(v=>v[key]||0));
        main.append(box(side(title('论文对比翻译'),link('按出版社查看实测','papers')),
            p(articles.papers.length+' 篇论文 · 逐篇对照网页和 PDF · 三档译文及原始返回'),
            hint('PDF 正文片段命中 '+rate(acc('body_hit'),acc('body_total'))+'，计入跨页接续后的段落对应率 '+rate(acc('linked_aligned'),acc('body_count'))+'。数字、单位、缩写和表格位置单独评估。')));
    }
    if(f.upgrade)main.append(box(side(title('从 1.30.1 r15 离线升级'),link('核对安装文件','checks')),
        p('升级包 '+num(f.upgrade.bytes/1048576,2)+' MiB。复用 '+f.upgrade.reused+' 个校验一致的资源，按差异重建主程序、专业词典'+(f.upgrade.patches===4?'和两份说明文件':'')+'。可从完整的 r15 目录或原始 ZIP 还原新版，保留原目录。首次安装请选择紧凑包或完整 ZIP。','hint')));
    const measures=[['检查范围','极速 · Mozilla','均衡 · Hy-MT3'],['短样本关键词规则',rule(a.all),rule(b.all)],
        ['首字中位数',ms(a.warm.first),ms(b.warm.first)],['总耗时中位数',ms(a.warm.ms),ms(b.warm.ms)],
        ['总耗时 P95',ms(a.warm.p95),ms(b.warm.p95)],['数字匹配',marks(a.all.marks),marks(b.all.marks)],
        ['单位匹配',marks(a.all.marks,3),marks(b.all.marks,3)],['工作进程峰值',mem(a.peak),mem(b.peak)]];
    main.append(div('two',
        box(side(title('本地翻译'),link('逐条对照','samples')),hint('两档各 '+a.all.n+' 条短样本。延迟统计去掉首次请求和 537 词长文，包含应用分句、查词及本地重试。'),
            table(measures[0],measures.slice(1),true)),
        box(side(title('独立样本表现'),tag('关键词与排除项','blue')),
            hint('两组各 24 条。下方显示每组首次运行，之后用于改进。点开译文可比较首次和复测。'),
            meter('A 组首次 · 极速',a.before,'mo'),meter('A 组首次 · 均衡',b.before,'hy'),
            meter('B 组首次 · 极速',a.beforeB,'mo'),meter('B 组首次 · 均衡',b.beforeB,'hy'),
            row(link('核对未通过样本','samples//miss'),link('查看语义复核','review'),link('公开基准','external')))));
    main.append(notice('自动规则只检查部分词语、关系和数值。漏译、否定反转或因果颠倒仍可能通过。合乎原意的同义词也可能未命中。没有独立人工质量总分。'));
    main.append(box(side(title('537 词英文长文'),link('对照原始译文','samples/fixed')),
        p('未找到历史 CDC 样本的准确文本。本轮使用自行撰写的虚构观察性研究，共 537 个以空白分隔的英文词。样本和处理器均有变化，无法与历史 EPYC 测量直接对比。','hint'),
        table(['引擎','首次输出','应用总耗时','数字匹配','单位匹配','提示核对'],D.local.map(x=>[name(x),ms(x.long.first),ms(x.long.ms),marks(x.long.marks),marks(x.long.marks,3),x.long.warnings?'有':'无'])),
        hint('批处理的首次输出可能包含多个句子。数字和单位分别比较出现次数，同样数量不保证对应关系准确。'),
        row(D.clinical?link('另看两篇 537 词 CDC 公开研究','external/mmwr-tests'):null,D.passages?link('逐段核对语义','external/passage-review'):null)));
    main.append(div('two',
        box(side(title('应用与文档'),link('查看验收','checks')),
          list('七个内置词库共 '+num(sum(D.delivery.map(t=>t.Count)))+' 行，另有个人词典和扩展组件。',
               '三档都验证了双语及纯译文 PDF。扫描、公式和跨栏内容仍需肉眼复核。',
               '本机使用 CPU。Vulkan 测试未表现出速度优势，本版 GPU 暂不可用。'),
            D.visuals?row(link('预览窗口','checks/app-windows'),link('并排查看 PDF','docs/paired-pages')):null),
        box(side(title('稳定性和费用'),link('运行曲线','stability')),
            list(minutes+' 分钟运行期间发起 '+num(soak.calls)+' 次翻译、'+num(soak.lookup)+' 次查词命中，含 '+soak.cancels+' 次主动取消。',
             '本地两档未触发云端传输。公网上仅调用 OpenAI。DeepSeek 使用模拟响应，自定义兼容接口另有本机协议测试。',
             '测试使用固定样本。未使用用户的文档或个人术语进行云端测试。'))));
    main.append(box(title('测量环境'),p([D.environment.system,D.environment.cpu,D.environment.logical+' 逻辑核心',D.environment.ram,D.environment.runtime].join('  ·  '),'hint'),
        p('报告生成于 '+new Date(D.generated).toLocaleString('zh-CN')+'。记录按运行批次归档，完整 JSONL、盲评表格和原创 PDF 样例见配套 TestData.zip。','hint'),
        journal()));
}


function browserPager(rows,starting,draw,desc){
    // Each list remains local. A selected example has a durable ID even
    // when its display index changes after applying a filter.
    const prev=button('上一条',()=>move(-1)),next=button('下一条',()=>move(1));
    const position=div('count'),chooser=select([]),out=div('wrap'),status=div('state');
    status.setAttribute('aria-live','polite');
    let data=rows,at=0;
    const controls=div('controls',control('跳转到样本',chooser,true),row(prev,position,next));
    const view=div('',controls,status,out);
    function move(n){at+=n;refresh();}
    function refresh(){
        prev.disabled=at<=0;next.disabled=at>=data.length-1;
        chooser.disabled=!data.length;
        position.textContent=(data.length?at+1:0)+' / '+num(data.length);
        chooser.value=String(at);
        status.textContent=data.length?'共匹配 '+num(data.length)+' 条':'';
        out.replaceChildren(data.length?draw(data[at]):div('empty','没有匹配的记录，请调整筛选条件。'));
    }
    chooser.onchange=()=>{at=Number(chooser.value);refresh();};
    function apply(items,start){
        data=items;
        at=Math.max(0,items.findIndex(r=>String(r.id)===String(start)));
        const opts=document.createDocumentFragment();
        items.forEach((r,i)=>{
            const o=node('option','',desc?desc(r):r.id+' · '+kind(r.category)+' · '+r.source.slice(0,50));
            o.value=i;opts.append(o);
        });
        chooser.replaceChildren(opts);refresh();
    }
    apply(rows,starting);
    return {view,apply};
}
function detail(r){
    const result=r.answer??r.raw,diagnoses=r.miss||[],marksData=r.marks,engine=r.engine||r.provider;
    const panel=sub(side(node('h3',engine==='mozilla'?'mo':engine==='hy3'?'hy':'oa',name(r)),
            tag(ms(r.ms),engine==='mozilla'?'warn':engine==='hy3'?'ok':'blue')),
        div('answer',result),div('tags',
            r.first_ms!=null&&r.first_ms>=0?tag('首字 '+ms(r.first_ms)):null,
            r.cold?tag('首次请求'):null,r.required?tag(diagnoses.length?'规则未命中':'命中规则',diagnoses.length?'warn':'ok'):null,
            marksData&&marksData[1]?tag('数字 '+marks(marksData)):null,marksData&&marksData[4]?tag('单位 '+marks(marksData,3)):null,
            r.review?tag('程序提示核对','warn'):null));
    if(diagnoses.length)panel.append(div('rule','未满足的检查项　'+diagnoses.join('　·　')));
    if(r.review)panel.append(div('rule',r.review));
    if(!r.engine)panel.append(hint(r.provider?('输入 '+r.input+' · 输出 '+r.output+' · '+money(r.usd)):('温度 '+r.request?.temperature+' · 种子 '+r.request?.seed+' · '+r.threads+' 线程')));
    if(r.engine){
        if(r.model_outputs?.length)panel.append(more('模型原始输出 · '+r.model_outputs.length+' 段 / 次',code(r.model_outputs)));
        else panel.append(more('流式结果记录',code(r.raw)));
        if(r.prompts?.length)panel.append(more('模型输入、占位符和重试',code(r.prompts)));
        if(r.glossary?.length)panel.append(more('相关术语',code(r.glossary)));
    } else panel.append(more('提示词与参数',code(r.request || r.prompt)));
    panel.append(more('完整记录',code(r)));
    return panel;
}
// Keep trial and policy together. The same policy was tested in different runs.
const cloudTrials={
    probe:'连通性',ab:'首轮',refine:'精简',holdout:'风格对比',stable:'统计与否定',
    release:'短句复测',semantics:'语义复测',duration:'年限复测'
};
const cloudStrategies={
    style:'按文体',legacy:'旧版',short:'短指令',terms:'加入术语',refined:'优化版',brief:'精简版',
    natural:'自然意译',literal:'直译',precise:'精确版',compact:'紧凑版',selected:'应用提示','year-control':'年限提示'
};
function repliesFor(pick){
    const result=[];
    for(const [key,label] of Object.entries(cloudTrials)){
        for(const record of D.raw['cloud-oa-'+key]||[]){
            if(record.id===pick.id&&record.source===pick.source)result.push({key,label,record});
        }
    }
    return result;
}
function hasStylePair(replies){
    return ['literal','natural'].every(style=>replies.some(t=>t.key==='holdout'&&t.record.variant===style));
}
function cloudAuditPanel(info){
    if(!info?.reviews)return null;
    const rows=Object.entries(info.checks).map(([label,c])=>[label,num(c.hit+c.miss),num(c.hit),num(c.miss)]);
    const panel=more('AI 复核 · '+info.samples+' 条原文，'+info.responses+' 份 OpenAI 回复',
        hint('同一原文可能尝试多套策略。列出所有短句回复，保留试连与早期提示，文档单独统计。各次回复并非独立样本。'),
        table(['判断','回复数','命中预设规则','未命中'],rows,true),
        hint('“保留”表示主旨与主要限定条件保留。“措辞”标记不够自然、缩写不一致或语境有歧义。“偏差”标记新增前提或关键含义变化。由 AI 查看原文和回复后判断，未做独立人工评审。'),
        p('同一轮的 '+info.styles+' 组直译与自然意译中，有 '+info.changed+' 组答复文字不同，包含标点与空格差异。'),
        row(link('年与年龄','samples/m01/cloud'),link('原样保留缩写','samples/v04/styles'),
            link('反话与语气','samples/s13/cloud'),link('查看偏差样本','samples//deviation')));
    panel.id='cloud-audit';
    return panel;
}
function cloudSample(replies,filter){
    if(!replies.length)return null;
    const style=t=>t.key==='holdout'&&['literal','natural'].includes(t.record.variant);
    const paired=hasStylePair(replies);
    const review=D.api.common?.reviews?.[replies[0].record.id];
    const cards=group=>div('two cloud-answers',...group.map(({key,label,record:r})=>{
        const card=detail(r);
        card.querySelector('h3').textContent=label+' · '+(cloudStrategies[r.variant]||r.variant);
        if(review){
            const grade=review.grades[key+'/'+r.variant];
            card.querySelector('.tags').append(tag('AI · '+grade,grade==='保留'?'ok':grade==='措辞'?'':'warn'));
        }
        return card;
    }));
    const panel=more('OpenAI · '+replies[0].record.model+'　同文实测 '+replies.length+' 次',
        hint('以下为不同批次的原始回复。提示词和术语版本可能不同。未命中规则的结果也列在内，展开可查阅对应输入。'),
        review?p('AI 复核　'+review.comment):null,
        paired?cards(replies.filter(style)):null,
        cards(paired?replies.filter(t=>!style(t)):replies));
    panel.id='cloud-sample';
    panel.open=['cloud','styles','deviation'].includes(filter);
    return panel;
}
function pairView(pick,rows,history,filter){
    const a=rows.filter(r=>r.id===pick.id);
    const body=box(side(row(tag(pick.id),tag(kind(pick.category),'blue'),tag(split(pick.split))),
        pick.id==='fixed'?tag('虚构的替代样本','warn'):null),div('source',pick.source),
        div('two compare',...a.map(detail)),cloudSample(repliesFor(pick),filter));
    if(pick.required)body.append(more('查看预设规则',hint('每个包含项都要匹配，排除项都不能出现。可展开各档的完整记录核对规则误报。'),
        code({包含:pick.required.split(';'),排除:pick.forbidden?.split(';').filter(Boolean)||[]})));
    if(pick.split==='journal')body.append(journal());
    if(history&&['independent','replication'].includes(pick.split)){
        const prior=D.raw['accuracy-'+pick.split].filter(r=>r.id===pick.id);
        body.append(more(split(pick.split)+' 首次运行 · 原始结果',div('two prior',...prior.map(detail))));
    }
    const view=history&&D.reviewed.find(v=>v.id===pick.id);
    if(view)body.append(row(link('AI 语义复核','review/'+pick.id),hint(view.comment)));
    if(pick.id==='fixed')body.append(notice('本样本为虚构英文研究摘要，按空白分隔为 537 词。历史 CDC 样本缺失，两轮数据不能直接比较。'));
    return body;
}
function samples(id,status){
    intro('02','译文逐条对照','对比极速与均衡的实际输出。筛选“三档同文”可展开同一句的 OpenAI 实测记录。全部内容来自本地报告，查看时不会调用 API。');
    const runs=select([['accuracy','统一复测'],['accuracy-prefix','数值保护改动前'],['accuracy-independent','独立组 A 首轮'],['accuracy-domain','术语与否定复测'],['accuracy-replication','独立组 B 首轮'],['accuracy-compare','比较方向修正前']],'accuracy'),
        source=D.raw.accuracy.filter(r=>r.engine==='mozilla'),
        test=select(group('全部样本组',source.map(r=>r.split),split),''),
        category=select(group('全部类型',source.map(r=>r.category),kind),''),
        filter=select([['','全部结果'],['cloud','三档同文'],['styles','含直译与自然意译'],['deviation','云端回复有偏差 · AI 复核'],['miss','任一本地档规则未命中'],['mozilla','极速规则未命中'],['hy3','均衡规则未命中'],['flag','程序建议核对'],['digits','数字数量有差异'],['units','单位数量有差异'],['retry','有重试记录']],status||''),
        searcher=search('搜索编号、原文或本地译文');
    filter.id='sample-filter';
    let pool=D.raw.accuracy;
    const pg=browserPager(source,id,r=>pairView(r,pool,runs.value==='accuracy',filter.value));
    function redraw(start){
        pool=D.raw[runs.value];
        const term=searcher.value.trim().toLowerCase();
        const subset=pool.filter(r=>r.engine==='mozilla'&&(!test.value||test.value===r.split)&&(!category.value||category.value===r.category)).filter(r=>{
            const both=pool.filter(t=>t.id===r.id);
            if(term&&!both.some(t=>(t.id+' '+t.source+' '+t.answer).toLowerCase().includes(term)))return false;
            const f=filter.value;
            if(!f)return true;
            if(f==='cloud')return repliesFor(r).length>0;
            if(f==='styles')return hasStylePair(repliesFor(r));
            if(f==='deviation'){
                const grades=D.api.common?.reviews?.[r.id]?.grades;
                return grades&&repliesFor(r).some(t=>grades[t.key+'/'+t.record.variant]==='偏差');
            }
            return both.some(t=>{
                if(f==='flag')return !!t.review;
                if(f==='digits'||f==='units'){
                    const i=f==='digits'?0:3;
                    return t.marks&&(t.marks[i]!==t.marks[i+1]||t.marks[i+2]>0);
                }
                if(f==='retry')return t.prompts?.some(q=>q.retry)||t.prompts?.length>t.parts&&t.engine==='hy3';
                return (f==='miss'||f===t.engine)&&t.miss?.length;
            });
        });
        pg.apply(subset,start);
    }
    [runs,test,category,filter,searcher].forEach(e=>e.oninput=()=>redraw());
    const reset=button('重置',()=>{[test,category,filter,searcher].forEach(e=>e.value='');runs.value='accuracy';redraw();});
    main.append(box(div('controls',control('运行批次',runs),control('样本组',test),control('类别',category),control('筛选结果',filter)),
        div('controls',control('查找',searcher,true),reset),
        hint('展开模型原始输出可查看引擎直接返回的内容。极速中的中间占位符由应用还原到最终译文。'),cloudAuditPanel(D.api.common)),pg.view);
    redraw(id);
}


const tests={
    'hy-v1':'提示词首轮 · 种子 42','hy-v2':'提示词复测 · 种子 17','hy-holdout':'独立题目与期刊题名',
    'hy-contrast':'统计和否定','hy-ids':'缩写与标识符','hy-fractions':'计数与比例','hy-ratios':'比例提示',
    'hy-long':'537 词整篇推理','hy-semantics / time':'时间和年龄','hy-semantics / talk':'日常语义',
    'cloud-oa-ab':'OpenAI 首轮','cloud-oa-refine':'OpenAI 精简','cloud-oa-holdout':'OpenAI 文体',
    'cloud-oa-stable':'OpenAI 统计与否定','cloud-oa-release':'OpenAI 应用提示与旧提示'};
function appliedHyParameters(){
    const cases=D.raw.accuracy.filter(r=>r.engine==='hy3');
    const calls=cases.flatMap(r=>(r.prompts||[]).map((p,j)=>({id:r.id,j,p})));
    if(!calls.length)return;
    const reference=node('a','hint','腾讯 Hy-MT3 官方推理说明');
    reference.href='https://github.com/Tencent-Hunyuan/Hy-MT3#inference-and-deployment';
    reference.target='_blank';reference.rel='noopener noreferrer';
    const base=calls.filter(({p})=>p.top_k===20&&p.top_p===0.6&&p.repeat_penalty===1.05);
    const current=calls.filter(({p})=>p.stream&&p.cache_prompt===false&&p.seed===42&&
        p.messages?.length===1&&p.messages[0].role==='user');
    const temps=unique(calls.map(c=>c.p.temperature)).sort((a,b)=>a-b);
    const readings=temps.map(t=>{
        const part=calls.filter(c=>c.p.temperature===t),caps=part.map(c=>c.p.max_tokens);
        return [String(t),part.length,bar(part.length,calls.length,'hy'),part.filter(c=>c.id==='fixed').length,
            unique(part.map(c=>c.id)).length,Math.min(...caps)+' – '+Math.max(...caps)];
    });
    const common=base.length===calls.length&&current.length===calls.length;
    const section=box(side(title('均衡档实际用了哪些参数'),reference),
        p('腾讯为 1.8B 版推荐温度 0.7、top_p 0.6、top_k 20 和重复惩罚 1.05，未设置默认系统提示。应用保留术语模板，科研或含数字的文本通常用 0.2，部分密集统计句和本地重试使用 0。'),
        table(['温度','请求数','占比','其中 537 词','涉及样本','输出上限范围'],readings,true),
        hint('本轮 '+cases.length+' 条均衡输入中的 '+calls.length+' 次本地推理请求，包含分段及重试。各温度可能覆盖同一条原文。输出上限以 Token 计，实际长度可能更短。'),
        hint('其中 '+base.length+' 次使用上述 top_p、top_k 和重复惩罚。'+current.length+' 次使用单条用户消息、流式输出和种子 42，关闭跨请求提示缓存。'+(common?'':'请展开确认各次请求。')),
        more('逐次核对采样参数和原文编号',code([['id','请求序号','temperature','top_p','top_k','repeat_penalty','max_tokens'],...calls.map(({id,j,p})=>[id,j+1,p.temperature,p.top_p,p.top_k,p.repeat_penalty,p.max_tokens])].map(x=>x.join('   ')).join('\n'))));
    section.id='hy-parameters';
    section.dataset.valid=String(common);
    section.dataset.count=String(calls.length);
    main.append(section);
}
function experiments(run){
    intro('03','提示词对比与原始记录','在同一实验内仅比较各变体都有的输入。不同轮次的样本和配置可能变化。复测时保留了失败样本，不对译文做人工改写。');
    const variants=select(D.experiments.map((e,i)=>[i,tests[e.name]||e.name]),0);
    const metrics=div(''),examples=div('');
    function compare(){
        const exp=D.experiments[Number(variants.value)],scope=exp.name.split(' / ')[0];
        const pool=D.raw[scope].filter(r=>r.split!=='speed'&&exp.variants.some(v=>v.name===r.variant));
        const common=unique(pool.map(r=>r.id)).filter(k=>exp.variants.every(v=>pool.some(r=>r.id===k&&r.variant===v.name)));
        const ref=common.map(k=>pool.find(r=>r.id===k));
        const max=Math.max(...exp.variants.map(t=>t.ms));
        const chooser=browserPager(ref,null,r=>div('',div('source',r.source),div('two',...exp.variants.map(v=>detail(pool.find(t=>t.id===r.id&&t.variant===v.name))))));
        metrics.replaceChildren(side(row(tag(exp.name),tag(common.length+' 条相同输入','ok'))),
            table(['变体','规则命中','数字匹配','首字中位数','耗时中位数','相对时长','总 Token'],exp.variants.map(v=>[
                v.name,rule(v),marks(v.marks),ms(v.first),ms(v.ms),bar(v.ms,max,scope.startsWith('hy-')?'hy':'oa'),v.tokens?num(v.tokens):'—']),true),
            hint('空白项表示没有对应标注或记录。先看具体译文，再比较速度。模型首字可能受网络和提示词缓存影响。'));
        examples.replaceChildren(chooser.view);
    }
    variants.onchange=compare;
    main.append(box(title('同一原文，切换策略'),div('controls',control('选择实验',variants,true)),metrics,
        more('变体说明',list(
            'zh 与 en 分别使用中文和英文指令，system 与 both 分别考察系统消息和组合消息，context 考察前文注入。',
            'enhanced 加入术语和数值注意项。low 降低温度，greedy 测试确定性解码。完整请求以各条记录为准。',
            '应用在科研和数值密集内容使用低温度。口语按需提供相关习语。涉及否定对照时，减少自动术语干扰，保留用户自定义条目。',
            'OpenAI 的 legacy 为历史提示，short、compact 和 brief 为精简变体。selected 为该轮开发选用的提示。后续另有时间单位复测。',
            '整篇推理记录与应用分段计时口径不同。只有载入同一实验的相同样本才适合逐条比较。'))),
        box(title('查看这一轮的原始输出'),examples));
    compare();
    appliedHyParameters();
    const archive=box(title('全部实验记录'),hint('可以按批次和关键词查找一个实验的全部记录，包括仅有一个变体的样本和真实 PDF 片段。'));
    const source=select([...D.families.app,...D.families.hy,...D.families.oa].map(k=>[k,k+'  ·  '+D.raw[k].length+' 条']),run||'cloud-oa-release');
    const lookup=search('变体、编号或正文');
    const pg=browserPager(D.raw[source.value],null,r=>div('',row(tag(r.id),tag(kind(r.category)),tag(r.variant||r.engine),r.variant?.startsWith('prefix-')?tag(r.repeat?'逆序':'正序'):null),
        div('source',r.source),detail(r)),r=>r.id+' · '+(r.engine||r.variant)+' · '+r.source.slice(0,42));
    const show=()=>{
        const s=lookup.value.toLowerCase().trim();
        pg.apply(D.raw[source.value].filter(r=>[r.id,r.engine,r.variant,r.source,r.answer,r.raw].join(' ').toLowerCase().includes(s)));
    };
    source.onchange=show;lookup.oninput=show;
    archive.append(div('controls',control('记录文件',source),control('查找',lookup,true)),pg.view);
    main.append(archive);
    main.append(box(title('本地迭代记录'),hint('相同的前 53 条题目用于横向检查，后续新增样本不混入这一列。首轮和后续开发期间的其他负载不同。'),
      table(['批次','引擎','输入数','共同规则命中','537 词耗时','长文数字匹配'],D.history.map(h=>[h.name,name(h),h.count,rule(h.common),ms(h.long?.ms),marks(h.long?.marks)]),true)));
}
function review(id){
    intro('04','语义复核','逐条对照 173 个短句或短段落的原文和两份译文。包含独立组 A、B 的全部 48 条，以及期刊题名、口语、新闻、广告、专利和医学统计样本。');
    const a=local('mozilla'),b=local('hy3'),items=D.reviewed;
    main.append(box(title('首次运行与改进后复测'),table(['样本组','极速首次','极速复测','均衡首次','均衡复测'],[
        ['独立组 A',rule(a.before),rule(a.independent),rule(b.before),rule(b.independent)],
        ['独立组 B',rule(a.beforeB),rule(a.replication),rule(b.beforeB),rule(b.replication)]]),
        hint('表内数字是关键词和排除规则命中数。两组均在开发时编写，在首次运行后用于修正问题。点击样本编号可查看首次译文和当前译文。')));
    main.append(notice('下方为 AI 逐句阅读后的判断，可能有误。没有医学专家审定或独立人工评分。为便于复查，备注与实际译文的 SHA-256 绑定，不改动模型输出。'));
    if(D.recheck){
        const c=D.recheck;
        const byEngine=['mozilla','hy3'].map(e=>{
            const a=c.ratings[e],f=r=>['保留','措辞','偏差','待上下文'].map(k=>r[k]||0).join(' / ');
            return [engines[e],c.changes.filter(t=>t.engine===e).length+' / 173',f(a.previous),f(a.current)];
        });
        const block=more('与前一版对照 · '+c.changes.length+' 份短句译文发生变化',
            table(['档位','译文变化','调整前各级数量','本轮各级数量'],byEngine,true),
            hint('四个数字依次对应保留、措辞、偏差、待上下文。仅重新评读变化的译文。下面保留两轮的原始文本，长文结果另列在速度与费用页。'),
            ...c.changes.map(t=>sub(side(link(t.id.toUpperCase()+' · '+t.focus,'review/'+t.id),tag(engines[t.engine])),
                p(t.source),hint('调整前 · '+t.old),p(t.previous),hint('本轮 · '+t.current),p(t.answer),hint(t.comment))));
        block.id='quality-updates';
        main.append(block);
    }
    const grades=['保留','措辞','偏差','待上下文'],palette={'保留':'ok','措辞':'','偏差':'warn','待上下文':'blue'};
    const data=items.map(x=>({...x,rows:D.raw.accuracy.filter(r=>r.id===x.id)}));
    const problems=['mozilla','hy3'].map(engine=>{
        const good=data.filter(x=>!x.rows.find(r=>r.engine===engine).miss.length);
        const flagged=data.filter(x=>x.rows.find(r=>r.engine===engine).miss.length);
        return [engines[engine],good.length,good.filter(r=>r[engine]==='偏差').length,flagged.length,flagged.filter(r=>r[engine]==='保留').length];
    });
    main.append(box(title('关键词规则可能漏掉哪些问题'),
        table(['档位','满足规则','其中评读发现偏差','不满足规则','其中评读认为保留'],problems,true),
        p('原来的关键词和排除规则保持不变。例如，否定可以有不止一种表达，保留两个数也可能把一个分数单位错换成百分比。点击示例可查看两份译文。','hint'),
        row(link('C10 · 未达统计学显著','review/c10'),link('E04 · 分数与百分点','review/e04'),link('E08 · 否定修饰谁','review/e08')),
        hint('补评的 112 组按译文摘要排列。评读时隐藏档位，评读者此前看过部分开发结果，且知道样本用途。此处没有把 AI 评语当作最终正确答案。')));
    const counts=box(title('逐句记录'),hint('“保留”表示关注的关键信息得以保留。“措辞”提示用词或流畅度问题。“偏差”表示存在漏译、增译或含义改变。“待上下文”表示仅凭当前句难以决定。'));
    const subset=select([['','全部范围'],['independent','独立组 A'],['replication','独立组 B'],['extra','其余样本']]),
        focus=select([['','全部判断'],...grades]),which=select([['','任一引擎'],['mozilla','极速'],['hy3','均衡']]),
        term=search('搜索原文、编号、重点或备注'),grid=div('');
    const active=(r)=>[r.mozilla,r.hy3].includes('偏差');
    const navigate=browserPager(data,id||'q12',r=>div('',side(row(tag(r.id),tag(r.focus,'blue')),link('查看原始记录','samples/'+r.id)),
        div('source',r.rows[0].source),div('two',...r.rows.map(t=>sub(side(node('h3','',name(t)),tag(r[t.engine],palette[r[t.engine]])),div('answer',t.answer),hint(t.miss.length?'未满足 · '+t.miss.join('　'):'满足关键词条件')))),
        div('note',r.comment)),r=>r.id+' · '+r.focus+' · '+r.rows[0].source.slice(0,48));
    function render(){
        const q=term.value.trim().toLowerCase();
        const inScope=data.filter(r=>{
            const category=r.rows[0].split;
            return (!subset.value || (subset.value==='extra'?!['independent','replication'].includes(category):subset.value===category))&&
                (!q||[r.id,r.focus,r.comment,r.rows[0].source,...r.rows.map(t=>t.answer)].join(' ').toLowerCase().includes(q));
        });
        const rows=inScope.filter(r=>!focus.value|| (which.value?r[which.value]===focus.value:[r.mozilla,r.hy3].includes(focus.value)));
        grid.replaceChildren(table(['引擎',...grades,'共计'],['mozilla','hy3'].map(k=>[engines[k],...grades.map(g=>inScope.filter(r=>r[k]===g).length),inScope.length]),true),
             hint('表格按范围和搜索内容统计。判断与引擎筛选只影响下方逐条浏览。'));
        navigate.apply(rows,id||'q12');
    }
    for(const e of [subset,focus,which,term])e.oninput=render;
    counts.append(div('controls',control('范围',subset),control('查找',term,true)),grid,
        div('controls',control('判断',focus),control('筛选依据',which)),navigate.view);
    main.append(counts,box(title('值得再看的例子'),row(...items.filter(active).map(r=>link(r.id+' · '+r.focus,'review/'+r.id)))));
    render();
}
function logicPanel(){
    if(!D.pairs)return;
    const tests=D.pairs,rows=D.raw.logicpairs;
    const reading=browserPager(tests,null,item=>{
        const source=rows.filter(x=>x.id.startsWith(item.id));
        const earlier=D.firstPairs.find(x=>x.id===item.id);
        const showNote=r=>div('note',row(...['mozilla','hy3'].map(k=>tag(engines[k]+'　'+r[k],r[k]==='保留'?'ok':'warn'))),p(r.comment));
        return div('',row(tag(item.id),tag(item.focus,'blue'),tag('复测')),
            ...['a','b'].map((v,i)=>{
                const cases=source.filter(x=>x.id===item.id+v);
                return div('',div('source',v.toUpperCase()+'　'+cases[0].source),
                    hint('判定重点　'+item.criterion[i]),div('two',...cases.map(detail)));
            }),showNote(item),more('首测译文和复核意见',showNote(earlier),
                ...['a','b'].map(v=>div('two',...D.raw['logic-first'].filter(x=>x.id===item.id+v).map(detail)))));
    },r=>r.id+' · '+r.focus);
    const labels=['保留','部分偏差','双句偏差','待核'];
    const panel=box(side(title('15 组关键关系对照'),row(link('首测记录','experiments/logic-first'),link('中间轮','experiments/logic-second'),link('复测记录','experiments/logicpairs'))),
        hint('每对句子调换主客体、否定、时间、数量或限定关系。首测前先固定判定重点。翻译时没有把另一个句子和判定提示传给模型。'),
        table(['轮次','档位','两句都保留','一句有偏差','两句有偏差','待核'],[D.firstPairs,tests].flatMap((set,i)=>['mozilla','hy3'].map(k=>[
            i?'复测':'首次',engines[k],...labels.map(l=>set.filter(r=>r[k]===l).length)]))),
        hint('复测前处理了结论强度、信息披露范围、失访和专利条件，复测样本已参与迭代。逐条 AI 复核仅评价指定关系，仍可能有误，未由独立专家评审。'),reading.view);
    panel.id='logic-pairs';
    main.append(panel);
}
function showAmounts(){
    if(!D.amounts?.length)return;
    const rows=D.raw.amounts;
    const label={'amounts-before':'初始模型','amounts-first':'首轮保护','amounts-protected':'全部替换','amounts':'最终策略'};
    const pager=browserPager(rows.filter(r=>r.engine==='mozilla'),null,item=>{
        const ref=item.scaleReference;
        const pair=key=>div('two',...D.raw[key].filter(a=>a.id===item.id).map(r=>div('',tag(r.amountMatch?'指定数值齐全':'存在数值差异',r.amountMatch?'ok':'warn'),detail(r))));
        return div('',row(tag(item.id),tag(item.split==='fresh'?'扩展组':'首组','blue')),div('source',item.source),
            hint('按原币种或个数展开　'+(ref.unit==='count'?'计数':ref.unit)+'　'+ref.amounts.split(' ').map(x=>Number(x).toLocaleString('en-US')).join('、')),
            pair('amounts'),more('查看早期译文',...['amounts-before','amounts-first','amounts-protected'].filter(key=>D.raw[key].some(x=>x.id===item.id)).map(key=>div('',node('h3','',label[key]),pair(key)))));
    },r=>r.id+' · '+r.source.slice(0,55));
    const section=box(side(title('金额与数量级的双向换算'),link('核对原始记录','experiments/amounts')),
        hint('20 条开发样本，随后加测另外 12 条。用独立十进制脚本比对原始金额或个数，包括负号和币种。1,607 万元等于 16.07 million yuan。没有进行汇率转换。'),
        table(['轮次','档位','样本','数值及币种齐全','未通过编号'],D.amounts.filter(r=>r.name!=='amounts-protected').map(r=>[
            label[r.name],name(r),r.split==='fresh'?'扩展组':'首组',r.ok+' / '+r.n,r.misses.join('、')||'—'])),
        hint('样本按句计分。扩展组第一次测量在首轮保护时，后来也参与了迭代。通过只表示指定金额或个数都出现，不检查账目含义、分组、其他数字或措辞。全部替换实验保留在下方展开项。'),
        pager.view);
    section.id='amounts';
    main.append(section);
}
function showJournals(){
    if(!D.journals)return;
    const rows=D.journals.rows;
    const rubric=['错漏','部分保留','明确保留'];
    const cell=g=>tag(rubric[g],['warn','blue','ok'][g]);
    const panel=box(side(title('独立期刊样本 · 6 篇完整摘要'),tag('18 个核对点','blue')),
        hint('Nature、Science、Cell 各两篇完整摘要，共 964 个以空白分隔的词。固定摘要与每篇三项核对条件后，每档预热一次，应用按默认文体翻译，不向引擎传入核对条件。'),
        table(['档位','明确保留','部分保留','错漏','总耗时','模型调用'],[0,1].map(index=>{
            const all=rows.map(m=>m.runs[index]),grades=all.map(r=>r.grades).join('');
            return [name(all[0]),...['2','1','0'].map(g=>grades.split(g).length-1),ms(sum(all.map(r=>r.ms))),sum(all.map(r=>r.calls))];
        }),true),
        hint('单次 AI 评阅。每篇随机交换两份应用译文的次序，每档各有三篇排在前面。评完全部核对点后揭晓档位。小样本中可从措辞推测引擎，不能替代独立专家审校。发现的源词典错误在评完后另行更正，原始评分保留。'),
        ...rows.map(m=>{
            const a=node('a','go',m.by+' · PubMed');a.href=m.url;a.target='_blank';a.rel='noopener noreferrer';
            return more(m.journal+'　'+m.topic+'　· '+m.words+' 词',
                row(a,tag('先展示'+lens[m.first])),
                table(['核对点','极速','均衡'],[0,1,2].map(i=>[m['check'+(i+1)],...m.runs.map(r=>cell(r.grades[i]))]),true),
                p(m.note),
                table(['档位','首字响应','摘要耗时','程序提醒'],m.runs.map(r=>[name(r),ms(r.first_ms),ms(r.ms),r.hint||'无']),true));
        }),
        hint('核对点与评语供软件测试使用。来源为 Europe PMC 的 MED 记录。报告存放来源、评分和摘要校验值。机译内容只保留在本机测试目录。'));
    if(D.journals.release){
        const current=D.journals.release;
        panel.append(more('本轮重跑 12 份摘要 · 与上次相比有 '+current.filter(r=>r.changed).length+' 份译文发生变化',
            hint('本轮只比较相同原文的输出变化、耗时和数值交集。上面的匿名评读保留原始分数。'),
            current.some(r=>r.id==='39558077'&&r.engine==='mozilla'&&!r.inline_before&&r.inline_now)?
                hint('PMID 39558077 的极速译文在引文调整前漏掉了句末编号 [1,2]。本轮复测已保留。'):null,
            table(['期刊','档位','译文不同','术语表不同','数字匹配','耗时'],current.map(r=>[
                rows.find(m=>m.id===r.id).journal,name(r),r.changed?'是':'否',r.glossary_changed?'是':'否',marks(r.marks),ms(r.ms)])),
            more('本轮摘要校验值',code(current))));
    }
    panel.id='journal-abstracts';main.append(panel);
    const correction=D.journals.replay;
    if(correction){
        const subset=correction.rows.filter(r=>r.changes.length);
        const repeat=box(side(title('词典勘误 · 相同摘要复测'),tag('不计入上面的盲评','blue')),
            hint('上面的评分和时间来自勘误前的首次运行。四部 NAER 词典共核验 '+num(sum(Object.values(correction.counts)))+' 行的来源文件校验值。相邻行的重复释义筛出 '+correction.flagged+' 组待查候选，结合其他拼写问题，共有 '+correction.verified.length+' 条经逐条核对后做了本地勘误。'),
            table(['档位','匹配术语','旧释义','替换为','旧词出现次数','新词出现次数'],subset.flatMap(r=>r.changes.map(c=>[
                name(r),c.word,c.previous,c.now,c.prior_counts[0]+' → '+c.final_counts[0],c.prior_counts[1]+' → '+c.final_counts[1]])),true),
            hint('次数按整篇译文中的字符串统计，含原本就有的词。另 '+(correction.rows.length-subset.length)+' 份没有涉及上述更改的译文均与首次完全相同。复测仅检查术语，未重新评分。上游原始表保持不变，用户术语仍优先。'),
            more('十二份复测的耗时和校验值',code(correction)));
        repeat.id='dictionary-replay';main.append(repeat);
    }
}
function statisticalExamples(extra=false){
    const subjects=extra==='subjects',fields=extra==='fields'||subjects;
    const audit=subjects?D.subjects:fields?D.fields:extra?D.followup:D.statistics;
    const prefix=subjects?'stat4-':fields?'stat3-':extra?'stat2-':'stat-';
    if(!audit)return;
    const titles={central:'均值与中位数',spread:'离散程度与分位数',interval:'区间和界值',
        effect:'效应量与变化',inference:'统计推断',control:'非统计语境'};
    const batches=subjects?['subjects','fields','transfer','validation','development']:fields?['fields','transfer','validation','development']:extra?['transfer','validation','development']:['validation','development'],models=['mozilla','hy3'];
    const moreTitles={bayes:'区间和分布',rates:'率与临床效应',money:'金额与币种',contrast:'日常对照'};
    const fieldsTitles={school:'返校与再入院',time:'随访量和发生率',interval:'区间、效应和混杂',everyday:'日常语境和界面文字'};
    const label=s=>s==='subjects'?'新增 32 句':s==='fields'?(subjects?'第三轮样本复测':'新样本'):fields&&s==='transfer'?'第二轮样本复测':extra?(s==='transfer'?'新样本':s==='validation'?'原留出组复测':'原调试组复测'):(s==='validation'?'留出验证':'调试');
    const namesFor=s=>s==='subjects'?{time:'否定与随访量',interval:'统计界值和人数',method:'回归方法和中位数'}:s==='fields'?fieldsTitles:s==='transfer'?moreTitles:titles;
    const set=div('');
    const rows=div(''),samples=div(''),chosen=div('');
    const source=select(batches.map(s=>[s,label(s)]),batches[0],reset);
    let group;
    function reset(){
        group=select([['all','全部主题'],...Object.entries(namesFor(source.value))],'all',refresh);
        group.id=prefix+'topic';set.replaceChildren(control('主题',group));
        verdict.value='all';refresh();
    }
    const verdict=select([['all','全部译文'],['change','评分有变化'],['loss','评分下降'],['check','仍有问题']],'all',refresh);
    const result=(r)=>tag(r.score,r.score==='保留'?'ok':'warn');
    function draw(id){
        const example=audit.cases.find(x=>x.id===id);
        if(!example){chosen.replaceChildren(hint('这个组合没有符合条件的译文。'));return;}
        const columns=models.map(engine=>{
            const lines=(subjects?['before','after','replay']:['before','after']).map((stage,i)=>{
                let run=fields?audit.trials[(example.split==='fields'?1:example.split==='transfer'?0:2)+3*i]:
                    extra?(example.split==='transfer'?(i?'relations-check':'relations-probe'):(i?'relations-retest':'relations-final')):
                    (i?'relations-final':'relations-base');
                if(subjects){
                    const pos=example.split==='subjects'?0:example.split==='fields'?1:example.split==='transfer'?2:3;
                    run=i===0?[audit.trials[0],'fields-new','fields-current','fields-repeat'][pos]:
                        i===1?audit.trials[pos+1]:audit.release.trials[pos];
                }
                const a=D.raw[run].find(t=>t.id===id && t.engine===engine);
                const r=(i===2?audit.release:audit).details.find(t=>t.id===id && t.engine===engine && t.stage===(i===2?'after':stage));
                return div('',side(hint((i===2?'修订复测':i?'调整后':'调整前')+' · '+ms(a.ms)),result(r)),p(a.answer),hint(r.why),
                    r.hint?hint('应用提示 · '+r.hint):null,
                    more('原始回复与请求',code({译前词表:a.glossary,模型回复:a.model_outputs,请求:a.prompts})));
            });
            return sub(node('b','',engines[engine]),...lines);
        });
        chosen.replaceChildren(p(example.source),hint('预设核对项 · '+example.criterion),div('two',...columns));
    }
    function refresh(){
        const topic=group.value,part=source.value,focus=verdict.value;
        const items=audit.cases.filter(x=>x.split===part && (topic==='all'||x.category===topic));
        const current=subjects?audit.release:audit;
        const totals=models.map(engine=>{
            const score=['before','after'].map(stage=>{
                const r=current.summary.find(a=>a.engine===engine && a.stage===stage && a.split===part);
                return topic==='all'?r:r.groups[topic];
            });
            const changes=current.moves.filter(x=>x.engine===engine && items.some(i=>x.id===i.id));
            const b=score[1];
            const middle=audit.summary.find(a=>a.engine===engine&&a.stage==='after'&&a.split===part);
            const initial=topic==='all'?middle:middle.groups[topic];
            return [engines[engine],score[0].ok+' / '+b.total,...(subjects?[initial.ok+' / '+b.total]:[]),b.ok+' / '+b.total,b.unsure,b.wrong,
                changes.filter(x=>x.improved).length,changes.filter(x=>!x.improved).length,ms(b.warm_ms)];
        });
        rows.replaceChildren(table(['档位','调整前保留',...(subjects?['初测保留','复测保留']:['调整后保留']),'存疑','错误','改善','下降','热运行中位数'],totals,true));
        const matches=items.filter(x=>focus==='all' ||
            (focus==='check'?current.details.some(a=>a.id===x.id && a.stage==='after' && a.score!=='保留'):
             current.moves.some(a=>a.id===x.id && (focus==='change'||!a.improved))));
        if(!matches.length){samples.replaceChildren();draw(null);return;}
        const entries=matches.map(x=>[x.id,x.id+'　'+namesFor(part)[x.category]]);
        const first=matches.find(x=>current.moves.some(m=>m.id===x.id))||matches[0];
        const test=select(entries,first.id,()=>draw(test.value));
        test.id=prefix+'example';
        samples.replaceChildren(control('选择原文',test),hint('共 '+matches.length+' 条。条件筛选只影响下方的逐句对照。'));
        draw(first.id);
    }
    source.id=prefix+'set';verdict.id=prefix+'result';
    reset();
    const panel=box(side(title(subjects?'否定对象与区间界值 · 第四轮':fields?'跨领域词义与随访量 · 第三轮':extra?'术语和币种 · 第二轮验证':'统计概念和对应数值 · 第一轮'),
        tag(subjects?'32 句新样本 · 240 句复测':fields?'64 句新样本 · 176 句复测':extra?'80 句新样本 · 96 句复测':'96 句 · 中英双向','blue')),
        subjects?p('固定第四轮方案后新增 32 句。初测发现强制替换回归方法名称会改变主客体，修订后仅在明显错译时尝试本地重译。下方复测已使用初测反馈。存疑、错误和耗时取自复测，改善与下降均相对于调整前。'):
        fields?p('固定调整方案后另编四组样本，每组 16 句。考查学校与医院的同形词、随访量、区间和非医学语境。旧样本在调整前重跑，两档共 352 份结果的请求、模型回复、译文和提示与第二轮一致。'):
        extra?p('先固定第二轮代码，再新增四组样本，各含 20 句。除统计概念和金额外，也用利率、学校、道路和重量等语境检查误改。复测沿用第一轮结束时的译文作基准，原留出组已用于分析问题。'):
            p('第一轮自编样本各半用于调试与留出验证。对照均值、离散程度、置信区间、效应量和否定关系，也检查道路、日常用语等语境。'),
        row(control('样本',source),set),rows,
        hint('按固定核对项判读。保留表示目标关系完整，存疑包括含义含混或不完整，错误包括概念错译、数值错配及关键限制丢失。'+(subjects?'':'存疑、错误和耗时均为调整后结果。')),
        extra?hint('新样本由同一 AI 在隐藏模型和轮次后按预设核对项判读，未做外部专家复核。复测复用已有评分，只补评发生变化的译文。'):
            hint('留出组在方案确定后才按编号评读，隐藏模型、轮次和程序提示。同一原文的相同译文只评一次。调试时已见过调试组输出。评分来自 AI，未做医学专家复核。'),
        row(control('逐句筛选',verdict),samples),chosen);
    panel.id=subjects?'subject-comparison':fields?'contextual-comparison':extra?'statistical-followup':'statistical-comparison';main.append(panel);
    if(!extra){statisticalExamples(true);statisticalExamples('fields');statisticalExamples('subjects');}
}
function showProcedures(){
    const audit=D.procedures;
    if(!audit)return;
    const engineList=['mozilla','hy3'],items=audit.cases;
    const badge=b=>tag(b?'命中':'待核对',b?'ok':'warn');
    const lines=[];
    for(const group of ['development','validation'])for(const e of engineList){
        const batch=items.filter(t=>t.split===group && t.engine===e);
        lines.push([group==='development'?'辨析组':'扩展组',engines[e],batch.filter(r=>r.before).length+' / '+batch.length,
            batch.filter(r=>r.after).length+' / '+batch.length,batch.filter(r=>r.after && !r.before).length,batch.filter(r=>r.before && !r.after).length]);
    }
    const all=D.raw.procedures.filter(r=>r.engine==='mozilla'),place=div(''),first=items.find(r=>!r.after || r.before===false);
    const pick=select(all.map(r=>[r.id,r.id+'　'+r.category]),first?.id||all[0].id,draw);
    pick.id='procedure-switch';
    function draw(){
        const id=pick.value;
        const one=all.find(r=>r.id===id);
        const columns=engineList.map(engine=>{
            const a=D.raw['procedures-before'].find(r=>r.id===id && r.engine===engine);
            const b=D.raw.procedures.find(r=>r.id===id && r.engine===engine);
            const stat=items.find(r=>r.id===id && r.engine===engine);
            return sub(side(node('b','',engines[engine]),stat.check==='='?tag(stat.identical?'保持原输出':'有变化',stat.identical?'ok':'warn'):row(badge(stat.before),' → ',badge(stat.after))),
                hint('添加前 · '+ms(a.ms)),p(a.answer),hint('添加后 · '+ms(b.ms)),p(b.answer),
                more('查看两次词表、请求和模型回复',code([a,b].map(r=>({匹配词表:r.glossary,请求:r.prompts,回复:r.model_outputs})))));
        });
        const rule=items.find(t=>t.id===id).check;
        place.replaceChildren(p(one.source),div('two',...columns),hint(rule==='='?'对照句按新旧输出逐字一致检查。':'预设匹配条件。分号隔开多项要求，竖线表示任选一项，叹号表示不应出现。'),rule==='='?hint('保持一致不能证明译文正确。'):code(rule));
    }
    draw();
    const pass=items.filter(r=>r.check==='=' && r.identical).length;
    const section=box(side(title('手术与检查术语 · 同句对照'),tag('本地两档','blue')),
        p('专业词典补充 '+audit.labels+' 条名称。另复核 ECDICT 的两条旧释义，在基础与扩展词典中按原词、原译文同时匹配后勘误。'),
        table(['组别','档位','添加前','添加后','新增命中','不再命中'],lines,true),
        hint('两组共 36 个自编句。输入和匹配条件在翻译前固定，词表整理者见过术语。这一检查只看术语线索、少量数字与否定词，不判断整句正确性。另有 12 个非目标句，两档共 '+pass+' / 24 份译文保持一致。'),
        row(control('选择编号',pick)),place);
    section.id='procedure-tests';main.append(section);
}
function showPassages(){
    const data=D.passages;
    if(!data)return;
    const items=data.rows,parts=r=>r.id.split('.'),isFixed=r=>r.id.startsWith('fixed.'),
        kindOf=r=>isFixed(r)?'自编长文':r.id.startsWith('mm')?'CDC 节选':'期刊摘要',
        where=r=>{
            const [key,n]=parts(r);
            return kindOf(r)==='期刊摘要'?'PMID '+key:({fixed:'自编长文',mm7406a1:'CDC 新冠研究',mm7406a2:'CDC 流感研究'}[key]+' · 第 '+n+' 段');
        },grade=(r,e)=>tag((e==='mozilla'?'极速':'均衡')+' · '+r[e],{保留:'ok',措辞:'warn',偏差:'bad'}[r[e]]);
    const grouped=unique(items.map(kindOf)).map(k=>{
        const here=items.filter(r=>kindOf(r)===k);
        const counts=key=>['保留','措辞','偏差'].map(v=>here.filter(t=>t[key]===v).length).join(' / ');
        return [k,here.length,counts('mozilla'),counts('hy3')];
    });
    function draw(r){
        const result=div('subbox',side(node('h3','',where(r)),row(grade(r,'mozilla'),grade(r,'hy3'))),p(r.comment));
        if(isFixed(r)){
            const i=Number(parts(r)[1])-1,split=t=>t.split(/\r?\n/).map(v=>v.trim()).filter(Boolean);
            const examples=['mozilla','hy3'].map(e=>D.raw.accuracy.find(v=>v.id==='fixed'&&v.engine===e));
            result.append(p(split(examples[0].source)[i],'source'),div('two',examples.map(x=>{
                const a=split(x.answer),j=data.joined.fixed-1;
                a.splice(j,2,a.slice(j,j+2).join('\n'));
                return sub(node('h3',x.engine==='mozilla'?'mo':'hy',name(x)),div('answer',a[i]));
            })));
        }else{
            result.append(hint('在本机交付清单的翻译原始记录里搜索 '+parts(r)[0]+'。公开文章的全文和译文未随报告转发。'),
                kindOf(r)==='期刊摘要'?link('期刊文章和题录','external/journal-abstracts'):link('查看 CDC 研究和用时','external/mmwr-tests'));
        }
        return result;
    }
    const pager=browserPager(items,items[0].id,draw,r=>where(r)+' · '+r.focus);
    const mode=select([['all','全部段落'],['mozilla','极速有偏差'],['hy3','均衡有偏差'],['both','两档均有偏差']],'all',()=>{
        pager.apply(items.filter(r=>mode.value==='all'||(mode.value==='both'?[r.mozilla,r.hy3].every(k=>k==='偏差'):r[mode.value]==='偏差')));
    });
    const section=box(side(title('长文中的语义和数据归属'),tag('逐段 AI 复核','blue')),
        hint('按段落核对应用最后显示的译文。表中各档依次为保留、措辞欠佳、语义偏差的段数。单段内发现一处相关含义有变就记为偏差，段落长短差异很大。'),
        table(['样本','段数','极速 · 保留 / 措辞 / 偏差','均衡 · 保留 / 措辞 / 偏差'],grouped,true),
        p('每篇期刊摘要算一段。样本可能已经用于回归，关注点在阅读译文后选择。一次评读仅作查错，不能推算总体准确率，也未经专家审核。','hint'),
        row(control('筛选偏差',mode)),pager.view,
        more('查看原文和译文的校验值',hint('段号按原文非空行计，从 1 开始。为对应原段，合并自编长文译文的第 7、8 行及 CDC 流感研究译文的第 5、6 行。原始记录保持不变。'),code(data)));
    section.id='passage-review';main.append(section);
}
function showClinical(){
    if(!D.clinical)return;
    const c=D.clinical,items=c.passages;
    const summary=r=>num(r.retained)+' / '+num(r.n)+(r.extra?'  ·  多 '+r.extra:'');
    const section=box(side(title('CDC 疫苗研究 · 两篇各 537 词'),tag('首次与复测','blue')),
        p('从美国疾病控制与预防中心（CDC）《发病率和死亡率周报》各取 537 词，保留段落和完整句子，去掉小标题。这两篇与原历史样本不同。首轮后优化了数值、术语保护和分句，复测结果只用于回归。每轮先预热一次。','hint'),
        table(['原文','轮次','档位','首字','全文耗时','数字匹配','单位匹配','带符号百分数','大写缩写'],items.flatMap(t=>t.output.map(r=>[
            t.title,r.phase==='first'?'首次':r.phase==='previous'?'前次复测':r.phase==='unlinked'?'引文调整前':'本轮复测',name(r),ms(r.first),ms(r.ms),marks(r.marks),marks(r.marks,3),summary(r.percent),summary(r.codes)])),true),
        hint('按原文和译文中的出现次数比对。百分数保留负号，大写缩写按连续两个或更多英文大写字母统计。把英文月份或数词译成阿拉伯数字也会产生差异。完全匹配仍可能存在分组、分母和结论错误。'),
        c.note?notice(c.note):null,
        ...items.map(t=>{
            const a=node('a','go',t.by);a.href=t.url;a.target='_blank';a.rel='noopener noreferrer';
            return row(a,tag(t.paragraphs+' 段 · '+t.words+' 词'));
        }),
        node('h3','','均衡档的数值密集句测试'),
        p('从这两篇研究中取出 27 段至少含 3 个数字的文本，每段用四套提示分别推理。表中为直接模型输出，未经过应用的数值保护。','hint'),
        table(['策略','采样温度','数字','带符号百分数','英文标识符','耗时中位数'],c.trials.map((t,i)=>[
            ['基础提示','强调百分比','增加缩写提示','缩写提示与零温度'][i],String(t.temp),summary(t.numbers),summary(t.percent),summary(t.symbols),ms(t.median)]),true),
        hint('斜杠组合和数字后缀在此实验中作为同一个标识符。零温度有助于保留缩写，仍可能遗漏分组百分比。交付版另对只出现一次的数值和对应注记做配对校验。'),
        more('输入、输出摘要和截取范围',code(c),hint('start 和 stop 是从零开始的句序，包含起点、排除终点。采样与验证见 Clinical.py。公开文章的模型原文和译文保留在本机测试目录。')),
        notice('仅用于软件评测。译文未经 CDC 审核。引用和链接不表示 CDC、ATSDR、美国卫生与公众服务部或美国政府对本工具和结果的认可。'));
    section.id='mmwr-tests';
    main.append(section);
}
function showSpecialty(){
    const data=D.specialty;
    if(!data)return;
    const titleOf={dev:'第一组',test:'第二组',count:'计数复核',zh:'中译英'};
    const kinds={specialty:'科室与称谓',method:'方法名',control:'普通对照',clinicians:'医生计数',departments:'科室计数',report:'研究与数据',daily:'日常表达',instruction:'原文包含指令'};
    const fast=data.groups.filter(v=>v.group!=='zh'&&v.category!=='control'),controls=data.groups.filter(v=>v.category==='control');
    const latest=g=>g.stats[g.stats.length-1];
    const format=(g,k,round)=>g.stats[round][k]+' / '+g.n;
    const matches=sum(controls.map(g=>g.n-latest(g).changed)),total=sum(controls.map(g=>g.n));
    const translation=data.groups.filter(g=>g.group==='zh');
    const info=div('subbox'),container=div('row'),entries=data.entries;
    const filter=select([['','全部样本'],['dev','第一组'],['test','第二组'],['count','计数复核'],['zh','均衡 · 中译英'],['miss','译名或拼写未命中'],['control','普通对照'],['instruction','原文包含指令']],'',()=>refill());
    const cases=select([],null,draw);
    function draw(){
        const v=entries.find(t=>t.id===cases.value);
        if(!v){info.replaceChildren(hint('没有符合条件的样本。'));return;}
        const answers=v.answers,show=(val,i)=>p(val||v.errors[i]||'没有返回译文','answer');
        info.replaceChildren(side(node('b','',v.id+'　'+kinds[v.category]),tag(v.split==='zh'?'均衡':'极速','blue')),
            p(v.source),v.target!=='-'?hint('目标片段　'+v.target.split('|').join(' / ')):hint('本项不按译名打分'),
            hint('调整前'),show(answers[0],0),hint('本轮译文'),show(answers.at(-1),answers.length-1),
            v.review?hint('程序提醒　'+v.review):hint('程序未标记疑点'),
            more('模型原始回复与中间轮次',code({model:v.replies,intermediate:answers.slice(1,-1),errors:v.errors,first_ms:v.first,total_ms:v.ms})));
    }
    function refill(initial){
        const key=filter.value;
        const filtered=entries.filter(v=>!key||v.split===key||v.category===key||key==='miss'&&v.hit===false);
        cases.replaceChildren(...filtered.map(v=>{
            const el=node('option','',v.id+'　'+v.source.slice(0,42)+(v.source.length>42?'…':''));el.value=v.id;return el;
        }));
        if(initial)cases.value=initial;
        draw();
    }
    refill('D03');
    container.append(control('类别',filter),control('选择句子',cases,true));
    const panel=box(side(title('科室、方法名称与翻译指令'),tag(entries.length+' 条自编样本','blue')),
        p('科室名替换成占位符后，模型可能看不出它指人还是机构。本轮补充了专业称谓和具名方法，并在极速档一起处理紧邻的数量词。'),
        table(['组别','关注点','调整前','首次补词','本轮','统一连字符后'],fast.map(g=>[titleOf[g.group],kinds[g.category],
            format(g,'hits',0),format(g,'hits',1),format(g,'hits',g.stats.length-1),format(g,'normalized',g.stats.length-1)]),true),
        hint('只查给定片段。人名方法按英文拼写与连字符逐字匹配，已有通行中文译名也可能不计分。医生及科室计数只接受指定量词。普通对照中有 '+matches+' / '+total+' 条译文未变。'),
        hint('第二组和计数复核用于找错，后续又做了修订。这里的结果可用于回归测试。T09 的称谓正确，但 draft 误成“选秀”。C25 中数量词符合要求，语序仍生硬。'),
        node('h3','','中译英是否混入翻译指令'),
        table(['内容','样本','首轮异常返回','本轮异常返回','本轮多次生成','本轮无结果'],translation.map(g=>[
            kinds[g.category],g.n,g.category==='instruction'?'—':g.stats[0].echoed,g.category==='instruction'?'—':latest(g).echoed,
            latest(g).repeated,latest(g).errors]),true),
        hint('异常返回按回答开头是否同时提到单位、统计符号、缩写来筛查。原文包含相似操作指令时不计这一项。多次生成可能也由其他检查触发，均未调用云端。'),
        container,info);
    panel.id='specialty';main.append(panel);
}
function showFileLabels(){
    const data=D.fileNames;
    if(!data)return;
    const cases=data.groups.flatMap(g=>g.examples);
    const detail=div('subbox');
    const selectCase=select(cases.map(v=>[v.id,v.id+'　'+v.target.split(' ')[0]]),'F24',draw);
    selectCase.id='file-case';
    function draw(){
        const value=cases.find(t=>t.id===selectCase.value);
        detail.replaceChildren(node('b','',value.source),
            ...value.answers.map((s,i)=>div('',hint(['调整前','两个方向都新增保护','仅英译中新增保护'][i]),p(s))),
            more('本轮模型原始回复',code(value.model)));
    }
    draw();
    const item=data.case;
    const panel=box(title('带数字的文件名'),
        p('复测句内引文时，旧译文中的连续重复触发了提醒。逐项检查后发现模型把三个文件名分成了若干片段。将带数字的文件名作为整体交给程序保护，翻译后再放回原位。'),
        sub(hint('触发复查的 Y45'),p(item.source),hint('改动前'),p(item.before),p(item.warning,'hint'),hint('改动后'),p(item.after)),
        table(['组别','调整前完整文件名','本轮完整文件名','整句全部保留','普通对照未变'],data.groups.map(g=>[
            g.key==='F'?'首组':'追加组',g.stats[0].kept+' / 45',g.stats[2].kept+' / 45',g.stats[2].complete+' / 32','16 / 16']),true),
        hint('中译英原有机制已保留测试中的文件名。给它增加占位符反而使部分操作词丢失，故额外保护仅用于英译中。这里按区分大小写的名称及出现次数核对，不能代表所有扩展名或整句准确率。'),
        control('比较两个方向的三次试验',selectCase,true),detail,
        more('复测了哪些旧样本',p('引文和多义词共 352 份，病名及其对照 192 份，数字断句与混排 156 份。比较应用译文、模型输入和原始回复、术语及提醒。700 份里只有 Y45 发生变化。'),code(data.rechecks)));
    panel.id='file-labels';main.append(panel);
}
function showCompoundNames(){
    const study=D.diagnoses;
    if(!study)return;
    const names={D:'开发 D',T:'转移 T',V:'边界 V',Z:'留出 Z'};
    const list=study.examples,detail=div('subbox');
    const choose=select(list.map(v=>[v.id,v.id+'　'+(v.kept?'补全':'仍缺失')]),'Z03',draw);
    choose.id='diagnosis-sample';
    function draw(){
        const v=list.find(x=>x.id===choose.value);
        detail.replaceChildren(side(node('b','',v.id+'　'+v.target.split('+').join(' / ')),tag(v.kept?'病名完整':'仍需核对',v.kept?'ok':'')),
            p(v.source),hint('调整前'),p(v.before),hint('本轮输出'),p(v.after),
            more('查看实际输入与原始模型返回 · '+v.calls+' 次',...v.prompt.map((o,i)=>sub(code(o),p(v.model[i])))));
    }
    draw();
    const panel=box(title('极速中译英 · 多词病名'),
        p('每组有 32 句要求出现指定英文病名，另有 16 句普通对照。初次翻译先保留上下文。若病名疑似缺词或拼错，最多在本地再试两次。只有病名位置及相邻文字对应时，才修改原译文中的相应片段。'),
        table(['样本','调整前','本轮','病名补全','普通对照改动','新增模型调用'],study.groups.map(({key,runs})=>{
            const a=runs[0],b=runs.at(-1);
            return [names[key],a.score+' / 32',b.score+' / 32',b.score-a.score,
                b.changed.filter(x=>Number(x.slice(1))>32).length+' / 16',b.calls-a.calls];
        }),true),
        hint('留出组在确认规则之后实测。V 组首次命中 27 句，第一版修订为 29 句，处理句首冠词后为 30 句。组间有相同病名、不同句式。表中只检查指定词组，无法证明整句准确。'),
        control('逐条查看调整前不完整的病名',choose),detail,
        more('为什么不能直接换成词典译名',p('在前两组中，直接插入术语也能使全部目标词出现，但有的句子因此缺少介词或丢掉了确认方法、病例登记状态等内容。本轮只借用核对后的病名片段。'),
             hint('即使病名已修订，周围文本仍可能存在拼写或医学语义错误。例如 T04 中表示“组织学”的用词仍有拼写问题。'),
             code(study.groups)),
        more('连续重复的词组 · '+num(study.loops.count)+' 对文本',
            p('用调整前的 4,556 份公开语料译文、2,530 份文档片段，以及双向配对的 2,278 份参考译文单独检查。命中 '+study.loops.found.length+' 处，均来自极速译文。'),
            hint('检测部分英文重复单词、反复出现的短语和明显的中文连续重复。刻意强调、专名及较短的重复仍难完全区分。仅提醒复核，不会据此删词。此处不估计检出率。'),
            code(study.loops)));
    panel.id='compound-names';main.append(panel);
}
function showContextTrials(){
    const data=D.contextStudy;
    if(!data)return;
    const labels={base:'改动前',proposed:'第一轮',interim:'语义修订复测',final:'提示调整复测'};
    const groups={shopping:'订单与折扣',order:'分类、数学与指令',center:'中心与统计语境',age:'年龄与时长'};
    const levels=['保留','存疑','错误'];
    const group=select([['G','第二组 · 64 句'],['B','调试组 · 64 句']],'G',reset);
    const engine=select([['mozilla','极速'],['hy3','均衡']],'mozilla',refresh);
    const kind=select([['all','全部类别'],...Object.entries(groups)],'all',refresh);
    const view=select([['all','全部结果'],['new','第一轮退步'],['gain','第一轮改善'],['check','修订后仍需核对'],['changed','修订后译文有变化']],'all',refresh);
    const board=div(''),chooser=div(''),details=div('');
    const record=(stage,id,e=engine.value)=>data.summary[group.value][stage].detail.find(r=>r.id===id&&r.engine===e);
    const rank=(stage,id)=>levels.indexOf(record(stage,id).score);
    function draw(id){
        const item=data.cases.find(r=>r.id===id);
        if(!item){details.replaceChildren(hint('没有符合条件的句子。'));return;}
        details.replaceChildren(side(node('b','',id+'　'+groups[item.category]),tag(engines[engine.value],'blue')),
            p(item.source),hint('核对要点　'+item.criterion),
            ...Object.entries(labels).map(([stage,label])=>{
                const note=record(stage,id);
                const run=D.raw['context-'+group.value+'-'+stage].find(r=>r.id===id&&r.engine===engine.value);
                return sub(side(node('b','',label),tag(note.score,note.score==='保留'?'ok':'warn')),p(run.answer),hint(note.why),
                    run.review?hint('应用提醒　'+run.review):null,
                    more('术语、请求和原始回复',code({术语:run.glossary,请求:run.prompts,模型回复:run.model_outputs,程序耗时毫秒:run.ms})));
            }));
    }
    function reset(){kind.value=view.value='all';refresh();}
    function refresh(){
        const summary=data.summary[group.value];
        board.replaceChildren(table(['档位','方案','保留','存疑','错误'],['mozilla','hy3'].flatMap(e=>
            Object.entries(labels).map(([stage,label])=>{
                const s=summary[stage].stats[e];
                return [engines[e],label,s.ok+' / 64',s.unsure,s.wrong];
            })),true));
        const lines=data.cases.filter(({id,category})=>{
            if(id[0]!==group.value||kind.value!=='all'&&kind.value!==category)return false;
            switch(view.value){
            case 'new':return rank('proposed',id)>rank('base',id);
            case 'gain':return rank('proposed',id)<rank('base',id);
            case 'check':return rank('final',id)>0;
            case 'changed':return record('base',id).sha256!==record('final',id).sha256;
            default:return true;
            }
        });
        if(!lines.length){chooser.replaceChildren();draw(null);return;}
        const start=(lines.find(r=>rank('proposed',r.id)>rank('base',r.id))||lines[0]).id;
        const menu=select(lines.map(r=>[r.id,r.id+'　'+r.source.slice(0,25)]),start,()=>draw(menu.value));
        menu.id='meaning-entry';
        chooser.replaceChildren(control('原文 · '+lines.length+' 句',menu,true));draw(start);
    }
    for(const [name,item] of Object.entries({group,engine,kind,view}))item.id='meaning-'+name;
    const panel=box(side(title('上下文与词义选择'),tag('两组各 64 句','blue')),
        p('专业释义有时会干扰日常翻译。这里考查首单与数学阶数、不同语境的中心，以及年龄门槛是否包含界值。每类还包括语境不同的对照。语义修订后，又把部分连接词从生成式模型提示中去掉，减少重复的介词。'),
        row(control('样本组',group)),board,
        hint('固定第一轮方案后新编第二组。先隐藏引擎和轮次，按预设要点评阅第二组的原译和第一轮译文，再查看归属并修订。修订结果属于复测。同一原文的相同译文只评一次。'),
        hint('由同一 AI 评阅，未经过独立专家审校。只评表明的语义要求。译文可能仍有语序、标点和语气问题。“以上”“以下”未明确严格不等时计为存疑。下方筛选只影响逐句对照。'),
        row(control('档位',engine),control('类别',kind),control('筛选',view)),chooser,details);
    panel.id='context-meaning';refresh();main.append(panel);
}
function showInlineRefs(){
    const t=D.inlineNotes;
    if(!t)return;
    const groupNames={caption:'括号图表号',linked:'带链接的图表号',body:'句中引用',bracket:'文献编号',control:'日常与文件名对照'};
    const names=['调整前','第一轮方案','修订后'];
    const ids={Y:['Y0','Y1','Y6'],R:['R0','R3','R8']};
    const group=select([['Y','新编验证 · 48 句'],['R','调试 · 48 句']],'Y',changeGroup);
    const kind=select([['all','全部类别'],...Object.entries(groupNames)],'all',refresh);
    const view=select([['all','全部结果'],['miss','调整前编号不完整'],['changed','修订后译文有变化']],'all',refresh);
    const stats=div(''),chooser=div(''),details=div('');
    const at=(run,id)=>t.summary[run].details.find(r=>r.id===id);
    function draw(id){
        const item=t.cases.find(i=>i.id===id);
        if(!item){details.replaceChildren(hint('当前条件下没有对照句。'));return;}
        details.replaceChildren(p(item.source),hint(item.expected==='='?'只比较是否与调整前逐字一致。':'要求同时保留　'+item.expected.split('|').join('　')),
            ...ids[group.value].map((run,i)=>{
                const r=at(run,id),sample=D.raw['inline-'+run].find(x=>x.id===id);
                const label=!r.items.length?(r.changed?'译文有变化':'对照一致'):r.missing.length?'标记有差异':r.unbalanced?'括号不成对':'标记完整';
                return sub(side(node('b','',names[i]),tag(label,r.missing.length||r.unbalanced||!r.items.length&&r.changed?'warn':'ok')),
                    p(sample.answer),r.missing.length?hint('未匹配　'+r.missing.join('　')):null,
                    more('实际请求和模型回复',code({请求:sample.prompts,模型回复:sample.model_outputs,程序耗时毫秒:sample.ms})));
            }));
    }
    function changeGroup(){kind.value=view.value='all';refresh();}
    function refresh(){
        const runs=ids[group.value];
        stats.replaceChildren(table(['方案','编号和链接均保留','对照逐字一致','括号不成对','译文有变化'],runs.map((run,i)=>{
            const r=t.summary[run];
            return [names[i],r.ok+' / 36',r.kept+' / 12',r.unbalanced+' / 48',i?r.changed+' / 48':'—'];
        }),true));
        const lines=t.cases.filter(r=>r.id[0]===group.value&&(kind.value==='all'||kind.value===r.category)&&
            (view.value==='all'||(view.value==='miss'?at(runs[0],r.id).missing.length:at(runs[2],r.id).changed)));
        if(!lines.length){chooser.replaceChildren();draw(null);return;}
        const start=(lines.find(r=>at(runs[0],r.id).missing.length)||lines[0]).id;
        const menu=select(lines.map(r=>[r.id,r.id+'　'+groupNames[r.category]+'　'+r.source.slice(0,22)]),start,()=>draw(menu.value));
        menu.id='inline-entry';chooser.replaceChildren(control('选择原文',menu),hint('共 '+lines.length+' 条。筛选仅影响逐句对照。'));
        draw(start);
    }
    group.id='inline-group';kind.id='inline-kind';view.id='inline-view';refresh();
    const panel=box(side(title('极速档 · 句内引文和图表编号'),tag('两组各 48 句','blue')),
        p('先固定第一轮方案，再写第二组样本。第一轮能保住编号，却会在缩短上下文后把普通日程误解成航班安排。修订版优先保留完整句子，仅在引用位置明确时恢复缺失的标记。'),
        row(control('样本组',group)),stats,
        hint('36 个例句逐项核对编号和网址，另 12 句检查普通语境、文件名和数字是否被误改。标记检查忽略编号内空格和全半角逗号。括号数量单列。两组样本均已用于改进，修订后结果属于复测。'),
        hint('此处只核对指定标记。正文仍有误译，例如 R22 的方法比较和 Y08 的均值变化。对照句也可能保留了原有错误。'),
        row(control('类别',kind),control('逐句筛选',view),chooser),details);
    panel.id='inline-references';main.append(panel);
}
function showFormat(){
    const score=D.format;
    if(!score)return;
    const labels={before:'原版',split:'句间拆分',space:'保留上下文',count:'增加数字检查',first:'第一轮方案',release:'复测',probe:'原版',fresh:'第一轮方案',repair:'标签修复后',prelabel:'修复前',labels:'修复后',button:'按钮名复测'};
    const stage=select([['button','标签和按钮 · 复测 48 条'],['labels','标签和文件名 · 新编 48 条'],['repair','断句和方向 · 修复后复测 48 条'],['fresh','断句和方向 · 初测 48 条'],['release','调试组 · 60 条']],'button',reset);
    const flag=select([['all','全部结果'],['change','译文有变化'],['issue','有风险或提示']],'all',reset);
    const numbers=div(''),options=div(''),details=div('');
    const pair=()=>[({button:'labels',labels:'prelabel',repair:'fresh',fresh:'probe',release:'before'})[stage.value],stage.value];
    const summary=(run,id)=>score.summary[run].details.find(t=>t.id===id);
    const item=(run,id)=>D.raw['format-'+run].find(t=>t.id===id);
    const issue=t=>!!(t.issue||t.missing.length||t.damaged.length||t.warned||(t.direction&&t.direction!==t.expected));
    function draw(id){
        if(!id){details.replaceChildren(hint('这个条件下没有对应结果。'));return;}
        details.replaceChildren(p(score.cases.find(x=>x.id===id).source),div('two',...pair().map(run=>{
            const x=summary(run,id),record=item(run,id);
            return sub(side(node('b','',labels[run]),tag(issue(x)?'建议核对':'未触发规则',issue(x)?'warn':'ok')),
                p(x.failed?"模型没有返回可用译文":record.answer),x.issue?hint(x.issue==='joined'?'检测到句间粘连':'两个独立数字疑似合成小数'):null,
                x.direction?hint('自动方向 · '+(x.direction===2?'中译英':'英译中')+(x.direction===x.expected?'':'，和预设不一致')):null,
                x.required.length?hint('原样核对 · '+x.required.join('　')):null,
                x.missing.length?hint('未完整匹配 · '+x.missing.join('　')):null,
                x.observed.length?hint('事后检查中文标签 · '+x.observed.join('　')+(x.damaged.length?'（有缺失）':'（保留）')):null,
                record.review&&!x.failed?hint('应用提示 · '+record.review):null,
                more('实际请求和模型回复',code({请求:record.prompts,模型回复:record.model_outputs})));
        })));
    }
    function reset(){
        const [before,after]=pair();
        const runs=stage.value==='release'?['before','split','space','count','first','release']:pair();
        numbers.replaceChildren(table(['方案','句间粘连','数字粘连','原样保留','自动方向','无译文','提示或失败'],runs.map(k=>{
            const s=score.summary[k];
            return [labels[k],s.sentences?s.joined+' / '+s.sentences:'—',s.sentences?s.decimal+' / '+s.sentences:'—',(s.tokens-s.missing)+' / '+s.tokens,
                s.routed==null?'未记录':s.routed+' / '+s.total,s.failures,s.warnings+' / '+s.total];
        }),true));
        if(after==='labels'||after==='button'){
            const categories=[['embedded','英文中夹中文标签'],['reverse','中文中夹英文标识'],['control','英文中的文件名等标识']];
            const exact=(run,cat)=>{
                const group=score.summary[run].details.filter(t=>t.category===cat);
                const count=group.reduce((s,t)=>s+t.required.length,0);
                return (count-group.reduce((s,t)=>s+t.missing.length,0))+' / '+count;
            };
            numbers.append(table(['逐项保留',labels[before],labels[after]],categories.map(([key,name])=>[name,...pair().map(k=>exact(k,key))]),true),
                hint('此组按大小写逐字核对。第一轮只有按钮名大小写不一致。增加对按钮和菜单标签的保护后，用原组复测。'));
        }else if(after!=='release'){
            const matches=pair().map(k=>score.summary[k].observed-score.summary[k].damaged);
            numbers.append(hint('另查英文里的 8 处中文标签，原样保留 '+matches[0]+' → '+matches[1]+' 处。这是初测后发现的新问题，未计入初测的预设指标。'));
        }
        const subset=score.summary[after].details.filter(r=>flag.value==='all'||(flag.value==='issue'?issue(r):
            item(before,r.id).answer!==item(after,r.id).answer));
        if(!subset.length){options.replaceChildren();draw(null);return;}
        const initial=(subset.find(issue)||subset.find(t=>issue(summary(before,t.id)))||subset[0]).id;
        const entry=select(subset.map(x=>[x.id,x.id+'　'+item(after,x.id).source.slice(0,25)]),initial,()=>draw(entry.value));
        entry.id='format-entry';
        options.replaceChildren(control('选择原文',entry),hint('共 '+subset.length+' 条，筛选只影响逐条对照。'));
        draw(initial);
    }
    flag.id='format-filter';stage.id='format-set';reset();
    const panel=box(side(title('极速档 · 标点、标识和翻译方向'),tag('156 条 · 本机','blue')),
        p('先用 60 句比较断句策略，再用 48 条新样本检验第一轮方案。发现英文夹中文标签时出现乱码后，修复并复测这 48 条，另编 48 条检验标签和文件名。两次新增样本都在相应代码固定后撰写。'),
        row(control('样本组',stage)),numbers,
        hint('句间粘连只查普通断句样例中紧贴标点的英文单词。数字粘连检查两个数是否合成原文没有的小数。原样保留逐项检查预列的文件名、标识、单位等字符串。'),
        hint('自动方向仅核对中译英或英译中的路由。风险提示与未能输出可用译文的情况一并计入最后一列。这些规则不判断整句准确性。'),
        row(control('逐条筛选',flag),options),details);
    panel.id='format-compare';main.append(panel);
}
function showDense(){
    if(!D.dense?.length)return;
    const phase=t=>t.name==='dense-before'?'首组首次':(t.split==='holdout'?'扩展组':'首组')+(t.name==='dense-holdout'?(t.split==='holdout'?'首次':'改进'):'复测');
    const rows=D.raw['dense-check'],base=D.raw['dense-before'];
    const pager=browserPager(rows.filter(r=>r.engine==='mozilla'),null,item=>{
        const cells=rows.filter(r=>r.id===item.id),before=(item.split==='holdout'?D.raw['dense-holdout']:base).filter(r=>r.id===item.id);
        return div('',row(tag(item.id),tag(item.split==='holdout'?'扩展组':'首组','blue')),
            div('source',item.source),div('two',...cells.map(detail)),
            before.length?more('查看首次译文',div('two',...before.map(detail))):null);
    },r=>r.id+' · '+r.source.slice(0,50));
    const section=box(side(title('人数、区间与单位'),link('查看推理记录','experiments/dense-check')),
        p('首组 16 句在优化前后测量。扩展组 16 句首次测试暴露了中文数量级误译。修复后用原样本复测。包括医学统计、新闻、专利、工程和财报。','hint'),
        table(['轮次','档位','数字','单位','百分数与界限','需核对提示','数值不同的编号'],D.dense.map(t=>[
            phase(t),name(t),marks(t.marks),marks(t.marks,3),t.retained+' / '+t.total+(t.extra?' · 多 '+t.extra:''),t.warn+' / '+t.n,t.check.join('、')||'—']),true),
        hint('百分数和带比较符号的值按同句逐项匹配，额外记录带负号、正负号的数值。异形数字、量纲换算或改用文字描述也会计入差异。核对提示包含语义和顺序检查，不能直接当作错误数。'),
        pager.view);
    section.id='quantitative';
    main.append(section);
}
function corpusReplay(titleText,comparison){
    if(!comparison)return;
    main.append(box(side(title(titleText+' · 本轮重跑'),tag('固定同一批输入','blue')),
        table(['档位','方向','首次得分','前次得分','本轮得分','与前次不同','核对提示','失败','耗时中位数','P95'],comparison.results.map(r=>[
            name(r),r.direction===1?'英译中':'中译英',r.previous.toFixed(3),
            comparison.prior?.results.find(t=>t.engine===r.engine&&t.direction===r.direction)?.score.toFixed(3)??'—',
            r.score.toFixed(3),r.sincePrior?r.sincePrior.length+' / '+r.n:'—' ,r.review,r.failed,ms(r.median),ms(r.p95)]),true),
        hint('各轮均按相同顺序计算整组 chrF2++。前次为'+(comparison.phase==='latest'?'科室词典和指令检查调整前':'引文与语境修订前')+'的复测。译文变化按实际返回文字逐条比较，也可能只涉及标点。核对提示来自程序规则。'),
        comparison.echo?sub(node('b','','均衡档中译英 · 指令混入正文'),
            p('前次筛出 '+comparison.echo.prior.shown.length+' 条。本轮模型原始回复中有 '+comparison.echo.current.raw.length+' 条包含相似指令，最终输出中有 '+comparison.echo.current.shown.length+' 条。'),
            hint('在开头 230 个字符内依次查找单位、统计符号和缩写的英文表述。程序会在本机尝试重新翻译。这项检查不能排除其他形式的提示残留或漏译。')):null,
        comparison.results.every(r=>r.carry)?more('核对译文里保留的原文片段',
            table(['档位','方向','上轮条数','本轮条数','本轮样本编号'],comparison.results.map(r=>[
                name(r),r.direction===1?'英译中':'中译英',r.carry.prior.length,r.carry.current.length,r.carry.current.join('、')||'—'])),
            hint('按最终译文统计。中译英检查是否含汉字，英译中检查是否连续保留四个及以上原文英文单词。保留作品标题、专名或引语可能合理，未命中也可能漏译。此项独立于应用的核对提示。')):null,
        comparison.diagnostic?more('中译英 · 第 '+comparison.diagnostic.id+' 条的 16 次本机试验',
            table(['处理方法','次数','回复中含汉字','达到输出上限'],comparison.diagnostic.groups.map(g=>[g.name,g.n,g.han,g.truncated])),
            hint('本组用于排查漏译。整句提示、定位词语和短语试验的输出长度不同。去掉汉字仍可能改变专业术语或原文语气。因此在疑似漏译时提示核对，未自动替换成本组试验结果。'),
            hint('本机逐句对照中的“中译英漏译试验”可展开原始请求与回复。公开对照不携带第三方语料正文。')):null,
        comparison.confirmation?more('最终代码复测 · '+num(sum(comparison.confirmation.rows.map(r=>r.n)))+' 条译文',
            table(['档位','方向','样本数','请求有变化','原始回复有变化','译文有变化','段落提示','中英文相连','语气变化','此前耗时','复测耗时'],
                comparison.confirmation.rows.map(t=>[name(t),t.direction===1?'英译中':'中译英',t.n,t.requests.length,t.raw.length,t.changed.length,
                    t.passage,t.fused.length,t.statement.length,ms(t.before),ms(t.after)]),true),
            hint('与加入文档地址及词义保护前的最近一轮复测比较。样本按同一顺序重跑，分别核对每条输入的完整请求、模型逐次返回和程序最终译文。耗时为各次测量之和，受同机负载影响。'),
            hint('上表中的核对提示采用各轮相同的基础检查。段落提示另计入阅读时的语言和上下文检查。中英文相连单独筛查英文单词紧贴两个及以上汉字的情况。语气变化表示原文的陈述变成了直接提问，需核对是否漏译主句。这些提示不等于已确认的翻译错误。')):null,
        more('变化行号、配置和校验信息',code(comparison))));
}
function heldOutMedical(){
    if(!D.medical)return;
    const d=D.medical,dir=n=>n===1?'英译中':'中译英';
    const externalLink=(caption,url)=>{const a=node('a','go',caption);a.href=url;a.target='_blank';a.rel='noopener noreferrer';return a;};
    const section=box(side(title('独立临床文本 · 127 对'),tag('翻译前固定','blue')),
        hint('从 BioWMT20_zh2en 公开镜像的 300 对片段中，按预先写定的长度、临床和统计关键词过滤并去重。固定原行号与文件摘要后双向翻译，首轮评分前未据此调参。后续版本根据已发现的错误改进了术语和中译英指令，重放数据只作回归对照。相同样本的反向测试也使用同一份参考。'),
        table(['方向','引擎','chrF2++','数值交集','额外数值','建议核对','中位耗时','失败'],d.results.map(r=>[
            dir(r.direction),name(r),r.score.toFixed(2),r.found+' / '+r.total,r.extra,r.flagged,ms(r.median_ms),r.failed])),
        table(['方向','均衡减极速','配对重采样中央 95% 范围'],d.differences.map(r=>[
            dir(r.direction),r.delta.toFixed(2),r.low.toFixed(2)+' 至 '+r.high.toFixed(2)])),
        hint('每次有放回抽取 127 个行号，两个引擎用同一组行号计算语料分差，共 2,000 次。同一论文的句子可能相关，范围只用于观察抽样变化。没有独立的人工审校。'),
        hint('数值按出现次数比较，统一全半角、小数和千分位，忽略正负号、单位、组别和中文数字。分值只衡量与参考译文的表面重叠。由本项目选取的片段和反向评测都不参与 WMT 官方排名，也不能据此判断模型训练时是否接触过语料。'),
        row(externalLink('数据镜像','https://huggingface.co/datasets/higgood/BioWMT20_zh2en'),externalLink('任务论文','https://aclanthology.org/2020.wmt-1.76/')),
        more('筛选编号、评分配置和校验值',code({...d,reading:undefined,repeat:undefined})));
    section.id='clinical-pairs';
    main.append(section);
    if(d.repeat){
        const latest=d.repeat.scores;
        const compared=box(side(title('专业词典扩充后 · 原样本复测'),tag('双向重跑','blue')),
            table(['方向','引擎','首次得分','复测得分','数值交集','译文变化','失败'],latest.results.map((r,i)=>[
                dir(r.direction),name(r),d.results[i].score.toFixed(3),r.score.toFixed(3),r.found+' / '+r.total,d.repeat.changed[i].answers.length+' / '+r.n,r.failed])),
            hint('使用完全相同的源文件、片段编号和评分脚本再跑 508 次应用翻译。上面的首次测试与下方的匿名评读保留原始结果。词库和程序都曾更新，分差不能单独归因于某一改动。'),
            more('发生变化的行号、两档复测指标和摘要',code(d.repeat)));
        compared.id='clinical-repeat';main.append(compared);
    }
    corpusReplay('BioWMT20 临床片段',d.release);
    if(d.reading){
        const r=d.reading;
        const grade=x=>x.meaning+' / '+x.fluency+(x.flagged?' · 提醒':'');
        const assess=box(side(title('64 组匿名临床译文对照'),tag('单次 AI 评读','blue')),
            p('固定随机抽取英译中及中译英各 32 条，两个方向不重复。每条同时呈现原文和随机排列的 A、B 译文，隐藏引擎、参考答案、速度及自动提醒。先完成逐条评分，再揭晓档位。'),
            table(['方向','引擎','主要事实保留','局部偏差','关键错漏','表达自然','关键错漏有提醒'],
               r.counts.map(t=>[dir(t.direction),name(t),t.meaning[2]+' / '+r.sample,t.meaning[1],t.meaning[0],t.fluency[2]+' / '+r.sample,t.major_alerts+' / '+t.meaning[0]])),
            notice('自动检查仍会漏掉对象错位、统计指标误译和语义偏差。未出现提醒时也请核对原文。样本小，评分来自单次 AI 判断，没有临床专家复核，结果不能视为医疗准确率。'),
            hint('语义和表达分开评分，各 0 至 2 分。语义从关键错漏、局部偏差到保留主要事实和限定条件。表达从难以理解、需要润色到自然。原句本身可能不完整，相同来源的句子也可能相关。'),
            more('按问题分类 · 每条可标多类',table(['方向','引擎',...Object.values(r.rubric.flags)],
                r.counts.map(t=>[dir(t.direction),name(t),...Object.keys(r.rubric.flags).map(k=>t.flags[k])]),true)),
            more('查看 64 条记录 · 得分为语义 / 表达',table(['编号','方向','A 引擎','A 评分','B 评分','评读记录'],
                r.items.map(t=>[t.id,dir(t.direction),t.first==='hy3'?'均衡':'极速',grade(t[t.first]),grade(t[t.first==='hy3'?'mozilla':'hy3']),t.note]),true),
                hint('同一行的 B 为另一引擎。报告仅含编号、评分与简评，原文及译文留在本机测试目录。')),
            more('核对复现信息',code({抽样种子:r.seed,盲序摘要:r.review_sha,评分摘要:r.notes_sha,语料测试摘要:r.trial_sha})));
        assess.id='paired-reading';
        main.append(assess);
    }
}
function external(){
    intro('05','公开中英双向基准','FLORES-200 的英语和简体中文 devtest 各 1,012 句。两个离线档位分别对两个方向推理，输入顺序和参考译文保持不变。');
    const d=D.external;
    if(D.clinical || D.pairs || D.dense?.length)main.append(row(D.medical?link('127 对临床片段','external/clinical-pairs'):null,D.medical?.reading?link('64 组匿名评读','external/paired-reading'):null,D.journals?link('6 篇期刊摘要','external/journal-abstracts'):null,D.procedures?link('手术与检查','external/procedure-tests'):null,D.clinical?link('CDC 两篇研究','external/mmwr-tests'):null,D.passages?link('长文逐段复核','external/passage-review'):null,D.dense?.length?link('数值和单位','external/quantitative'):null,D.amounts?.length?link('数量级','external/amounts'):null,D.pairs?link('15 组关键关系','external/logic-pairs'):null));
    if(D.statistics||D.format)main.append(row(
        D.specialty?link('科室、方法与指令','external/specialty'):null,
        D.statistics?link('统计概念与数值','external/statistical-comparison'):null,
        D.followup?link('术语与币种','external/statistical-followup'):null,
        D.fields?link('跨领域词义','external/contextual-comparison'):null,
        D.subjects?link('否定与区间界值','external/subject-comparison'):null,
        D.format?link('断句、标签与文件名','external/format-compare'):null,
        D.inlineNotes?link('引文与图表编号','external/inline-references'):null,
        D.contextStudy?link('上下文与词义选择','external/context-meaning'):null));
    if(!d){
        heldOutMedical();showJournals();statisticalExamples();showFormat();showInlineRefs();showContextTrials();showCompoundNames();showFileLabels();showSpecialty();showProcedures();showClinical();showPassages();showDense();showAmounts();logicPanel();
        main.append(box(title('本轮仍在运行'),hint('完整结果需要同时取得两个方向、两个引擎的输出。未完成的运行不会计入汇总。')));
        return;
    }
    corpusReplay('FLORES-200',d.release);
    const totals=d.results.filter(r=>r.domain==='all'),labels={wikibooks:'维基教科书',wikinews:'维基新闻',wikivoyage:'维基导游'};
    const direction=n=>n===1?'英译中':'中译英';
    const pair=(n)=>box(title(direction(n)+' · 首轮 '+d.metric),hint('每档 1,012 句，按整组计算。'),
        ...totals.filter(r=>r.direction===n).map(r=>div('meter',side(lens[r.engine],node('b','',r.score.toFixed(2))),
            bar(r.score,100,r.engine==='mozilla'?'mo':'hy'))));
    main.append(div('two',pair(1),pair(2)),notice('chrF2++ 衡量与一份参考译文的字符和词组重叠。得分越高，一般表示表面形式越接近，不能当作翻译正确百分比。中文和英文的书写及分词方式不同，宜在同一方向内比较。'));
    main.append(box(title('首轮不同来源的表现'),
        table(['方向','文本来源','句数','极速','均衡','分差 · 均衡减极速'],d.results.filter(r=>r.engine==='mozilla'&&r.domain!=='all').map(r=>{
            const b=d.results.find(s=>s.engine==='hy3'&&s.direction===r.direction&&s.domain===r.domain);
            return [direction(r.direction),labels[r.domain]||r.domain,r.n,r.score.toFixed(2),b.score.toFixed(2),(b.score-r.score).toFixed(2)];
        })),hint('各分组独立汇总。整组得分无法由子组分数简单平均得出。这个基准以通用内容为主，不能代表医学文献翻译质量。')));
    main.append(box(title('首轮 '+num(sum(totals.map(r=>r.n)))+' 次本地翻译'),
        table(['档位','方向','请求失败','原样返回','提示核对','中位耗时','P95','累计时间'],totals.map(r=>[
            name(r),direction(r.direction),r.failed,r.echo,r.flagged,ms(r.median_ms),ms(r.p95_ms),num(r.seconds/60,1)+' 分钟'])),
        hint('同一台电脑上还运行过其他验证任务，公开基准的时间仅描述当次运行。程序按原文顺序逐条翻译，保留未命中的行，未向引擎提供另一种语言的参考。'),
        hint('数据来自 Meta FAIR / NLLB Team，按 CC BY-SA 4.0 提供。报告仅含汇总值和校验信息。源文件与模型输出在对应测试目录中单列，未放入应用。'),
        row(...[['基准与引用','https://github.com/facebookresearch/flores/tree/main/flores200'],['许可条款',d.license]].map(([caption,url])=>{
            const a=node('a','go',caption);a.href=url;a.target='_blank';a.rel='noopener noreferrer';return a;
        })),more('复现所需信息',code({语料:d.dataset,集合:d.split,版本:d.scorer,参数:d.signature,压缩包:d.sha256,文件:d.hashes}))));
    heldOutMedical();showJournals();statisticalExamples();showFormat();showInlineRefs();showContextTrials();showCompoundNames();showFileLabels();showSpecialty();showProcedures();showClinical();showPassages();showDense();showAmounts();logicPanel();
}

function showMemory(){
    const ram=D.ram;
    if(!ram)return;
    const labels={'accuracy-compare':'改动前','evaluate-hy':'关闭历史快照','accuracy-prefix':'另关闭前缀复用','accuracy':'交付版'};
    const test=box(title('均衡连续翻译的内存变化'),
        table(['测试版本','首条工作集','末条工作集','峰值','与改动前译文不同','短句规则命中'],ram.app.map(r=>[
            labels[r.name],mem(r.first),mem(r.last),mem(r.peak),r.changed+' / '+r.n,rule(r.hits)])),
        hint('在相同的 173 条中英短句和一篇替代长文上，按顺序记录独立推理进程工作集。首轮与第二轮的请求逐项相同。之后关闭历史前缀复用，再更新长句与数值保护。交付版的全部请求和译文可按编号查阅。'));
    if(ram.prefix.length)test.append(
        side(node('h3','','上一条请求的影响'),link('打开正序与逆序记录','experiments/hy-prefix')),
        table(['单槽前缀复用','两种顺序下译文相同','正序规则命中','逆序规则命中','首字中位数','耗时中位数'],ram.prefix.map(r=>[
            r.reuse?'开启':'关闭',r.stable+' / '+r.n,rule(r.forward),rule(r.reverse),ms(r.average.first),ms(r.average.ms)])),
        hint('关闭历史快照后，将原本复用提示前缀的单次请求分别按原顺序、逆顺序执行。每组单独启动进程，使用相同种子、采样参数和文本。相同仅指逐字一致，不代表翻译正确。其他测试同时运行，时间只用于观察。'),
        more('译文发生变化的编号',...ram.prefix.map(r=>p((r.reuse?'开启复用　':'关闭复用　')+(r.delta.join('、')||'无')))));
    main.append(test);
    if(ram.longrun){
        const a=ram.longrun,s=ram.series,u=s.at(-1),limit=Math.max(a.prevPeak,a.peak);
        const scores=D.external.results.filter(r=>r.engine==='hy3'&&r.domain==='all').map(r=>r.score);
        main.append(box(side(title('连续翻译 '+num(a.n)+' 条公开样本'),link('查看公开基准','external')),
            div('two',lineChart(s,1,'#dd6925','原配置',limit,true),lineChart(s,2,'#148571','交付版',limit,true)),
            table(['版本','第 '+num(s[0][0])+' 条','第 '+num(u[0])+' 条','进程峰值记录','英译中 chrF2++','中译英 chrF2++'],[
                ['原配置',mem(s[0][1]),mem(u[1]),mem(a.prevPeak),...a.prior],
                ['交付版',mem(s[0][2]),mem(u[2]),mem(a.peak),...scores]]),
            hint('原配置从第 '+num(s[0][0])+' 条起，每 15 秒观察一次进程内存，同时记录已完成条数。交付版每条完成后记录，按相同进度取点。两张图使用同一纵轴，原配置最后一次观察后仍有可能出现更高峰值。'),
            hint('两个版本逐字不同的译文有 '+num(a.changed)+' 条。两轮之间调整了缓存、分句、提示词及数值保护，不能把分数差异归因于某一项。应用继续使用独立的段落译文缓存，模型进程空闲时释放。')));
    }
}

function indexTiming(){
    const v=D.indexTiming;
    if(!v)return;
    const labels={term:'专业单词',phrase:'固定短语',reverse:'中文反查',general:'普通单词',form:'常见变形',miss:'未收录对照',extension:'仅扩展可查'};
    const modes=['关闭','启用'],a=v.rows[0],b=v.rows[1];
    const us=n=>num(n,2)+' μs',duration=n=>ms(n/1000),rate=r=>r.hits+' / '+r.keys;
    const scale=Math.max(...v.rows.map(r=>r.overall.fresh.p95));
    const graph=(value,cls)=>div('meter',node('b','',us(value)),bar(value,scale,cls));
    const timings=v.rows.map((r,i)=>[modes[i],rate(r.overall),duration(r.opening.median),
        graph(r.overall.fresh.median),graph(r.overall.fresh.p95),graph(r.overall.repeat.p95,'hy')]);
    const groups=Object.keys(labels).map(k=>{
        const x=a.cohorts[k],y=b.cohorts[k];
        return [labels[k],rate(x),rate(y),us(x.fresh.p95),us(y.fresh.p95),us(y.repeat.p95)];
    });
    const panel=box(side(title('ECDICT 扩展版对查词速度的影响'),tag(num(v.queries)+' 次查词','blue')),
        p('在 7 份内置词典和空的个人词典上，分别关闭和启用已安装的 '+num(v.extra)+' 行扩展词典。每轮先查 affinity，再查 512 个不同的词和短语，随后按原顺序重查。'),
        table(['扩展版','命中','首词中位数','换词中位数','换词 P95','重复 P95'],timings,true),
        hint('首词在重新连接词库并预热后测量。换词包含命中和未命中。重复查询也包含缓存的未命中结果。只计应用查词，不含界面、模型与安装时间。'),
        more('展开七组的原始命中数和延迟',
            table(['样本','关闭命中','启用命中','关闭换词 P95','启用换词 P95','启用重复 P95'],groups,true),
            hint('专门加入 64 条只有扩展版能查到的输入和 64 条两边都未收录的对照。命中率仅描述这组样本。启用后新增 '+v.extra_hits+' 个命中，已有命中中有 '+v.common_changes+' 个首选释义发生变化。')),
        hint('4 对测试交替安排先后顺序。每对使用相同查词顺序。各档共 4 轮，每轮清空应用缓存，系统文件缓存可能保留。每组命中只计不同的输入。'),
        hint('Windows SQLite '+v.sqlite+' 中，8 份词库文件通过完整性检查。正查和反查的查询计划均使用索引。原始计时见数据包 raw/indexperf.json。'));
    panel.id='index-timing';main.append(panel);
}
function speed(){
    intro('06','本地性能与云端用量','所有时间来自本机测量。窗口初始化、首次启动模型、等待首字、单条总耗时和整篇计时分别统计。');
    const z=D.lookup,host=D.startup;
    main.append(stats(stat('首次查词',ms(z.first),z.words+' 个词和短语'),stat('重复查询 P95',num(z.p95*1000,1)+' μs','只统计成功返回的调用'),
        stat('隔离进程空闲工作集',mem(host.rss),'初始化 5 次中位数'),stat('后台索引就绪',ms(host.index),'初始化测试另行记录')));
    main.append(box(title('从启动到界面就绪'),table(['启动轮次','启动至视图','仅视图创建','索引预热','空闲工作集','私有提交'],host.rows.map((r,i)=>[
        '第 '+(i+1)+' 次',ms(r.launch),ms(r.views),ms(r.index),mem(r.rss),mem(r.commit)]),true),
        hint('在隔离桌面建立实际 WPF 视图，未启动日常全局钩子和完整托盘。计时不代表用户登录后的系统启动耗时。'),
        more('查词逐项命中',table(['查询','命中数'],z.entries.map(e=>[e.word,e.hits]),true),hint('首次查词后，轮流查询 20 个词和短语共 1,000 次。这个小型重复集用于测量缓存路径。'))));
    indexTiming();
    if(D.interaction){
        const c=D.interaction;
        const panel=box(title('单词卡片与阅读缓存'),
            table(['缓存命中后的处理步骤','中位数','P95'],[['本地查询',ms(c.lookup),ms(c.p95)],['查询并完成 WPF 卡片布局',ms(c.card),ms(c.card95)]],true),
            hint('同一短语 '+c.word+' 先预热 '+c.warmup+' 次，再连续测量 '+c.n+' 次。包含排版的数据从查词开始，到离屏布局结束。两行计时有重叠。未包括全局取词、点击和实际屏幕显示。'),
            hint((c.speech?'本机英语语音已将 affinity 合成为内存音频，未播放。':'本机缺少 en-US 语音，跳过发音合成检查。')+'另在隔离进程中重新打开已有译文缓存的样例 PDF，至首次布局用时 '+ms(c.cached_pdf_ms)+'。'));
        panel.id='card-timing';main.append(panel);
    }
    if(D.wordForms){
        const audit=D.wordForms;
        const labels={uppercase:'全大写词头',quick:'专业词典',irregular:'自定义名词和短语',verbs:'自定义动词等',restricted:'大小写敏感对照'};
        const value=(items,i,n)=>items.length?items[i]+' / '+n:'—';
        const body=audit.groups.filter(r=>r.kind!=='restricted').map(r=>[labels[r.kind],value(r.cards,0,r.total),value(r.cards,1,r.total),
            value(r.prose,0,r.total),value(r.prose,1,r.total)]);
        const controls=audit.groups.find(r=>r.kind==='restricted');
        const rows=div('');
        const group=select(Object.entries(labels),'uppercase',redraw);
        group.id='forms-topic';
        function redraw(){
            const all=audit.details.before.map((r,i)=>{
                const a=audit.details.after[i];
                if(r.group!==group.value)return null;
                const brief=v=>v.split('；')[0]||'未命中';
                const text=v=>v==null?'—':v?'是':'否';
                return [r.input,r.lemma,brief(r.answer),brief(a.answer),text(r.prose),text(a.prose)];
            }).filter(Boolean);
            rows.replaceChildren(table(['查询','对照词形','原首义','新首义','原段落匹配','新段落匹配'],all));
        }
        redraw();
        const panel=box(side(title('大写、复数和时态'),tag('170 条 · 三档','blue')),
            p('检查查词卡片是否保留查询拼写，首义是否和词典中的原形一致。段落测试另看原文中出现的词形是否能匹配原形的术语。三档都符合才计为命中。'),
            table(['选词范围','原词卡','新词卡','原段落','新段落'],body,true),
            hint('另有 '+controls.total+' 个大小写敏感标识，更新前后结果均相同。其中 '+controls.cards[1]+' 个能直接查到，其余仍不匹配普通词义。'),
            hint('这些是开发用例。个人术语均为临时样例，专业词典组单独启用 QuickGloss。此处只验证词卡和译前词表，不调用翻译引擎，也不评价整句语义。'),
            more('查看每个词的首义',control('范围',group),rows));
        panel.id='word-forms';main.append(panel);
    }
    const both=D.local;
    main.append(box(title('应用单条请求'),table(['引擎','首次请求','首请求首字','热首字','热耗时','热 P95','空闲释放'],both.map(x=>[
        name(x),ms(x.cold.ms),ms(x.cold.first),ms(x.warm.first),ms(x.warm.ms),ms(x.warm.p95),ms(D.release.find(t=>t.engine===x.engine).release)])),
        hint('首次请求包含启动引擎和生成首条译文。热请求去掉首次请求和长文，保留方向变化造成的重载。工作进程空闲后实际退出，再次翻译时重新启动。')));
    if(D.reopen){
        const data=D.reopen,labels=['原始路径','按需核对','按需核对并复用段落分类'];
        const headers=['步骤','仅恢复译文','再核对前 8 段','核对全部 320 段'];
        const describe=(label,t)=>[label,ms(t.load),ms(t.first),ms(t.all)];
        const panel=box(title('重开长文 · 320 段译文缓存'),
            table(headers,data.map((r,i)=>describe(labels[i],r.medians)),true),
            hint('同一篇自编文章混合普通内容与医学内容，两类段落中有相同的短标题。每版在独立进程中预先写入缓存，再分五轮新建段落并恢复译文。每列为五轮累计耗时的中位数。'),
            hint('恢复后只在需要时检查疑似错译，避免打开时同步核对整篇。相邻段落共用已有的文体判断。测试逐条比较恢复内容与核对提示，另验证清空和替换后没有旧提示。'),
            hint('计时含数据库查询、上下文分类和段落赋值，不含页面下载、PDF 解析、界面排版及模型推理。后两列由测试代码主动读取提示，用来说明全部核对的开销。'),
            more('查看 15 次计时',table(headers,data.flatMap((r,i)=>r.times.map((t,j)=>describe(labels[i]+' · '+(j+1),t))),true)));
        panel.id='reopen-latency';
        main.append(panel);
    }
    if(D.direction){
        const sw=D.direction;
        main.append(box(title('极速中英方向连续切换'),table(['策略','计时次数','中位数','P95','工作集合计峰值'],sw.pairs.map(x=>[
            x.enabled?'短时复用':'每次重载',x.n,ms(x.ms),ms(x.p95),mem(x.peak)])),
            hint('同一组中英句交替 16 次，每个方向首次加载后记录余下 14 次。两组输出完全一致。内存列为请求结束时各进程工作集之和的最大值，共享页可能被重复计算。'),
            hint('仅在有充足物理内存和提交空间时保留反向进程。测试中反向进程在 '+ms(sw.expiry)+' 后退出，当前方向继续工作。切换至均衡会释放两者。')));
    }
    showMemory();
    const list=D.speeds,top=Math.max(...list.map(r=>r.ms));
    const best=list.findIndex(r=>r.device==='cpu'&&r.threads===4&&r.batch===512&&r.context===8192);
    main.append(box(side(title('Hy-MT3 · CPU 和 Vulkan'),tag('GPU 暂不可用','warn')),
        hint('每个组合对同一条英文输入重复三次。时间条表示三次平均值，越短越快。首字取中位数。加载为启动服务至就绪。'),
        table(['设备','线程','上下文','批量','卸载层','加载','首字','平均耗时','相对时长','Token/s'],list.map(r=>[
            r.device.toUpperCase(),r.threads,r.context,r.batch,r.ngl,ms(r.load),ms(r.first),ms(r.ms),bar(r.ms,top,r.device==='cpu'?'hy':'muted'),r.rate]),true,best),
        notice('此机的 Intel 集成显卡 Vulkan 路径未带来加速。默认采用 4 个 CPU 线程、8,192 上下文、512 批量，GPU 卸载为 0。无独显或独立显存实测数据，结果不外推到其他显卡。')));
    main.append(box(title('长文缓存与上下文'),table(['上下文','KV 缓存','模型载入','首字','生成完成','工作集峰值'],D.raw['hy-memory-long'].map(r=>[
        r.context,r.kv,ms(r.load_ms),ms(r.first_ms),ms(r.ms),mem(r.peak_rss)])),
        hint('同一 537 词替代样本，单次引擎输入。程序内部的段落切分和提示策略不同。')));
    if(D.fixed_repeats){
        const f=D.fixed_repeats;
        const panel=box(side(title('固定长文 · 重复测量'),link('对照 537 词原文','samples/fixed')),
            hint('两轮使用同一份自编样本与同一套源码，分别在两个新进程中测试。每轮先翻译一个无关短句预热。第一轮跑一次，第二轮跑三次。独立于上方应用样本的计时。'),
            table(['本机引擎','轮次','预热短句','首段中位','整篇中位','整篇各次','进程峰值'],f.scores.map(x=>[
                name(x),x.all_times.length===1?'首次':'复测',ms(x.warm),ms(x.first),ms(x.time),x.all_times.map(t=>ms(t)).join(' / '),mem(x.peak)]),true),
            hint('测试数据包中的 checks/replay537-series74/index.html 可查看每次原始结果。用源码附带的 Replay537.py 对自己的文件运行时，前后两次输入摘要必须相符。附录含 19 项回放检查，包括字数、原文摘要、计时和原始输出完整性。'),
            more('每次耗时、字面数值、译文摘要和环境',code(f)));
        panel.id='fixed-repeats';main.append(panel);
    }
    const a=D.api;
    if(D.reading_study){
        const b=D.reading_study.billing;
        main.append(box(side(title('全部 OpenAI 用量'),link('核对论文实测','papers')),
            table(['试验','生成次数','输入 Token','输出 Token','美元估算'],[
                ['对比阅读、提示词与准备检查',num(b.requests),num(b.input),num(b.output),money(b.usd)],
                ['其他短句和文档试验',num(a.count),num(a.input),num(a.output),money(a.usd)],
                ['合计',num(a.count+b.requests),num(a.input+b.input),num(a.output+b.output),money(a.usd+b.usd)]],true),
            hint('按每百万输入 $0.10、输出 $0.50 估算，未扣除缓存优惠。最终结算以服务商账单为准。')));
    }
    main.append(box(side(title('短句与文档 · '+a.model),link('查看原始请求','experiments/cloud-oa-release')),
        stats(stat('生成调用',num(a.count),'另有读取可用模型列表的请求'),stat('输入 Token',num(a.input),'每百万 $0.10'),
            stat('输出 Token',num(a.output),'每百万 $0.50'),stat('合计估算',money(a.usd),'按短请求标准价估算')),
        table(['运行批次','生成数','首字中位数','耗时中位数','规则命中','Token','费用估算'],a.runs.map(r=>[
            r.name,r.n,ms(r.first),ms(r.ms),rule(r),num(r.tokens),money(r.usd)]),true),
        a.common?row(link('三档同文 · '+a.common.samples+' 条','samples//cloud'),link('直译与自然意译 · '+a.common.styles+' 条','samples//styles'),
            hint('短句共 '+num(a.common.responses)+' 次回复、'+num(a.common.tokens)+' Token。文档请求另计。')):null,
        hint('按服务返回的用量和测试时的 GPT-6 Luna 标准短请求单价估算，最终以服务商账单为准。文档一行合计两轮 PDF 测试。DeepSeek 仅用模拟响应，预估使用高峰时段未命中缓存的参考价。未测试自定义服务商的公网计费。'),
        row(...[['OpenAI 价格','https://developers.openai.com/api/docs/pricing/'],['DeepSeek 价格','https://api-docs.deepseek.com/quick_start/pricing/']].map(([s,url])=>{
            const t=node('a','go',s);t.href=url;t.target='_blank';t.rel='noopener noreferrer';return t;
        }))));
    if(D.protocol?.custom?.length){
        const panel=box(side(title('自定义兼容接口'),tag('本机协议测试','blue')),
            hint('在测试版本中用一次性令牌将自定义接口接到本机 llama.cpp 与 Hy-MT3。检查无密钥连通性、模型列表、查词零请求、首段取消和取消后的连续翻译。不读取用户配置。'),
            table(['风格','返回片段','首个片段','总耗时'],D.protocol.custom.map(r=>[
                ({Auto:'默认',Literal:'直译',Extended:'自然意译'})[r.mode],num(r.chunks),ms(r.first_ms),ms(r.elapsed_ms)])),
            hint('仅验证 Chat Completions 协议。三次请求均使用云端提示模板，耗时与译文不代表第三方服务，也不用于评价均衡档。本测试不产生 API 费用。'),
            more('合成输入、提示词、原始译文和实际返回',code(D.protocol.custom)));
        panel.id='compatible-session';main.append(panel);
        const pair=D.protocol.directions;
        if(pair?.scores?.length){
            const summary=pair.scores.map(s=>[s.split==='dev'?'开发组':'独立验证',s.target==='zh'?'英 → 中':'中 → 英',
                s.auto+' / '+s.n,s.direct+' / '+s.n]);
            const groups=new Map();
            for(const r of pair.trials){
                if(!groups.has(r.id))groups.set(r.id,{});
                groups.get(r.id)[r.variant]=r;
            }
            const labels={Auto:'默认',Literal:'直译',Extended:'自然意译'};
            const screen=box(side(title('自定义接口 · 译文方向'),tag('本机对照','blue')),
                hint('同一台本机服务、同一模型，温度 0，种子 14049。每条合成输入分别发送两次，轮换先后顺序。保留术语和风格，只改变目标语言指令。'),
                table(['分组','方向','模型自行判断','明确指定目标'],summary),
                hint('只检查主要文字是否符合目标方向。中文要求至少两个汉字，汉字数乘三大于英文字母数。英文要求没有汉字且至少三个英文字母。中英混排和手选方向仍用原逻辑。'),
                hint('例如验证样本 v13 的译文仍含 further。方向通过不能说明语义正确或没有漏译。此项结果只代表受测的本机兼容服务。'),
                more('展开 36 组原文和原始返回',table(['编号','风格','合成原文','模型自行判断','明确指定目标'],
                    Array.from(groups,([id,g])=>[id,labels[g.auto.mode],g.auto.source,g.auto.raw,g.direct.raw]))),
                more('调整前的 3 次实测与 72 次对照请求',code(pair)));
            screen.id='compatible-directions';main.append(screen);
        }
    }
}


function showForms(check){
    const groups=[['development','开发组'],['validation','第二组'],['independent','独立组']];
    const pairs=(a,b)=>a+' / '+b;
    const rows=groups.map(([split,title])=>{
        const r=check.files.filter(t=>t.split===split);
        const field=k=>sum(r.map(t=>Number(t[k]||0)));
        const lengths=k=>sum(r.map(t=>t[k]?.length||0));
        const earlier=r.every(t=>t.initial_plates!=null);
        return [title,r.length,field('pages'),earlier?pairs(field('initial_cover'),field('cover')):'—',
            pairs(field('form'),field('cover')),earlier?pairs(lengths('initial_plates'),lengths('expected')):'—',
            pairs(lengths('plates'),lengths('expected')),pairs(field('original_match'),lengths('plates'))];
    });
    const listing=check.files.map(t=>{
        const a=node('a','go',t.name);
        a.href='https://patents.google.com/patent/'+t.name+'/en';a.target='_blank';a.rel='noopener noreferrer';
        const missed=t.expected.filter(n=>!t.plates.includes(n));
        return [a,t.pages,!t.cover?'无摘要首页':t.form?'按栏处理':'常规排版',pairs(t.plates.length,t.expected.length),
            missed.length?missed.join('、'):'无',t.top_identical?'一致':'—'];
    });
    const block=box(side(title('扫描专利 · 首页与独立附图'),tag(num(sum(check.files.map(r=>r.pages)))+' 页','blue')),
        hint('表中首页仅统计第一页有题名和摘要的文档。符合条件时，题名、摘要分别翻译，日期、申请号和引证在原位。无法确认的页面交由一般排版处理。编号附图需同时有页眉信息和稀疏的文字。'),
        table(['组别','份数','页数','首页初测','首页复测','附图初测','附图复测','原图像素一致'],rows,true),
        hint('开发组和第二组先测后修正。独立组在规则固定后首次运行，结果列在复测列。期望页码根据原始页面目视标记。实际检测出的附图中，正文误判 0 页。另有 '+check.controls+' 个带相似页眉的中英文正文对照页全部进入翻译流程。'),
        hint('本项检查真实 PDF 的页型识别、选页及渲染。题名和摘要使用固定测试文字，核对开头、末尾和页顶图像。附图单独导出时不调用翻译接口，并比较原页与纯译文页在 72 dpi 下的 RGB 像素。未识别的页面仍可能受 OCR 或排版影响。'),
        more('逐份核对及漏识别页码',table(['公开专利','页数','首页处理','独立附图','未识别附图页','页顶像素'],listing,true)),
        more('文件摘要与图像测量',code(check)));
    block.id='form-checks';main.append(block);
}
function layoutTiming(){
    const r=D.layout_timing;
    if(!r)return;
    const latest=r.full.find(x=>x.scenario==='release');
    const names={stock:'原配置',release:'当前配置'};
    const tableData=items=>items.map((a,i)=>[i+1,names[a.scenario]||(a.scenario[0]==='q'?'允许休眠':'空转等待'),
        a.threads||'自动',ms(a.load_ms),ms(a.ms),ms(a.cpu_ms),mem(a.peak),a.identical+' / '+a.pages]);
    const heading=['顺序','方案','线程','加载','识别用时','累计 CPU','峰值内存','逐页一致'];
    const average=(k,key)=>sum(r.full.filter(a=>a.scenario===k).map(a=>a[key]))/2;
    const compare=(label,key,format)=>side(hint(label),row(format(average('stock',key)),node('b','','→'),node('b','',format(average('release',key)))));
    const panel=box(side(title('PDF 版面识别 · 单独计时'),tag(latest.boxes+' 个区域','blue')),
        p('同一 CPU 模型依次跑原配置、当前配置、当前配置、原配置。每轮新开进程，识别四篇论文 40 页及两件专利 4 页，核对区域顺序、类别、置信度和各边坐标。'),
        div('two',sub(compare('识别用时均值','ms',ms),compare('累计 CPU 时间均值','cpu_ms',ms)),
            sub(compare('峰值工作集均值','peak',mem),compare('加载后工作集均值','live',mem))),
        table(heading,tableData(r.full),true),
        hint('识别用时包括渲染页面和提取版面框，另列模型加载时间。翻译、OCR 识字和 PDF 回写耗时不在这项计时内。CPU 时间累计所有线程，可能超过实际经过的时间。'),
        more('查看此前的线程数对照及后台运行结果',p('常规优先级 · 每轮 12 页'),table(heading,tableData(r.panel),true),
            p('低于常规优先级 · 每轮 2 页'),table(heading,tableData(r.background),true),
            hint('同一组均与首轮原配置核对。允许休眠表示工作线程空闲时可以等待新任务。当前版本直接读取本机模型文件，用 '+latest.threads+' 个线程。'),
            hint('ONNX Runtime '+r.ort+' · '+r.logical+' 个逻辑处理器。后台负载和电源状态会影响复测结果。'),
            r.prior?hint('本轮 44 页的版面结果另与上轮适配器输出比较，'+r.prior.identical+' 页中 '+r.prior.boxes+' 个区域的类别、置信度和位置全部相同。上轮耗时没有计入本轮。'):null,
            code({模型:r.model,脚本:r.script,上轮:r.prior})));
    panel.id='layout-timing';main.append(panel);
}
function showColumnCheck(test){
    const accepted=test.files.filter(d=>d.used.length);
    const measurements=accepted.flatMap(d=>d.tests);
    const candidates=sum(test.files.map(d=>d.candidates.length));
    const used=sum(accepted.map(d=>d.used.length));
    const block=box(side(title('扫描专利 · 双栏正文'),tag(used+' 页按栏回填','blue')),
        p('对附有文字层的英文授权专利，先核对连续栏号、中央行号和扫描图留白，再由版面模型排除含图表和独立公式等区域的页面。证据不足时走常规排版。'),
        hint('读取 '+test.files.length+' 份扫描专利的 '+sum(test.files.map(d=>d.pages))+' 页，找到 '+candidates+' 页候选，最终按栏处理 '+accepted.length+' 份中的 '+used+' 页。只对正文密集且栏号清晰的页面采用这套处理。'),
        table(['模拟译文长度','段落区','分段请求','回读字符','最小字号','栏外像素变化'],[.44,.58].map(x=>{
            const trials=measurements.filter(r=>r.ratio===x);
            const tally=k=>sum(trials.map(r=>r[k]));
            return [(x*100).toFixed(0)+'% 原长度',tally('segments'),tally('calls'),num(tally('chars')),Math.min(...trials.map(t=>t.glyphs.minimum)).toFixed(2)+' pt',num(tally('outer_changes'))];
        }),true),
        hint('固定汉字和标点只用来核对回填顺序、字号和边界。按 144 dpi 比较译文矩形外的灰度像素，忽略边缘 1 像素。跨栏续句可合并请求。还检查了错乱行号、跳页、旋转、批注、含数字的断点等 '+test.controls.length+' 项。'));
    const fields=test.files.flatMap(f=>f.titles);
    const corrected=fields.filter(t=>t.changed);
    block.append(title('扫描题名与文字层'),
        p('检查 '+fields.length+' 个封面题名及首栏标题。'+corrected.length+' 处通过本地 OCR 复读，补回 '+sum(corrected.map(t=>t.spaces))+' 个空格和 '+sum(corrected.map(t=>t.letters))+' 个英文字母。'),
        hint('仅限纯英文大写题名。三种分辨率下结果相同、符合字母与词界保护规则时才采用。OCR 引擎相同，仍可能重复出错。主样本的封面和首栏在两个档位下均提示核对。'));
    if(test.real.length){
        const pair=(t,f)=>f(t.before)+' → '+f(t.after);
        const rows=test.real.map(t=>[t.label==='patentpdf'?'极速':'均衡',t.name+' · '+t.pages[0]+'–'+t.pages.at(-1),
            pair(t,q=>num(q.han)),pair(t,q=>num(q.collision+q.repeat)),pair(t,q=>num(q.tiny)),
            pair(t,q=>q.minimum.toFixed(2))+' pt',pair(t,q=>q.median.toFixed(2))+' pt']);
        block.append(title('真实译文 · 纯译文 PDF 字形核对'),
            table(['档位','专利与页码','汉字数','疑似重叠对数','小于 5 pt','最小字号','中位字号'],rows,true),
            hint('箭头前后为改动前与当前导出的正文页。US20190162215A1 沿用常规排版，作为对照。只统计非透明填充或描边的汉字，两字中心在横纵方向的距离均小于较小字号的 55% 时记一对。裁切路径和字形差异会干扰判断，仍需目视核对。文字量的变化不能直接用来评价翻译完整性。'));
    }
    block.append(more('逐份页码和前后文件摘要',code(test)));
    block.id='column-checks';main.append(block);
}
function setPng(element,record,alt){
    element.alt=alt;
    element.width=record.w;
    element.height=record.h;
    element.src='data:image/png;base64,'+record.png;
}
function windowsGallery(images){
    const captions=[
        ['word','紧凑词卡','词典命中后直接显示专业释义。底部切换档位只重译当前内容，设置中的默认档位不变。'],
        ['expanded','展开词卡','同一个 affinity 的完整显示。音标、发音按键和通用释义可在设置中分别开关。'],
        ['local','全局设置','选择全局翻译档位、风格与方向。切到云端时可配置服务和模型。改动后点保存设置。'],
        ['dictionaries','词典管理','勾选多个词典，拖动条目或用箭头排序。个人词典优先。回到设置点保存。'],
        ['models','可选组件','默认安装包括 Mozilla 和七个词库。其余组件独立安装，GPU 在本版暂不可用。'],
        ['local-install','本机安装','可用本机索引安装，也可单独选取模型、运行库或扩展词典的原始文件。主动选择联网下载时才从上游获取。'],
        ['document-queue','批量翻译','可以一次添加多份文档，选择页码、输出目录和单独的翻译档位。此处只展示测试文件。'],
        ['document-confirm','云端确认','这张图是用于检查界面的模拟估价。实际测试的模型、用量和费用可在速度与费用页查看。'],
        ['document-review-many','译后核对','示例故意放入缺少数字和混淆统计概念的译文，用于检查翻页功能。请对照原文判断每条提醒。']
    ];
    const shots=node('img'),caption=node('h3'),body=p(''),position=div('small');
    const chooser=div('walk-picks'),metadata=div('walk-copy',position,caption,body);
    const screen=div('walk-stage',shots);
    const activate=i=>{
        const [key,name,explanation]=captions[i];
        for(const [j,tab] of [...chooser.children].entries())tab.setAttribute('aria-pressed',String(j===i));
        position.textContent=String(i+1).padStart(2,'0')+'  /  '+String(captions.length).padStart(2,'0');
        caption.textContent=name;body.textContent=explanation;
        setPng(shots,images[key],'QuickGloss · '+name);
    };
    metadata.setAttribute('aria-live','polite');
    captions.forEach(([,name],i)=>chooser.append(button(name,()=>activate(i))));
    activate(0);
    const shell=box(side(title('界面实测'),tag('Windows · WPF 离屏渲染','blue')),
        chooser,div('walk-stage-grid',metadata,screen),
        hint('图像来自应用在隔离环境中渲染的测试窗口。切换查看不同状态，图内控件不可操作。主题、桌面背景和显示比例会影响实机效果。'));
    shell.id='app-windows';
    return shell;
}
function pageGallery(samples){
    const views={input:'原文',docs:'极速',docshy:'均衡',docslive:'云端'};
    const names=['双栏论文 · 第 1 页','研究结论 · 第 2 页','专利 · 第 3 页','扫描页 · 本地 OCR','中文记录 · 中译英'];
    const items=select(names.map((name,i)=>[i,name]),'0');
    const zoom=select([['1','适应宽度'],['1.5','放大到 1.5 倍'],['2','放大到 2 倍'],['3','放大到 3 倍']],'1');
    const panes=[0,1].map(n=>{
        const picture=node('img'),viewport=div('pdf-viewport',picture),choice=select([]);
        viewport.tabIndex=0;
        const name=n?'对照 B':'对照 A';
        viewport.setAttribute('aria-label',name+'，可滚动查看');
        return {picture,viewport,choice,panel:div('pdf-sheet',control(name,choice,true),viewport)};
    });
    const current=()=>samples[+items.value];
    const refresh=pane=>{
        const sample=current(),key=pane.choice.value,image=sample.views[key];
        setPng(pane.picture,image,views[key]+' · '+names[+items.value]);
    };
    function applyScale(){
        for(const pane of panes){
            pane.picture.style.width=(100*Number(zoom.value))+'%';
            pane.viewport.scrollLeft=0;pane.viewport.scrollTop=0;
        }
    }
    function choose(){
        const options=Object.keys(current().views);
        for(const [index,pane] of panes.entries()){
            const key=index===0?'input':options.includes('docshy')?'docshy':'docs';
            pane.choice.replaceChildren(...[...select(options.map(k=>[k,views[k]]),key).children]);
            pane.choice.value=key;refresh(pane);
        }
        applyScale();
    }
    for(const [index,pane] of panes.entries()){
        const a=pane.viewport,b=panes[1-index].viewport;
        // The panes have one page size and zoom. Avoid rounding feedback
        // between panels differing by one physical pixel on fractional DPI.
        a.onscroll=()=>{
            if(Math.abs(b.scrollTop-a.scrollTop)>1)b.scrollTop=a.scrollTop;
            if(Math.abs(b.scrollLeft-a.scrollLeft)>1)b.scrollLeft=a.scrollLeft;
        };
        pane.choice.onchange=()=>refresh(pane);
    }
    zoom.onchange=applyScale;items.onchange=choose;
    const reset=button('复位',()=>{zoom.value='1';choose();});
    choose();
    const shell=box(side(title('同页对照'),tag('5 页原创测试材料','blue')),
        p('首张双栏论文可在两侧分别选择原文、极速、均衡或云端。放大后在任一侧滚动，两边同步移动。其余页面显示实际完成的档位。','hint'),
        div('controls page-controls',control('样例页',items,true),control('缩放',zoom),reset),
        div('pdf-pair',...panes.map(s=>s.panel)),
        hint('以 126 dpi 直接渲染测试数据包里的 PDF，隐藏批注层。均衡档选译第 1、3 页，专利页取自其输出第 2 页。文字层和双语输出请查看配套 PDF。'));
    shell.id='paired-pages';
    return shell;
}
function showWordBreaks(data){
    const {totals:t,rounds}=data;
    const labels={flores:'FLORES · devtest',biowmt:'WMT 生物医学',prose:'六篇摘要与两段 CDC',dev:'FLORES · dev'};
    const rows=rounds[rounds.length-1].map((r,i)=>{
        const first=rounds.find(a=>a.length>i)[i];
        const result=(field,total)=>num(first[field])+' → '+num(r[field])+(total?' / '+num(r[total]):'');
        return [labels[r.dataset],num(r.stable)+' / '+num(r.raw),result('joined','words'),result('closed','compounds'),result('removed')];
    });
    const shell=box(title('英文断行与复合词'),
        p('把正常单词人为拆成两段，并在带连字符的词中插入空格。检查阅读和文档翻译共用的词典规则能否恢复原拼写。'),
        stats(stat('还原为原词',num(t.joined)+' / '+num(t.words),'原来没有连字符'),
            stat('保留原有连字符',num(t.compounds-t.removed)+' / '+num(t.compounds),'其中 '+t.closed+' 个也去掉了多余空格'),
            stat('原始输入未改动',num(t.stable)+' / '+num(t.raw),'英文行或完整段落')),
        table(['样本','原文未改变','断词还原','复合词完整还原','误删连字符'],rows,true),
        hint('每行从该组的首次检查对比到最后一次重放。四组加入时间不同，均已用于复核规则。只统计指定长度的小写字母词，各组内部去重，同一词可能出现在不同组。'),
        hint('无连字符的词中，'+t.dashed+' 个被拼成带连字符的形式，'+(t.words-t.joined-t.dashed)+' 个保持拆分。原有连字符的词中，'+(t.compounds-t.closed-t.removed)+' 个多余空格仍在。这些数字不代表真实 PDF 的识别率。'),
        more('查看四轮统计',code(rounds)));
    shell.id='wordbreaks';
    main.append(shell);
}
function showFragments(evidence,jobs){
    const group={notation:'代号',title:'短标题',pair:'语种',statistics:'统计',control:'语境',heading:'全大写',mechanics:'工程用语'};
    const heading=box(title('短片段与图表标记'),
        p('48 条自编样例经过实际文档适配器，调用两个离线引擎。开发组用于观察已知问题，验证组另取不同词语和场景。每组有 6 条符号输入，应保持完全一致。'),
        hint('其余样例检查指定表达是否出现，另查是否混入提示、无依据的“中位数”或明显不符的语种。命中规则并不保证句意正确，合理的同义句也可能未命中。原始请求和回复在测试数据包的 reading 目录。'));
    heading.id='fragment-checks';
    const before=evidence.before.rows,after=evidence.after.rows,details=[],summary=[];
    const old=new Map(before.map(r=>[r.engine+r.id,r]));
    const arrow=(rows,fn)=>fn(rows.map(r=>old.get(r.engine+r.id)))+' → '+fn(rows);
    const summaryPair=(rows,fn)=>arrow(rows,rs=>rs.filter(fn).length);
    const mark=r=>r.passed?'通过':r.error?'未完成':r.instruction?'混入提示':r.added_median?'新增中位数':r.language_flags?'语种存疑':'未命中';
    for(const [engine,label] of [['mozilla','极速'],['hy3','均衡']]){
        for(const [split,part] of [['development','开发组'],['validation','验证组']]){
            const rows=after.filter(r=>r.engine===engine&&r.split===split);
            const ids=rows.filter(r=>r.group==='notation');
            summary.push([label+' · '+part,summaryPair(rows,r=>r.passed)+' / '+rows.length,
                summaryPair(ids,r=>r.match)+' / '+ids.length,arrow(ids,rs=>sum(rs.map(r=>r.calls))),
                summaryPair(rows,r=>r.instruction),summaryPair(rows,r=>r.added_median)]);
            const cases=rows.map(r=>{
                const initial=old.get(r.engine+r.id);
                return [r.id+' · '+group[r.group],r.source,initial.answer||initial.error,r.answer||r.error,mark(initial)+' → '+mark(r)];
            });
            details.push(more(label+' · '+part+'　查看 '+rows.length+' 条对照',
                table(['样例','原文','调整前','调整后','规则结果'],cases,true)));
        }
    }
    heading.append(table(['分组','规则通过','代号一致','代号推理次数','混入提示','新增中位数'],summary,true),
        hint('箭头左侧为调整前，右侧为复测。代号推理统计向本地模型发送的片段数，包含重试。'),...details);
    if(evidence.reviewed) {
        const grades=evidence.reviewed.totals.map(([e,s,total])=>(e==='hy3'?'均衡':'极速')+
            (s==='validation'?'验证组':'开发组')+' '+total+' / 24');
        heading.append(title('逐句检查之后的复测'),
            p('逐句检查时的规则结果为 '+grades.join('，')+'。即使标记为通过，也可能留有英文词或混淆机械部件与日常用语。'),
            hint('检查后调整了部分语境判断。上表为同一组样本重放，验证组已看过，不再作为新的盲测。以下列出逐句检查后发生改变的全部译文。'),
            table(['档位','样例','原文','检查时','重放时'],evidence.reviewed.changes.map(c=>[
                c.engine==='hy3'?'均衡':'极速',c.id,c.source,c.previous,c.current]),true));
    }
    const article=jobs.find(r=>r.label==='articlehyfull' && r.before_prompts);
    if(article){
        const records=[article.before_prompts,article.fragments].map((phase,index)=>{
            const count=metric=>sum(phase.files.map(t=>t.language_checks[metric]));
            return [index?'调整后':'调整前',sum(phase.files.map(t=>t.pieces)),count('instruction'),count('added_median'),
                count('language_flags')+' / '+count('language_tests'),ms(phase.ms)];
        });
        heading.append(title('均衡档复测 · 同一批 40 页论文'),
            table(['版本','核对片段','混入提示','新增中位数','语种存疑 / 匹配','耗时'],records,true),
            hint('检查原文不含相应提示、译文却出现指令特征的片段。另计原文没有中位数相关用语且未命中提示规则，译文却出现“中位数”的片段。语种检查仅覆盖带连接线且后接语料、翻译或词典等词的语言对。'),
            hint('代号直接保留时可能跳过核对，片段总数会变化。两次检查的文本来自真实排版流程，未对译文做手工修改。'));
    }
    main.append(heading);
}
function warningExamples(d){
    const classes={same:'内容相同',amount:'百分数',unit:'单位',missing:'译文缺项',extra:'译文增项',copies:'重复次数',
        order:'顺序',repeat_order:'相同数值换序',symbol:'不等号',duration:'时长',abbr:'缩写',end:'末尾差异',
        near:'多处不同',url:'网址',signed:'正负号',range:'连续差异'};
    const choose=select(Object.entries(classes),'amount',redraw);
    const sizes=[...new Set(d.rows.map(r=>r.n))];
    const length=select(sizes.map(n=>[n,n+' 项']),13,redraw);
    const view=div('');
    choose.id='marker-case';length.id='marker-prefix';view.id='marker-example';
    function redraw(){
        const r=d.rows.find(x=>x.kind===choose.value&&x.n===+length.value);
        view.replaceChildren(sub(node('b','','原文'),p(r.source,'source'),node('b','','候选译文'),p(r.answer,'answer')),
            sub(node('b','','之前的提示'),p(r.before||'无提醒','source'),node('b','','当前提示'),p(r.after||'无提醒','answer')));
    }
    redraw();
    const scores=d.pdf.counts;
    return more('核对提示 · 定位长段中的第一处差异',
        p('自编 '+d.rows.length+' 对文本，'+d.flagged+' 对需要提醒。其中 '+d.hidden+' 对的旧提示只列出相同的开头，看不出差异。新提示从首个不一致的标记开始显示。'),
        row(control('变动类型',choose),control('开头相同的标记数',length)),view,
        p('在同一批 PDF 的 '+num(d.pdf.total)+' 条记录上复测，这次包括 4 条 OCR 相关记录。各段是否提醒与修改前一致。'),
        table(['仅原文有','仅译文有','顺序不同','其他标记差异','非数字类提醒','未提醒'],[
            [scores.missing,scores.extra,scores.reordered,scores.different,scores.other,num(scores.quiet)]]),
        hint('此处仅检验提示文字的变化。词序调整也可能导致顺序不同，请对照上下文判断。演示地址使用虚构参数。'));
}
function assessmentChip(v){
    return tag('AI 复核 · '+v,v==='偏差'?'bad':v==='措辞'?'warn':'ok');
}
function showAddressCases(proof){
    if(!proof)return;
    const names={address:'网址和 DOI',suffix:'文件类型',math:'数学与时间',control:'日常用法'};
    const group=select(Object.entries(names),'address'),engine=select([['all','两档'],['mozilla','极速'],['hy3','均衡']],'all');
    const filter=select([['all','全部'],['problem','本轮措辞或偏差'],['lost','原来地址有变化'],['improved','本轮改为保留']],'all');
    const sample=select([]),view=div(''),status=div('state');
    status.setAttribute('aria-live','polite');
    for(const [item,key]of [[group,'set'],[engine,'engine'],[filter,'filter'],[sample,'case']])item.id='address-'+key;
    function card(row,k,title,grade){
        const m=row.versions[k],uri=row.link?tag(m.kept?'地址完整':'地址改变',m.kept?'ok':'bad'):null;
        return sub(side(node('h3','',title),tag(ms(m.ms))),div('answer',m.answer),
            div('tags',grade?assessmentChip(grade):null,uri,tag(m.calls.length+' 次推理')),
            ...m.review.map(t=>hint(t)),more('模型请求与原始回复',code(m.calls)));
    }
    function selectOne(){
        const r=proof.entries.find(t=>t.id===sample.value);
        if(!r){view.replaceChildren(hint('此范围没有匹配的记录。'));return;}
        const a=r.assessment,typed=r.group==='suffix';
        view.replaceChildren(div('entry',row(tag(name(r),'blue'),tag(r.id),
            tag(r.direction===1?'英译中':'中译英'),node('b','',a.focus)),div('source',r.source),
            r.link?more('核对完整地址和版面标记',code(r.link)):null,
            div('two compare',card(r,'initial',typed?'隐藏文件类型':'修改前',a.earlier),card(r,'current','本版',a.current)),
            p(a.note,'review-note'),
            more('两次中间试验',div('two',
                card(r,'split',typed?'保留扩展名':r.group==='address'?'保护地址后分段':'第一轮词义判断'),
                card(r,'pilot',typed?'增加图片语境':r.group==='address'?'整句隐藏地址':'收窄适用范围')))));
    }
    function refresh(){
        const kind=group.value;
        const single=kind==='math'||kind==='control';
        engine.disabled=single;
        if(single)engine.value='hy3';
        const list=proof.entries.filter(r=>r.group===kind&&(engine.value==='all'||engine.value===r.engine)&&(
            filter.value==='all'||filter.value==='problem'&&r.assessment.current!=='保留'||
            filter.value==='lost'&&r.link&&!r.versions.initial.kept||
            filter.value==='improved'&&r.assessment.current==='保留'&&r.assessment.earlier!=='保留'));
        const selected=sample.value;
        sample.replaceChildren(...list.map(r=>new Option(name(r)+' · '+r.id.split('-')[1]+'　'+r.assessment.focus,r.id)));
        if(list.some(r=>r.id===selected))sample.value=selected;
        sample.disabled=!list.length;status.textContent='匹配 '+list.length+' 条';
        selectOne();
    }
    group.onchange=()=>{engine.value='all';filter.value='all';refresh();};
    engine.onchange=filter.onchange=refresh;sample.onchange=selectOne;
    const panel=box(title('文档中的网址、文件类型与多义词'),
        p('排版引擎有时只取走链接中的一个字符。分开翻译容易把动词插入路径，或把英文目录名当成正文。新版先保护整段地址，本地引擎还能结合文件类型翻译前后文。'),
        div('two',...proof.groups.filter(g=>g.group==='address').map(g=>sub(
            side(node('b','',name(g)+' · 首组地址完整'),tag(g.initial.kept+' → '+g.current.kept+' / '+g.n,'ok')),
            hint('修改前'),bar(g.initial.kept,g.n,'muted'),hint('本版'),bar(g.current.kept,g.n,'hy'),
            hint('推理次数从 '+g.initial.calls+' 次降至 '+g.current.calls+' 次。')))),
        more('分组计数与判断口径',
            table(['样本','档位','条数','地址完整 · 前 → 后','推理次数 · 前 → 后','译文改变','措辞 · 本版','偏差 · 本版'],
                proof.groups.map(g=>[names[g.group],name(g),g.n,g.initial.kept===null?'—':g.initial.kept+' → '+g.current.kept,
                    g.initial.calls+' → '+g.current.calls,g.current.changed,g.ratings.current['措辞'],g.ratings.current['偏差']]),true),
            hint('首组 12 条网址先比较调整前后的结果。另加 12 条文件名，基线已隐藏整段地址。两组都测两档，另有均衡档的 12 条专业句和 12 条普通对照。'),
            hint('完整性按原始地址及标记在译文中连续出现一次检查。未实际访问这些示例地址。AI 阅读前后结果，结合本句说明措辞和偏差，未做独立盲评。')),
        div('controls',control('样本组',group),control('档位',engine),control('复核',filter),control('选择原文',sample,true)),
        status,view, hint('文件扩展名只提供词义线索。地址完整时仍可能出现语义偏差，例如图片是否按比例绘制。'));
    panel.id='address-context';main.append(panel);refresh();
}
function showFormulaSentences(proof,papers,files){
    if(!proof)return;
    const groups={context:'初测',control:'保护对照',independent:'新增样本'};
    const rows=proof.groups, entry=select([]),group=select(Object.entries(groups),'independent'),
        show=select([['all','全部'],['extra','仍有额外省略号'],['same','译文没变'],['joined','采用整句结果'],
            ['check','本版措辞或偏差'],['revised','较上一轮有变化']],'all');
    const output=div(''),status=div('state');
    group.id='flow-batch';show.id='flow-filter';entry.id='flow-case';status.setAttribute('aria-live','polite');
    function choose(){
        const sample=proof.entries.find(x=>x.id===entry.value);
        if(!sample){output.replaceChildren(hint('此组没有符合条件的记录。'));return;}
        const card=(k,name)=>{
            const r=sample.runs[k];
            const grade=k==='joined'?sample.assessment.current:k==='split'?sample.assessment.earlier:null;
            return sub(side(node('h3','',name),tag(ms(r.ms))),div('answer',r.answer),
                div('tags',grade?assessmentChip(grade):null,tag(r.calls.length+' 次推理'),r.extra?tag('多出省略号','warn'):null),
                ...r.review.map(s=>hint(s)),more('逐次请求与模型原文',code(r.calls)));
        };
        output.replaceChildren(div('entry',
            row(tag(sample.id,'blue'),tag(sample.accepted?'采用整句结果':'分段处理')),
            div('source',sample.source),div('two compare',card('split','按标记分开'),card('joined','本版均衡档')),
            sub(node('b','',sample.assessment.focus),p(sample.assessment.note,'review-note')),
            more('上轮结果与模型记录',div('two',card('priorSplit','上轮分段'),card('previous','上轮整句'))),
            more('首轮结果与模型记录',div('two',card('before','最初分段'),card('first','最初整句')))));
    }
    function refresh(){
        const chosen=proof.entries.filter(r=>r.group===group.value&&(
            show.value==='all'||show.value==='extra'&&r.runs.joined.extra||show.value==='joined'&&r.accepted||
            show.value==='check'&&r.assessment.current!=='保留'||show.value==='revised'&&proof.revised.includes(r.id)||
            show.value==='same'&&r.runs.split.answer===r.runs.joined.answer));
        const id=entry.value;
        entry.replaceChildren(...chosen.map(t=>new Option(t.id+'　'+t.source.slice(0,46),t.id)));
        if(chosen.some(r=>r.id===id))entry.value=id;
        entry.disabled=!chosen.length;status.textContent='匹配 '+chosen.length+' 条';
        choose();
    }
    group.onchange=show.onchange=refresh;entry.onchange=choose;
    const paper=division=>sum(papers.rows.map(t=>t[division].extra));
    const panel=box(title('均衡档 · 公式两侧的句意'),
        p('公式把一句话分开时，模型有时会自行补出省略号。新版尝试用临时代号连贯翻译，再按原顺序放回公式。还原失败或数量关系不明确时仍分段翻译。'),
        table(['测试集','原文','采用整句','新增省略号 · 分段','首轮整句','本版','推理次数 · 分段 → 本版'],
            rows.map(g=>[groups[g.group],g.n,g.adopted,g.split.extra,g.first.extra,g.joined.extra,g.split.calls+' → '+g.joined.calls]),true),
        hint('一条只统计一次。初测后另写 24 条样本，首轮后又调整过计数核对规则，本版数据用于回归。两种策略交替先后运行，耗时受同机任务影响。'),
        more('AI 逐句复核 · 公式两侧的对象、逻辑关系与措辞',
            table(['样本组','策略','保留','措辞','偏差'],rows.flatMap(g=>['earlier','current'].map(k=>[
                groups[g.group],k==='earlier'?'分段':'本版',...['保留','措辞','偏差'].map(t=>g.ratings[k][t])]))),
            hint('每条按所列关注点评读。保留表示关系清楚，措辞包括语序不自然和指代不清，偏差表示含义改变。已看到策略和译文，不能当作盲评准确率。'),
            hint('分段与本版均使用新版词义和地址保护。与上一次复测相比，本版有变化的编号为 '+(proof.revised.join('、')||'无')+'。')),
        div('controls',control('样本组',group),control('结果',show),control('选择原文',entry,true)),status,output,
        hint('花括号表示版面引擎提取的标记。临时代号只会出现在测试请求与模型记录中。没有额外省略号仍可能误译，请核对原文。'),
        papers?more('4 篇论文 · 511 段中多出省略号的段落从 '+paper('before')+' 降至 '+paper('after'),
            table(['文件','片段','输出改变','原先','本版','推理次数 · 原先 → 本版'],
                papers.rows.map(r=>[files[r.name]||r.name,r.n,r.changed,r.before.extra,r.after.extra,r.before.calls+' → '+r.after.calls]),true),
            hint('按文件逐段核对。6 段的 9 个分数在新版由原字形保留，其余输入一致。论文曾用于定位问题。原文跨页截断等情况仍可能留下省略号，需与上下页对照。此指标不能衡量总体漏译率。'),
            code(papers)):null);
    panel.id='formula-context';main.append(panel);refresh();
    showAddressCases(proof.followup);
}
function showNotation(labels,files){
    const d=D.notation;
    if(!d)return;
    const groupNames={d:'调试组',p:'新编验证组',q:'追加边界组'},stages=['改动前','初版','复测'];
    const board=div(''),entries=div(''),details=div('');
    const group=select(Object.entries(groupNames),'p',refresh);
    const expected=select([['all','所有情况'],['flag','应提醒'],['ok','无需提醒']],'all',refresh);
    function draw(i){
        const x=d.sets[group.value],r=x.cases[i];
        details.replaceChildren(side(node('b','',r.id+'　原文与候选译文'),tag(r.expect==='flag'?'应提醒':'无需提醒','blue')),
            p(r.source),p(r.answer),
            ...Object.entries(x.ratings).map(([stage,reasons],k)=>{
                const why=reasons[i],ok=Boolean(why)===(r.expect==='flag');
                return sub(side(node('b','',stages[k]),tag(ok?'符合预期':why?'误报':'漏报',ok?'ok':'warn')),hint(why||'无提醒'));
            }));
    }
    function refresh(){
        const x=d.sets[group.value];
        board.replaceChildren(table(['版本','符合预期','误报','漏报'],x.scores.map((s,k)=>[
            stages[k],s.correct+' / '+x.cases.length,s.extra.length+' / '+x.expected.ok,s.missed.length+' / '+x.expected.flag]),true));
        const items=x.cases.map((r,i)=>({i,...r})).filter(r=>expected.value==='all'||r.expect===expected.value);
        const first=items.find(r=>x.scores[1].missed.includes(r.id))||items.find(r=>x.scores[0].missed.includes(r.id))||items[0];
        const menu=select(items.map(r=>[r.i,r.id+'　'+r.source.slice(0,28)]),first.i,()=>draw(+menu.value));
        menu.id='notation-entry';entries.replaceChildren(control('逐句核对 · '+items.length+' 条',menu,true));draw(first.i);
    }
    const sumOf=k=>sum(d.pdf.map(r=>r[k]));
    group.id='notation-group';expected.id='notation-rule';refresh();
    const panel=box(side(title('阅读核对 · 日期、时间单位与标题'),tag('固定译文','blue')),
        p('在同一份译文上重跑核对。用时缩写和中文单位可以等价，日期需要在日历上有效且年月日一一对应。遇到“30s”“14d”等连写时，还要区分时长、年代和编号。'),
        row(control('测试组',group)),board,
        hint('共 120 组自编对照，其中 4 个标题分别搭配不同译文。固定初版后增加验证组，随后追加 24 个边界例子。筛选仅影响逐句对照。'),
        row(control('预期',expected),entries),details,
        node('h3','','真实 PDF 片段重放'),
        p('按同一份原文和译文核对 '+num(sumOf('n'))+' 条记录。原来有 '+sumOf('old')+' 条提醒，复测有 '+sumOf('final')+' 条。减少 '+sumOf('removed')+' 条，新增 '+sumOf('added')+' 条。'),
        hint('用前一版的公开论文和专利记录复测，排除 4 条额外 OCR 提示。包含重复片段。核对变化只反映提示规则的差别，不能据此推断全文翻译质量。'),
        more('查看各文档的变化',table(['文档','场景','片段','原有提醒','当前提醒','减少','新增'],d.pdf.map(r=>[
            files[r.name]||r.name,labels[r.job],r.n,r.old,r.final,r.removed,r.added]),true),
            hint('可在测试包的 checks/notation-pdf.json 查看逐条核对状态和输入摘要。未收录第三方文章正文。')));
    if(D.markerExamples)panel.append(warningExamples(D.markerExamples));
    panel.id='notation-panel';main.append(panel);
}
function pdfNavigation(report,labels,files){
    const items=report.samples;
    const sums=(key,rows)=>sum(rows.map(r=>r[key]));
    const first=items.filter(r=>r.label==='articlepdf');
    const both=r=>r.internal+r.web;
    const skip=k=>sums(k,first);
    const summary=['articlepdf','articlehyfull'].map(label=>{
        const list=items.filter(r=>r.label===label);
        return [labels[label],sums('left',list)+' / '+sums('eligible',list),
            sum(list.map(both))+' / '+sums('eligible',list),sums('internal',list),sums('web',list),
            sums('bookmarks',list)+' / '+skip('bookmarks')];
    });
    const n=sums('pages',items)*2;
    const panel=box(side(title('PDF 书签与链接'),tag('离线核对','blue')),
        p('4 篇论文共 '+skip('pages')+' 页。先前的输出没有可点击的正文链接。源文件的 '+skip('total')+' 个链接中，'+skip('unresolved')+' 个找不到目标，'+skip('empty')+' 个点击区域为空，另有 '+skip('email')+' 个邮件链接。其余 '+skip('eligible')+' 个用于比较。按链接记录计数，含原文件中同一图标上的两条重复记录。'),
        table(['档位','原文侧','译文侧','其中页内或跨页','其中网页','书签定位'],summary,true),
        hint('双语版两侧跳到各自的目标位置。译文侧和纯译文版逐项核对链接内容、位置和目标，表内只计一次。书签按原文标题、页码和坐标核对。'),
        hint('转移到译文时要求编号、图表标识、链接文字或原位置的文字匹配。碰到歧义会放弃。译文重排会影响落点，无法保证每次跳转都正好落在目标句。网址只在本机比较字符串，未访问网页。恢复的译文链接中有 '+sums('duplicate',items)+' 对沿用原文的重叠区域，目标相同。'),
        more('按论文查看保留的引用和网址',table(['档位','论文','原有','原文侧','译文侧','书签'],
            items.map(r=>[labels[r.label],files[r.paper],r.total,r.left,both(r),r.bookmarks]),true)),
        more('选页后的跳转和版面检查',
            p('用 4 张尺寸不同的合成页面分别测试全文、非连续选页、连续范围和单页。替换测试标题后走实际排版流程，由另一个 PDF 解析器检查 '+sums('links',report.controls)+' 个链接和 '+sums('bookmarks',report.controls)+' 个书签。指向未选页的引用和邮件链接均未转移。'),
            table(['输入页码','版式','输出页数','链接','书签'],report.controls.map(c=>[
                c.selection||'全文',c.kind==='dual'?'双语':'纯译文',c.pages,c.links,c.bookmarks]),true),
            p('另有 '+report.guards.guarded.length+' 组保护检查，覆盖编号变化、相同引用数目不同、源文件变更、页面旋转、裁切、隐藏链接和重复处理。模拟保存失败后，原译文文件逐字节一致。'),
            p('两档共 '+num(sums('answers',items))+' 段原文和译文与恢复链接前一致。对纯译文和双语输出共 '+num(n)+' 页核对文字、页框和 '+report.dpi+' dpi 渲染像素，未发现变化。'),
            hint('阅读器的实际交互可能不同。以上核对检查文件内保存的数据和静态渲染。'),
            more('查看文件与页面的校验值',code(report))));
    panel.id='pdf-navigation';
    main.append(panel);
}
function showNumericSymbols(proof,documents){
    const stages={initial:'初测',extra:'追加',replication:'复核'};
    const current=proof.runs.filter(t=>t.phase==='current');
    const of=(r,phase)=>proof.runs.find(t=>t.phase===phase&&t.group===r.group&&t.engine===r.engine);
    const score=t=>t?t.exact+' / '+t.rows.length:'—';
    const tier=select([['mozilla','极速'],['hy3','均衡']],'hy3'),
          category=select([...Object.entries(stages),['units','单数量句']],'initial'),
          type=select([['all','全部'],['changed','有变化'],['same','无变化']],'all'),
          output=div(''),status=div('state');
    const labels={mixed:'分数',index:'上下标',other:'普通数字'};
    tier.id='symbol-engine';category.id='symbol-group';type.id='symbol-kind';
    status.setAttribute('aria-live','polite');
    const draw=()=>{
        const units=category.value==='units',job=current.find(x=>x.engine===tier.value&&x.group===category.value);
        const base=units?null:(of(job,'old')||of(job,'first'));
        const data=units?proof.units.find(x=>x.engine===tier.value).rows.map(r=>
            [r.control?'排除项':'数量',r.source,r.old,r.current,r.control?'原流程':r.previous?'均相邻':'恢复相邻']):
            job.rows.map((r,i)=>[labels[r.group],r.source,base.rows[i].translated,r.translated,r.exact?'原字符':'须复核']);
        const filtered=data.filter(r=>type.value==='all'||(type.value==='changed')===(r[2]!==r[3]));
        status.textContent='显示 '+filtered.length+' / '+data.length+' 条。'+
            (units?'花括号表示排版程序提供的原始对象。':'对比 PDF 提取的完整文字，空格差异也计入变化。');
        output.replaceChildren(filtered.length?table(['类别','英文原文',units?'分开翻译':base.phase==='old'?'保护前':'该组首测','本版','检查'],filtered,true):hint('本组没有符合条件的记录。'));
    };
    tier.onchange=category.onchange=type.onchange=draw;
    const panel=box(title('分数、上下标与单位'),
        p('原本的 1¼ 可能被拆成 11⁄4，10⁸ 也可能变成 108。新版在排版前保留 PDF 的分数和上下标字形，并将相邻的短单位、算符和离子名称作为一组处理。'),
        table(['样本组','档位','保护前','该组首测','本版保留','本版推理次数','含排版耗时'],current.map(r=>
            [stages[r.group],name(r),score(of(r,'old')),score(of(r,'first')),score(r),r.calls,ms(r.meta.ms)]),true),
        hint('每档 96 行。初测先对比旧版和字形保护，追加组用来修正遗漏，复核组在调整算符与单位后首次运行。不同阶段的输入 PDF 按文件摘要核对。'),
        hint('按行核对原件、双语左右两侧及纯译文。忽略空格后，目标字符须完整出现一次且不与其他数字连写。等值改写也可能不计分。此项只衡量符号保留。'),
        more('公开论文中 9 个分数和 3 处对数的页码',
            p('两档分别检查纯译文和双语右侧，左侧与输入页比对。PLOS Biology 的分数原先被拆成带斜线的字符，Frontiers 中的 log₂ 被译成了“日志 2”。'),
            table(['档位','论文','页码','检查内容','修改前','本版纯译文','本版双语右侧'],
                documents.filter(r=>r.symbols).flatMap(r=>r.symbols.proofs.map(d=>{
                    const frac=d.name==='plosbio',count=x=>sum(x.counts.map(t=>t[0]+(frac?t[1]:0))),
                        compare=x=>count(x)+' / '+count(d.source);
                    return [r.label==='articlepdf'?'极速':'均衡',frac?'PLOS Biology':'Frontiers',d.pages.join('、'),frac?'½ 与 ¼':'log₂',
                            compare(d.before.single),compare(d.current.single),compare(d.current.dual)];
                })),true),
            hint('按指定页提取的字符计数。另逐处检查 log 旁的数字 2，确认字号比正文小、基线更低。与原页相比，字号比例和相对下移量的差均不超过 0.01。')),
        more('数字和中文单位是否相邻',
            p('另测 20 个只含一个数量标记的短句和 4 个排除项。两个本地档位可用临时小数让模型读完整句。收到译文后校验小数和单位，再还原 PDF 原始标记。检查未通过时回到原流程。云端不采用该方法。'),
            table(['档位','分开翻译','本版','推理次数变化','排除项保持原结果'],proof.units.map(r=>{
                const rows=r.rows.filter(t=>!t.control),controls=r.rows.filter(t=>t.control),calls=i=>sum(rows.map(x=>x.calls[i]));
                return [name(r),rows.filter(x=>x.previous).length+' / '+rows.length,rows.length+' / '+rows.length,
                    calls(0)+' → '+calls(1),controls.filter(t=>t.old===t.current).length+' / '+controls.length];
            }),true),
            hint('单位相邻时也可能出现词义偏差。均衡档在海报宽度例句中将 poster 理解成“发布者”。排除项包括多数量和近似值，旧流程仍有误译。')),
        more('逐句查看 PDF 和单位例子',
            div('controls',control('样本组',category),control('档位',tier),control('译文变化',type)),status,output),
        more('查看校验值与运行记录',code(proof.runs.map(({rows,...r})=>r))));
    panel.id='numeric-symbols';main.append(panel);draw();
}
function docs(){
    intro('07','PDF 文档与网页阅读','逐份检查译文、双语版页数与宽度，搜索常见占位符残留。三档样例均由同一批自制 PDF 取得，页码范围和输入规模不同。');
    const labels={docs:'极速 · 混合批次',docshy:'均衡 · 选页',docslive:'云端 · 选页',articlepdf:'极速 · 公开论文',articlehy:'均衡 · 论文节选',articlehyfull:'均衡 · 公开论文',patentpdf:'极速 · 公开专利',patenthy:'均衡 · 公开专利'};
    const files={compbiol:'PLOS Computational Biology',plosbio:'PLOS Biology',frontiers:'Frontiers',attention:'Attention 论文'};
    const descriptions={docs:'3 页双栏、专利与表格，另加 1 页扫描件和 1 页中译英。',docshy:'翻译双栏样例的第 1、3 页。',docslive:'只发送原创样例第 1 页的已确认片段。',articlepdf:'4 份公开论文全文。',articlehy:'PLOS Biology 前两页。',articlehyfull:'与极速使用相同的 4 份公开论文全文。',patentpdf:'两份带隐藏文字层的扫描专利。',patenthy:'与极速使用相同的两份扫描专利。'};
    const a=D.documents,b=a.find(r=>r.label==='docslive');
    main.append(stats(stat('输入页次',sum(a.map(r=>r.pages))+' 页','不同引擎的重复页分别计数'),
        stat('输出文件',sum(a.map(r=>r.outputs))+' 份','每次同时生成两种版式'),
        stat('云端样页请求',b.calls+' 次','单页拆成多个片段'),stat('云端样页估算',money(b.actual.usd),'按服务返回的 Token 计算')));
    if(D.visuals)main.append(pageGallery(D.visuals.pages));
    const tbl=box(title('BabelDOC 0.8.2 · 实际输出'),table(['场景','文档数','页次','输出数','整批时间','建议核对段落'],
        a.map(r=>[labels[r.label],r.files,r.pages,r.outputs,ms(r.ms),r.warnings])),
        hint('时间包含版面解析、模型推理、排版和写文件。核对提示来自应用检查，每项都可能有误报或漏报。'));
    for(const r of a){
        const detailTable=table(['输入','页数','纯译文','双语对照','建议核对','处理耗时'],r.documents.map(t=>[
            files[t.name]||t.name,t.pages,mem(t.single.bytes),mem(t.dual.bytes),t.warnings??'—',t.ms?ms(t.ms):'整批计时']),true);
        tbl.append(more(labels[r.label]+'  ·  '+descriptions[r.label],detailTable,
            ...r.documents.filter(t=>t.marks).map(t=>hint(t.name+' 通过的文字定位项　'+t.marks.join('　'))),more('文件摘要和逐页比对',code(r.documents))));
    }
    main.append(tbl,notice('扫描件、复杂跨栏、特殊字体、上下标、图内文字或表格可能出现 OCR 与重排偏差。PDF 复制出的文本顺序也可能与视觉顺序不同。请核对原页。'));
    if(D.navigation)pdfNavigation(D.navigation,labels,files);
    if(D.symbols)showNumericSymbols(D.symbols,a);
    showNotation(labels,files);
    showFormulaSentences(D.formulaStudy,a.find(r=>r.label==="articlehyfull")?.context,files);
    if(D.scan){
        const scan=a.find(r=>r.label==='docs').documents.find(t=>t.name==='Scanned');
        const rows=a.map(r=>{
            const t=r.layout;
            return [labels[r.label],t.left+' / '+r.pages,t.right+' / '+r.pages,t.max_mad.toFixed(6),
                t.original_images?t.retained+' / '+t.original_images:'—',t.found+' / '+t.original_numbers,t.new_numbers];
        });
        const panel=box(title('双语 PDF 逐页比对'),table(['批次','左侧一致','右侧一致','最大色差均值','位图匹配','数值交集','额外数值'],rows),
            hint('把每一页按 72 dpi 渲染成 RGB，左侧对原件，右侧对纯译文，关闭批注层。两侧统计逐字节相同的页数。每页另计算各像素颜色通道差值绝对值的均值，取整批最大值，范围为 0 到 255。'),
            hint('位图按解码后的摘要和位置核对，坐标保留到 0.1 点，不含矢量图。数值来自原件和纯译文同页的文字层，按出现次数取交集。断行、连字、图内数字、OCR 和中英数量写法都会影响统计，额外数值也可能是原文拼写出的数字。以上检查无法评价语义或保证每个公式和表格都正确。'),
            more('逐文档数据',table(['场景','文档','原件一致','译文一致','位图匹配','数值交集'],a.flatMap(r=>r.documents.map(t=>[
                labels[r.label],files[t.name]||t.name,t.layout.left+' / '+t.pages,t.layout.right+' / '+t.pages,
                t.layout.original_images?t.layout.retained+' / '+t.layout.original_images:'—',t.layout.found+' / '+t.layout.original_numbers])))));
        panel.id='page-audit';
        main.append(panel,box(title('本机 OCR · 原图与文字层'),
            p('独立测试把 2 个文字页、4 个纯图像页、2 个已有隐形文字层的扫描页和 1 个带可见说明的图片页合并，正确识别出全部 6 个扫描页。处理前后原件摘要一致。'),
            hint('纯图像页只有在渲染结果相同时才复用整页原图。其中一页在遮盖下预埋了一句隐形文本。程序重新识别可见内容，估算样本和工作副本均未出现该句。PDF 的可见遮挡不能替代正式脱敏。影像识别和可搜索文字层仍有误差，阅读前请核对原件。'),
            p('单页样例的双语版原先为 '+num(D.scan.before)+' 字节，当前为 '+num(scan.dual.bytes)+' 字节。扫描原件没有文字层，OCR 后可搜索识别出的内容。'),
            p('另将 1 个扫描页夹在两个普通文字页之间。使用固定测试字符串验证写入、遮盖和页序，3 页双语版均与左右两份单页渲染一致。此项未调用翻译引擎。'),
            D.scan.rechecks?hint('一次混合文档导出返回通用失败信息。原适配器随后重跑 16 次通过。本次适配器另通过 '+D.scan.rechecks.current+' 次，包含 12 次独立启动的连续导出。未复现最初失败，原因尚未确定。'):null,
            more('混合文档测试记录',code(D.scan))));
        const digits=box(title('数值与文字层分隔'),
            hint('部分扫描件的译文层为每个字符单独定位。提取工具可能把 123 读为 1 2 3，使完整数值的交集变小、额外数值变多。下表按页比较十个数字字符各自的出现次数，并统计由空格或制表符分开的三位及以上单个数字串。'),
            table(['测试','完整数值交集','数字字符交集','额外字符','分隔串 · 原件','分隔串 · 译文'],a.map(r=>{
                const t=r.layout;
                return [labels[r.label],num(t.found)+' / '+num(t.original_numbers),num(t.found_digits)+' / '+num(t.original_digits),
                    num(t.new_digits),num(t.raw_runs),num(t.out_runs)];
            }),true),
            hint('原件和纯译文都使用同一个提取方法，保留原有分隔。字符相同不能证明顺序、位值、单位、正负号或对应关系正确。请结合下方排版前的片段检查和原始文件复核。'));
        digits.id='text-layer';main.append(digits);
        if(D.forms)showForms(D.forms);
        layoutTiming();
        if(D.columns)showColumnCheck(D.columns);
        const patents=a.filter(x=>x.label.startsWith('patent'));
        if(patents.length){
            const rows=[];
            const register=(job,key,label)=>{
                const marks=job.documents.flatMap(t=>t[key]);
                const pictures=marks.filter(t=>t.drawing),texts=marks.filter(t=>!t.drawing);
                const show=v=>(100*v).toFixed(2)+'%';
                rows.push([label,pictures.filter(t=>!t.cleared).length+' / '+pictures.length,
                    show(Math.max(...pictures.map(t=>t.fraction))),
                    texts.filter(t=>t.fraction>.25).length+' / '+texts.length,
                    show(Math.min(...texts.map(t=>t.fraction)))]);
            };
            register(patents[0],'overlay','初测 · 文字重叠');
            register(patents[0],'mask','中间轮 · 附图被覆盖');
            for(const job of patents)register(job,'scan',labels[job.label]);
            const forms=patents.flatMap(job=>job.documents.filter(t=>t.fields).map(t=>{
                const a=t.initial_fields,b=t.fields;
                return [labels[job.label],t.name,num(a.changed)+' → '+num(b.changed),a.matched+' → '+b.matched+' / '+b.numbers,
                    a.extra+' → '+b.extra,b.identical+' / '+b.sheets];
            }));
            if(forms.length)main.append(box(title('实译核对 · 专利首页和图纸'),
                table(['档位','文件','页顶变化像素','首页数值交集','首页额外数值','整页附图一致'],forms,true),
                hint('箭头左侧为增加首页识别前的结果。两份专利的页顶分别取上方 114 和 99 点，覆盖日期与公开号。在 72 dpi 下与原件对照 RGB 像素，数值按整张首页的文本层统计。单独附图另按整页比对。题名和摘要的译文仍需人工审阅。')));
            const bodyIds=patents.flatMap(job=>job.documents.filter(t=>t.body_ids).map(t=>{
                const b=t.body_ids,count=k=>b.before[k].length+' → '+b.current[k].length+' / '+b.pages.length;
                return [labels[job.label],t.name,b.pages.join('、'),count('single'),count('dual')];
            }));
            if(bodyIds.length){
                const ids=box(side(title('专利正文页的公开号'),tag('文本层','blue')),
                    p('极速曾把公开号的一部分当作日期，插入“年”字，还把附近的日期穿插在编号里。独立出现的编号现在可以跳过翻译。含有叙述文字的句子仍然翻译。'),
                    table(['档位','文件','正文页','纯译文 · 匹配页','双语右页 · 匹配页'],bodyIds,true),
                    hint('数字表示调整前和本轮从译文中提取到完整编号的页数。核对页面顶部 96 点内的文本，忽略空白、逗号和斜线。旧专利按其印刷形式只核对数字。实际复制还会受阅读器选择顺序影响。'));
                ids.id='publication-codes';main.append(ids);
            }
            if(D.copyChecks){
                const c=D.copyChecks,count=v=>num(v.singletons),span=(v,n)=>num(v.matched)+' / '+num(n);
                const readings=patents.flatMap(job=>job.documents.filter(t=>t.copy_order).flatMap(t=>{
                    const f=t.copy_order;
                    return Object.entries(f.outputs).map(([k,g])=>[
                        labels[job.label],t.name,k==='dual'?'双语右页':'纯译文',
                        count(g.before)+' → '+count(g.current),
                        num(g.before.matched)+' → '+span(g.current,f.targets),
                        num(g.before.located)+' → '+num(g.current.located),
                        g.pages.length+' 页一致']);
                }));
                const panel=box(side(title('扫描件复制时是否逐字断行'),tag('验证文字层','blue')),
                    p('部分扫描页的译文按段落轮流写入第一个字，再轮流写第二个字。页面看起来正常，复制时却会把相隔很远的字排在一起。程序只在识别出这种交错、且渲染结果相同时重排已有字形的绘制指令。'),
                    table(['档位','文件','版式','单字行','忽略空白提取','直接搜索','像素与字形'],readings,true),
                    hint('同一份原文的模型返回与应用译文分别保留在本机。比较前先核对实际排版片段的原文、应用译文及出现次数一致。统计每份专利 3 页正文中提取后只有一个字符的行，其中也可能包含正常的页码。'),
                    hint('将本次应用译文中连续至少 8 个汉字的片段去重，在译文页内按默认内容顺序提取并忽略空白，逐一检查能否找回。直接搜索则把同一批片段逐字交给 MuPDF，不清理换行，统计至少匹配一次的片段数。跨行和空格仍会影响命中。其他阅读器的查找与复制可能有差别。'),
                    hint('逐张比较 72 和 144 dpi 的完整正文页像素，并核对字体、字形、字号和位置。双语版的比较包含左侧原文。另用 '+c.ordered+' 份合成输入、'+c.rejected+' 个不适用变体和 '+c.guarded.length+' 组保护检查测试处理边界。'),
                    more('查看测试摘要和页面校验值',code({controls:c,samples:patents.flatMap(j=>j.documents.map(t=>t.copy_order))})));
                panel.id='scan-copy';main.append(panel);
            }
            const links=['US20190162215A1','US4869529A'].map(name=>{
                const link=node('a','hint',name);
                link.href='https://patents.google.com/patent/'+name+'/en';
                link.target='_blank';link.rel='noopener noreferrer';return link;
            });
            main.append(box(title('扫描专利 · 识别叠字和图纸遮挡'),
                p('2 份专利都有不可见的英文文字层。初测把中文画在了扫描原文上。开启扫描页处理后，个别正文遮罩向下延伸到了图内。当前版保留图中原始标注，限制正文遮罩范围。'),
                table(['版本','附图无擦除','附图最大擦除率','正文通过','正文最低擦除率'],rows),
                hint('对 11 个附图区和 6 个正文页按 72 dpi 渲染灰度图。以原灰度低于 170 的像素为分母，统计纯译文中变为 240 以上的比例。附图希望接近 0，正文超过 25% 作为排查整页原文叠印的最低要求。局部错误、译文遮挡和误译仍需人工复核。'),
                hint('画面比较使用固定检查区。两份封面检查区分别从第 270、585 点起，独立图页从第 120 点起。检查区仅用于验收。'),
                row(...links)));
        }
    }
    const inspected=a.flatMap(r=>r.documents.filter(x=>x.decimal).map(x=>[labels[r.label],x.decimal]));
    if(inspected.length){
        const lines=inspected.flatMap(([name,d])=>['before','after'].map(stage=>{
            const t=d[stage];
            return [name,stage==='before'?'调整前':'复测',t.unbroken+' / '+t.expected,t.retained+' / '+t.expected,t.extra,
                t.preserved+' / '+t.comparisons];
        }));
        const panel=box(title('公式边缘的小数 · 实际译文 PDF'),
            p('排版时，部分等式只把数值的前半段当成公式。初测中，p = 0.0081 的整数和小数部分被分开翻译。修复后，相邻的数字、比较符号和小数部分保留在公式旁。'),
            table(['档位','轮次','连续小数','计入换行','多出小数','p 值与关系符相邻'],lines,true),
            hint('针对发现问题的 Frontiers 论文第 5 页逐位比较小数字符串，保留前导零和末位零。换行口径只接受小数点后紧跟换行再接数字，仍可能受抽取顺序影响。另一列独立检查 p、关系符和对应数值是否连在一起。'),
            hint('此页已用于定位问题。数字仍可能排在两行，数值相同也不能证明组别和上下文正确。下方的整批片段统计保持原始计数方法。'));
        panel.id='decimal-page';
        main.append(panel);
    }
    const names=a.filter(job=>job.neighbours);
    if(names.length){
        const letters=names.flatMap(job=>{
            const t=job.neighbours,sum=r=>r.two+r.single+r.joined;
            const kept=r=>r.two_kept+r.single_kept+r.joined_kept;
            const fmt=(n,total)=>n+' / '+total,change=(old,now,total)=>old+' → '+fmt(now,total);
            const pair=(v,k)=>change(v.before[k].kept,v.current[k].kept,v.current[k].total);
            const count=key=>t.unmapped.reduce((n,r)=>n+r[key],0);
            return t.rendered.map(v=>[labels[job.label],change(kept(t.before),kept(t.after),sum(t.after)),
                pair(v,'single'),pair(v,'dual'),change(count('before_mono'),count('after_mono'),count('total')),
                change(count('before_dual'),count('after_dual'),count('total'))]);
        });
        const section=box(side(title('公式附近的字母与符号'),tag('排版前后','blue')),
            p('有些缩写只有中间的希腊字母被识别成公式。例如 NF-κB 末尾的 B 曾与下文连在一起。现在会同时保护缩写和部分紧贴上下标的变量。'),
            table(['档位','字母与公式相邻','缩写 · 纯译文','缩写 · 双语右页','特殊字形 · 纯译文','特殊字形 · 双语右页'],letters,true),
            hint('箭头左侧为调整前。排版前核对四篇文章中 46 个片段的字母与标记，区分大小写。两侧都有字母的组合和单字母变量共 143 处，另查 38 处容易被当成单词的 A 或 I。'),
            hint('导出后逐页复核含希腊字母的短缩写。只有 Frontiers 样本命中此种写法。另有 6 个缺少 Unicode 映射的字形，按原页、嵌入字体摘要和字形编号复核，未推断这些符号的含义。'),
            hint('这些是用于发现排版问题的回归样本。字母和符号保留完整，仍需对照原文核对动作、否定和比较关系。'),
            more('逐页核对和原始记录校验值',code(names.map(v=>({engine:v.label,result:v.neighbours})))));
        section.id='formula-labels';main.append(section);
    }
    if(D.breaks)showWordBreaks(D.breaks);
    if(D.fragment_checks)showFragments(D.fragment_checks,a);
    const traced=a.filter(r=>r.fragments);
    if(traced.length){
        const rows=traced.flatMap(r=>r.fragments.files.map(t=>[labels[r.label],files[t.name]||t.name,num(t.pieces),t.warnings,
            t.by_type.notation||0,t.by_type.logic||0,t.by_type.other||0,t.found+' / '+t.numbers,t.echo]));
        const summary=box(title('排版前的片段检查'),table(['测试','输入','片段','提醒','数值或符号','逻辑','其他','数值交集','原样保留'],rows,true),
            hint('片段按本地译文核对步骤计数。引擎分句不同，片段数可能不同。跳过的参考文献、公式占位符和缓存复用不计入。保留代号、短标题和专名也可能使原译文完全相同。'),
            hint('提醒分类按首个原因归类。数值交集按同片段内出现次数统计，不计正负号、单位或组别。日期改写、等价单位换算、缩写调序和抽取错误也会触发提示。提醒总数与错误率不能换算。'),
            more('原数值有缺口的片段与提示覆盖',table(['批次','文档','原数值有缺口','其中有提示','无提示','额外数值'],traced.flatMap(r=>r.fragments.files.map(t=>[
                labels[r.label],files[t.name]||t.name,num(t.differing),num(t.alerted),num(t.differing-t.alerted),num(t.extra)])),true),
                hint('有缺口指同一片段内至少一个原数值未按原次数匹配。该片段的提示可能出于其他原因。不会拼接排版后的数字来修正这项统计。')),
            more('复核标记和本机记录摘要',code(traced.map(t=>t.fragments))));
        const attempts=traced.filter(r=>r.fragments.raw_sha);
        if(attempts.length){
            summary.append(more('模型原始输出与断词修复计数',table(['批次','输入','本地推理','原始指令特征','修复片段','删除字符'],
                attempts.flatMap(r=>r.fragments.files.map(t=>[labels[r.label],files[t.name]||t.name,
                    num(t.raw_count),num(t.raw_markers),num(t.repairs),num(t.removed_chars)])),true),
                hint('本地推理含分句、重试和纠错。原始指令特征只检查未整理的模型回复，可能匹配原文。修复片段按输入计，一段可包含多个断词。'),
                hint('完整论文与专利的中间文本仅留在本机测试目录。可在记录摘要中查看逐批文件的 SHA-256。正式程序不会生成这些记录。')));
        }
        const placed=traced.filter(r=>r.fragments.positions_sha);
        if(placed.length){
            const counts=placed.map(r=>{
                const marks=r.fragments.files.map(t=>t.markers);
                const total=k=>sum(marks.map(m=>m[k]));
                const pair=(a,b)=>total(b)?num(total(a))+' / '+num(total(b)):'—';
                return [labels[r.label],num(total('rows')),num(total('formulas')),num(total('styles')),
                    pair('aligned','marked'),pair('left_kept','left'),pair('right_kept','right')];
            });
            const section=more('公式和样式标记的原位检查',
                table(['批次','排版段','公式标记','样式标记','序列一致的段落','左侧数字和点','右侧小数'],counts,true),
                hint('逐段比较送回排版器的标记种类、编号和顺序。按序号对应前后两份标记，核对紧贴标记的数字。左侧包括年份和句号，右侧包括小数末位零、指数和百分号。没有相应样本时显示横线。'),
                hint('本项在 PDF 绘制前统计，单独的数字和排版后的换行另有检查。样式标签另用混合测试覆盖，包含 96 组重复输入和 480 次故意删改。'));
            section.id='layout-tokens';
            summary.append(section);
        }
        summary.id='pdf-segments';
        main.append(summary);
    }
    const prior=traced.filter(r=>r.before_refs);
    if(prior.length){
        const sumField=(x,field)=>sum(x.files.map(t=>t[field]));
        const profile=(label,x,stage)=>[labels[label],stage,ms(x.ms),num(sumField(x,'pieces')),num(sumField(x,'warnings')),num(sumField(x,'citations')),num(sumField(x,'ref_chars'))];
        const block=box(title('参考文献 · 同一组 40 页论文'),
            hint('先按编号、作者、年份与卷页等信息保留成组引文。之后在分段前识别连续的引文栏，保留其原字形位置，避免重新排版导致文献编号挪位。单独的图注、标题和声明仍可翻译。'),
            table(['档位','轮次','耗时','翻译片段','核对提醒','文本保留段','对应字符'],
                prior.flatMap(r=>[profile(r.label,r.before_refs,'初测'),...(r.text_refs?[profile(r.label,r.text_refs,'文本判断')]:[]),
                    profile(r.label,r.fragments,r.text_refs?'加整栏保护':'复测')]),true),
            hint('文本保留段只统计在译文处理阶段新增识别的成组引文，不含单条引文。在版面阶段已保留的整栏不会进入后续计数。各轮还有其他变化，处理速度也受负载影响，提醒减少不代表其余段落更准确。'),
            D.citation_controls?hint('另用 FLORES 与临床语料中连续 1、3 或 9 句的滑动窗口，以及 6 篇期刊摘要和 2 篇 CDC 节选检查文本误跳过。共 '+num(D.citation_controls)+' 次，新增误跳过 0 次。相邻窗口有重叠。'):null,
            more('逐篇统计和本地校验值',code(prior.map(r=>({engine:labels[r.label],before:r.before_refs,text:r.text_refs,after:r.fragments})))));
        block.id='references';main.append(block);
        const phases=prior.filter(r=>r.text_refs);
        if(phases.length && D.ref_layout){
            const fixed=D.ref_layout;
            const controls=fixed.controls.filter(c=>c.protected).length;
            const names={...files,plosone:'PLOS One',prisma20:'PRISMA 2020',prisma09:'PRISMA 2009',meals:'PLOS Medicine · 队列研究',fnirs:'Frontiers · 认知发展',wmt20:'WMT · 医学翻译'};
            const identifiers=phases.flatMap(r=>r.documents.map(t=>{
                const a=t.reference_audit;
                const keep=k=>a.before[k]?a.before[k+'_found']+' → '+a.after[k+'_found']+' / '+a.after[k]:'—';
                const meanError=stage=>num(sum(a.columns.map(c=>c[stage].mad*c.pixels))/sum(a.columns.map(c=>c.pixels)),3);
                return [labels[r.label],files[t.name],a.columns.length,keep('doi'),keep('pmid'),keep('arxiv'),meanError('before')+' → '+meanError('after')];
            }));
            const samples=fixed.papers.filter(t=>t.sample);
            const panels=fixed.papers.map(r=>{
                const anchor=node('a','go',names[r.name]||r.name);
                anchor.href=r.url;anchor.target='_blank';anchor.rel='noopener noreferrer';
                return [anchor,r.sample?'补充检查':'全文翻译',r.pages,r.candidates.length,
                    r.groups.map(g=>g.page).join('、')||'—',sum(r.groups.map(g=>g.regions.length))];
            });
            const report=box(side(title('导出 PDF 中的文献标识'),tag('纯译文逐页复查','blue')),
                hint('每格显示仅按文本判断时的保留数、增加整栏保护后的保留数及原文总数。每页同一标识只计一次。此前出现编号错位的 Frontiers 末页在两档都从 21 / 29 改善到 29 / 29。'),
                table(['档位','论文','引文栏','DOI','PMID','arXiv','像素平均绝对差'],identifiers,true),
                hint('取原件可见的 DOI 链接目标与可辨认的完整文本，以及带标签的 PMID 和 arXiv 号。忽略大小写和空白，检查同页文字层中能否找回，不测试超链接是否有效。异常断字和图片内的标识可能未被计入。'),
                hint('引文区域由原件的版面模型与规则独立生成。原件和两次输出均按 72 dpi 渲染，逐栏统计 RGB 通道的平均绝对差，按面积加权，范围 0 到 255。低差值有助于判断版式是否保留，不能证明引文内容或顺序完全正确。'),
                more('原始文献与额外版面检查',
                    p('另取 '+samples.length+' 份公开论文共 '+sum(samples.map(t=>t.pages))+' 页，只作版面检测，不交给翻译模型。页码从 1 开始。触发预筛的候选页不一定满足整栏保留条件。其他引用仍会走常规处理流程。'),
                    table(['论文','用途','页数','候选页','判定页码','保留栏数'],panels,true),
                    p('另有 '+controls+' 个应当保留的合成版式和 '+(fixed.controls.length-controls)+' 个对照，覆盖不连续编号、正文尾段、表格、缺失年份和无作者的编号段落。补充文献没有人工标注的召回率。'),
                    code(fixed.controls)),
                more('逐页结果与文件摘要',code(phases.map(r=>({engine:labels[r.label],
                    files:r.documents.map(t=>({name:t.name,...t.reference_audit}))})))));
            const chars=(parts)=>{
                const g=parts.map(x=>x.chars),ledger=sum(g.map(x=>x.letters));
                return [num(ledger),g.filter(x=>x.exact).length+' / '+g.length,
                    num(Math.max(...g.map(x=>x.max_pt)),4),parts.filter(x=>x.mad>1).length];
            };
            const mainRows=phases.map(r=>[labels[r.label]+' · 4 篇',...chars(r.documents.flatMap(t=>
                t.reference_audit.columns.map(c=>({chars:c.after_chars,mad:c.after.mad}))))]);
            const proofs=(fixed.render||[]).map(doc=>[names[doc.name]+' · 专项',...chars(doc.pages.flatMap(p=>p.geometry))]);
            const proofSection=box(title('引文字形与相邻正文'),
                table(['检查对象','非空白字符','顺序完全一致的栏','最大偏移 pt','像素差需复核的栏'],[...mainRows,...proofs],true),
                hint('只对有文字层的引文区逐个比较非空白字符和顺序。位置偏移是对应字形起点间的距离，1 pt 等于 1/72 英寸。最初设置的像素平均绝对差超过 1 的提醒仍保留。超过阈值的栏需要复核，保留的文字与字体相同也可能有亚像素级区别。'),
                hint('补充检查只替换“作者贡献”和“参考文献”两个标题，其余文字原样返回。PRISMA 2020 与队列研究共 7 页、109 条编号引文，两个标题在两篇的输出中都已改变。另对 Attention 第 11 页单独导出，翻译请求为 0。专项输出不计入翻译质量或性能。'),
                more('专项渲染摘要、标识符与逐栏结果',code(fixed.render)));
            proofSection.id='reference-letters';
            report.id='printed-references';main.append(report,proofSection);
        }
    }
    for(const r of a.filter(x=>x.memory)){
        const prof=r.memory,roles={host:'测试宿主',layout:'BabelDOC',hy3:'Hy-MT3'};
        const section=box(side(title('全文处理进程 · '+labels[r.label]),tag(prof.count+' 次同步采样','blue')),
            table(['进程','采样工作集最高','系统工作集峰值','专用字节峰值采样','累计 CPU 秒'],
              prof.rows.map(t=>[roles[t.role],mem(t.rss),mem(t.peak),mem(t.private),num(t.cpu,1)])),
            div('two',lineChart(prof.series,4,'#148571','同刻工作集合计'),lineChart(prof.series,2,'#dd6925','排版进程工作集')),
            hint('每约 10 秒读取一次，从本批次启动后 '+ms(prof.from_ms)+' 到 '+ms(prof.until_ms)+'。图中横轴是自进程启动起的分钟数。系统报告的进程峰值包含采样前时段，CPU 秒数累计多个核心。'),
            hint('三个进程同一时刻工作集之和的最高采样值为 '+mem(prof.total)+'。共享内存可能重复计算，定时采样也会漏过短时尖峰。未统计桌面其他进程。'));
        main.append(section);
    }
    main.append(div('two',box(title('云端费用预估与实测'),table(['单页','输入 Token','输出 Token','费用'],
       [['发送前',b.estimate.input,b.estimate.output,money(b.estimate.usd)],['发送后',b.actual.input,b.actual.output,money(b.actual.usd)]]),
       hint('选择云端时先在本机估算，确认后逐片段提交。复杂页面、短段落和重试都会影响费用。此处仅计第二轮样页。'),
       link('查看样页的模型请求','experiments/cloud-oa-document')),
       box(title('成对 PDF 与网页'),table(['来源','PDF 图','网页图','图片表格'],D.paired.rows,true),
       hint('固定公开页面测试插图边界、图注、跨页位置和浏览器导入。多面板图在网页中可能分别计数。没有上传这些文献进行云端翻译。'))));
}
function lineChart(values,key,color,unit,limit,items=false){
    const ns='http://www.w3.org/2000/svg';
    function vector(tag,values){
        const el=document.createElementNS(ns,tag);
        for(const [name,v] of Object.entries(values))el.setAttribute(name,String(v));
        return el;
    }
    const graph=vector('svg',{viewBox:'0 0 500 168','aria-label':unit,role:'img'});
    const max=Math.max(...values.map(r=>r[key]),limit||0),step=Math.max(1,Math.ceil(max/1048576/4));
    const scale=step*4*1048576;
    for(let i=0;i<5;i++){
        const y=12+35*i;
        graph.append(vector('line',{x1:44,x2:494,y1:y,y2:y,stroke:'#ebe8e4','stroke-width':1}));
        const label=vector('text',{x:37,y:y+4,'text-anchor':'end','font-size':12,fill:'#766e68'});
        label.textContent=String((4-i)*step);graph.append(label);
    }
    const last=values.at(-1)[0],start=items?values[0][0]:0;
    const path=values.map(r=>[44+450*(r[0]-start)/Math.max(1,last-start),152-140*r[key]/scale].map(n=>n.toFixed(1)).join(',')).join(' ');
    graph.append(vector('polyline',{points:path,fill:'none',stroke:color,'stroke-width':2.3,'stroke-linejoin':'round'}));
    return div('chart',side(node('h3','',unit),tag('MiB')),graph,div('xaxis',...Array.from({length:5},(_,i)=>node('span','',items?num(Math.round(start+i*(last-start)/4)):Math.round(i*last/240000)+' 分钟'))));
}
function stability(){
    intro('08','持续运行和进程释放','每约 5 秒进行一轮查词和翻译，交替使用两个本地引擎并主动取消部分任务。通过测试传输层统计是否触发云端。');
    for(const [i,s] of [...D.soak].reverse().entries()){
        const first=s.file===D.soak[0].file;
        const content=box(side(title(first?'开发期长测':i===0?'交付版长测':D.soak.indexOf(s)===2?'关闭前缀复用后':D.soak.indexOf(s)===4?'引文和语境调整前':D.soak.indexOf(s)>2?'先前稳定性测试':'缓存改动前长测'),tag(Math.round(s.elapsed/60000)+' 分钟',first?'':'ok')),
            stats(stat('翻译请求',num(s.calls),'主动取消 '+s.cancels+' 次'),stat('查词命中',num(s.lookup),'每轮 10 次查询'),
                stat('宿主峰值',mem(s.max_host),'进程工作集采样'),stat('引擎峰值',mem(s.max_worker),'进程工作集采样')),
            div('two',lineChart(s.series,1,'#dd6925','测试宿主'),lineChart(s.series,2,'#148571','翻译工作进程')),
            hint('每六轮归为一段。宿主画工作集中位数，模型进程画最大值。进程切换会改变内存，图中采样无法排除短时尖峰。'),
            table(['引擎','完成数','首字中位数','总耗时中位数','P95','工作集峰值'],s.machines.map(m=>[
               name(m),m.count,ms(m.first),ms(m.ms),ms(m.p95),mem(m.peak)]),true),
            hint('本轮共有 '+s.transitions+' 次计划启动或切换，'+s.flags+' 条建议复核。统计时剔除了主动取消和预设切换点。短句循环测试不代表长文吞吐量。'));
        if(s.max_gap!=null)content.append(hint('从开始记录起，最长采样间隔为 '+ms(s.max_gap)+'。每轮计划约 5 秒，包含休息、查询和翻译。'));
        if(first)content.append(notice('测试程序完成了一小时断言。旧版批处理文件在执行期间被修改，命令解释器随后以代码 '+D.development.code+' 退出。该批次只保留监测数据，未计入通过的发布检查。候选版使用独立脚本快照重跑。'));
        main.append(content);
    }
    if(D.interrupted){
        const t=D.interrupted;
        const gap=box(side(title('待机期间的长测'),tag('未通过')),
            p('这次调整前长测发起 '+num(t.calls)+' 次翻译，低于最低要求 '+t.minimum+' 次。相邻记录最长间隔约 '+num(t.gap/60000,1)+' 分钟，时间与 Windows 待机记录重叠。该轮单独保存，未计入验收通过数。'),
            table(['进程退出码','查词命中','主动取消','间隔结束至试验结束的记录数'],[[t.code,num(t.hits),t.cancels,t.after]],true),
            hint('跨越待机时段的请求返回时已过 '+num(t.first/60000,1)+' 分钟，后一个请求用时 '+ms(t.second)+'。跨越待机的计时包含系统暂停，不能代表模型推理耗时。'),
            more('查看间隔时间与电源事件',code(t)));
        gap.id='interrupted';main.append(gap);
    }
    main.append(box(title('真实等待空闲释放'),table(['引擎','释放前工作集','经过时间','释放后再次请求'],D.release.map(r=>[
        name(r),mem(r.bytes),ms(r.release),tag('重新加载成功','ok')])),
        hint('单独等待实际空闲超时，同时验证工作进程被意外关闭后的重建。用户设置、个人词典和 API 服务均未参与该测试。')));
}
function blind(){
    intro('09','300 组中英双向盲评','每条原文有四份译文，顺序按行随机。可先自行比较语义、术语与自然度，再揭开引擎名称。配套数据包有可填写的 TSV 评分表。');
    const scores=D.blind.metrics.filter(r=>r.category==='all');
    const type=select(group('全部类型',D.blind.rows.map(r=>r.category),kind)),dir=select([['','全部方向'],['1','英译中'],['2','中译英']]),q=search('按原文查找');
    const pg=browserPager(D.blind.rows,null,r=>{
        const answers=r.answers.map((a,i)=>sub(node('h3','','译文 '+'ABCD'[i]),p(a,'translation')));
        let open=false;
        const reveal=button('揭开本条顺序',()=>{
            open=!open;
            reveal.textContent=open?'重新隐藏':'揭开本条顺序';
            answers.forEach((el,i)=>el.querySelector('h3').textContent='译文 '+'ABCD'[i]+(open?' · '+engines[r.key[i]]:''));
        },'primary');
        return box(side(row(tag('第 '+r.id+' 组'),tag(kind(r.category)),tag(r.direction==='1'?'英译中':'中译英')),reveal),div('source',r.source),div('two',...answers));
    });
    [type,dir,q].forEach(item=>item.oninput=()=>pg.apply(D.blind.rows.filter(r=>(!type.value||r.category===type.value)&&(!dir.value||r.direction===dir.value)&&r.source.toLowerCase().includes(q.value.trim().toLowerCase()))));
    main.append(box(div('controls',control('类别',type),control('方向',dir),control('筛选',q,true))),pg.view,
        box(title('查词和应用增强对照'),table(['组别','输入总数','直接查词','含参考术语','其余请求中位数','P95'],
        scores.map(s=>[engines[s.run],s.n,s.dictionary,s.term_reference_contained+' / '+s.term_n,ms(Number(s.total_median_ms)),ms(Number(s.total_p95_ms))])),
        hint('包含 100 个专业词条、100 条研究表达、50 条数字和 50 条日常样本。参考术语来自项目词表，包含检查用于验证路由和优先级。词条均出自已知词库，不能据此推断新词召回率。没有预填人工评分。')));
}


function desktopTrials(proof){
    const overlap=v=>({yes:'相交',no:'分离',unknown:'未知'})[v]||'—';
    const fixture=k=>({word:'单词',sentence:'首句',second:'次句',both:'两句',unmatched:'未识别'})[k];
    const hosts={winword:'Word',chrome:'Chrome',acrobat:'Acrobat',acrord32:'Reader',msedge:'Edge',firefox:'Firefox'};
    const names={
        probe:'首次显示图标',earlier:'早期取词检查',current:'修复后',
         'pdf-initial':'Acrobat · 避让调整前','pdf-clear':'Acrobat · 高亮与卡片复测',
    'pdf-off':'Acrobat · 关闭取词回退' ,'pdf-once':'Acrobat · 仅复制一次','pdf-ready':'Acrobat · 复制确认',
        'margin-before':'Word · 增加页边距识别前','margin-first':'Word · 首次调整','margin-final':'Word · 扩展首次读取时间后',
        'browser-before':'Chrome · 图标避让前','browser-final':'Chrome · 图标避让后',
        'word-repeat':'Word · 正文反向拖选复核',
    'word-extend':'Word · 扩展选择和页边距复测',
    'word-last':'Word · 连击与反向整句验证'
    };
    const notes={
        probe:'只检查图标是否显示，没有继续触发翻译。',
        earlier:'Word 最后一条 37 字符的结果没有匹配当时的检查条件。该轮未留存选中文字，不能据长度推定内容。随后将第二句加入可识别的测试文本。',
        'pdf-initial':'第 1 次仅检查图标。第 2 次从正文外侧开始拖动，未选中内容。第 3 次在第二次复制确认前关闭浮窗。双击时无法取得单词外框，截图观察到取词框遮字。第 6 次在高亮内再次拖动，Acrobat 保留了两行，按本次拖动端点计算的外框偏小，实际遮挡第二行。该组仅作修改前对照。',
    'pdf-clear':'Acrobat 106% 缩放。第 1 次双击，第 2 次跨行反向拖选，第 3 次在旧选区内重新拖动保留两行，第 4 和 5 次分别反向选词、选句。均手动复制两次并由测试回调触发。双击无外框，表中仍显示未知。现场画面复核了双击与第 3 次，译文均位于完整高亮下方。其余拖动按端点估算。',
    'pdf-off':'两次都形成了可见选区，Acrobat 没有通过辅助功能接口提供文字。关闭回退时没有显示图标。',
        'pdf-once':'首次复制的文字缺少来源标识，未完成二次确认。程序没有把未核对的内容送入翻译。',
        'pdf-ready':'在允许复制的测试 PDF 中手动按两次 Ctrl+C，确认内容一致。图标计时取首次出现，排除了后续等待手动复制的时间。边界按拖选起止点估计。',
        'margin-before':'第 1 次只观察图标。第 3、4 条来自连续点击，第 4 条选中了两句。第 6 次在页边距拖动时选中了第一行，但没有显示图标。',
        'margin-first':'第 1 次页边距拖动仍未显示图标。再次单击选中第二句，随后向上拖选命中了第一句。',
        'margin-final':'第 1 次从页边距向上拖选，实际只选中首行。第 2 次单击第二行的页边距。第 3 次双击单词。第 4 次在正文拖动只移动了插入点，未能验证正文跨行拖选。',
        'word-last':'Word 80%。第 1 至 3 次普通拖动均未形成选区，含反向跨行、从词尾向左和从词首向右。第 4 次双击单词，第 5 至 6 次为一次三击，前一个图标在触发前被后一个覆盖，最终取得两行。第 7 次放置插入点，第 8 次按 F8 固定起点后从句尾拖到句首。普通按住鼠标的反向拖动仍待手动复核。',
    'word-extend':'Word 80%。第 1 至 3 次普通反向拖动后未形成选区。第 3 次手势下另有两次键盘选文通知，单独标记。第 4 至 5 次为页边距双击，第 6 次拖动行选择栏只选中首行。第 7 和 9 次先按 F8 固定起点，再由右向左拖动，分别得到两行和单词。第 8 次清除选区。扩展选择与普通拖动分开判断。',
    'word-repeat':'从第二句末尾向左上方拖到第一句开头。只记录到拖动手势，没有取得可读的选文，未触发翻译。该轮中止，不能据此判断正文拖选的兼容性。',
        'browser-before':'反向拖选时，图标外框与单词及两行选区相交。三个译文浮窗均避开了选区。',
        'browser-final':'第 1 次关闭自动回调，只观察图标。之后对整句、反向单词和反向跨行分别检查了图标与浮窗。'
    };
    const tableRows=rows=>rows.map(r=>{
        const icons=r.events.filter(e=>e.name==='icon'&&!e.key);
    const keyboard=r.events.filter(e=>e.name==='icon'&&e.key);
        const actions=r.events.filter(e=>e.name==='activate');
        const values=r.events.filter(e=>e.name==='result');
        const label=v=>v.length?v.join(' / '):'—';
        const direction=(r.left?'向左':'向右或原位')+(r.vertical?' · 跨行候选':'');
        const gesture=({single:'单击',multi:'连击',drag:(r.left?'向左':'向右')+'拖选'+(r.vertical?' · 跨行候选':'')})[r.action]||direction;
        return [r.gesture,hosts[r.host.toLowerCase()],gesture,(icons.length?ms(icons[0].ms):'未记录')+(keyboard.length?' · 另有键盘 '+keyboard.length+' 次':''),
            label(actions.map(a=>a.callback?(icons.some(e=>e.copied)?'手动复制＋回调':'测试回调'):'直接触发')),
            label(values.map(v=>fixture(v.kind)+' · '+v.chars)),
            values.length?tag(values.every(v=>v.matched)?'匹配':'未匹配',values.every(v=>v.matched)?'ok':''): '未完成',
            label(actions.map(a=>overlap(a.overlap))),label(values.map(v=>overlap(v.overlap)))];
    });
    const recent=new Set(['browser-final','margin-final','word-repeat','word-extend','word-last','pdf-ready','pdf-clear','current']);
    const all=[...proof.sessions].reverse();
    const current=all.filter(s=>recent.has(s.stage));
    const earlier=all.filter(s=>!recent.has(s.stage));
    const rows=current.flatMap(s=>s.rows);
    const calls=rows.flatMap(r=>r.events.filter(e=>e.name==='activate'));
    const results=rows.flatMap(r=>r.events.filter(e=>e.name==='result'));
    const clear=rows.filter(r=>r.events.some(e=>e.name==='activate'&&e.overlap==='no')&&
        r.events.some(e=>e.name==='result'&&e.overlap==='no')).length;
    const panel=box(title('真实应用中的划词记录'),
        p('Windows 10，系统缩放 200%。在本地合成的 HTML、RTF 和 PDF 上使用独立测试版。关闭联网翻译和自动复制，仅在指定的 Acrobat 测试中接受新复制的文字。以下记录不计入自动验收通过数。'));
    panel.id='desktop-trials';
    if(rows.length)panel.append(stats(stat('三个应用修订后复测',rows.length+' 次手势','包含只观察图标和未形成选区的动作'),
        stat('鼠标选文后显示图标',rows.filter(r=>r.events.some(e=>e.name==='icon'&&!e.key)).length+' 次','同一手势只记一次，键盘通知另计'),
        stat('选文与基本内容匹配',results.filter(e=>e.matched).length+' / '+calls.length,'分母为触发翻译的次数，未验证真实点击'),
        stat('图标和浮窗均未与外框相交',clear+' 次','按窗口矩形与选区外框计算')));
    const session=s=>{
        const time=s.file.slice(13,15)+':'+s.file.slice(15,17)+':'+s.file.slice(17,19)+' UTC';
        const block=sub(side(node('h3','',names[s.stage]),tag(time)),
            table(['手势','程序','鼠标操作','图标出现','触发方式','选文与字符数','检查','图标与选区','浮窗与选区'],tableRows(s.rows),true));
        if(notes[s.stage])block.append(hint(notes[s.stage]));
        return block;
    };
    panel.append(...current.map(session));
    if(earlier.length)panel.append(more('展开早期试验和修复前记录 · '+earlier.reduce((n,s)=>n+s.total,0)+' 次手势',...earlier.map(session)));
    panel.append(hint('方向取手势起点和终点。纵向相差超过 20 像素时记为跨行候选。图标耗时从应用收到手势到显示图标事件。没有图标记录的手势可能未形成选区。'),
        hint('直接触发表示记录中未走自动回调。勾选测试回调后，图标出现约 800 毫秒再调用同一处理函数，这部分未验证鼠标点中图标。'),
        hint('单词检查亲和力，含第一句时核对数字 12。其余匹配仅检查选文和非空译文。相交按外接矩形计算，未测其他应用的悬浮工具栏。未记录或未完成项目不计作通过。'),
        more('按手势查看图标、触发和匹配事件',code(proof)));
    return panel;
}
function checks(){
    const suites=D.suites,n=sum(suites.map(s=>s.checks));
    intro('10','功能验收与交付检查','每一项可展开查看断言名称。耗时包含编译、启动和测试准备，同一验证目的可能在不同打包方式下重复执行。');
    main.append(stats(stat('通过的测试进程',suites.filter(s=>s.code===0).length+' / '+suites.length,'不含早期失败的开发批次'),
        stat('记录的通过断言',num(n),'不等于独立测试用例数'),
        stat('原目录保护',D.files.protected_existing?'通过':'未通过','拒绝覆盖已有内容'),
        stat('损坏文件拦截',D.files.rejected_changed_model?'通过':'未通过','校验失败时清理临时目录')));
    if(D.visuals)main.append(windowsGallery(D.visuals.windows));
    if(D.desktop)main.append(desktopTrials(D.desktop));
    const listbox=box(title('测试执行记录')),groupInput=select(group('全部批次',suites.map(s=>s.group),x=>x)),text=search('按套件名或断言查找');
    const details=div('');
    const draw=()=>{
        const needle=text.value.toLowerCase().trim();
        const filtered=suites.filter(x=>(!groupInput.value||x.group===groupInput.value)&&[x.group,x.name,...x.assertions].join(' ').toLowerCase().includes(needle));
        details.replaceChildren(...filtered.map(s=>more([s.group,s.name,s.checks+' 项',s.seconds+' 秒',s.code===0?'通过':'退出码 '+s.code].join('　·　'),
            hint('UTC '+s.utc),list(...s.assertions))));
        if(!filtered.length)details.append(hint('没有符合条件的测试。'));
    };
    text.oninput=groupInput.onchange=draw;draw();
    const f=D.files;
    main.append(listbox);
    listbox.append(div('controls',control('批次',groupInput),control('过滤测试记录',text,true)),details);
    if(D.edges)main.append(box(title('图注在下一页时的插图裁切'),
        table(['轮次','上缘空白占页高','下缘空白占页高','边界断言'],D.edges.map((r,i)=>[
            i?'复测 '+i:'发现偏差',num(r.top*100,2)+'%',num(r.bottom*100,2)+'%',tag(r.passed?'通过':'未通过',r.passed?'ok':'warn')])),
        hint('初测横向矢量图的上下留白超过 2.4% 限值。按页面宽高分别限制后复测三次。这里的开发期测试不重复计入上方的验收通过数。')));
    main.append(box(title('安装与离线升级'),table(['安装方式','文件数','下载字节','解压后','解压耗时'],[
        ['紧凑自解压包',f.compact.entries,num(f.compact.bytes),mem(f.compact.extracted),ms(f.compact.extract_seconds*1000)],
        ['完整 ZIP',f.portable.entries,num(f.portable.bytes),mem(f.portable.extracted),ms(f.portable.extract_seconds*1000)],
        ...(f.upgrade?[['r15 目录升级',f.upgrade.entries,num(f.upgrade.bytes),mem(f.upgrade.extracted),ms(f.upgrade.extract_seconds*1000)],
           ['r15 原始 ZIP 升级',f.upgrade.entries,num(f.upgrade.bytes),mem(f.upgrade.extracted),ms(f.upgrade.zip_seconds*1000)]]:[])]),
        f.upgrade?hint('小型升级包分别通过文件夹和 ZIP 路径重建。全部文件与紧凑完整包一致。拒绝包含已修改主程序或词典的目录、损坏的普通资源、错误 ZIP、目标已存在、缺少来源及嵌套目标。'):null,
        hint('紧凑包直接还原索引数据库，ZIP 保留词典压缩包并在首次使用时按需展开。两者对同一组原生模型和词典内容做字节校验。'),
        D.protocol?.workers?.compact?more('从三种安装结果运行内置翻译引擎',
            p('每次从解压目录启动正式 QuickGloss.exe 的离线翻译进程。双向各处理一批两个句子、重复第一句并关闭输入。三个目录的原始结果一致，工作进程均正常退出。此项不启动托盘和全局划词。'),
            code(D.protocol.workers)):null,
        D.profiles?more('旧版配置迁移 · '+D.profiles.profiles+' 组加密设置',
            p('使用 r15 和新版 ZIP 中的程序文件，在三个独立进程内调用数据读写功能。四个原档位分别交叉测试三家服务配置和三种翻译风格。使用临时账户数据与虚构密钥。'),
            table(['阶段','检查范围','结果'],['旧版写入和读取','新版导入和重存','旧版回读'].map(label=>[
                label,'36 组设置、个人词典、收藏词、文章、文件夹、译文及对齐标记',tag('通过','ok')])),
            p('原精细档重存为均衡，回到旧版后也保留为均衡。本测试不触碰真实配置或登录启动项。'),
            code(D.profiles)):null,
        D.storage?more('无损模型压缩 · '+num(sum(D.storage.map(x=>x.saved))/1024,1)+' KiB 额外节约',
            p('比较相同安装代码的两种编码方式。分组版把大型矩阵中相似行的共同偏移量存入表中，每个位置的差值全部保留。每份模型分别做 9 项检查，包括两种编码逐字节还原、取消和拒绝异常数据。表格只统计资源段。'),
            table(['方向','原始字节','常规编码','分组编码','节约字节'],D.storage.map(r=>[
                r.language==='en-zh'?'英 → 中':'中 → 英',num(r.original),num(r.ordinary),num(r.grouped),num(r.saved)]),true),
            code(D.storage)):null,
        D.modelComparison?more('安装包的两轮分组压缩对照',
            p('制作安装包时，先提取相似行共有的偏移，再按行、列剩余差值的幅度分别调整 12 轮。还原仍只用原有解码器。只调整制作过程，模型文件的全部字节保持一致。'),
            table(['制作方式','英译中模型段','中译英模型段','自解压程序','解压中位用时'],['before','after'].map((key,i)=>{
                const src=i?D.storage:D.modelComparison.previous;
                return [i?'再次调整偏移':'初次分组',...src.map(x=>num(x.grouped)+' B'),
                    num(D.modelComparison.proof.size[key])+' B',ms(1000*D.modelComparison.median[key])];
            }),true),
            hint('同一份开发用便携 ZIP 在两种方式下各解压 4 次，每次验证完整的 42 个文件。安装器减少 '+
                num((D.modelComparison.proof.size.before-D.modelComparison.proof.size.after)/1024,1)+' KiB。文件按 512 字节对齐，实际减少量与两个模型段相加可能略有不同。'),
            hint('只比较同一输入的打包方法。这里的安装器用于试验，本次交付文件大小见本页上方。中位数只概括本机这 8 次试验。'),
            code(D.modelComparison.proof.runs)):null,
        D.dictionary_storage?more('词典无损压缩 · '+num(sum(D.dictionary_storage.slice(1).map(x=>x.saved))/1024,1)+' KiB 额外节约',
            p('安装时还原英文词头大小写和词形，按原始字节回填重复的反向索引项。共 '+sum(D.dictionary_storage.map(x=>x.checks.length))+' 项检查，包括七个真实数据库、混合大小写和长词形的合成数据、取消与截断处理。全库与原件逐字节相同。'),
            table(['词典','原始字节','旧编码','当前编码','节约字节','复用索引项'],D.dictionary_storage.slice(1).map(r=>[
                r.name,num(r.original),num(r.before),num(r.after),num(r.saved),num(r.reverse)]),true),
            hint('对照为上一版打包方式处理同一批数据。字节数仅含资源段，安装器本身另计。扩展词典仍为独立组件。'),
            code(D.dictionary_storage)):null,
        D.recompiled?more('重新编译后复查译文 · '+num(sum(D.recompiled.map(x=>x.count)))+' 份',
            p('把语境判定拆分到单独的源码文件，并更新核对提示后，重新运行相同输入。逐一比对术语、提示词、模型原始返回、处理后结果及是否触发提醒。提示文字允许变化。'),
            table(['测试组','份数','模型原始返回差异','应用译文差异','提醒状态差异','提示文字变化'],D.recompiled.map(r=>[
                ({r:'句内引文 R',y:'句内引文 Y',b:'多义词 B',g:'多义词 G'})[r.name],
                r.count,r.changes.model_outputs.length,r.changes.answer.length,r.flags,r.changes.review.length]),true),
            hint('两组引文只用极速档。每组多义词用极速和均衡各译 64 句。加入病名核对和词组重复检测后，又以相同输入复测一轮。译文保持一致。Y45 的数字提醒还附加了词组重复提示，这条记录暴露了含数字文件名的问题。另见文件名保护测试。'),
            code(D.recompiled)):null,
        D.ocr_storage?more('OCR 词表压缩 · 同一程序包节约 '+num((D.ocr_storage.proof.bytes.before-D.ocr_storage.proof.bytes.after)/1024,1)+' KiB',
            p('两份识别数据只在安装器内改变存放方式，安装时逐字节还原。用相同的候选程序包交替解压，前后各 4 次。文件数量和内容都相同。'),
            table(['识别文字','原始字节','普通压缩','分栏压缩','节约字节','新增还原步骤'],D.ocr_storage.info.files.map(r=>[
                r.name.startsWith('eng')?'英文':'简体中文',num(r.original),num(r.before),num(r.after),num(r.saved),ms(r.restore_ms)]),true),
            table(['完整安装器','包大小','解压时间中位数','4 次完整解压耗时'],['before','after'].map(phase=>[
                phase==='before'?'调整前':'调整后',num(D.ocr_storage.proof.bytes[phase])+' 字节',ms(D.ocr_storage.proof.medians[phase]*1000),
                D.ocr_storage.proof.runs.filter(r=>r.phase===phase).map(r=>ms(r.seconds*1000)).join(' / ')]),true),
            hint('上表包含安装器代码。两轮使用同一个较早的候选 ZIP，最后交付包的大小见本节开头。测试同时运行本地翻译，计时会受波动影响。'),
            code(D.ocr_storage)):null,
        D.decoder?more('解压器专项测试 · '+D.decoder.length+' 项',
            p('最初的预处理在连续候选字节上出现位置偏差。首次整包还原时，安装器拒绝了校验不符的文件。修复后，用正式解码器测试三个运行库、两个词表、重叠位置、截断和异常数据。专项测试单独计数。'),
            code(D.decoder)):null,
        D.normalized_program?hint('另将发布 ZIP 中的资源与源码放入全新目录，重新恢复依赖并构建。41 个资源逐字节一致。主程序在内存比对时仅排除编译器产生的时间戳和模块标识，其他字节一致。用于验证下载的仍是发布文件原始摘要。'):null,
        more('文件摘要',code({...f,source_sha256:D.source_sha256,normalized_exe_sha256:D.normalized_program}))),box(title('词典与可选组件'),
        table(['资源包','词条行数','数据库字节'],D.delivery.map(d=>[d.Id,num(d.Count),num(d.DatabaseBytes)]),true),
        table(['可选资源','清单字节数','大小'],D.optional.filter(d=>d.Id!=='bridge').map(d=>[d.Name,num(d.Bytes),mem(d.Bytes)]),true),
        more('资源清单与摘要',code({内置:D.delivery,可选:D.optional}))));
    if(D.wraps){
        const w=D.wraps;
        const els={'web-plain':'单一文字元素','web-back':'跨斜体与普通文本','web-zoom':'145% 词内折行'};
        const section=box(title('反向拖选与网页换行'),
            hint('隔离的 WebView2 页面反向选择同一句原文。读取 Windows UI Automation 的实际选区和边界，核对结果是否逐字相同，并用离线引擎翻译。表格中的缩放指浏览器内容缩放。没有向用户桌面注入鼠标或键盘事件。'),
            table(['排版','原始字符数','修复前','复测','与原文一致'],w.samples.map(r=>[
                els[r.name],r.uia.length,r.before.length,r.after.length,tag(r.after===w.samples[0].uia?'通过':'需核对',r.after===w.samples[0].uia?'ok':'warn')]),true),
            hint('普通换行可能漏掉原本的词间空格。若单词恰好在同一个文字元素内折行，原来自动补空格的规则会拆散药名。现在只在相邻选中文字跨元素时考虑补空格。'),
            more('查看原始文本和八档缩放结果',...w.samples.map(r=>div('entry',title(els[r.name]),p('系统　'+r.uia),p('旧版　'+r.before),p('复测　'+r.after))),
                table(['页面缩放','系统字符数','处理后','预期'],w.zoom.map(r=>[r.scale+'%',r.uia,r.after,r.target]),true)));
        section.id='wrap-trials';
        main.append(section);
    }
    if(D.components){
        const c=D.components;
        const label={hy3:'均衡模型与 CPU 库',extra:'ECDICT 扩展版',babel:'BabelDOC'};
        const net={'transfer':'GitHub · CPU 库','transfer-python':'Python 官网 · 归档','fetch-document':'BabelDOC · 全部文件',
            'wire-extra':'ECDICT 扩展 · HTTPS','wire-hy3':'Hy-MT3 · HTTPS','wire-cpu':'CPU 库 · HTTPS'};
        const recent=c.network.filter(r=>r.name==='transfer' || r.name==='wire-cpu').at(-1);
        main.append(box(title('可选组件安装与断点续传'),
            hint('将下载地址设为不可用，在隔离目录中按本机索引逐项校验并安装全部 232 个文件。校验失败或取消时，已有网络下载片段保持不变。'),
            c.media?.length?div('',table(['组件','校验字节数','原缓存安装','迁移后安装'],c.installed.map((r,i)=>[label[r.id],num(r.bytes),ms(r.ms),ms(c.media[i].ms)]),true),
                hint('第二组把相同组件复制到一个新目录，重新建立索引，再次在禁用下载地址的条件下安装。最初的命令行测试把斜杠混入 Windows 索引路径，在打开文件前被拒绝。改用标准 Windows 路径后通过。两组数据均来自同一机器。')):
                table(['本机安装','校验字节数','安装耗时'],c.installed.map(r=>[label[r.id],num(r.bytes),ms(r.ms)]),true),
            table(['联网批次 · UTC','组件','恢复位置','总耗时','结果'],c.network.map(r=>[
                r.utc.slice(5,19).replace('T',' '),net[r.name],r.resumed?num(r.resumed)+' B':r.received?'首次完整安装':'未能暂停',ms(r.seconds*1000),tag(r.code===0?'通过':'未通过',r.code===0?'ok':'warn')])),
            more('直接安装原始文件 · '+c.direct.length+' 项验证',
                hint('禁用下载地址，从手动选择的原始文件分别安装运行库、模型和扩展词典。运行库先安装，模型保留暂停的进度。安装成功后查词，卸载时保留原始文件。'),
                code(c.direct)),
            hint('CPU 运行库在最初一次实测中可下载和续传。后续有多次连接在收到可续传的数据前中断，独立请求也在 GitHub 跳转后遇到 TLS 握手失败。'+(recent?.code===0?'之后已恢复并通过复测。':'本机安装可以使用已验证的原始文件。')+' Python 官网测试使用相同下载与校验流程。'),
            hint('Hy-MT3 在保留前段缓存的基础上从 Hugging Face 补全最后 11,900,000 字节并核对完整模型摘要。ECDICT 从空目录开始，经 SourceForge 镜像取得完整压缩包。压缩包及解压后的数据库均通过校验，随后完成扩展词条查询。'),
            hint('联网批次包括测试编译和启动。本表按时间保留成功和失败记录。未通过的联网尝试和混合批次不加入上方通过数。'),
            more('逐次记录',code(c.network))));
    }
    if(D.notices){
        const n=D.notices;
        const panel=box(title('数据、来源与许可'),
            p('项目许可适用于 QuickGloss 原创部分。第三方作品和数据各自保留原许可。打开条目可离线查看随附声明。'),
            more('QuickGloss · MITNC-1.0',code(n.app)),more('数据来源与处理说明',code(n.sources)),
            more('ECDICT · MIT',code(n.dictionary)),more('第三方组件声明',code(n.others)),
            ...Object.entries(n.corpora).map(([k,t])=>more(k+' · 测试材料来源',code(t))),
            hint('文档组件的文件清单、独立适配器许可和其他离线资源声明见测试数据包 versions 目录。'));
        panel.id='rights';main.append(panel);
    }
    main.append(box(title('尚待实机验证'),
        list('合成文件以外的 Office、Acrobat 和浏览器环境，实体多显示器、混合 DPI 和其他 Windows 版本。',
            '其他 CPU 与独显上的性能、显存占用和驱动兼容性。当前安装包只提供 CPU 推理。',
            'DeepSeek 和自定义服务商的真实翻译质量、用量及计费。',
            '所有译文的独立人工盲评，以及缺失的历史 CDC 样本复测。',
            '面向公众分发前的组件许可兼容、对应源码提供和签名流程。')));
}
/*READING-COMPARISON*/
const pages=[
    ['overview','总览',overview],...(D.reading_study?[['papers','论文对比',papers]]:[]),['samples','译文对照',samples],['experiments','提示词',experiments],
    ['review','语义复核',review],['external','公开基准',external],['speed','速度与费用',speed],['docs','PDF 与网页',docs],['stability','稳定性',stability],['blind','盲评',blind],['checks','验收记录',checks]];
function route(){
    const [key,...args]=location.hash.slice(1).split('/');
    const [section,,draw]=pages.find(x=>x[0]===key)||pages[0];
    for(const anchor of nav.children){
        const active=anchor.hash==='#'+section;
        anchor.className=active?'active':'';
        if(active){anchor.setAttribute('aria-current','page');anchor.scrollIntoView({block:'nearest',inline:'nearest'});}
        else anchor.removeAttribute('aria-current');
    }
    main.replaceChildren();
    try{
        draw(...args);
        main.dataset.page=section;
        document.title=main.querySelector('h1').textContent+' · QuickGloss '+D.version;
    }catch(err){
        main.dataset.page='error';
        main.append(notice('报告读取失败，请核对文件完整性。'),code(String(err)));
        throw err;
    }
    window.scrollTo(0,0);
    if(['external','checks','docs'].includes(section))scrollPanel(args[0]);
    if(section==='papers'&&args.length){
        const view=document.getElementById('reader-study-examples');
        if(view)view.scrollIntoView({block:'start'});
    }
}
function scrollPanel(id){
    const item=id&&document.getElementById(id);
    if(item&&item.parentElement===main)window.scrollTo(0,Math.max(0,window.scrollY+item.getBoundingClientRect().top-document.querySelector('header').offsetHeight-14));
}
main.addEventListener('click',event=>{
    const a=event.target.closest('a[href^="#external/"],a[href^="#checks/"],a[href^="#docs/"]');
    if(!a||a.hash!==location.hash||event.ctrlKey||event.altKey||event.metaKey||event.shiftKey)return;
    event.preventDefault();
    scrollPanel(a.hash.split('/')[1]);
});
for(const [s,label] of pages)nav.append(link(label,s,''));
window.addEventListener('hashchange',route);route();
})();
