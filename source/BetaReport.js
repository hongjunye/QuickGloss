
// Beta-only summary. All counts are derived from the bundled records.
const S=D.reading_study, F=D.downloads, B=D.build, P=D.profile, Q=D.suites, A=D.binding;
const pkgNames={compact:'完整自解压包',upgrade:'1.30.1 r15 增量包',portable:'便携 ZIP',source:'完整源码'};
const testsById={compact:'完整包还原',upgrade:'增量包还原',portable:'便携 ZIP',copy:'完整包安装窗口',delta:'增量包安装窗口',
    bundle:'分项更新',plan:'订阅、场景与计价',ui:'界面与划词',library:'阅读库与公式',reading:'阅读交互',layouts:'窗口子集',captions:'跨页图注'};
const readingTypes={article:'PDF',archive:'归档 HTML',original:'原始 HTML',rendered:'可见正文',exposed:'展开图表'};
const filters=[['article','PDF 全文'],['site','出版社网页'],['archive','归档 HTML'],['exposed','展开图表']];
const selected=(rows,type)=>rows.filter(x=>type==='site'?['original','rendered'].includes(x.kind):x.kind===type);
const total=(rows,key)=>sum(rows.map(r=>Number(r[key])||0));
const pc=(rows,n,d)=>{const a=total(rows,n),b=total(rows,d);return b?(100*a/b).toFixed(2)+'%':'—';};
const sizeOf=n=>n>=1048576?(n/1048576).toFixed(2)+' MiB':(n/1024).toFixed(0)+' KiB';
function auditEntry(item){
    const itemId=item.key;
    return [link(itemId,'papers/'+itemId+'/passage'),readingTypes[item.kind],item.index+1,item.letters,
        item.samples?marks([item.matches||0,item.samples]):'未命中',item.author_conflicts||'—'];
}
const inspect=(k)=>more(testsById[k]+' · '+num(Q[k].checks)+' 项',code(Q[k].verdicts.join('\n')));
const fileLink=(s,path)=>{const el=node('a','go',s);el.href=path;return el;};
function overview(){
 intro('01','QuickGloss 本机验收记录','2.0.0-beta1 修订 3 · Windows x64 · 2026 年 12 月 26 日。本次核对了独立设置、快速模式、费用确认、安装和升级。论文读取和翻译对比沿用上轮封存数据。');
    const n=total(S.after,'errors');
    main.append(stats(stat('原版设置未改动',marks([P.unchanged_originals,P.profiles]),'1.30.1 r15 · 同一账户下的模拟配置'),
        stat('读取完成',marks([S.after.length-n,S.after.length]),num(S.papers.length)+' 篇论文 · '+num(total(S.papers,'pages'))+' 页 PDF'),
        stat('原文与位置一致',marks([A.links.pairs,S.examples.length]),'核对送翻片段、上下文、页码与行号'),
        stat('完整自解压包',sizeOf(F.compact.bytes),'保留双向 Mozilla 和 7 个内置词库')),
        box(side(title('本次修订'),link('订阅与计费','limits')),
   list('保留主界面的三档。对照阅读和文档翻译可直接打开基础设置。保存后保持当前窗口，文档翻译会显示默认模型状态。启用全文极速翻译时才弹出风险提示。',
   '订阅和 OpenAI 可独立选择标准或快速模式。订阅额度耗尽后暂停。已核对两家公开价目表，未使用真实账户请求翻译。',
   '首份 beta1 的 '+D.previous.profiles+' 组、修订 2 的 '+D.revision2.profiles+' 组模拟配置通过读取、保存与回读。1.30.1 的 36 组验证另列在安装页。')),
    box(side(title('封存的阅读结果'),link('查看逐篇对照','papers')),
            table(['输入','份数','解析报错','正文片段命中','阅读顺序','单段匹配','含相邻续段'],
                filters.map(([k,s])=>{
                    const v=selected(S.after,k);
                    return [s,v.length,total(v,'errors'),pc(v,'body_hit','body_total'),pc(v,'monotone','points'),
                        pc(v,'aligned','body_count'),pc(v,'linked_aligned','body_count')];
                }),true),
            hint('正文按连续字母抽样，顺序按唯一命中位置的有序程度计算。单段匹配要求参照段与读取段的覆盖率、长度和类型同时满足阈值。拆栏、跨页或断句都会拉低分数。这些比例不能代表翻译准确率。'),
            row(link('检查遗漏和顺序','scope'),link('查看百分比漏译实例','papers/PMC12809608/passage'))),
        box(title('安装和回退'),
            div('beta-columns',
                div('',tag('隔离配置通过','ok'),p('三种分发形式均还原出 42 个相同文件。每种在空数据目录执行 26 项检查，包含发布程序双向离线翻译、七个 SQLite 词库和个人词条。')),
                div('',tag('需保留旧目录','warn'),p('新版从旧配置复制设置并单独保存。词典、收藏与阅读记录由两个版本共用。升级前先退出托盘程序，保留数据备份。'))),
            row(link('安装证据与迁移步骤','install'),link('校验与复算','checks'))),
        box(title('本轮验证范围'),
            list('模型对比使用开发阶段的 880 条原文，每条分别保留三档结果。读取范围包含全文，模型对比选取了标题和摘录。',
                '实际窗口检查覆盖 9 篇论文、36 条 OpenAI 摘录。另有 4 处续页图注。未逐页目测所有文献。',
                '订阅登录、授权、切换账户、模型列表和流式请求使用本机模拟服务。真实订阅授权与可选模型仍需账户本人确认。',
                '安装测试在同一台 Windows 电脑上使用隔离目录。没有在全新 Windows 虚拟机或其他硬件上复测。'),
            row(link('查看订阅与待验证项','limits'),link('浏览代码与日志清单','checks'))));
}

