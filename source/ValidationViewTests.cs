using System;
using System.Threading.Tasks;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace QuickGloss {
    // Exercise our generated offline report, never an existing browser or
    // desktop. The embedded browser is given an empty, private QA profile.
    internal static partial class Tests {
        static async Task StartWindow(CoreWebView2 core,WebView2 browser,Window window,string output) {
            browser.ZoomFactor=1.0;
            foreach(int width in new[]{1210,700,355}) {
                window.Width=width;
                await Task.Delay(175);
                string ok=await core.ExecuteScriptAsync(@"(()=>{
                    const all=s=>Array.from(document.querySelectorAll(s)),fit=()=>document.documentElement.scrollWidth<=innerWidth+1;
                    const keys=all('nav a').map(a=>a.hash.slice(1));
                    const expected=['install','options','files','topics','hashes'];
                    const guide=all('.files article code').map(e=>e.innerText);
                    return fit() && !all('script,iframe,form,img').length && guide.length===3 &&
                        ['-Compact.exe','-Upgrade.exe','-Windows.zip'].every(k=>guide.some(f=>f.endsWith(k))) &&
                        keys.every(k=>document.getElementById(k))&&expected.every(k=>keys.includes(k)) &&
                        all('.actions a').length===2 && all('a').every(a=>a.href.startsWith('file:')||
                            a.href.startsWith('https://github.com/ggml-org/llama.cpp/releases/download/')) &&
                        (!keys.includes('pdf')||all('#pdf tbody tr').length===6) &&
                        all('#hashes pre')[0].textContent.match(/[0-9a-f]{64}/g).length===6;
                })()");
                Check(ok=="true","start guide links, packages, local samples and width "+width);
                using(var data=File.Create(Path.Combine(output,"start-"+width+".png")))
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,data);
                Check(await core.ExecuteScriptAsync(@"(()=>{
                    const pane=document.querySelector('#hashes details');pane.open=true;
                    const ok=document.documentElement.scrollWidth<=innerWidth+1;
                    pane.open=false;return ok;
                })()")=="true","checksums fit at "+width);
            }
        }

        static async Task ReviewWindow(CoreWebView2 core,WebView2 browser,Window window,string output) {
            Func<string,Task<string>> evaluate=source=>core.ExecuteScriptAsync(@"(()=>{
                const e=id=>document.getElementById(id),rows=JSON.parse(e('results').textContent).entries,
                   view=()=>e('record').dataset.item,click=id=>e(id).click(),
                   set=(id,v)=>{e(id).value=v;e(id).dispatchEvent(new Event(id==='query'?'input':'change'));},
                   fits=()=>document.documentElement.scrollWidth<=innerWidth+1;
                "+source+"})()");
            Check(await evaluate(@"return rows.length===2278 &&view()==='medical-1-1'&&
                rows.every(r=>r.text&&r.reference&&r.mozilla&&r.hy3)&&!document.querySelector('a[href]');")=="true",
                "private QA corpus pairs without network links");
            foreach(int width in new[]{1152,620,348}) {
                browser.ZoomFactor=1;
                window.Width=width;
                await Task.Delay(175);
                Check(await evaluate(@"click('reset');click('next');const next=view()==='medical-1-2';
                    click('previous');const head=view()==='medical-1-1'&&e('previous').disabled;
                    set('direction','2');set('dataset','medical');set('query','#2');
                    const data=rows.find(x=>x.key==='medical'&&x.id===2&&x.d===2);
                    return next&&head&&view()==='medical-2-2'&&e('next').disabled&&e('previous').disabled&&
                        document.querySelector('.source').textContent===data.text&&data.text.includes('\u2029')&&fits();")=="true",
                    "paired source with embedded paragraph separator "+width);
                Check(await evaluate(@"set('query','__quickgloss_no_such_item__');
                    const none=!e('empty').hidden&&e('mark').disabled&&e('next').disabled&&e('record').childNodes.length===0;
                    click('reset');set('filter','echo');
                    const n=rows.filter(r=>r.hy3.echo?.some(Boolean)).length;
                    return none&&n>0&&e('position').textContent.endsWith('/ '+n)&&fits();")=="true",
                    "empty search, reset and instruction filter "+width);
                Check(await evaluate(@"set('query','#81');const r=rows.find(x=>x.key==='medical'&&x.id===81&&x.d===2);
                    click('mark');click('reset');set('filter','marked');const match=view()==='medical-2-81'&&e('next').disabled;
                    click('history');const visible=document.querySelectorAll('.history').length===2;
                    click('blind');const answers=()=>Array.from(document.querySelectorAll('.answer'),e=>e.textContent);
                    const order=answers(),hidden=e('history').disabled&&!document.querySelector('.model,.history,.flag,.prompts')&&
                        order.length===2&&order.includes(r.mozilla.answer)&&order.includes(r.hy3.answer)&&fits();
                    click('blind');const found=answers().every((a,i)=>a===order[i])&&!!document.querySelector('.history');
                    click('history');click('mark');return match&&visible&&hidden&&found&&!e('empty').hidden&&fits();")=="true",
                    "mark, conceal and reveal in place "+width);
                Check(await evaluate(@"click('reset');set('dataset','external');set('query','#1012');set('direction','2');
                    const f=rows.at(-1),ok=view()==='external-2-1012'&&
                        document.querySelector('.source').textContent===f.text&&document.querySelector('.meta').textContent===f.meta[0];
                    document.querySelectorAll('details').forEach(d=>d.open=true);const full=fits();
                    document.querySelectorAll('details').forEach(d=>d.open=false);
                    for(const k of ['numbers','flag','changed','carry']){
                        click('reset');set('filter',k);
                        const n=rows.filter(row=>[row.mozilla,row.hy3].some(x=>k==='flag'?x.error||x.review:x[k])).length;
                        if(!e('position').textContent.endsWith('/ '+n.toLocaleString('zh-CN')))return false;
                    }
                    return ok&&full&&fits();")=="true","metadata, traces and filter counts "+width);
                Check(await evaluate(@"click('reset');set('filter','trial');
                    const verify=()=>{const list=Array.from(document.querySelectorAll('.experiment'));
                        const r=rows.find(x=>[x.key,x.d,x.id].join('-')===view());
                        const logs=r.hy3.probes.flatMap(p=>p.requests);
                        return list.length===16&&list.every((e,i)=>e.querySelector('.translation').textContent===logs[i].raw&&
                            JSON.stringify(JSON.parse(e.querySelector('pre').textContent))===JSON.stringify(logs[i]));};
                    const first=view()==='medical-2-81'&&verify()&&fits();
                    click('next');const second=view()==='external-2-436'&&verify()&&fits()&&e('next').disabled;
                    click('blind');const blind=!document.querySelector('.experiment');
                    click('blind');click('reset');return first&&second&&blind;")=="true",
                    "both local diagnostic cases, 32 raw replies, inputs and blind mode "+width);
                Check(await evaluate(@"click('reset');set('dataset','medical');set('direction','2');set('query','#81');
                    const r=rows.find(x=>x.key==='medical'&&x.id===81&&x.d===2);
                    const card=Array.from(document.querySelectorAll('.compare section')).find(c=>c.querySelector('h2').textContent==='均衡');
                    return JSON.stringify(JSON.parse(card.querySelector('.model').textContent))===JSON.stringify(r.hy3.model_outputs)&&
                        JSON.stringify(JSON.parse(card.querySelector('.prompts').textContent))===JSON.stringify(r.hy3.prompts)&&fits();")=="true",
                    "unaltered model calls and parameters "+width);
                await Task.Delay(110);
                using(var data=File.Create(Path.Combine(output,"local-review-"+width+".png")))
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,data);
            }
        }

        static async Task BetaGuide(CoreWebView2 core,WebView2 browser,Window window,string output) {
            browser.ZoomFactor=1;
            foreach(int width in new[]{1230,680,340}) {
                window.Width=width;
                await Task.Delay(210);
                string ok=await core.ExecuteScriptAsync(@"(()=>{
                    const get=id=>document.getElementById(id);
                    const fits=()=>document.documentElement.scrollWidth<=innerWidth+1;
                    if(!get('packages')||!get('digests')||!fits())return false;
                    if(!get('compact').pathname.endsWith('-Windows-Compact.exe')||
                       !get('upgrade').pathname.endsWith('-Windows-Upgrade.exe')||
                       !get('portable').pathname.endsWith('-Windows.zip'))return false;
                    if(document.querySelectorAll('h1').length!==1||document.querySelectorAll('script').length||
                       document.querySelectorAll('nav a').length!==3||document.querySelectorAll('tbody tr').length!==6)return false;
                    get('digests').open=true;
                    const expanded=fits()&&[...document.querySelectorAll('td code')].every(e=>/^[0-9a-f]{64}$/.test(e.innerText));
                    get('digests').open=false;
                    return expanded;
                })()");
                Check(ok=="true","beta links, hashes and guide fit "+width);
                using(var data=File.Create(Path.Combine(output,"guide-"+width+".png")))
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,data);
            }
        }

        static int CheckValidationView() {
            QuietTests.Verify();
            string html=Path.GetFullPath(Environment.GetEnvironmentVariable("QG_TEST_REPORT"));
            bool beta=Path.GetFileName(html).StartsWith("QuickGloss-2.0.0-beta1-",StringComparison.Ordinal);
            bool guide=html.EndsWith("-Start.html",StringComparison.Ordinal);
            bool local=html.EndsWith("-LocalReview.html",StringComparison.Ordinal);
            if(!File.Exists(html) || (!local && !guide && !html.EndsWith("-Validation.html",StringComparison.Ordinal)) ||
                BabelRuntime.Digest(html)!=File.ReadAllText(html+".sha256").Split(' ')[0]) throw new InvalidDataException();
            string output=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"source","lib","140","report-preview");
            if(beta) output=Path.Combine(output,"beta1");
            Directory.CreateDirectory(output);
            int rc=1;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    ImportBrowser.PrepareLoader();
                    using(var browser=new WebView2()) {
                        browser.CreationProperties=new CoreWebView2CreationProperties {
                            UserDataFolder=ImportBrowser.BrowserFolder, IsInPrivateModeEnabled=true
                        };
                        var window=new Window {Width=1290,Height=940,WindowStyle=WindowStyle.None,ShowInTaskbar=false,
                            ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-8000,Top=50,Content=browser};
                        window.Show();
                        await browser.EnsureCoreWebView2Async();
                        var core=browser.CoreWebView2;
                        core.Settings.IsScriptEnabled=true;
                        core.Settings.IsWebMessageEnabled=false;
                        core.Settings.AreHostObjectsAllowed=false;
                        core.Settings.AreDevToolsEnabled=false;
                        int blocked=0;
                        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                        core.WebResourceRequested+=(s,e)=>{
                            if(e.Request.Uri.StartsWith("https:") || e.Request.Uri.StartsWith("http:")) {
                                blocked++;
                                e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(),403,"Blocked","Content-Type: text/plain");
                            }
                        };
                        core.NewWindowRequested+=(s,e)=>{e.Handled=true;};
                        var complete=new TaskCompletionSource<bool>();
                        core.NavigationCompleted+=(s,e)=>complete.TrySetResult(e.IsSuccess);
                        core.Navigate(new Uri(html).AbsoluteUri);
                        if(await Task.WhenAny(complete.Task,Task.Delay(30000))!=complete.Task || !complete.Task.Result) throw new TimeoutException("navigation");
                        await Task.Delay(450);
                        if(guide && beta) await BetaGuide(core,browser,window,output);
                        else if(guide) await StartWindow(core,browser,window,output);
                        else if(local) await ReviewWindow(core,browser,window,output);
                        else foreach(int width in new[]{1290,564,328,348}) {
                            browser.ZoomFactor=width==348?1.0:0.7;
                            window.Width=width;
                            await Task.Delay(180);
                            foreach(string section in beta ? new[]{"overview","papers","install","scope","limits","checks"} : new[]{"overview","papers","samples","experiments","review","external","speed","docs","stability","blind","checks"}) {
                                await core.ExecuteScriptAsync("document.querySelector('nav a[href=\"#"+section+"\"]').click()");
                                await Task.Delay(180);
                                string result=await core.ExecuteScriptAsync("document.querySelector('main').dataset.page");
                                if(result!="\""+section+"\"")
                                    throw new Exception("Failed section "+section+" "+await core.ExecuteScriptAsync("document.querySelector('main').innerText.slice(-320)"));
                                string bounds=await core.ExecuteScriptAsync("[innerWidth,document.documentElement.scrollWidth,document.querySelectorAll('h1').length,document.querySelectorAll('main section').length]");
                                Console.WriteLine("Viewport {0} {1}",section,bounds);
                                if(await core.ExecuteScriptAsync("document.documentElement.scrollWidth>innerWidth+1")=="true")
                                    Console.WriteLine("Overflow {0}",await core.ExecuteScriptAsync(@"[...document.querySelectorAll('main *')].filter(e=>e.getBoundingClientRect().right>innerWidth+1 && !e.closest('table,pre,.pdf-page')).map(e=>[e.tagName,e.id,e.className,e.closest('section')?.id,e.getBoundingClientRect().right]).slice(0,20)"));
                                Check(await core.ExecuteScriptAsync("document.documentElement.scrollWidth<=innerWidth+1&&document.querySelectorAll('h1').length===1&&document.querySelectorAll('main section').length>0")=="true",section+" fits "+width);
                                if(width==1290 || section=="overview" || section=="samples" || section=="papers" || section=="checks" || section=="docs") {
                                    using(var data=File.Create(Path.Combine(output,section+"-"+width+".png")))
                                        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,data);
                                }
                                if(beta && section!="papers"){
                                    string resultCheck=await core.ExecuteScriptAsync(@"(()=>{
                                        const main=document.querySelector('main');
                                        if(/undefined|NaN/.test(main.innerText))return false;
                                        if(main.dataset.page==='overview')return main.innerText.includes('880 / 880')&&main.innerText.includes('620 / 620');
                                        if(main.dataset.page==='install')return main.innerText.includes('preferences-v2.dat')&&main.innerText.includes('火车在早上');
                                        if(main.dataset.page==='scope')return main.querySelectorAll('section')[0].querySelector('tbody').rows.length===5&&main.innerText.includes('94.41%');
                                        if(main.dataset.page==='limits')return main.innerText.includes('Continue with ChatGPT')&&main.innerText.includes('47.8%');
                                        if(main.dataset.page==='checks')return main.querySelectorAll('.beta-hash').length===5;
                                        return false;
                                    })()");
                                    Check(resultCheck=="true",section+" beta evidence "+width);
                                    continue;
                                }
                                if(section=="papers") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
const $=k=>document.getElementById('paper-'+k), main=document.querySelector('main');
const choose=$('choose'), term=$('search'), count=$('count');
const change=(k,value)=>{const e=$(k);e.value=value;e.dispatchEvent(new Event(k==='search'?'input':'change'));};
if(!choose||choose.options.length!==220||$('publisher').options.length!==23)return false;
if(!main.innerText.includes('比例与对照组')||!main.innerText.includes('布局检查'))return false;
if(main.querySelectorAll('.paper-source').length!==2||main.querySelectorAll('.paper-output').length!==6)return false;
change('publisher','plos');
if(choose.options.length!==10||!count.innerText.includes('10 篇'))return false;
change('variant','site');
change('part','title');
const first=choose.value,old=main.querySelector('.paper-source').innerText;
const next=[...main.querySelectorAll('button')].find(b=>b.textContent==='下一篇');
next.click();
if(!first||choose.value===first||old===main.querySelector('.paper-source').innerText)return false;
change('search','absent-id-for-unit-test');
if(choose.options.length||main.querySelector('.paper-source'))return false;
change('search',first);
if(choose.options.length!==1||choose.value!==first)return false;
change('publisher','');change('search','');change('part','');change('engine','openai');change('filter','missing');
if(choose.options.length<1||!main.querySelector('#reader-study-examples').innerText.includes('未匹配到'))return false;
const view=main.querySelector('#reader-study-examples');
if(choose.value!=='PMC12809608'||!view.querySelector('.paper-note[data-issue=偏差]')||!view.innerText.includes('47.8%'))return false;
change('filter','marker');
if(!choose.options.length||![...choose.options].some(o=>o.value==='PMC12890503'))return false;
change('choose','PMC12890503');
if(!view.innerText.includes('VEVENT')||!view.innerText.includes('thromboinflammation'))return false;
change('filter','error');if(choose.options.length!==9)return false;
for(let i=0;i<9;++i){
  const id=choose.value;
  next.click();
  if(id===choose.value||!view.querySelector('.paper-note[data-issue=偏差]'))return false;
}
change('filter','comment');
if(choose.options.length!==63||main.querySelectorAll('#paper-review .review-table')[1].querySelectorAll('tbody tr').length!==29)return false;
change('engine','hy3');if(choose.options.length)return false;
change('engine','openai');change('filter','number');
if(!view.querySelector('details[open]')||!view.innerText.includes('原文中未匹配'))return false;
change('carrier','pdf');if(view.querySelector('[data-carrier=html][data-match=true]'))return false;
change('carrier','');change('filter','prevalence');if(choose.options.length!==11)return false;
change('filter','');change('variant','exposed');change('engine','');
const termChange=(id,value)=>{const el=document.getElementById('term-'+id);el.value=value;el.dispatchEvent(new Event('change'));};
const sent=document.getElementById('term-sentence');
if(!sent||sent.options.length!==38||main.querySelectorAll('#term-study .term-output').length!==2)return false;
termChange('filter','outside');if(sent.options.length!==14)return false;
termChange('pool','paper');if(sent.options.length!==11)return false;
termChange('tier','mozilla');termChange('filter','disease');if(sent.options.length!==10)return false;
termChange('filter','');if(sent.options.length!==45)return false;
termChange('tier','hy3');termChange('pool','control');
const section=document.getElementById('term-supplement');
if(!section||section.querySelectorAll('tbody tr').length!==24)return false;
section.closest('details').open=true;
termChange('topic','staging');
if(section.querySelectorAll('tbody tr').length!==18||!section.innerText.includes('TNM'))return false;
termChange('tier','mozilla');termChange('topic','qual');
if(section.querySelectorAll('tbody tr').length!==24||!section.innerText.includes('性骚扰')||
    document.documentElement.scrollWidth>innerWidth+1)return false;
section.closest('details').open=false;
termChange('tier','hy3');
if(main.querySelectorAll('#paper-profiles table')[0].querySelectorAll('tbody tr').length!==3)return false;
return choose.options.length===220&&document.documentElement.scrollWidth<=innerWidth+1;
})()")=="true","paper comparison: all publishers, both sources, real outputs, missing rates and filters at "+width);
                                }
                                if(section=="docs") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.getElementById('paired-pages'),[sample,zoom,left,right]=p.querySelectorAll('select');
                                        if(sample.options.length!==5||left.options.length!==4||right.value!=='docshy')return false;
                                        const change=(e,v)=>{e.value=v;e.dispatchEvent(new Event('change'));};
                                        for(const [i,size] of [4,2,3,2,2].entries()){
                                            change(sample,i);
                                            if(left.options.length!==size||right.options.length!==size)return false;
                                        }
                                        change(sample,0);change(right,'docslive');change(left,'docs');change(zoom,'3');
                                        const pane=p.querySelector('.pdf-viewport');pane.scrollTop=94;pane.scrollLeft=114;
                                        return document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","five sample pages and only available engines at "+width);
                                    await Task.Delay(190);
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.getElementById('paired-pages'),[a,b]=p.querySelectorAll('.pdf-viewport');
                                        const ok=[...p.querySelectorAll('img')].every(i=>i.complete&&i.naturalWidth>1000) &&
                                            b.scrollTop>80&&b.scrollLeft>95&&Math.abs(a.scrollLeft-b.scrollLeft)<2&&Math.abs(a.scrollTop-b.scrollTop)<2;
                                        p.querySelector('button').click();
                                        return ok&&a.scrollLeft===0&&b.scrollTop===0&&p.querySelector('select').value==='0';
                                    })()")=="true","synced page comparison scrolls and resets at "+width);
                                }
                                if(section=="checks") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.getElementById('app-windows'),tabs=p.querySelectorAll('.walk-picks button');
                                        const snapshots=new Set();
                                        for(const tab of tabs){
                                            tab.click();const img=p.querySelector('img');
                                            if(!img.alt.includes(tab.textContent)||!img.src.startsWith('data:image/png;base64,'))return false;
                                            snapshots.add(img.src);
                                        }
                                        return snapshots.size===9&&p.querySelectorAll('button[aria-pressed=true]').length===1;
                                    })()")=="true","nine WPF fixtures in the local gallery");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.getElementById('desktop-trials');
                                        if(!panel)return false;
                                        const rows=Array.from(panel.querySelectorAll('tbody tr'));
                                        const proof=JSON.parse(panel.querySelector('pre').textContent);
                                        const previous=panel.querySelector('details');
                                        previous.open=true;
                                        const clear=rows.filter(t=>t.cells[7].textContent==='分离'&&t.cells[8].textContent==='分离');
                                        const complete=rows.length===proof.sessions.reduce((n,x)=>n+x.total,0) &&
                                               rows.filter(t=>t.cells[4].textContent==='手动复制＋回调'&&t.cells[6].textContent==='匹配').length===3 &&
                                               rows.some(t=>t.cells[1].textContent==='Word'&&t.cells[2].textContent==='单击'&&t.cells[5].textContent==='次句 · 37') &&
                                               rows.filter(t=>t.cells[1].textContent==='Chrome'&&t.cells[7].textContent==='相交').length===2 &&
                                               ['Chrome','Word','Acrobat'].every(host=>clear.filter(t=>t.cells[1].textContent===host).length>=3) &&
                                               document.documentElement.scrollWidth<=innerWidth+1 &&
                                               rows.filter(t=>t.cells[4].textContent==='测试回调').length>=3 &&
                                               rows.some(t=>t.cells[5].textContent==='未识别 · 37'&&t.cells[6].textContent==='未匹配') &&
                                               rows.some(t=>t.cells[4].textContent==='直接触发'&&t.cells[6].textContent==='匹配') &&
                                               rows.some(t=>t.cells[3].textContent==='未记录'&&t.cells[6].textContent==='未完成');
                                        previous.open=false;
                                        return complete;
                                    })()")=="true","desktop gestures, callbacks, PDF copy, icon overlap and incomplete selections");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.getElementById('rights');if(!p||p.querySelectorAll('details').length!==8)return false;const d=p.querySelector('details');d.open=true;const ok=p.textContent.includes('MITNC-1.0')&&p.textContent.includes('BioWMT')&&p.textContent.includes('ECDICT')&&p.textContent.includes('FLORES')&&document.documentElement.scrollWidth<=innerWidth+1;d.open=false;return ok;})()")=="true","standalone report license and corpus notices");
                                    await Task.Delay(150);
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('#app-windows img').naturalWidth>500&&document.documentElement.scrollWidth<=innerWidth+1")=="true","selected screenshot fits "+width);
                                }
                                if(section=="samples") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{let q=document.querySelector('input[type=search]');q.value='q16';q.dispatchEvent(new Event('input'));return document.querySelector('.count').textContent.includes('1 / 1') && document.querySelectorAll('.compare .answer').length===2;})()")=="true","paired result search");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
    const menu=document.getElementById('sample-filter'),query=document.querySelector('input[type=search]');
    const set=(el,val)=>{el.value=val;el.dispatchEvent(new Event('input'));};
    const count=()=>document.querySelector('.count').textContent;
    set(query,'');set(menu,'cloud');
    if(count()!=='1 / 110'||!document.querySelector('#cloud-sample')?.open)return false;
    const proof=document.getElementById('cloud-audit');
    if(!proof||proof.querySelectorAll('tbody tr').length!==3||!proof.textContent.includes('289'))return false;
    proof.open=true;
    set(menu,'deviation');
    if(count()!=='1 / 4')return false;
    set(query,'v02');
    const notes=document.getElementById('cloud-sample');
    if(!notes?.open||!notes.textContent.includes('年龄')||Array.from(notes.querySelectorAll('.tag')).filter(t=>t.textContent==='AI · 偏差').length!==6)return false;
    if(document.documentElement.scrollWidth>innerWidth+1)return false;
    set(query,'');
    set(menu,'styles');
    if(count()!=='1 / 18')return false;
    const data=JSON.parse(document.getElementById('results').textContent).raw;
    for(const id of ['v03','v12']){
        set(query,id);
        const rows=data['cloud-oa-holdout'].filter(r=>r.id===id);
        const matches=Array.from(document.querySelectorAll('#cloud-sample .cloud-answers:first-of-type .answer'));
        const local=Array.from(document.querySelectorAll('.compare .answer'));
        if(count()!=='1 / 1'||matches.length!==2||local.length!==2)return false;
        if(!['literal','natural'].every(v=>matches.some(a=>a.textContent===rows.find(r=>r.variant===v).raw)))return false;
        if(!local.every(a=>data.accuracy.some(r=>r.id===id&&a.textContent===r.answer)))return false;
        if(document.documentElement.scrollWidth>innerWidth+1)return false;
    }
    set(query,'q16');
    if(count()!=='0 / 0'||document.querySelector('#cloud-sample'))return false;
    set(menu,'');
    return count()==='1 / 1'&&!document.querySelector('#cloud-sample');
})()")=="true","local and OpenAI source pairing, both styles in raw records and empty results at "+width);
                                }
                                if(section=="experiments") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.getElementById('hy-parameters');
                                        if(!p||p.dataset.valid!=='true'||Number(p.dataset.count)<174)return false;
                                        const entries=Array.from(p.querySelectorAll('tbody tr'));
                                        const shown=entries.map(t=>Number(t.cells[1].textContent)).reduce((a,b)=>a+b,0);
                                        const logs=p.querySelector('pre').textContent.split('\n');
                                        return entries.map(t=>t.cells[0].textContent).join(',')==='0,0.2,0.7'&&
                                            shown===Number(p.dataset.count)&&logs.length===shown+1&&logs[0].includes('max_tokens');
                                    })()")=="true","application sampling settings align with the raw request list");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{let sel=document.querySelector('select');sel.selectedIndex=2;sel.dispatchEvent(new Event('change'));return document.querySelectorAll('main .answer').length>1;})()")=="true","change prompt experiment");
                                }
                                if(section=="review")
                                    Check(await core.ExecuteScriptAsync(@"(()=>{let q=document.querySelector('input[type=search]');q.value='u11';q.dispatchEvent(new Event('input'));return document.querySelector('.count').textContent.includes('1 / 1') && document.querySelector('.note').textContent.length>8 && document.querySelectorAll('main .answer').length===2;})()")=="true","semantic review filters and pairs");
                                if(section=="stability") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const node=document.getElementById('interrupted');
                                        if(!node||!node.textContent.includes('未通过'))return false;
                                        const v=JSON.parse(node.querySelector('pre').textContent);
                                        return v.calls<v.minimum&&v.gap>1200000&&v.code!==0&&v.events.length>=2;
                                    })()")=="true","standby-affected trial is separate from completed checks");
                                }
                                if(section=="speed") {
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('#card-timing tbody tr').length===2 && document.querySelector('#card-timing').textContent.includes('离屏布局')")=="true","word lookup and WPF card timings distinguished");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#index-timing');if(!p)return document.querySelector('main').textContent.includes('内部预览');const more=p.querySelector('details');if(!more)return false;more.open=true;const ok=p.querySelectorAll('tbody tr').length===9&&p.textContent.includes('8,200')&&p.textContent.includes('仅扩展可查')&&p.textContent.includes('512')&&document.documentElement.scrollWidth<=innerWidth+1;more.open=false;return ok;})()")=="true","all lookup cohorts, paired table and index timing controls");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#word-forms');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const pick=panel.querySelector('#forms-topic'),d=panel.querySelector('details');
                                        if(!pick||!d||pick.options.length!==5)return false;
                                        d.open=true;
                                        const expected={uppercase:49,restricted:31,quick:20,irregular:40,verbs:30};
                                        for(const k in expected){
                                            pick.value=k;pick.dispatchEvent(new Event('change'));
                                            if(d.querySelectorAll('tbody tr').length!==expected[k]||document.documentElement.scrollWidth>innerWidth+1)return false;
                                        }
                                        d.open=false;
                                        return true;
                                    })()")=="true","word variants and protected controls across three tiers");
                                }
                                if(section=="speed")
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('#reopen-latency tbody tr').length===18")=="true","reader cache median and all fifteen reopen timings");
                                if(section=="speed")
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('均衡连续翻译的内存变化') && (document.querySelectorAll('main .chart svg').length===2 || document.querySelector('main').textContent.includes('内部预览'))")=="true","local worker memory summary and aligned samples");
                                if(section=="speed")
                                    Check(await core.ExecuteScriptAsync(@"(document.querySelector('main').textContent.includes('内部预览') && !document.querySelector('#compatible-session')) || (document.querySelectorAll('#compatible-session tbody tr').length===3 && document.querySelector('#compatible-session details').textContent.includes('first_ms'))")=="true","custom chat completion stream results are separate from paid API usage");
                                    Check(await core.ExecuteScriptAsync(@"!document.querySelector('#compatible-session') || (document.querySelectorAll('#compatible-directions table:first-of-type tbody tr').length>=4 && document.querySelectorAll('#compatible-directions details table tbody tr').length===36 && document.querySelector('#compatible-directions').textContent.includes('14049'))")=="true","paired compatible direction controls and all raw responses");
                                if(section=="speed")
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('内部预览') || (document.querySelectorAll('#fixed-repeats tbody tr').length===4 && document.querySelector('#fixed-repeats').textContent.includes('Replay537.py'))")=="true","single and repeated warm passage timings in a separate display");
                                if(section=="external")
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('4,048') && document.querySelectorAll('main .bar').length===4 || document.querySelector('main').textContent.includes('本轮仍在运行') && document.querySelector('main').textContent.includes('内部预览')")=="true","public paired comparison or explicitly pending preview");
                                if(section=="docs")
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('#page-audit tbody tr').length>=13 && document.querySelector('main').textContent.includes('72 dpi')")=="true","per-page bilingual raster and OCR comparisons");
                                if(section=="docs")
                                {
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('内部预览') || (document.querySelectorAll('#decimal-page tbody tr').length===4 && document.querySelector('#decimal-page').textContent.includes('0.0081'))")=="true","split decimals on final exported pages");
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('内部预览') || (document.querySelectorAll('#layout-tokens tbody tr').length===4 && document.querySelector('#layout-tokens').textContent.includes('480'))")=="true","formula token order and decimal adjacency audit");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{if(document.querySelector('main').textContent.includes('内部预览'))return true;const panel=document.getElementById('printed-references');if(!panel)return false;const t=panel.querySelectorAll('table');return document.querySelectorAll('#reference-letters tbody tr').length===5&&t.length===2&&t[0].querySelectorAll('tbody tr').length===8&&t[1].querySelectorAll('tbody tr').length===10&&panel.textContent.includes('29 / 29');})()")=="true","four pairs of exported identifier checks and additional reference pages");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.getElementById('layout-timing');
                                        if(!p)return document.querySelector('main').textContent.includes('内部预览');
                                        const more=p.querySelector('details');more.open=true;
                                        const ok=Array.from(p.querySelectorAll('table')).map(t=>t.querySelectorAll('tbody tr').length).join(',')==='4,9,9'&&
                                            p.textContent.includes('44 / 44')&&p.textContent.includes('647 个区域')&&
                                            document.documentElement.scrollWidth<=innerWidth+1;
                                        more.open=false;return ok;
                                    })()")=="true","bounded PDF layout and full ordered detection comparison");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const panel=document.querySelector('#wordbreaks');if(!panel)return document.querySelector('main').textContent.includes('内部预览');const t=panel.textContent;return panel.querySelectorAll('tbody tr').length===4&&t.includes('5,672')&&t.includes('207 / 207')&&t.includes('2,144 / 2,144')&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","controlled word breaks, true compounds, unchanged prose");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const panel=document.querySelector('#fragment-checks');if(!panel)return document.querySelector('main').textContent.includes('内部预览');const t=Array.from(panel.querySelectorAll('details'));if(t.length!==4)return false;t[2].open=true;const ok=t.every(x=>x.querySelectorAll('tbody tr').length===24)&&panel.textContent.includes('代号推理次数')&&document.documentElement.scrollWidth<=innerWidth+1;t[2].open=false;return ok;})()")=="true","two engines and all heading and code controls");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.getElementById('formula-context');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const menu=k=>panel.querySelector('#flow-'+k);
                                        const change=(k,v)=>{menu(k).value=v;menu(k).dispatchEvent(new Event('change'));};
                                        const answers=()=>Array.from(panel.querySelectorAll('.compare .answer')).map(a=>a.textContent);
                                        for(const [k,n]of [['control',12],['context',24],['independent',24]]){
                                            change('batch',k);
                                            if(menu('case').options.length!==n||answers().length!==2)return false;
                                        }
                                        change('case','V12');
                                        if(!answers()[1].includes('{v1}')||!answers()[1].includes('29')||!answers()[1].includes('17'))return false;
                                        change('filter','extra');
                                        if(!menu('case').options.length||!panel.textContent.includes('省略号'))return false;
                                        change('batch','context');
                                        if(!menu('case').disabled||answers().length)return false;
                                        change('filter','all');
                                        change('filter','revised');
                                        if(!menu('case').options.length||menu('case').value!=='C12'||
                                           !answers()[1].includes('均值')||!panel.querySelector('.review-note'))return false;
                                        change('filter','check');
                                        if(!menu('case').options.length)return false;
                                        change('filter','all');change('case','C04');
                                        const x=answers();
                                        return x[0].includes('…')&&x[1].includes('平方根')&&!x[1].includes('QZA')&&
                                            document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","formula context options, count alignment, fallback warning and empty filter");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.getElementById('address-context');
                                        if(!panel)return false;
                                        const get=k=>panel.querySelector('#address-'+k);
                                        const change=(k,v)=>{get(k).value=v;get(k).dispatchEvent(new Event('change'));};
                                        const answers=()=>Array.from(panel.querySelectorAll('.compare .answer')).map(a=>a.textContent);
                                        if(get('case').options.length!==24||panel.querySelectorAll('tbody tr').length!==6)return false;
                                        change('engine','hy3');change('filter','lost');
                                        if(get('case').options.length!==7)return false;
                                        change('case','hy3-L02');
                                        if(answers().length!==2||!answers()[1].includes('/papers/{v4}/tables/{v5}?lang=en')||
                                           answers()[0].includes('/papers/{v4}/tables/{v5}?lang=en'))return false;
                                        change('set','suffix');change('case','mozilla-L15');
                                        if(!answers()[1].includes('.tif')||!answers()[1].includes('图表')||
                                           !panel.querySelector('.review-note').textContent.includes('剧情'))return false;
                                        change('set','math');change('case','hy3-S01');
                                        if(!get('engine').disabled||!answers()[1].includes('符号'))return false;
                                        change('set','control');change('filter','problem');
                                        if(!get('case').disabled||answers().length)return false;
                                        change('filter','all');
                                        if(get('case').options.length!==12||answers()[0]!==answers()[1])return false;
                                        change('set','address');change('engine','mozilla');change('filter','lost');
                                        const valid=get('case').options.length===4 && panel.querySelectorAll('.compare pre').length===2;
                                        change('set','address');
                                        return valid&&document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","file types, URL paths, ordinary senses and raw local replies");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.getElementById('notation-panel');
                                        if(!panel)return false;
                                        const get=k=>panel.querySelector('#notation-'+k);
                                        const change=(k,v)=>{const el=get(k);el.value=v;el.dispatchEvent(new Event('change'));};
                                        for(const [g,n,e] of [['d',48,21],['p',48,19],['q',24,10]]){
                                            change('group',g);
                                            if(get('entry').options.length!==n)return false;
                                            change('rule','flag');
                                            if(get('entry').options.length!==e)return false;
                                            change('rule','all');
                                        }
                                        if(!panel.textContent.includes('30s')||!panel.textContent.includes('漏报'))return false;
                                        const papers=panel.querySelector('details');
                                        papers.open=true;
                                        const ok=papers.querySelectorAll('tbody tr').length===12&&panel.textContent.includes('2,526')&&
                                            document.documentElement.scrollWidth<=innerWidth+1;
                                        papers.open=false;change('group','p');return ok;
                                    })()")=="true","date and duration controls, missed units and fixed document warning comparisons");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const select=k=>document.getElementById('marker-'+k);
                                        const detail=select('example');
                                        if(!detail||select('case').options.length!==16||select('prefix').options.length!==8)return false;
                                        const area=detail.closest('details');area.open=true;
                                        const change=(k,v)=>{const el=select(k);el.value=v;el.dispatchEvent(new Event('change'));};
                                        const check=q=>detail.lastElementChild.lastElementChild.textContent.includes(q);
                                        let ok=check('73% → 37%');
                                        change('prefix','160');change('case','abbr');ok=ok&&check('161 项')&&check('ABC → XYZ');
                                        change('case','order');ok=ok&&check('顺序')&&document.documentElement.scrollWidth<=innerWidth+1;
                                        change('case','url');ok=ok&&check('网址')&&!check('private')&&!check('example.org');
                                        change('case','same');ok=ok&&check('无提醒');
                                        change('prefix','13');change('case','amount');area.open=false;return ok;
                                    })()")=="true","review first differing markers, matching controls and hidden URL parameters");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const extra=document.querySelector('#form-checks');if(!extra||!document.querySelector('#text-layer'))return false;extra.querySelector('details').open=true;return extra.querySelectorAll('a[href^=""https://patents.google.com/""]').length===16&&extra.querySelectorAll('tbody tr').length===19&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","additional patent form routing and numerical layer checks");
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('main a[href^=""https://patents.google.com/""]').length===18 && document.querySelector('main').textContent.includes('附图无擦除') || document.querySelector('main').textContent.includes('内部预览') && document.querySelectorAll('main a[href^=""https://patents.google.com/""]').length===16")=="true","two public patents and additional routing controls");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#publication-codes');if(!p)return document.querySelector('main').textContent.includes('内部预览');return p.querySelectorAll('tbody tr').length===4&&p.textContent.includes('双语右页')&&p.textContent.includes('3 → 3 / 3')&&(p.textContent.includes('0 → 3 / 3')||document.querySelector('main').textContent.includes('内部预览'));})()")=="true","patent body page identifiers and right half of the bilingual PDF");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.querySelector('#pdf-navigation');
                                        if(!p)return document.querySelector('main').textContent.includes('内部预览');
                                        const rows=p.querySelectorAll('tbody tr'),d=p.querySelectorAll('details');
                                        if(rows.length!==16||d.length!==3||!p.textContent.includes('562 / 562')||!p.textContent.includes('45 / 45'))return false;
                                        d.forEach(t=>t.open=true);
                                        const ok=p.textContent.includes('63 个链接')&&p.textContent.includes('15 个书签')&&
                                            p.textContent.includes('160 页')&&p.textContent.includes('15 组保护检查')&&p.textContent.includes('1,3')&&document.documentElement.scrollWidth<=innerWidth+1;
                                        d.forEach(t=>t.open=false);return ok;
                                    })()")=="true","PDF selected-page destinations, link counts and layout invariance");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const p=document.querySelector('#numeric-symbols');
                                        if(!p)return document.querySelector('main').textContent.includes('内部预览');
                                        const group=p.querySelector('#symbol-group'),engine=p.querySelector('#symbol-engine');
                                        const pick=(el,v)=>{el.value=v;el.dispatchEvent(new Event('change'));};
                                        const d=p.querySelectorAll('details'),cases=d[2];
                                        const visible=()=>document.documentElement.scrollWidth<=innerWidth+1;
                                        if(!p.textContent.includes('9 / 9')||!p.textContent.includes('3 / 3')||d.length!==4)return false;
                                        const inspect=n=>cases.querySelectorAll('tbody tr').length===n&&visible();
                                        d.forEach(x=>x.open=true);
                                        let ok=inspect(48)&&cases.textContent.includes('1¼');
                                        pick(group,'units');ok=ok&&inspect(24)&&cases.textContent.includes('发布者');
                                        pick(engine,'mozilla');pick(group,'replication');ok=ok&&inspect(24)&&cases.textContent.includes('6.4 mm³');
                                        pick(group,'initial');pick(engine,'hy3');d.forEach(x=>x.open=false);return ok;
                                    })()")=="true","PDF numeric symbols, unit comparisons and selectable examples");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#scan-copy');if(!p)return document.querySelector('main').textContent.includes('内部预览');const rows=Array.from(p.querySelectorAll('tbody tr'));return rows.length===8&&rows.filter(r=>r.textContent.includes('172 / 172')).length===4&&rows.every(r=>r.textContent.includes('3 页一致'))&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","scan copy order, visual equivalence and unaffected control");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#formula-labels');if(!p)return document.querySelector('main').textContent.includes('内部预览');return p.querySelectorAll('tbody tr').length===2&&p.textContent.includes('NF-κB')&&(p.textContent.includes('181 / 181')&&p.textContent.includes('6 / 6')&&p.textContent.includes('58 / 58')||document.querySelector('main').textContent.includes('内部预览'))&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","measure alphabetic labels before drawing and in both PDF outputs");
                                }
                                if(section=="checks") {
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('#wrap-trials tbody tr').length===11 && document.querySelector('main').textContent.includes('232 个文件') && document.querySelector('main').textContent.includes('联网批次')")=="true","real wrap probes and offline installation summary");
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('内部预览') || [...document.querySelectorAll('main details')].some(n=>n.textContent.includes('从三种安装结果运行内置翻译引擎') && n.textContent.includes('Tomorrow') && n.textContent.includes('火车'))")=="true","shipped Mozilla worker responses from all three installs");
                                }
                                if(section=="external") {
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('#clinical-pairs tbody tr').length===6 || !document.getElementById('clinical-pairs') && document.querySelector('main').textContent.includes('内部预览')")=="true","clinical pair scores or incomplete preview");
                                    Check(await core.ExecuteScriptAsync(@"document.querySelector('main').textContent.includes('内部预览') || (document.querySelectorAll('#clinical-repeat tbody tr').length===4 && document.querySelector('#clinical-repeat').textContent.includes('508'))")=="true","repeat clinical pairs and compare all four groups");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#paired-reading');if(!p)return document.querySelector('main').textContent.includes('内部预览');const q=p.querySelectorAll('details');q[1].open=true;const ok=p.querySelectorAll('tbody tr').length===72&&q[1].querySelectorAll('tbody tr').length===64&&p.textContent.includes('单次 AI 评读')&&document.documentElement.scrollWidth<=innerWidth+1;q[1].open=false;return ok;})()")=="true","show all sixty-four blinded assessments and four groups");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#mmwr-tests');return !!p&&p.querySelectorAll('tbody tr').length===20&&p.textContent.includes('引文调整前')&&p.textContent.includes('前次复测')&&p.textContent.includes('本轮复测')&&p.querySelectorAll('a[href^=""https://www.cdc.gov/""]').length===2&&p.textContent.includes('零温度');})()")=="true","two CDC passages, four measurements and four prompt variants");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#specialty');if(!p)return document.querySelector('main').textContent.includes('内部预览');const [filter,choice]=p.querySelectorAll('select');if(choice.options.length!==192||choice.value!=='D03'||!p.querySelector('.subbox').textContent.includes('口腔科'))return false;function choose(k){filter.value=k;filter.dispatchEvent(new Event('change'));return choice.options.length;}const correct=choose('instruction')===8&&choice.value==='Z41'&&choose('control')===48&&choose('count')===48&&choose('test')===48;choice.value='T15';choice.dispatchEvent(new Event('change'));const text=p.querySelector('.subbox').textContent;return correct&&text.includes('两名妇科医生')&&p.querySelectorAll('tbody tr').length===9&&choose('')===192&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","navigate terminology trials, ordinary controls and instruction-bearing source text");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#passage-review');if(!p)return false;const [m,q]=p.querySelectorAll('select'),choose=(x,i)=>{x.selectedIndex=i;x.dispatchEvent(new Event('change'));};if(m.options.length!==4||q.options.length!==25||p.querySelectorAll('tbody tr').length!==3||p.querySelectorAll('.answer').length!==2)return false;choose(q,6);const a=p.querySelectorAll('.answer');if(!a[0].textContent.includes('应考虑')||!a[1].textContent.includes('症状')||!a[1].textContent.includes('识别'))return false;choose(m,2);const ok=q.options.length===3&&p.querySelector('.wrap').textContent.includes('未显著');choose(q,2);const last=p.querySelector('.wrap').textContent.includes('40804514')&&p.querySelectorAll('.answer').length===0;choose(m,1);const second=q.options.length===23;choose(m,0);return ok&&last&&second&&q.options.length===25&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","check paragraph alignment and filter semantic concerns for both engines");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#logic-pairs'),q=p.querySelector('select');q.selectedIndex=11;q.dispatchEvent(new Event('change'));return q.options.length===15&&p.querySelector('.count').textContent.includes('12 / 15')&&p.querySelectorAll('.answer').length===8&&p.textContent.includes('失访')&&p.textContent.includes('lost access');})()")=="true","logic contrast selector displays both directions and earlier failures");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#quantitative'),q=p.querySelector('select');q.selectedIndex=31;q.dispatchEvent(new Event('change'));return q.options.length===32&&p.querySelector('.count').textContent.includes('32 / 32')&&p.querySelectorAll('.answer').length===4&&p.textContent.includes('万元');})()")=="true","compare dense text to its first independent run");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#amounts'),q=p.querySelector('select');q.selectedIndex=21;q.dispatchEvent(new Event('change'));return q.options.length===32&&p.querySelectorAll('.answer').length===6&&p.textContent.includes('-1,500,000')&&p.textContent.includes('−0.015 million')&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","negative amount and failed first attempt remain visible in validation");
                                }
                                if(section=="external") {
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const p=document.querySelector('#journal-abstracts');if(!p)return document.querySelector('main').textContent.includes('内部预览');p.querySelectorAll('details').forEach(t=>t.open=true);return p.querySelectorAll('details').length===8&&p.textContent.includes('重跑 12 份摘要')&&p.querySelectorAll('a[href^=""https://pubmed.ncbi.nlm.nih.gov/""]').length===6&&p.querySelectorAll('tbody tr').length===44&&document.documentElement.scrollWidth<=innerWidth+1;})()")=="true","journal cases show links, assessments and timings");
                                    Check(await core.ExecuteScriptAsync(@"document.querySelectorAll('#dictionary-replay tbody tr').length===4 && document.querySelector('#dictionary-replay').textContent.includes('体重减轻')")=="true","original journal result and dictionary replay shown separately");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const s=document.getElementById('procedure-tests'),e=document.getElementById('procedure-switch');
                                        if(!s||!e)return document.querySelector('main').textContent.includes('内部预览');
                                        e.value='PC12';e.dispatchEvent(new Event('change'));
                                        if(!s.textContent.includes('camera captured')||!s.textContent.includes('保持原输出'))return false;
                                        e.value='PD05';e.dispatchEvent(new Event('change'));
                                        return e.options.length===48 && s.querySelectorAll('tbody tr').length===4 &&
                                            s.querySelectorAll('.two details').length===2 && s.textContent.includes('gastrectomy');
                                    })()")=="true","compare 48 procedure checks, controls and original responses");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#statistical-comparison');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const by=id=>panel.querySelector('#stat-'+id);
                                        const change=(id,value)=>{const item=by(id);item.value=value;item.dispatchEvent(new Event('change'));};
                                        if(by('set').value!=='validation'||by('example').options.length!==48)return false;
                                        for(const part of ['development','validation']){
                                            change('set',part);
                                            let total=0;
                                            for(const topic of Array.from(by('topic').options).slice(1)){
                                                change('topic',topic.value);
                                                const examples=by('example').options;
                                                if(!examples.length||!examples[0].value.startsWith(part==='validation'?'V':'D'))return false;
                                                total+=examples.length;
                                                change('example',examples[examples.length-1].value);
                                                if(panel.querySelectorAll('tbody tr').length!==2||panel.querySelectorAll('details').length!==4)return false;
                                            }
                                            if(total!==48)return false;
                                            change('topic','all');
                                            for(const mode of ['loss','change','check','all'])change('result',mode);
                                        }
                                        const details=panel.querySelector('details');
                                        details.open=true;
                                        const ok=panel.textContent.includes('模型回复')&&by('example').options.length===48&&document.documentElement.scrollWidth<=innerWidth+1;
                                        details.open=false;
                                        return ok;
                                    })()")=="true","filter all statistical topics and inspect exact model requests");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#statistical-followup');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const get=id=>panel.querySelector('#stat2-'+id);
                                        const edit=(id,v)=>{const t=get(id);t.value=v;t.dispatchEvent(new Event('change'));};
                                        if(get('set').value!=='transfer'||get('example').options.length!==80)return false;
                                        for(const [split,key,total,topics] of [['validation','V',48,6],['development','D',48,6],['transfer','N',80,4]]){
                                            edit('set',split);
                                            const all=get('example').options;
                                            if(get('topic').options.length!==topics+1||all.length!==total||!all[0].value.startsWith(key))return false;
                                            let count=0;
                                            for(const c of Array.from(get('topic').options).slice(1)){
                                                edit('topic',c.value);
                                                const samples=get('example').options;
                                                count+=samples.length;
                                                if(split==='transfer'&&samples.length!==20)return false;
                                                edit('example',samples[samples.length-1].value);
                                                if(panel.querySelectorAll('details').length!==4||!panel.textContent.includes('模型回复'))return false;
                                            }
                                            if(count!==total)return false;
                                            edit('topic','all');
                                            for(const mode of ['loss','change','check','all'])edit('result',mode);
                                        }
                                        return get('example').options.length===80&&document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","follow-up comparison separates the unseen set and two reused groups");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#contextual-comparison');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const get=id=>panel.querySelector('#stat3-'+id);
                                        const edit=(id,v)=>{const item=get(id);item.value=v;item.dispatchEvent(new Event('change'));};
                                        for(const [sample,total] of [['fields',64],['transfer',80],['development',48],['validation',48]]){
                                            edit('set',sample);
                                            const ids=get('example').options;
                                            if(ids.length!==total)return false;
                                            edit('example',ids[total-1].value);
                                            if(panel.querySelectorAll('details').length!==4||!panel.textContent.includes('模型回复'))return false;
                                            if(sample==='fields'){
                                                for(const c of Array.from(get('topic').options).slice(1)){
                                                    edit('topic',c.value);
                                                    if(get('example').options.length!==16)return false;
                                                }
                                            }
                                            edit('topic','all');
                                            for(const status of ['loss','change','check','all'])edit('result',status);
                                            if(get('example').options.length!==total||document.documentElement.scrollWidth>innerWidth+1)return false;
                                        }
                                        return true;
                                    })()")=="true","contextual studies separate all four sample groups");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#subject-comparison');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const get=id=>panel.querySelector('#stat4-'+id);
                                        const edit=(id,v)=>{const item=get(id);item.value=v;item.dispatchEvent(new Event('change'));};
                                        for(const [sample,total] of [['subjects',32],['fields',64],['transfer',80],['development',48],['validation',48]]){
                                            edit('set',sample);
                                            const ids=get('example').options;
                                            if(ids.length!==total)return false;
                                            edit('example',ids[total-1].value);
                                            if(panel.querySelectorAll('details').length!==6||!panel.textContent.includes('修订复测'))return false;
                                            for(const status of ['loss','change','check','all'])edit('result',status);
                                            if(get('example').options.length!==total||document.documentElement.scrollWidth>innerWidth+1)return false;
                                        }
                                        return true;
                                    })()")=="true","loss of subject tests contain three steps and raw requests for both engines");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#format-compare');
                                        if(!panel)return document.querySelector('main').textContent.includes('内部预览');
                                        const get=id=>panel.querySelector('#format-'+id);
                                        const change=(id,v)=>{const item=get(id);item.value=v;item.dispatchEvent(new Event('change'));};
                                        for(const [set,first,n] of [['release','P',60],['fresh','J',48],['repair','J',48],['labels','M',48],['button','M',48]]){
                                            change('set',set);
                                            if(set==='labels'&&!panel.textContent.includes('英文中夹中文标签'))return false;
                                            if(set==='repair'&&!panel.textContent.includes('初测后'))return false;
                                            const letters=get('entry').options;
                                            if(letters.length!==n||!letters[0].value.startsWith(first))return false;
                                            change('entry',letters[n-1].value);
                                            if(panel.querySelectorAll('details').length!==2||!panel.textContent.includes('实际请求'))return false;
                                            for(const k of ['change','issue','all'])change('filter',k);
                                            if(get('entry').options.length!==n||document.documentElement.scrollWidth>innerWidth+1)return false;
                                        }
                                        return true;
                                    })()")=="true","format tests show both raw responses and the separate sample sets");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.querySelector('#inline-references');
                                        if(!panel)return false;
                                        const get=id=>panel.querySelector('#inline-'+id);
                                        const change=(id,v)=>{const i=get(id);i.value=v;i.dispatchEvent(new Event('change'));};
                                        for(const [letter,old] of [['R',5],['Y',15]]){
                                            change('group',letter);
                                            const all=get('entry').options;
                                            if(all.length!==48||!all[0].value.startsWith(letter))return false;
                                            change('entry',letter+'03');
                                            if(panel.querySelectorAll('details').length!==3||!panel.textContent.includes('模型回复'))return false;
                                            change('view','miss');
                                            if(get('entry').options.length!==old)return false;
                                            change('kind','control');
                                            if(get('entry')||!panel.textContent.includes('没有对照句'))return false;
                                            change('view','all');
                                            if(get('entry').options.length!==12||document.documentElement.scrollWidth>innerWidth+1)return false;
                                        }
                                        change('group','Y');return true;
                                    })()")=="true","numeric references and linked captions grouped, filtered and verifiable");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const panel=document.getElementById('context-meaning');
                                        if(!panel)return false;
                                        const get=id=>panel.querySelector('#meaning-'+id);
                                        const change=(id,v)=>{let t=get(id);t.value=v;t.dispatchEvent(new Event('change'));};
                                        for(const letter of ['B','G']){
                                            change('group',letter);
                                            for(const engine of ['hy3','mozilla']){
                                                change('engine',engine);
                                                if(get('entry').options.length!==64||panel.querySelectorAll('tbody tr').length!==8)return false;
                                                change('kind','age');
                                                if(get('entry').options.length!==16)return false;
                                                change('entry',letter+'56');
                                                if(!panel.textContent.includes(letter+'56')||!panel.textContent.includes('模型回复')||
                                                   panel.querySelectorAll('details').length!==4)return false;
                                                change('kind','all');
                                            }
                                        }
                                        change('view','new');
                                        if(!get('entry')||get('entry').options.length!==2)return false;
                                        change('kind','center');
                                        if(get('entry')||!panel.textContent.includes('没有符合条件'))return false;
                                        change('group','G');
                                        if(get('entry').value!=='G11'||!panel.textContent.includes('new members')&&
                                           !panel.textContent.includes('New members'))return false;
                                        return document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","context study tiers, rating transitions and raw translations");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const t=document.querySelector('#compound-names');
                                        if(!t||t.querySelectorAll('table tbody tr').length!==4)return false;
                                        const s=t.querySelector('#diagnosis-sample');
                                        if(s.options.length!==22||!t.textContent.includes('19 / 32')||!t.textContent.includes('26 / 32'))return false;
                                        s.value='Z21';s.dispatchEvent(new Event('change'));
                                        const v=t.querySelector('.subbox');
                                        if(!v.textContent.includes('仍需核对')||v.querySelectorAll('pre').length<1)return false;
                                        s.value='Z03';s.dispatchEvent(new Event('change'));
                                        return v.textContent.includes('病名完整')&&v.textContent.includes('systemic lupus erythematosus')&&document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","diagnostic names, remaining gaps and independent sample");
                                    Check(await core.ExecuteScriptAsync(@"(()=>{
                                        const t=document.getElementById('file-labels');
                                        if(!t||!t.textContent.includes('fig.4.png')||!t.textContent.includes('23 / 45'))return false;
                                        const s=t.querySelector('#file-case');
                                        if(s.options.length!==64||s.value!=='F24')return false;
                                        s.value='W13';s.dispatchEvent(new Event('change'));
                                        return t.textContent.includes('page.9.pdf')&&t.querySelector('pre').textContent.length>4 &&
                                               document.documentElement.scrollWidth<=innerWidth+1;
                                    })()")=="true","two-direction numbered file comparison and original replies");
                                    int count=Int32.Parse(await core.ExecuteScriptAsync(@"document.querySelectorAll('main a[href^=""#external/""]').length"));
                                    Check(count>=6,"external navigation present");
                                    for(int n=0;n<count;n++) {
                                        string click=@"document.querySelectorAll('main a[href^=""#external/""]')["+n+"].click()";
                                        string visible=@"(()=>{const p=document.getElementById(location.hash.split('/')[1]);if(!p)return false;const top=p.getBoundingClientRect().top-document.querySelector('header').offsetHeight;return top>=-1&&(top<18||top<innerHeight&&scrollY+innerHeight>=document.documentElement.scrollHeight-2)})()";
                                        await core.ExecuteScriptAsync(click);
                                        await Task.Delay(150);
                                        Check(await core.ExecuteScriptAsync(visible)=="true","external link positioned "+n+" at "+width);
                                        await core.ExecuteScriptAsync("window.scrollTo(0,0);"+click);
                                        Check(await core.ExecuteScriptAsync(visible)=="true","repeat anchor positioned "+n+" at "+width);
                                    }
                                }
                                if(section=="blind")
                                    Check(await core.ExecuteScriptAsync(@"(()=>{const b=document.querySelector('button.primary');b.click();return document.querySelector('h3').textContent.includes('·');})()")=="true","reveal blind keys after click");
                            }
                        }
                        Check(blocked==0,"report made no HTTP requests");
                        window.Close();
                    }
                    rc=0;
                } catch(Exception ex){Console.WriteLine(ex);}
                finally {app.Shutdown();}
            }));
            app.Run();
            return rc;
        }
    }
}
