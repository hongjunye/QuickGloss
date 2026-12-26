// This section shares the report's DOM helpers. Titles, articles and
// provider responses only become text nodes. No third-party requests.
function papers(initial,point){
    const d=D.reading_study;
    intro('02','论文对比翻译','逐篇对照网页和 PDF 的原文、实测译文与正文读取指标。可按出版社或刊组、来源和样本分组筛选。');
    const labels={plos:'PLOS',frontiers:'Frontiers',nature:'Springer Nature · 含 BMC',elsevier:'Elsevier',wiley:'Wiley · Cancer Medicine',
        oup:'Oxford University Press',bmj:'BMJ',cambridge:'Cambridge University Press',taylor:'Taylor & Francis',
        sage:'SAGE',aaas:'AAAS',mdpi:'MDPI',elife:'eLife',jmir:'JMIR',jci:'ASCI · JCI',ivyspring:'Ivyspring',
        f1000:'F1000',elseblood:'ASH · Blood Advances',aha:'AHA · Wiley',acs:'ACS',rup:'Rockefeller University Press',peerj:'PeerJ'};
    const kinds={article:'PDF',archive:'JATS 归档网页',original:'站点原始 HTML',rendered:'浏览器可见正文',exposed:'展开图表后'};
    const roles={body:'正文',title:'标题',numeric:'数字段落',abstract:'摘要',figure:'图注',ethics:'伦理声明'};
    const versions={openai:'OpenAI · GPT-6 Luna',hy3:'均衡 · Hy-MT3',mozilla:'极速 · Mozilla'};
    const urls=(name,url)=>{
        const a=node('a','small',name);a.href=url;a.target='_blank';a.rel='noopener noreferrer';return a;
    };
    const total=(items,k)=>sum(items.map(v=>Number(v[k])||0));
    const paired=(items,k,den)=>[total(items,k),total(items,den)];
    const ratio=(items,k,den)=>rate(...paired(items,k,den));
    const value=(items,k,den)=>marks(paired(items,k,den));
  const exact=([n,t])=>t?num(n*100/t,2)+'%':'—';
    const isSite=k=>k==='original'||k==='rendered';
    const source=d.papers, byKey=new Map(source.map(v=>[v.pmcid,v]));
    const attribution=new Map(d.credits.map(v=>[v.pmcid,v]));
    const examples=new Map(source.map(v=>[v.pmcid,[]]));
    d.examples.forEach(v=>examples.get(v.case.id.split('-')[0]).push(v));
    const modelKeys=Object.keys(versions);
    const siteCount=source.filter(v=>v.sha256['original.html']||v.sha256['rendered.html']).length;

    const comments=d.examples.filter(x=>x.outputs.openai.comment);
    const referenceLinks={
        lbw:[['国家卫健委 · 低出生体重率','https://www.nhc.gov.cn/ewebeditor/uploadfile/2018/05/20180510155541214.pdf#page=10']],
        ipv:[['世界卫生组织 · 亲密伴侣暴力','https://www.who.int/zh/news-room/fact-sheets/detail/violence-against-women']],
        tnm:[['NCI · TNM 含义','https://www.cancer.gov/publications/dictionaries/cancer-terms/def/tnm-staging-system'],
          ['国家卫健委 · 肿瘤分期','https://www.nhc.gov.cn/yzygj/c100068/202204/0c1f7d3aca0545abbeb02030ce255930/files/1732863054755_83603.pdf#page=70']],
        behaviour:[['该研究原文','https://pmc.ncbi.nlm.nih.gov/articles/PMC12809606/'],
          ['中国疾控中心 · 行为指标','https://www.chinacdc.cn/jksj/jksj04/202506/P020250616403576918910.pdf#page=3']],
        andiroba:[['Andiroba 油的来源','https://pmc.ncbi.nlm.nih.gov/articles/PMC5954914/'],
          ['湖南省林业局 · 印楝','https://lyj.hunan.gov.cn/tslm_71206/lykp/syjs/201512/t20151227_2617410.html']],
        thrombo:[['中华脑血管病杂志 · 血栓炎症','https://zhnxgbzz.cma-cmc.com.cn/CN/10.11817/j.issn.1673-9248.2023.06.001']]
    };
    const annotated=(x,k)=>x.outputs[k].comment;
    const concern=c=>c&&['偏差','待核','续页'].includes(c.kind);
    const observe=c=>{
        const links=referenceLinks[c.reference]||[];
        const el=div('paper-note'+(concern(c)?' noted':''),
            row(tag(c.kind,concern(c)?'warn':'ok'),hint('Codex 核对记录')),
            p(c.note),links.length?row(...links.map(([name,href])=>urls(name,href))):null);
        el.dataset.issue=c.kind;
        return el;
    };
    const scoreDefs=[
        ['正文片段','body_hit','body_total'],['阅读顺序','monotone','points'],['单段对应','aligned','body_count'],
        ['含跨页续段','linked_aligned','body_count'],['摘要片段','abstract_hit','abstract_total'],
        ['图注绑定','figure_attached','figure_count'],['表注绑定','table_attached','table_count'],
        ['单元格原位','cell_position','cell_ref'],['含接续表格','combined_position','cell_ref'],
        ['数字单元格','number_cell_exact','number_cell_ref']];
    function comparison(rows,old){
        return table(['指标','优化前','当前','变化','命中 / 总数'],scoreDefs.map(([label,k,b])=>{
            const [x,t]=paired(rows,k,b),[y,u]=paired(old,k,b), delta=t&&u?100*(x/t-y/u):null;
            const change=delta===null?'—':Math.abs(delta)<.005?'持平':(delta>0?'+':'−')+num(Math.abs(delta),2)+' 个百分点';
            const visual=div('paper-track');
      for(const [n,b,k] of [[y,u,'muted'],[x,t,'hy']]){
        const stripe=bar(n,b,k);
        if(!n)stripe.firstChild.style.minWidth='0px';
        stripe.setAttribute('aria-hidden','true');
        visual.append(stripe);
      }
      return [div('paper-label',label,visual),exact([y,u]),exact([x,t]),change,marks([x,t])];
        }),true);
    }
    const buttons=select([['','全部来源'],['site','有站点网页'],['archive','仅归档网页'],['exposed','可展开图表']]);
    const publisher=select(group('全部出版组',source.map(v=>v.group),key=>labels[key]));
    const slice=select([['','每组全部 10 篇'],['dev','每组第 1–7 篇'],['check','每组第 8–10 篇']]);
    const metrics=select([['article','PDF 全文'],['site','站点网页合计'],['original','站点原始 HTML'],['rendered','可见正文'],
        ['archive','JATS 归档网页'],['exposed','展开图表前后']]);
    const term=search('题名、期刊、DOI 或 PMCID'), status=div('state'), reading=div(''), outputs=div(''),listview=div('');
    publisher.id='paper-publisher';metrics.id='paper-variant';term.id='paper-search';status.id='paper-count';
    status.setAttribute('aria-live','polite');
    main.append(stats(stat('不同论文',num(source.length)+' 篇',num(unique(source.map(p=>p.group)).length)+' 个出版组 · 每组 10 篇'),
        stat('PDF 全文读取',num(total(source,'pages'))+' 页',num(total(source,'figures'))+' 个图 · '+num(total(source,'tables'))+' 个表'),
        stat('站点网页',num(siteCount)+' 份','另有 220 份归档网页、30 份展开页面'),
        stat('实际翻译',num(d.examples.length*3)+' 条','每篇标题和一段摘录 · 两种载体 · 三档')));
    main.append(box(title('筛选论文'),div('controls',control('出版社或刊组',publisher),control('网页来源',buttons),control('分组',slice),
        control('搜索',term,true)),status,
        hint('按采集时的出版组计数。AHA 的期刊由 Wiley 出版，F1000、PeerJ 及 Taylor & Francis 分组展示。每组末 3 篇用于复测，早期整批读取包含这些论文。')));
    function score(t,ids){
        const include=r=>ids.has(r.key)&&(metrics.value==='site'?isSite(r.kind):metrics.value===r.kind);
        const rows=t.after.filter(include), expanded=metrics.value==='exposed', have=new Set(rows.map(r=>r.key));
        const baseline=expanded?t.after.filter(r=>have.has(r.key)&&isSite(r.kind)):t.before.filter(include);
        if(!rows.length){reading.replaceChildren(notice('当前筛选没有这种格式。可更换来源或查看 PDF。')); return;}
        reading.replaceChildren(p((expanded?'展开图表前后，':'同一输入在前后两版开发代码中的结果。')+'共 '+num(rows.length)+' 份，解析报错从 '+total(baseline,'errors')+' 份变为 '+total(rows,'errors')+' 份。'),
            comparison(rows,baseline),hint('上方灰条为优化前，下方绿条为当前。按命中数和总数汇总。正文采样不计数字和标点。原位单元格要求行、列、规范化内容均相同，不含空格位。缺少参照时显示横线。'),
            more('查看计分规则、误差来源和原始计数',
                list('用同篇 JATS 全文作参照。正文和摘要按规范化后的 23 个连续字母取样，步长为 7。阅读顺序按唯一匹配点的最长有序子序列占比计算。',
                    '单段对应要求单个正文段至少覆盖 85% 的参照片段，长度不超过参照段的 1.25 倍再加 24 个字符。含跨页续段一列也接受同一片段在相邻续段中命中。',
                    '图注或表注绑定要求至少 60% 的片段落在同类对象。正文复用图注、公式表示差异、站点折叠图表、图片表格和跨栏会影响统计。',
                    'PDF 原位单元格按首个匹配表逐格核对，含接续表格另算。数字单元格对整格匹配，不单独抽取数字。'),
                table(['指标','原始计数 · 前','原始计数 · 后'],scoreDefs.map(([n,k,b])=>[n,value(baseline,k,b),value(rows,k,b)]),true),
                p('首段含题名开头 '+total(rows,'title_first')+' 份。未匹配到任何字母片段的正文段落 '+total(rows,'lost')+' 段。'),
                hint('站点原始 HTML 与浏览器可见正文分别为 50 份和 100 份。可见正文保留当时的可读结构，部分页面含图片或公式占位。归档网页由同一份 XML 转换。展开样本比较同一版程序中图表展开前后的结果。')));
    }
    main.append(box(side(title('全文读取'),control('读取格式',metrics)),reading));


    const speed=d.performance, scales=d.coordinates;
    const coordinateDetails=()=>more('再次阅读同一页的耗时',
            p('逐页比较字符、文本框和字符边界，覆盖 '+num(scales.chars)+' 个字符。'+num(scales.hits)+' 页复用已保存的选区坐标。'),
            table(['步骤','单页中位','单页 P95','全部页面合计'],
                [['all','重新解析页面'],['coordinates','只重建选区坐标'],['cached','直接复用坐标']].map(([k,label])=>{
                    const a=scales.speeds[k];return [label,ms(a.median),ms(a.p95),ms(a.total)];
                }),true),
            hint('同一文件先读入一次，再交替测试完整重读与重建坐标。只计选区所需的内存数据，不含屏幕绘制和翻译。'));
    let speedPanel;
    if(speed){
    const techniques={classic:'逐次打开 · 默认缩放',session:'复用进程 · 默认缩放',scale:'逐次打开 · 按像素限制',current:'复用进程 · 按像素限制'};
    const speedKeys=Object.keys(techniques), duration=k=>speed.stats[k].average;
    const saved=100*(1-duration('current')/duration('classic'));
    speedPanel=box(title('PDF 读取与转换耗时'),
        stats(stat('测量范围',num(speed.papers.length)+' 篇',num(speed.pages)+' 页 · 每组两轮'),
            stat('原配置',ms(duration('classic')),'每次渲染重新打开文件'),
            stat('当前配置',ms(duration('current')),'同文档复用进程，限制像素数'),
            stat('平均总耗时变化',(saved>0?'−':'+')+num(Math.abs(saved),1)+'%','相同文档，第二轮反向运行')),
        table(['渲染设置','首轮总耗时','次轮总耗时','单页中位','单页 P95','文本差异页','结构差异页','复测差异页'],
            speedKeys.map(k=>{
                const x=speed.stats[k];
                return [techniques[k],ms(x.totals[0]),ms(x.totals[1]),ms(x.median),ms(x.p95),x.text,x.layout,x.repeats];
            }),true),
        p('每个出版组选取第一篇 PDF。记录打开文件、分页提取和解析图表的用时。单页计时包含该文档首页的打开开销。渲染设置由测试版开关控制，其他代码保持相同。'),
        hint('文本、结构各按页比较两轮中至少有一次与同轮原配置不同的页数。结构含标题、图注、单元格、公式和跨页关联。复测差异按同一设置两轮的结构比较。这里没有计入模型翻译和 BabelDOC 生成文件的耗时。'),
        more('逐篇核对两轮平均值',
            table(['出版组','论文','页数',...speedKeys.map(k=>techniques[k])],
                speed.papers.map(x=>[labels[x.group],link(x.key,'papers/'+x.key+'/passage'),x.pages,...speedKeys.map(k=>ms(x.times[k]))]),true)),
        coordinateDetails());
    }else{
        speedPanel=box(title('PDF 选区坐标复用'),
            p('开发阶段记录了 22 篇论文共 320 页。按本轮停止点保留已有计时，未追加文件转换速度对照。'),
            coordinateDetails());
    }
    speedPanel.id='paper-runtime';
    main.append(speedPanel);
    const carrier=select([['','网页和 PDF'],['html','网页'],['pdf','PDF']]);
    const section=select([['','标题和内容'],['title','仅标题'],['passage','仅内容']]);
    const focus=select([['','全部结果'],['comment','有云端核对记录'],['prevalence','患病率与比例'],['concern','云端需重点核对'],['error','云端已发现偏差'],['warning','有待复核提示'],['missing','百分比高亮'],['marker','多余格式标记'],['number','数字有差异'],['value','计入数量级后有差异'],['unit','单位有差异'],
        ['abbr','缩写有差异'],['fmt','格式异常'],['excerpt','仅截取开头']]);
    const checkEngine=select([['','任一档位'],...modelKeys.map(k=>[k,versions[k]])]);
    const same=select([['','全部原文'],['same','网页与 PDF 完全相同'],['different','原文有差异']]);
    function flagged(item,k){
        const t=item.outputs[k].counts,name=focus.value;
        if(!name)return true;
        if(name==='excerpt')return item.case.excerpt;
        if(name==='comment')return !!annotated(item,k);
        if(name==='prevalence')return !!annotated(item,k)&&/\bprevalence\b/i.test(item.case.source);
        if(name==='concern')return !!concern(annotated(item,k));
        if(name==='error')return annotated(item,k)?.kind==='偏差';
        if(name==='warning')return t.warnings;
        if(name==='missing'||name==='marker')return !!item.outputs[k][name];
        if(name==='fmt')return t.fmt;
        return t[name]!==t[name+'_hit']||t[name+'_extra']>0;
    }
    function translation(entries){
        if(!entries.length){outputs.replaceChildren(notice('没有符合当前条件的译文。'));return;}
        const timing=(arr)=>{const a=arr.filter(x=>x>=0).sort((x,y)=>x-y);
            return a.length?ms((a[(a.length-1)>>1]+a[a.length>>1])/2):'—';};
        const rates=modelKeys.map(k=>{
            const values=entries.map(e=>e.outputs[k]),a=values.map(v=>v.counts);
            const hit=n=>value(a,n+'_hit',n)+' · +'+total(a,n+'_extra');
            return [versions[k],hit('number'),hit('value'),hit('unit'),hit('abbr'),num(total(a,'fmt')),num(total(a,'warnings')),
                timing(values.map(v=>v.first)),timing(values.map(v=>v.ms))];
        });
        const cost=entries.map(e=>e.outputs.openai.counts);
        outputs.replaceChildren(p(num(entries.length)+' 条摘录 × 3 档，涉及 '+num(unique(entries.map(e=>e.case.id.split('-')[0])).length)+' 篇论文。'),
            table(['引擎','数字','计入数量级','数字与单位','缩写','格式提示','待复核','首字中位','单条耗时中位'],rates,true),
            hint('计数写作“命中 / 原文 · +新增”。相同数字按出现次数计。计入数量级一列识别万、亿、million 等显式倍数及常见负号，无法判断所有连字符和公式语境。数字移位、符号、同义改写、因果和语气仍需逐句核对。各档运行时段不同。'),
            row(tag('OpenAI '+total(cost,'requests')+' 次'),tag(num(total(cost,'input')+total(cost,'output'))+' Token'),tag(money(total(cost,'usd'))+' 估算')),
            hint('本页只翻译抽取的标题和段落。极速档通过测试开关启用，日常对比翻译及翻译打印默认使用均衡或云端。'));
    }
    main.append(box(title('同一摘录，三个档位'),div('controls',control('载体',carrier),control('位置',section),control('原文一致性',same),
        control('筛选条件',focus),control('检查档位',checkEngine)),outputs));

    let chosen=byKey.has(initial)?initial:null, chosenPanel=point==='title'?'title':'passage';
    const choices=select([]), jump=div('controls'), detail=div(''), small=div('state');
    let shown=[], matchedIds=new Set();
  const goPaper=()=>{
    const list=examples.get(choices.value)||[];
    const matches=list.filter(x=>matchedIds.has(x.case.id));
    if(matches.length&&!matches.some(x=>(x.case.role==='title')===(chosenPanel==='title')))
      chosenPanel=matches[0].case.role==='title'?'title':'passage';
    drawCase();
  };
    function drawCase(){
        const doc=byKey.get(choices.value);
        if(!doc){detail.replaceChildren(hint('当前筛选没有可展示的论文。'));small.textContent='';return;}
        chosen=doc.pmcid;
        const credit=attribution.get(chosen),index=shown.findIndex(v=>v.pmcid===chosen);
        small.textContent=(index+1)+' / '+shown.length+'　'+labels[doc.group]+' · 第 '+doc.index+' 篇';
        const items=examples.get(chosen), mode=chosenPanel==='title';
        const sectionRows=items.filter(x=>(x.case.role==='title')===mode);
        const web=sectionRows.find(x=>x.case.kind!=='article'), pdf=sectionRows.find(x=>x.case.kind==='article');
        const raw=(item,k)=>{
            const v=item.outputs[k];
            if(!v.traces.length)return hint('该批次未留存独立的模型响应。');
      const logs=v.traces.flatMap((t,i)=>{
                const data=[p('第 '+(i+1)+' 次 · 模型返回','hint'),code(t.raw)];
                if(t.prompt)data.push(more('实际提示词及输入',code(t.prompt),code(t.source)));
                if(t.body)data.push(more('本地推理输入',code(t.body)));
                return data;
            });
            if(v.before)logs.push(more('本轮排版前的程序显示',code(v.before)));
            if(v.repairs.length)logs.push(more('本地修订步骤',code(v.repairs)));
            return more('模型原始输出及请求',...logs);
        };
        const constrained=focus.value||section.value||carrier.value||same.value;
    const matched=x=>matchedIds.has(x.case.id);
    const input=x=>{
            const c=x.case, heading=kinds[c.kind]+(c.kind==='article'?' · 第 '+c.page+' 页':'')+' · 第 '+(c.line+1)+' 条';
            const label=tag(roles[c.selected]||c.reference);
      const block=sub(side(tag(heading,'blue'),row(label,constrained?tag(matched(x)?'符合筛选':'配对原文',matched(x)?'ok':''):null)),p(c.source,'paper-source'),
                c.excerpt?hint('摘录行首，未翻译此行的剩余部分。'):null);
      block.dataset.match=String(matched(x));block.dataset.carrier=c.kind==='article'?'pdf':'html';
      return block;
        };
        const answer=(item,k)=>{
            const v=item.outputs[k], c=v.counts, hit=focus.value&&matched(item)&&(!checkEngine.value||checkEngine.value===k)&&flagged(item,k);
      const result=sub(side(row(tag(kinds[item.case.kind]),hit?tag(focus.selectedOptions[0].textContent,'warn'):null),hint(ms(v.ms))),
                p(v.display,'paper-output'),v.checks?notice(v.checks):null);
            if(v.comment)result.append(observe(v.comment));
            const residual=Object.entries(v.delta);
      if(residual.length){
        const labels={number:'数字',value:'含数量级',unit:'数字与单位',abbr:'缩写'};
        const countText=list=>list.map(([s,n])=>n>1?s+' × '+n:s).join('、')||'—';
        const diff=more('逐项核对差异',table(['类别','原文中未匹配','译文中多出'],
          residual.map(([name,[a,b]])=>[labels[name],countText(a),countText(b)]),true),
          hint('仅核对写法和出现次数。省略重复的百分号、展开缩写、换算单位或用汉字写数字也可能造成差异。'));
        if(hit&&Object.prototype.hasOwnProperty.call(v.delta,focus.value))diff.open=true;
        result.append(diff);
      }
      const detail=['number','value','unit','abbr'].map((j,i)=>[(['数字','含数量级','单位','缩写'])[i],c[j],c[j+'_hit'],c[j+'_extra']]);
            result.append(more('核对数量和耗时',table(['项目','原文','保留','新增'],detail,true),
                p('首字 '+ms(v.first<0?null:v.first)+(k==='openai'?'，用量 '+num(c.input+c.output)+' Token':'，本地运行')+'。')));
            result.append(raw(item,k));return result;
        };
        const pub=doc.publisher||'Rockefeller University Press';
        const meta=more('作者、来源、许可与文件校验值',
            p(credit.authors.join(' · ')),p(credit.copyright),p(pub+' · '+doc.journal+' · '+doc.date),
            row(urls('论文 DOI','https://doi.org/'+doc.doi),urls('PubMed Central','https://pmc.ncbi.nlm.nih.gov/articles/'+doc.pmcid+'/'),
                urls('CC BY 4.0',credit.license)),hint('本页对开放论文进行摘录、分段、规范化和机器翻译。译文未经作者核定。未收录期刊整页或原文档。'),
            code(doc.sha256));
        const toggle=(key,s)=>{
      const b=button(s,()=>{chosenPanel=key;drawCase();},key===chosenPanel?'on':'');
      b.setAttribute('aria-pressed',String(key===chosenPanel));
      return b;
    };
        const identical=web.case.source===pdf.case.source;
        const rows=d.after.filter(r=>r.key===chosen);
        detail.replaceChildren(node('h3','',doc.title),hint(doc.journal+' · '+doc.doi+' · '+doc.pmcid+' · PDF '+doc.pages+' 页'),meta,
            more('该篇的全文读取情况',table(['来源','正文片段','顺序','含续段对应','图注','表注','单元格含接续'],
                rows.map(r=>[kinds[r.kind],...[0,1,3,5,6,8].map(i=>ratio([r],...scoreDefs[i].slice(1)))]),true)),
            space(),side(row(toggle('title','看标题'),toggle('passage','看内容')),
                tag(identical?'两份原文逐字相同':'两份原文有差异',identical?'':'warn')),
            p(identical?'相同原文可能因上下文或采样不同得到不同译文。':'比较译文前先看断行、图号、上标与截取范围的差异。','hint'),
            div('two',input(web),input(pdf)));
        modelKeys.forEach(k=>detail.append(node('h3','',versions[k]),div('two',answer(web,k),answer(pdf,k))));
        const anchor=link('定位到本篇','papers/'+chosen+'/'+chosenPanel);
        detail.append(space(),row(anchor,hint('切换到本篇的固定地址，便于返回。')));
    }
    function step(delta){
        if(shown.length){choices.selectedIndex=(choices.selectedIndex+delta+shown.length)%shown.length;goPaper();}
    }
    choices.id='paper-choose';focus.id='paper-filter';section.id='paper-part';checkEngine.id='paper-engine';
    choices.onchange=goPaper;
  carrier.id='paper-carrier';same.id='paper-same';slice.id='paper-split';buttons.id='paper-site';
    jump.append(control('论文',choices,true),row(button('上一篇',()=>step(-1)),button('下一篇',()=>step(1))));
    listview.id='reader-study-examples';
    listview.append(jump,small,detail);
    main.append(box(title('逐篇查看'),listview));
    function filter(){
        const q=term.value.toLowerCase().trim();
        const articles=source.filter(v=>(!publisher.value||v.group===publisher.value)&&
            (!slice.value||(slice.value==='dev'?v.index<=7:v.index>7))&&
            (!buttons.value||(buttons.value==='exposed'?v.sha256['exposed.html']:
                (buttons.value==='site')===!!(v.sha256['original.html']||v.sha256['rendered.html'])))&&
            (!q||[v.doi,v.title,v.journal,v.pmcid,labels[v.group]].join(' ').toLowerCase().includes(q)));
        const keys=new Set(articles.map(v=>v.pmcid));
        status.textContent='选中 '+articles.length+' 篇 · '+unique(articles.map(v=>v.group)).length+' 个出版组 · PDF '+num(total(articles,'pages'))+' 页';
        score(d,keys);
        const selected=[];
        shown=articles.filter(doc=>{
            const rows=examples.get(doc.pmcid),matched=rows.filter(x=>{
                const c=x.case,title=c.role==='title';
                if(section.value&&title!==(section.value==='title'))return false;
                if(carrier.value&&(c.kind==='article')!==(carrier.value==='pdf'))return false;
                if(same.value){
                    const matching=rows.filter(t=>(t.case.role==='title')===title);
                    if((matching[0].case.source===matching[1].case.source)!==(same.value==='same'))return false;
                }
                return (checkEngine.value?[checkEngine.value]:modelKeys).some(k=>flagged(x,k));
            });
            selected.push(...matched);return matched.length;
        });
        matchedIds=new Set(selected.map(t=>t.case.id));
    translation(selected);
        choices.replaceChildren(...shown.map(v=>{const opt=node('option','',labels[v.group]+' · '+v.title);opt.value=v.pmcid;return opt;}));
        if(shown.some(v=>v.pmcid===chosen))choices.value=chosen;
        if(section.value)chosenPanel=section.value;
        goPaper();
    }
    [buttons,publisher,slice,metrics,carrier,section,focus,checkEngine,same].forEach(el=>el.onchange=filter);
    term.oninput=filter;
    filter();


    const evaluated=comments.filter(x=>x.outputs.openai.comment.fields.length);
    const countReview=n=>evaluated.filter(x=>x.outputs.openai.comment.fields.includes(n)).length;
    const notable=comments.filter(x=>concern(x.outputs.openai.comment));
    const issues=comments.filter(x=>x.outputs.openai.comment.kind==='偏差');
    const indexing=list=>{
        const result=table(['论文与载体','类别','核对记录'],list.map(x=>{
            const id=x.case.id.split('-')[0],section=x.case.role==='title'?'title':'passage',c=x.outputs.openai.comment;
            return [link(id+' · '+(x.case.kind==='article'?'PDF':'网页'),'papers/'+id+'/'+section),
                tag(c.kind,concern(c)?'warn':'ok'),c.note];
        }),true);
        result.classList.add('review-table');
        return result;
    };
    const numeral=comments.filter(x=>x.outputs.openai.comment.fields.includes('number'));
    const panels=box(title('云端译文核对'),
        p('排版前，'+num(d.examples.length)+' 条云端译文中有 '+evaluated.length+' 条在数字、单位或缩写上与原文存在差异。另核对了 '+(comments.length-evaluated.length)+' 条配对结果与词义对照。'),
        row(tag('数字 '+countReview('number')),tag('单位 '+countReview('unit')),tag('缩写 '+countReview('abbr')),
            tag('发现偏差 '+issues.length+' 条 · '+unique(issues.map(x=>x.case.id.split('-')[0])).length+' 篇','warn')),
        p('数字有差异的 '+numeral.length+' 条中，确认一条 PDF 摘要漏掉了体重正常组的两个百分比。其它差异涉及日期、数量换算、术语复现和汉字数字等。有些标题保留了全部数字和缩写，仍然可能译错。'),
        hint('Codex 逐条对照原文和排版前的程序译文。分类可重叠，同一篇可能含多条。下列记录覆盖本轮初筛与配对检查，不是独立人工盲评，也不能据此推算整篇误译率。点击论文可查两个载体、三种译文和原始回复。'),
        more('查看需要核对的 '+notable.length+' 条记录',indexing(notable)),
        more('按论文查看数字差异',indexing(numeral)),
        more('患病率与比例 · 21 条摘录',
            p('对照所有含 prevalence 的输入。疾病、行为、低出生体重和数据特征需要分别理解。标题和图注有时比数字本身更能看出问题。'),
            indexing(comments.filter(x=>/\bprevalence\b/i.test(x.case.source)))),
        hint('在上方的筛选条件中选择“有云端核对记录”，可查看所有核对结果。这里列出的历史译文保持原样，未套用随后增加的术语。'));
    panels.id='paper-review';
    main.append(panels);
    const w=d.typography, t=d.layout, budget=d.billing, cap=d.captions;
    const comparisons=[['独立构造的短句',d.tests.synthetic],['真实论文的摘录',d.tests.papers],['比较组提示 · 复查',d.tests.mixed]];
    const retained=s=>marks([s.kept,s.rates]);
    const actual=w.replaced.find(v=>v.engine==='openai'), corrected=d.examples.find(x=>x.case.id===actual.id);
    const flaggedCases=d.examples.filter(v=>modelKeys.some(k=>v.outputs[k].missing));
    const markers=d.examples.filter(x=>modelKeys.some(k=>x.outputs[k].marker));
  const additions=flaggedCases.slice(0,8).map(x=>{
        const selected=modelKeys.filter(k=>x.outputs[k].missing);
        return row(link(x.case.id.split('-')[0]+' · '+kinds[x.case.kind],'papers/'+x.case.id.split('-')[0]+'/passage'),
            hint(selected.map(k=>versions[k]+' · '+x.outputs[k].missing).join(' / ')));
    });
    main.append(box(title('比例与对照组'),
        p('同一组病例数据可以用不同语序表达。给提示词附上数字清单后，构造句的百分比保留数提高，真实摘录反而减少。这项改动未启用。'),
        table(['样本','条数','原提示词','试验提示词','完整条数 · 前后','输入 Token · 前后'],
            comparisons.map(([name,{base:a,candidate:b}])=>[name,b.samples,retained(a),retained(b),
                a.complete+' → '+b.complete,num(a.input)+' → '+num(b.input)]),true),
        hint('前两组试验附上有序百分比。最后一组在 4 条论文摘录和 3 条短句上改用允许换序的提示。按数字与百分号重复出现的次数核对。全部原始回复均保留。'),
        more('查看阅读器对百分比的提示',p('含多个百分比时，若译文缺少原文中的独立数值，重译按钮保持橙色。悬停核对未找到的数值。不会自动发起重译或补写数字。'),...additions)),
        box(title('排版回放'),table(['档位','检查条数','显示变化','格式提示 · 前后','百分比高亮','多余标记高亮'],
            Object.entries(w.versions).map(([n,v],i)=>[versions[modelKeys[i]],v.visible.samples,v.changes,
                v.original.fmt+' → '+v.visible.fmt,v.alerts,v.markers]),true),
            hint('模型输出已保存。读者看到的内容使用最新排版，再次处理须保持相同且不能改动字母、汉字或数字。各档运行时的排版版本不同。'),
            markers.length?more('检查译文末尾的多余标记',
      p('阅读器保留收到的译文。末尾出现原文没有的日历或模型标记时，会突出重译按钮，提醒先核对是否漏译。'),
      ...markers.map(x=>{
        const id=x.case.id.split('-')[0],where=x.case.role==='title'?'title':'passage';
        return row(link(id+' · '+kinds[x.case.kind],'papers/'+id+'/'+where),
          hint(modelKeys.filter(k=>x.outputs[k].marker).map(k=>versions[k]+' · '+x.outputs[k].marker).join(' / ')));
      })):null,
    more('公式修复前后 · 同一段落',p('原页面在公式中包含文档设置。清理后用同一个参照片段在三个档位各重跑一次。220 篇对照使用修复后的输入，费用统计包括前后两次。'),
                div('two',sub(tag('原提取'),p(actual.source)),sub(tag('修改后'),p(corrected.case.source))),
                link('查看三个档位的结果','papers/'+actual.id.split('-')[0]+'/passage'))));


    const [initialWire,nowWire]=d.payloads.profiles.map(v=>v.vendors);
    const changed=Object.entries(d.payloads.changes);
    const sent={OpenAI:'OpenAI',DeepSeek:'DeepSeek',Custom:'自定义兼容'};
    const showTerms=values=>Object.entries(values).map(([src,dst])=>src+' → '+dst).join('、')||'无';
    const wordChanges=changed.filter(([_,x])=>JSON.stringify(x.terms)!==JSON.stringify(x.prior));
    const payloads=box(title('云端接口离线复测'),
        p('用同一批 '+num(nowWire.OpenAI.calls)+' 条摘录分别构造三种请求。旧版 OpenAI 的输入与提示词逐条匹配当时发出的请求。新词典和排版规则启用后，比较哪些内容发生了变化。'),
        table(['服务商','每轮模拟请求','注入术语的摘录 · 前后','术语总数 · 前后','提示词变化','小数点规范化','同一回复的显示变化'],
            Object.entries(nowWire).map(([k,c])=>[sent[k],num(c.calls),num(initialWire[k].injected)+' → '+num(c.injected),
                num(initialWire[k].terms)+' → '+num(c.terms),c.prompt_changed,c.input_changed,c.display_changed]),true),
        hint('每条只构造一份请求。检查术语键出现在当前原文、服务商参数和流式响应处理。三种接口都用历史 OpenAI 回复作为固定测试数据，未连接服务商。表格不反映 DeepSeek、自定义模型或新提示词的真实翻译质量。'),
        more('词典更新影响的 '+wordChanges.length+' 条摘录',
            p('查看术语表变化。旧模型输出仍可在对应论文中查阅。'),
            table(['论文与来源','原术语表','新术语表'],wordChanges.map(([id,c])=>{
                const pmc=id.split('-')[0],where=id.endsWith('-title')?'title':'passage';
                return [link(pmc+' · '+(id.includes('-pdf-')?'PDF':'网页'),'papers/'+pmc+'/'+where),showTerms(c.prior),showTerms(c.terms)];
            }),true)));
    payloads.id='paper-profiles';
    main.append(payloads);

    const termStudy=d.terminology,domains={behaviour:'行为',indicator:'非疾病指标',disease:'疾病',controls:'相近词义',staging:'肿瘤分期',platelets:'血小板',oils:'植物油',statistics:'数字与单位',reverse:'中译英'};
    const pool=select([['control','独立对照句'],['paper','论文摘录']]);
    const tier=select([['hy3','均衡 · Hy-MT3'],['mozilla','极速 · Mozilla']]);
    const restrict=select([['','全部'],['change','译文有变化'],['outside','行为及其他指标'],['disease','疾病'],['switch','患病率等用词有变化']]);
    const sentence=select([]),preview=div(''), termCount=div('small'),summary=div('');
    const isOutside=x=>['behaviour','indicator'].includes(x.topic);
    const termRows=termStudy.examples;
    function showTerm(){
        const x=termRows.find(x=>x.id===sentence.value);
        if(!x){preview.replaceChildren(hint('此筛选没有匹配的句子。'));return;}
        const result=x.outputs[tier.value],source=x.id.split('-')[0],title=x.id.endsWith('-title');
        const copy=v=>sub(side(tag(v==='before'?'原版':'更新后',v==='before'?'':'ok'),hint(ms(result[v].ms))),
            p(result[v].text,'term-output'),result[v].flag===null?null:
            tag(result[v].flag?'含患病率等用词':'未见患病率等用词',result[v].flag===isOutside(x)?'warn':''),
            result[v].review?notice(result[v].review):null);
        preview.replaceChildren(row(tag(domains[x.topic]||'专业用词与格式'),tag(result.before.text===result.after.text?'显示相同':'显示有变化'),
            x.kind==='paper'?link(source+' · 原始三档对照','papers/'+source+'/'+(title?'title':'passage')):null),
            p(x.source,'term-source'),div('two',copy('before'),copy('after')));
    }
    function filterTerms(){
        const old=sentence.value,key=tier.value;
        const rows=termRows.filter(x=>{
            if(x.kind!==pool.value)return false;
            const {before:a,after:b}=x.outputs[key];
            switch(restrict.value){
                case 'change':return a.text!==b.text;
                case 'outside':return isOutside(x);
                case 'disease':return x.topic==='disease';
                case 'switch':return a.flag!==b.flag;
                default:return true;
            }
        });
        termCount.textContent=rows.length+' 条';
        const carry=rows.some(x=>x.id===old);
        sentence.replaceChildren(...rows.map(x=>{
            const prefix=x.kind==='paper'?x.id.replace('-html-',' 网页 · ').replace('-pdf-',' PDF · '):domains[x.topic]+' · '+x.id.slice(-2);
            const a=node('option','',prefix+'　'+x.source.slice(0,80));a.value=x.id;return a;
        }));
        if(carry)sentence.value=old;
        showTerm();
        const row=(name,group)=>{
            const d=termStudy.groups[key][group];
            const hit=(field)=>[d['before_'+field],d['after_'+field]].map(n=>num(n)).join(' → ')+' / '+num(d[field]);
            const scores=f=>num(d['before_'+f+'_hit'])+' → '+num(d['after_'+f+'_hit'])+' / '+num(d['after_'+f]);
            return [name,d.total,d.changed,hit('outside'),hit('disease'),scores('number'),scores('unit'),scores('abbr')];
        };
        summary.replaceChildren(table(['样本','条数','显示有变化','非疾病用词','疾病用词','数字','数字与单位','缩写'],
            [row('独立对照句','control'),row('真实论文','paper')],true));
    }
    const moveTerm=delta=>{
        if(!sentence.options.length)return;
        sentence.selectedIndex=(sentence.selectedIndex+delta+sentence.options.length)%sentence.options.length;
        showTerm();
    };
    pool.onchange=restrict.onchange=filterTerms;sentence.onchange=showTerm;
    tier.id='term-tier';pool.id='term-pool';sentence.id='term-sentence';restrict.id='term-filter';
    filterTerms();
    const termBox=box(side(title('本地档位的术语复测'),control('查看档位',tier)),summary,
        hint('表中的箭头表示更新前后，斜杠后为总数。统计“患病率”“发病率”“罹患率”等字样在两类语境中出现的条数。行为类通常越少越好，疾病类仍须结合原文判断。数字、单位和缩写按出现次数核对。'),
        p('38 条对照句和 20 篇论文的 45 条摘录使用相同输入复测。更新包含词典、语境规则与数字排版。采样也可能造成差别，不能将每处变化都归因于词典。'),
        div('controls',control('材料',pool),control('比较条件',restrict),termCount),
        div('controls',control('句子',sentence,true),row(button('上一条',()=>moveTerm(-1)),button('下一条',()=>moveTerm(1)))),
        preview);
    termBox.id='term-study';
    const qualifier=select([['qual','限定词与数值 · 24 条'],['staging','分期与编号 · 18 条']]);
    qualifier.id='term-topic';
    const qualifierDetail=div('');
    qualifierDetail.id='term-supplement';
    function showSupplement(){
      const key=tier.value, topic=qualifier.value, tests=termStudy.supplement[topic][key];
      const s=tests.stats, count=(a,b,t)=>num(s[a])+' → '+num(s[b])+' / '+num(s[t]);
      const result=(tag)=>count('before_'+tag+'_hit','after_'+tag+'_hit','after_'+tag);
      const evidence=topic==='qual'?
        [stat('未写明类型',count('workbefore','workafter','work'),'检查是否添加“性骚扰”'),
         stat('明确写明类型',count('sexbefore','sexafter','sex'),'检查是否保留“性骚扰”')]:
        [stat('保留 TNM',count('tnmbefore','tnmafter','after_source_tnm'),'含缩写的片段'),
         stat('同一论文标题','2 条','一个网页与一份 PDF')];
      qualifierDetail.replaceChildren(stats(...evidence,stat('数字',result('number'),'按出现次数核对'),stat('缩写',result('abbr'),'按出现次数核对')),
        p(topic==='qual'?'在一条原对照句中，极速档曾把职场骚扰译成性骚扰。这里另取 8 条没有该限定的句子及 4 条明确提及的句子，连同 12 条其他指标和疾病对照一起复查。两档在这组新增句子里，调整前后都能区分这两类用词。':
         '均衡档引入较长的分期释义后，两条论文标题中的 TNM 和紧随的数字消失。再将原文中相连的短语、括号缩写和数字一起提示，复测这两条标题及 16 条构造句。'),
        hint('箭头左侧为本次调整前的版本，已含第一轮词典变更。下表展示全部复测结果。“保留”只检查字样或记号，不判断句法、引文位置和结论是否正确。'),
        table(['原文','本次调整前','复测'],tests.examples.map((item,i)=>[
          div('term-pair',hint('第 '+(i+1)+' 条'+(item.kind==='paper'?' · 真实标题':'')),p(item.source)),
          p(item.before),div('term-pair',p(item.after),item.middle?hint('中间版本为“'+item.middle+'”'):null)
        ]),true));
    }
    qualifier.onchange=showSupplement;
    tier.onchange=()=>{filterTerms();showSupplement();};
    showSupplement();
    termBox.append(more('限定词、分期与缩写 · 额外复查',
      div('controls',control('问题类型',qualifier)),qualifierDetail,
      row(urls('中国结直肠癌诊疗规范 · 2023 版','https://xhyxzz.pumch.cn/cn/article/doi/10.12290/xhyxzz.2023-0315'),
        urls('NCI · 肿瘤分期','https://www.cancer.gov/types/colorectal/hp/colon-treatment-pdq'))));
    main.append(termBox);
    const runs=select(unique(d.runs.map(r=>r.series)));
    const body=div('');
    function reviewExperiments(){
        const trials=d.runs.filter(r=>r.series===runs.value);
        const model=engine=>engine==='openai'?'云端':engine==='hy3'?'均衡':'极速';
        body.replaceChildren(table(['批次','档位','组别','条数','数字','计入数量级','缩写','数字与单位','格式提示','待复核','单条耗时中位'],
            trials.map(r=>{
                const s=r.results;
                return [r.name,model(r.engine),r.note,s.samples,...['number','value','abbr','unit'].map(k=>marks([s[k+'_hit'],s[k]])),
                    num(s.fmt),num(s.warnings),ms(s.ms_median)];
            }),true),hint('表中为应用输出的自动核对，按各批实际输入计算。首轮采样 88 篇，末轮扩到 220 篇，不能直接比较两轮百分比。其余批次含单独构造的短句、对话、公式和数值对照。'),
            more('查看所选批次用量与时间',table(['批次','开始时间 · UTC','模型返回数','API 请求','首字中位','输入','输出','费用估算'],
                trials.map(r=>{const s=r.results;return [r.name,r.first.slice(0,19).replace('T',' '),s.raw,s.requests,ms(s.first_ms_median),s.input,s.output,money(s.usd)];}),true)));
    }
    runs.onchange=reviewExperiments;
    runs.value=d.runs.at(-1).series;
    reviewExperiments();
    main.append(box(side(title('多轮试验'),control('样本组',runs)),body,
        hint('完整请求、未改写的模型返回、程序显示值及分段重试记录在测试包 reading/raw 中。输入保留已送翻的摘录，邻段仅用于本地判别文体，包内存校验值。')),
        box(title('界面回放与用量'),stats(stat('布局检查',num(t.screens)+' 次',num(t.excerpts)+' 条摘录 · 860 和 1160 宽度'),
            stat('PDF 高亮',num(t.maps)+' 次','检查开启和关闭原图高亮'),
            stat('付费接口',num(budget.requests)+' 次',num(budget.input+budget.output)+' Token · 含准备检查'),
            stat('本页全部批次',money(budget.usd),'按基础单价估算 · 未扣减可能的缓存折扣')),
            p((speed?'用已保存的三档输出':'另取 9 篇论文在隔离的 Windows 阅读窗口中，用当时保存的 OpenAI 输出')+'检查原文、译文、位置和图注切换。PDF 检查原版式和文字对照。'+num(t.prefixes)+' 条为段落开头，回放核对开头位置。网页回放关闭外部图片请求。'),
            hint('这项检查不包含逐像素视觉判断、第三方站点登录、实时更新或逐句人工审阅。原文语义、统计方向和专业用词仍需抽查。'),
            more('跨页图注连读 · '+cap.tests.length+' 处',
                p('只计算明确标有续页的图注。与同篇 JATS 图注逐段核对，首页原文匹配 '+num(cap.caption_first)+' 个片段，合并后匹配 '+marks([cap.caption_both,cap.caption_spots])+'。'),
                table(['论文','图号','相邻页','打开位置'],cap.tests.map(t=>[link(t.key,'papers/'+t.key+'/passage'),
                    t.cases[0].split('-').at(-1),t.page+' – '+(t.page+1),'上页原图与下页对照视图']),true),
                hint('另做的窗口测试检查前后页连读、图注高亮与原文完整性，译文位置使用占位文字。不会发起翻译请求，也不计入上方的三档译文统计。')),
            row(urls('PMC 开放文献来源','https://pmc.ncbi.nlm.nih.gov/tools/pmcaws/'),
                urls('JATS 转换样式','https://github.com/ncbi/JATSPreviewStylesheets/blob/4b99300fb8a440a77fdaaf8b582430be0c071977/xslt/main/jats-html.xsl'),
                urls('许可与署名要求','https://creativecommons.org/licenses/by/4.0/'),
                link('查看文件与复核方法','checks'))));
}