function install(){
    intro('03','安装、继承与回退','建议保留 1.30.1 原目录，退出旧版后将新版还原到另一个空目录。使用同一 Windows 账户。');
    main.append(stats(stat('增量下载',sizeOf(F.upgrade.bytes),'仅限 1.30.1 r15 的原始目录或 ZIP'),
        stat('原目录文件',num(B.upgrade.legacy_files_preserved)+' 个','逐件核对摘要和修改时间，含额外测试文件'),
        stat('已导入新配置',P.imported_copies+' 份','4 个旧档位 × 3 个服务商 × 3 种风格'),
        stat('可离线启动',num(Q.portable.checks)+' 项','每个安装来源均检查双向翻译和词库')),
        box(title('选择安装方式'),
            table(['文件','下载大小','本机还原耗时','适用范围'],[
                [pkgNames.compact,sizeOf(F.compact.bytes),ms(B.compact.extract_seconds*1000),'首次安装或旧资源不完整'],
                [pkgNames.upgrade,sizeOf(F.upgrade.bytes),ms(B.upgrade.extract_seconds*1000)+' / '+ms(B.upgrade.zip_seconds*1000),'依次为旧文件夹和旧 ZIP'],
                [pkgNames.portable,sizeOf(F.portable.bytes),ms(B.portable.extract_seconds*1000),'可手动解压，保留整个目录']
            ],true),
            hint('单次还原耗时受硬盘、缓存和防病毒软件影响。未计下载、启动、索引或模型预热。安装包未签名。'),
            more('查看原目录、损坏和冲突检查',code(D.install.join('\n')))),
        box(title('旧版数据如何继承'),
            table(['数据','新版处理','回到 1.30.1 时'],[
                ['翻译档位与风格','旧本地可选模型映射至均衡，其他偏好按兼容规则继承','旧配置不变'],
                ['API 密钥与云端地址','已保存的加密配置在同一 Windows 用户下继承','仍使用原有保存值'],
                ['个人词典和收藏词','读取同一数据目录','两版继续共享'],
                ['文章、文件夹、检索词及高亮','原文、译文、位置与双侧高亮共同核对','旧版复读通过'],
                ['开机启动及 PDF 右键菜单','启用过的入口可在新版点保存设置更新路径','回退后可在旧版重新保存']
            ],true),
            p('备份 %LOCALAPPDATA%\\QuickGloss。首次运行读取 preferences.dat，经校验创建 preferences-v2.dat。新设置单独保存，旧配置损坏时拒绝导入。已有新版设置时不会反复覆盖。'),
            notice('使用旧版实际程序在临时目录创建了 36 份模拟配置，未读取个人密钥。共享数据库中的后续编辑仍会影响另一版本。跨账户或重装系统后的密钥恢复未验证。'),
            more('查看 36 组配置和回退检查',code(P.checks.join('\n')))),
  box(title('从早期 beta1 更新'),
   p('选择完整包或 ZIP，安装至新目录。各修订共用同一 Windows 用户的 preferences-v2.dat。首份 beta1 和修订 2 各验证了 12 组模拟配置。旧版回读未改变文件，重新保存时可能丢失新增偏好。'),
   p('修订 2 的检查还覆盖两个文档场景、每周更新和极速翻译许可。升级时快速模式保持关闭。另行保存后已确认各场景的速度选择互不影响。'),
   more('首份 beta1 的加密配置回读',code(D.previous.checks.join('\n'))),
   more('修订 2 的加密配置回读',code(D.revision2.checks.join('\n')))),
    box(title('真实程序的离线输出'),
            table(['方向','测试输入','程序输出'],Q.compact.workers.flatMap(w=>w.input.map((v,i)=>[w.direction,v,w.output[i]])),true),
            p('使用发布包中的 QuickGloss.exe 工作进程。检查冷索引、词形、个人词条和离线批量翻译。网页阅读依赖 WebView2，主程序依赖 .NET Framework 4.8。'),
            ...['compact','upgrade','portable','copy','delta','bundle'].map(inspect)));
}

function scope(){
    intro('04','正文、顺序与公式','把解析内容与同一篇论文的 JATS 参照段落做离线比较。原文分段、公式写法和网页可见范围会影响统计。');
    const pages=selected(S.after,'article'), refs=new Set(A.gaps.map(x=>x.key+'-'+x.index));
    const sorted=pages.filter(x=>x.points).sort((a,b)=>a.monotone/a.points-b.monotone/b.points);
    main.append(stats(stat('正文段落样本',num(total(S.after,'body_count')),'同文不同格式分别计算'),
        stat('整段未命中',A.gaps.length+' 次',refs.size+' 个不同参照段 · 含声明和短公式'),
        stat('部分命中不足一半',A.weak.length+' 次','仅计至少 100 个字母且有命中记录的段落'),
        stat('PDF 最低顺序值',pc(sorted.slice(0,1),'monotone','points'),'汇总值不能代替逐篇检查')),
        box(title('大段内容的复核'),
            p('PDF、归档网页和原始 HTML 中，整段没有匹配到连续字母的参照段最长为 '+A.max_letters+' 个规范化字母。浏览器可见页和展开页中，最长的差异集中在 5 篇论文的利益披露。'),
            p('其中一篇的完整声明在作者信息标签页中，正文仅匹配 1 个片段。其余页面快照只能找到少量或找不到对应片段。需要核对声明时，请打开原站作者信息或查阅 PDF。'),
            table(['论文','来源','参照段序号','字母数','读取命中','作者栏命中'],A.sites.filter(x=>x.kind==='rendered').map(auditEntry),true),
            hint('参照序号从 1 开始。作者栏单独统计，横线代表未找到该栏。差异也可能来自同篇论文的不同版本。'),
            more('展开整段无命中记录',table(['论文','来源','序号','字母数','读取命中','作者栏命中'],A.gaps.map(auditEntry),true)),
            more('展开部分命中记录',table(['论文','来源','序号','字母数','读取命中','作者栏命中'],A.weak.map(auditEntry),true))),
        box(title('PDF 阅读顺序'),
            p('按参照顺序排列所有唯一匹配的字母片段，检查它们在读取结果中的先后次序。下面列出顺序得分最低的 8 篇。'),
            table(['论文','页数','有序片段 / 唯一片段','阅读顺序','正文命中','含相邻续段'],
                sorted.slice(0,8).map(x=>[link(x.key,'papers/'+x.key+'/passage'),x.pages,marks([x.monotone,x.points]),
                    pc([x],'monotone','points'),pc([x],'body_hit','body_total'),pc([x],'linked_aligned','body_count')]),true),
            hint('跨栏框、图表和小标题可能局部错序。该指标覆盖可匹配的文字，不能判断图片、公式或无法抽取的文字顺序。')),
        box(title('公式与译文位置'),
            list('独立数学表达式保留原文。已核对 MathML、上下标、重复标记、标点边界和公式高亮。部分内嵌公式可能触发复核，请与原页对照。',
                '880 条已送翻片段按唯一编号复查，正文、上下文、选中位置、行号及页码与最终提取记录一致。三档共 2,640 条译文复核排版稳定性和字母、汉字、数字保留。',
                '窗口子集检查原文与译文位置、切换和高亮。覆盖 108 个布局及 36 个 PDF 映射，另有 4 处图注连读。没有对 3,262 页逐像素检查。'),
            more('查看公式专项断言',code(Q.library.verdicts.filter(v=>/math|formula|script position|superscript/i.test(v)).join('\n'))),
            inspect('layouts'),inspect('captions'),inspect('reading')));
}

function limits(){
    intro('05','账号与已知问题','两档本地翻译无需云端授权。订阅与 API 独立管理，公开分发前仍需确认各上游条款。');
    const external=(name,href)=>{const a=fileLink(name,href);a.rel='noreferrer noopener';a.target='_blank';return a;};
    main.append(box(side(title('用 ChatGPT 订阅翻译'),tag('模拟流程已通过','ok')),
        p('在主界面选择「云端 → ChatGPT 订阅」，点 Continue with ChatGPT，在系统浏览器选择工作区并授权。回到应用后从账户可用的模型列表中选择并保存。'),
        p('本机应用按 OpenAI 预览协议接入，能否使用由账户资格、地区、工作区和当前策略决定。订阅额度不足时暂停，不会自动切到保存的 API Key。未代替用户登录，未消耗真实订阅。'),
        row(external('登录协议','https://developers.openai.com/siwc/token-sharing-open-source/sign-in'),
            external('可用模型与推理','https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference'),
            external('用量管理','https://chatgpt.com/settings/usage')),inspect('plan')),
        box(title('切换 API 和更新价格'),
   p('已保存密钥时，在主界面选择「云端 → OpenAI」，核对模型并保存。订阅无需退出。从对照阅读和文档翻译点「设置」可单独修改对应场景。'),
   p('模型旁的空心闪电表示标准模式，橙色实心表示快速模式。快速模式可能消耗更多额度或增加费用。订阅是否能开启取决于账户和所选模型，必要时刷新列表。'),
   p('下表来自公开价目表请求。查询不发送密钥、选文或文档。模拟测试覆盖七天更新、旧缓存迁移、失败回退和取消确认。'),
   table(['服务','识别的模型数','检查时间（UTC）'],D.quotes.flatMap(q=>{
      const when=q.utc.slice(0,19).replace('T',' ');
      return q.service==='OpenAI' ? [['OpenAI 标准',q.count,when],['OpenAI 快速',D.fastCount,when]] : [[q.service,q.count,when]];
   }),true),
   p('「更新价格」只在文档翻译费用确认窗口提供。OpenAI 区分标准和快速短上下文价格，DeepSeek 显示分时区间。输入按未命中缓存估算。官方单价只读，仅自定义 API 可填写单价。实际费用以服务商账单为准。'),
   row(external('快速模式','https://developers.openai.com/api/docs/guides/fast-mode'),external('OpenAI 定价','https://developers.openai.com/api/docs/pricing/'),external('DeepSeek 定价','https://api-docs.deepseek.com/quick_start/pricing/')),inspect('ui')),
    box(title('已知边界'),
            table(['场景','需要留意的情况','建议'],[
                ['论文阅读','图注与多级表头可能分离，折叠图表或作者标签页可能未进入正文','按需展开后读取，重要数据核对 PDF'],
                ['统计结果','一条云端译文遗漏对照组的 46.5% 和 47.8%，本地译文也有数字和术语遗漏',link('看该条原文和各档译文','papers/PMC12809608/passage')],
                ['阅读或打印','极速档处理整篇论文时可能漏译或重复。默认禁用，划词极速时这两项默认均衡','优先选均衡或云端'],
                ['文档转换','扫描件、低质量文字层、特殊公式和跨栏书签可能失真','保留原文件，复核重要段落'],
                ['桌面划词','曾在 Word 普通拖选时未能稳定产生选区。其他选取方式有通过记录','必要时双击、三击或使用键盘选区'],
                ['运行条件','当前均衡档使用 CPU，GPU 未启用。未覆盖干净 Windows 虚拟机、其他系统和多台硬件','首次启动前确认系统依赖']
            ],true)),
        box(title('测试暂停点'),
            p('封存 92 组记录。此前论文批次按基础单价估算为 '+money(S.billing.usd)+'，不包含其他早期试验。真实账单以服务商为准。论文对比使用 OpenAI API，ChatGPT 订阅和 DeepSeek 没有参加此次实测。'),
            p('未补跑全部窗口组合、文件转换全量计时和新一轮翻译优化。此前的 537 词 CDC 固定原稿尚未取得，替代文本不能作为该回归样本的成绩。')));
}

function checks(){
    intro('06','文件与复核方法','交付文件使用原始 SHA-256。摘要可检测文件变化，不能替代 Windows 发布者签名。');
    main.append(box(title('交付清单'),
        table(['文件','大小','SHA-256'],[
           ...Object.values(F).map(f=>[f.name,sizeOf(f.bytes),node('code','beta-hash',f.sha256)]),
           ['QuickGloss-'+D.version+'-TestData.zip',sizeOf(D.archive.bytes),node('code','beta-hash',D.archive.sha256)]
        ],true),
        p('源码在临时目录中恢复同版资源、重新编译和打包。逐项比较 42 个文件，程序只忽略编译器产生的时间戳和模块标识等可变字段。实际下载请使用上表中的原始摘要。'),
        more('查看复建判定',code(D.rebuild.join('\n')))),
        box(title('离线复算'),
            p('在解压后的同版源码目录运行以下命令。测试包内含 '+num(D.archive.entries)+' 份记录和校验清单。无需登录或连接模型。'),
            code('python source/BetaReport.py --from-zip ..\\QuickGloss-'+D.version+'-TestData.zip --output ..\\replay'),
            p('reading/raw 存放模型原始返回，reading/inputs 按摘要组织送翻片段，邻段只保留摘要值。reading/ReadingCredits.json 和 ReadingPapers.json 记录原作者、来源及许可。beta 目录收录安装、配置、订阅模拟和窗口检查。'),
            p('QuickGloss 自有代码沿用 MITNC-1.0。第三方代码、词典、模型和数据保留原协议。独立 BabelDOC 适配脚本附 AGPL-3.0-only 许可及源码。请在公开发布前逐项核对许可和源码交付义务。')),
        box(title('检查记录'),table(['项目','检查数','时间（UTC）','用时'],
            Object.entries(Q).map(([k,v])=>[testsById[k],v.checks,v.utc.slice(0,19).replace('T',' '),ms(v.seconds*1000)]),true),
            hint('阅读库、阅读交互、窗口子集及跨页图注沿用此前实测，未增加翻译质量测试。窗口子集和图注各按一次整组统计。检查项可能交叉，请分项查看。'),
            ...Object.keys(Q).map(inspect)));
}
const pages=[['overview','验收概览',overview],['papers','论文对比',papers],['install','安装与回退',install],
             ['scope','正文与公式',scope],['limits','账号与限制',limits],['checks','文件与日志',checks]];
function route(){
    const [key,...args]=location.hash.slice(1).split('/');
    const [section,h,draw]=pages.find(x=>x[0]===key)||pages[0];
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
        document.title=h+' · QuickGloss '+D.version;
    }catch(err){
        main.dataset.page='error';
        main.append(notice('报告读取失败，请核对文件完整性。'),code(String(err)));
        throw err;
    }
    window.scrollTo(0,0);
    if(section==='papers'&&args.length){
        const view=document.getElementById('reader-study-examples');
        if(view)view.scrollIntoView({block:'start'});
    }
}
for(const [s,label] of pages)nav.append(link(label,s,''));
window.addEventListener('hashchange',route);
route();
})();
