using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    // One translation at a time. Never put selected text in arguments or temporary files.
    internal static partial class LocalEngine {
        // Keep the entire quantity together. Missing, repeated or malformed slots cause a clean retry.
        const string number=@"[−\-+]?\d+(?:[.,]\d+)*(?:[eE][−\-+]?\d+)?";
        const string units=@"(?:[µμmunpk]?g|[dµμmun]?L|[µμmun]?M|[µμmun]?mol|[nμµmck]?m[²³]?|°C|Hz|kDa|IU)(?:/(?:[µμmd]?L|kg|m[²³]?))?(?![A-Za-z])";
        const string scientific=@"(?<![A-Za-z0-9])(?:[αβγρτΔδ]|χ²|R²|r|t|z|[Ff]|[Pp])\s*(?:[<>]=?|=|≥|≤|≈)\s*"+number+@"|"+@"https?://[^\s，。]+|10\.\d{4,9}/[^\s，。]+|\[\d+(?:[,\-–]\s*\d+)*\]|"+
            @"(?<![a-zA-Z0-9])(?:[<>≤≥±≠]=?\s*)?"+number+@"(?:\s*(?:±|–|—|×)\s*"+number+@")?(?:[⁺⁻⁰¹²³⁴⁵⁶⁷⁸⁹]+|\s*"+units+@"|[%％])?"+
            @"|[A-Za-z]+[₀-₉]+[A-Za-z]*[⁺⁻]?|(?:Na|Cl|Ca|Mg|K)[⁺⁻]+|(?<![A-Za-z0-9])[pP]\s*[<>≤≥]=?\s*"+number+
            @"|(?<![A-Za-z0-9])(?:[A-Z]{2,}[A-Z0-9α-ω]*(?:[-–](?!"+Language.IdentifierSuffix+@"\b)[A-Za-z0-9α-ω]+)*[⁺⁻+]?|[a-z]{1,3}RNA|Ig[GAMED][1-4]?|[a-z]{1,3}[A-Z]{2,}[\dα-ω]*|[A-Z][a-z]*\d+[A-Za-z]?[⁺⁻+]?)(?![A-Za-z0-9])";
        // One slot for the whole parenthesis prevents a sequence of
        // adjacent slots from losing its limit, label or minus sign. Restrict
        // matching to numeric/statistical notation, never ordinary sentences.
        const string statsGroup=@"\((?=[^()]{0,100}\))(?=[^()]*\d)(?=[^()]*(?:CI|IQR|SD|OR|RR|HR|CrI|SEM|SE|[pP]\s*[=<>≤≥]))(?:(?:CI|IQR|SD|OR|RR|HR|CrI|SEM|SE|[Pp])|[\d \t,:.;%％+−–—/<>≤≥±=\-]){2,96}\)";
        const string timeClause=@"(?i:\b(?<stat>median|mean|average)\s+(?<field>age|follow[- ]up(?: (?:time|period|duration))?|disease duration|duration of follow[- ]up)\s+(?:was|is|of|:|=)\s*(?<count>[0-9]{1,5}(?:\.[0-9]+)?)\s+(?<unit>years?|months?|weeks?|days?))\b";
        const string periodNote=@"(?i: *\((?<noteKind>interquartile range|range|IQR|(?:\d+(?:\.\d+)?%\s*)?CI)[ ,:]+(?<from>\d+(?:\.\d+)?) *(?:to|[–—-]) *(?<until>\d+(?:\.\d+)?) +(?<noteUnit>years?|months?|weeks?|days?)\))";
        const string durationRange=@"(?i:\b(?:(?<ranged>range[ds]? from|ranging from)|(?<ages>aged))\s+(?<lower>\d+(?:\.\d+)?)\s*(?:to|[–—-])\s*(?<upper>\d+(?:\.\d+)?)\s+(?<period>years?|months?|weeks?|days?))\b";
        static string RangeMeasurement(Match m,string text) {
            string unit=m.Groups["period"].Value.TrimEnd('s','S').ToLowerInvariant();
            string before=text.Substring(Math.Max(0,m.Index-72),Math.Min(72,m.Index));
            bool age=m.Groups["ages"].Success || Regex.IsMatch(before,@"(?i)\b(?:ages?|age at (?:onset|diagnosis|entry|enrollment|enrolment|baseline))\s+$");
            string label=unit=="year"?(age?"岁":"年"):unit=="month"?"个月":unit=="week"?"周":"天";
            return (m.Groups["ages"].Success?"年龄为":"为")+m.Groups["lower"].Value+"至"+m.Groups["upper"].Value+label;
        }
        static string TimeMeasurement(Match match) {
            string unit=match.Groups["unit"].Value.TrimEnd('s','S').ToLowerInvariant();
            string field=match.Groups["field"].Value.ToLowerInvariant();
            string stat=match.Groups["stat"].Value.ToLowerInvariant()=="median"?"中位":"平均";
            bool age=field=="age";
            string label=age?"年龄":field=="disease duration"?"病程":"随访时间";
            string name=unit=="year"?(age?"岁":"年"):unit=="month"?"个月":unit=="week"?"周":"天";
            string note=match.Groups["note"].Value;
            if(match.Groups["noteKind"].Success) {
                string kind=match.Groups["noteKind"].Value;
                if(kind.Equals("interquartile range",StringComparison.OrdinalIgnoreCase)) kind="四分位距";
                else if(kind.Equals("range",StringComparison.OrdinalIgnoreCase)) kind="范围";
                string measure=match.Groups["noteUnit"].Value.TrimEnd('s','S').ToLowerInvariant();
                string noteName=measure=="year"?(age?"岁":"年"):measure=="month"?"个月":measure=="week"?"周":"天";
                note="（"+kind+"，"+match.Groups["from"].Value+"至"+match.Groups["until"].Value+noteName+"）";
            }
            return stat+label+"为 "+match.Groups["count"].Value+" "+name+note;
        }
        static readonly Regex placeholder=new Regex(@"\[QG(\d+)\]");
        static readonly Regex alternate=new Regex(@"ZXQ(\d+)XZ");
        static string RestoreSlots(string text,List<string> values,Regex format) {
            var seen=new HashSet<int>();
            string restored=format.Replace(text,m=>{
                int i;
                if(!Int32.TryParse(m.Groups[1].Value,out i) || i>=values.Count || !seen.Add(i)) return m.Value;
                return values[i];
            });
            return seen.Count==values.Count && !restored.Contains("\uFFFD") && !Regex.IsMatch(restored,@"(?i)QG|ZXQ|Q\d+XZ")?restored:null;
        }
        // After a failed slot pass, try equivalent noun modifiers and
        // parenthetical test statistics. Each slot must still survive exactly
        // once. Never infer a missing number from the source.
        static string CompactNotation(string text,List<string> values) {
            text=Regex.Replace(text,@"(?i)\b(function|expression|level|levels|concentration|concentrations|abundance|binding|activity|activation|locali[sz]ation|production|secretion|density|depletion|inhibition|accumulation|release|distribution|response) of (?:the )?(\[QG(\d+)\])(?=[.,;:)]|$| (?:and|or|is|are|was|were|may|might|can|in|at|on|to|by|with|has|had|have|[a-z]+[eds]))",m=>{
                string term=values[Int32.Parse(m.Groups[3].Value)];
                if(!Regex.IsMatch(term,@"[\u3400-\u9fff]|^[A-Za-z][A-Za-z0-9+⁻⁺α-ω\-]*$")) return m.Value;
                return m.Groups[2].Value+" "+m.Groups[1].Value.ToLowerInvariant();
            });
            return Regex.Replace(text,@"\bat (\[QG(\d+)\])",m=>
                Regex.IsMatch(values[Int32.Parse(m.Groups[2].Value)],@"^[αβPpFzt]\s*[=<>≤≥]")?"("+m.Groups[1].Value+")":m.Value);
        }
        static string ChineseSpacing(string text) {
            text=Regex.Replace(text,@"(?<=[\u3400-\u9fff])[ \t]+(?=[\u3400-\u9fff，。！？])","");
            text=Regex.Replace(text,@"(?<=[\u3400-\u9fff0-9])\s*,\s*(?=[\u3400-\u9fff])|(?<=[\u3400-\u9fff]),\s*(?=[A-Za-z])","，");
            text=Regex.Replace(text,@"(?<=[0-9一二三四五六七八九十])\s*(?:分|个|场|起)?\s*(?=(?:严重|治疗相关)?(?:不良)?事件)","起");
            text=Regex.Replace(text,@"(?<=[0-9一二三四五六七八九十])\s*(?:位|个)?\s*(?=受试者)","名");
            text=Regex.Replace(text,@"(?<=[0-9一二三四五六七八九十])\s*(?:位|个)\s*(?=(?:前瞻性|回顾性|横断面|队列|临床|随机对照|观察性|多中心|独立|病例对照)*(?:研究|试验)(?!中心|人员|者|员|机构|团队|地点|点|基地|站|所|室|部门|单位|小组))","项");
            text=Regex.Replace(text,@"(\d+起事件，\s*[A-Za-z0-9]+\s*组(?:有|为)\s*\d+)个(?=[。；，]|$)","$1起");
            text=Regex.Replace(text,@"(?<=[）)%％，A-Za-z])\s*,\s*(?=[\u3400-\u9fff])","，");
            text=Regex.Replace(text,@"(?<=[异化果性者员])是(?=无统计学显著性|具有统计学显著性|不知晓)","");
            return text.Replace("这系统综述","这篇系统综述");
        }
        // Restrict alternate senses to their source clause. A protein has a
        // function, but a survival function is a mathematical expression.
        internal static string DomainSenses(string source,string answer) {
            // Guard an explicit score or scale and a unique amount. A
            // closing rate, percentage or index can use different units.
            if(answer.Contains("百分点") && Regex.IsMatch(answer,@"评分|分数|得分|量表|成绩|均分") &&
               !Regex.IsMatch(source,@"(?i)[%％]|\b(?:per\s*cent\w*|rates?|basis|prevalence|shares?|proportions?|interest|polls?|odds|risk|prices?|indices|index|yields?|probabilit(?:y|ies)|support|coverage|votes?|accuracy|inflation|turnout|unemployment)\b")) {
                foreach(Match m in Regex.Matches(source,@"(?i)(?<![\w.,])(?<n>\d+(?:\.\d+)?)\s+points?\b")) {
                    string number=@"(?<![\d.,])"+Regex.Escape(m.Groups["n"].Value)+@"(?!\d|\.\d|,\d)";
                    if(Regex.Matches(source,number).Count!=1 || Regex.Matches(answer,number).Count!=1) continue;
                    string before=source.Substring(0,m.Index),after=source.Substring(m.Index+m.Length);
                    if(!Regex.IsMatch(before,@"(?i)\bscores?\b(?:\s+(?!(?:and|but|for|on|in|with|while|when|from|as|or)\b)[a-z\-]+){0,5}\s+\z") &&
                       !Regex.IsMatch(after,@"(?i)^\s+(?:on|in)\s+(?:[a-z\-]+\s+){0,5}(?:scores?|scale)\b")) continue;
                    answer=Regex.Replace(answer,@"("+number+@")\s*(?:个)?百分点",m2=>m2.Groups[1].Value+"分");
                }
            }
            if(answer.Contains("缓冲液") && Regex.IsMatch(source,@"(?<![\w.,])\d+(?:\.\d+)?\s*(?:[KMGT]i?B|bytes?)\s+buffers?\b") &&
               Regex.Matches(source,@"(?i)\bbuffers?\b").Count==1 && Regex.Matches(answer,"缓冲液").Count==1)
                answer=answer.Replace("缓冲液","缓冲区");
            if(answer.Contains("利率") && source.Contains("%") &&
               Regex.IsMatch(source,@"(?i)\b(?:clinical|medical|study|outcomes?|patients?|participants?|cohorts?|hospitali[sz]ation|adverse|(?:adults?|children|people|adolescents?) aged)\b") &&
               Regex.IsMatch(source,@"(?i)^(?:the )?rates?\b") &&
               !Regex.IsMatch(source,@"(?i)\b(?:loans?|pensions?|saving[s]?|deposits?|funds?|debts?|payments?|finance|interest|markets?|mortgages?|bank\w*|financial|exchange|currency|tax|discount|bond|inflation|unemployment|insurance)\b"))
                answer=answer.Replace("利率","比例");
            if(answer.Contains("保存") && source.Contains("%") &&
               Regex.IsMatch(source,@"(?i)\bsave (?:up to )?\d+(?:\.\d+)?\s*%") &&
               !Regex.IsMatch(source,@"(?i)\b(?:files?|data|memory|disk|storage|space|documents?|photos?)\b"))
                answer=Regex.Replace(answer,@"保存(?=了?\s*(?:高达|多达|最高)?\s*\d+(?:\.\d+)?\s*%)","节省");
            if(answer.Contains("封锁") && Regex.IsMatch(source,@"(?i)\b(?:immune|receptors?|pathways?|cytokines?|signaling|signalling|checkpoints?|blockade of (?:the )?(?:receptor|[a-z]{2,8}-\d)|[a-z]{2,8}-[A-Za-z]?\d+\s+blockade)\b") &&
               Regex.IsMatch(source,@"(?i)\bblockade\b") && !Regex.IsMatch(source,@"(?i)\b(?:naval|police|trade|economic|military|road|sea|air|border|port|lockdown)\b"))
                answer=answer.Replace("封锁","阻断");
            if((answer.Contains("函数") || answer.Contains("指令")) &&
               Regex.IsMatch(source,@"(?i)\b(?:cells?|proteins?|receptors?|antibod(?:ies|y)|enzymes?|genes?|immune|tissues?|kidney|liver|heart|lungs?|renal|cardiac|hepatic|pancreatic|ovarian|mitochondrial|tumou?rs?|neurons?|lymphocytes?|macrophages?)\b") &&
               !Regex.IsMatch(source,@"(?i)\b(?:software|command|instructions?|programming|algorithm|scripts?|polynomial|function of (?:time|age|dose)|as a function of|survival function|loss function|distribution function|[a-z]+\(x\))\b")) {
                if(Regex.IsMatch(source,@"(?i)\bdictat(?:e|es|ed)\b")) answer=answer.Replace("指令","决定");
                if(Regex.Matches(source,@"(?i)\bfunctions?\b").Count==1)
                    answer=Regex.Replace(answer,@"(?<=细胞|蛋白|受体|酶|免疫|基因|抗体|肝|心脏|肾|肺|肿瘤|线粒体|神经元|组织)\s*的?函数","功能");
            }
            return answer;
        }
        // Short "attribute + noun of term" research headings may be split
        // through the middle of the complement by placeholder reordering.
        // Compose only fully recognized glossary spans. Never infer a verb,
        // argument, abbreviation, or missing text.
        static readonly Dictionary<string,string> headingNouns=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"determinants","决定因素"},{"predictors","预测因素"},{"markers","标志物"},{"biomarkers","生物标志物"},
            {"mediators","介导因素"},{"correlates","相关因素"},{"mechanisms","机制"},{"effects","效应"},
            {"features","特征"},{"outcomes","结局"},{"targets","靶点"},{"indicators","指标"}
        };
        static readonly Dictionary<string,string> modifiers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"immune","免疫"},{"checkpoint","检查点"},{"combination","联合"},{"systemic","全身"},{"adjuvant","辅助"},
            {"targeted","靶向"},{"maintenance","维持"},{"cancer","肿瘤"},{"cellular","细胞"},{"antibody","抗体"}
        };
        internal static string GlossaryTitle(Language plan,string source) {
            if(plan.Personal.Count!=0 || source.Length>105 || source.IndexOf(" of ",StringComparison.OrdinalIgnoreCase)<0) return null;
            var match=Regex.Match(source,@"(?i)^(?<qual>[a-z-]{3,22}) (?<noun>[a-z]{5,18}) of (?<term>[a-z-]+(?: [a-z-]+){0,4})(?<stop>\.?)$");
            string qualifier,noun,term;
            if(!match.Success || !plan.Terms.TryGetValue(match.Groups["qual"].Value,out qualifier) ||
               !headingNouns.TryGetValue(match.Groups["noun"].Value,out noun) ||
               !Regex.IsMatch(qualifier,@"^[\u3400-\u9fff]{1,8}$")) return null;
            string phrase=match.Groups["term"].Value;
            if(!plan.Terms.TryGetValue(phrase,out term)) {
                int i=phrase.IndexOf(' ');
                string prefix;
                if(i<0 || !modifiers.TryGetValue(phrase.Substring(0,i),out prefix) ||
                    !plan.Terms.TryGetValue(phrase.Substring(i+1),out term) ||
                    !Regex.IsMatch(term,"(?:治疗|疗法|试验|研究|疫苗|抗体|疗效)$")) return null;
                term=prefix+term;
            }
            return Regex.IsMatch(term,@"^[\u3400-\u9fff]{2,24}$")?
                term+"的"+qualifier+noun+(match.Groups["stop"].Value.Length>0?"。":""):null;
        }
        static readonly SemaphoreSlim slot=new SemaphoreSlim(1,1);
        static readonly object sync=new object();
        static Process worker;
        static string active;
        static HttpClient local;
        static readonly Timer idle=new Timer(delegate {if(slot.Wait(0)) try {Release();} finally {slot.Release();}});
        static readonly Encoding utf8=new UTF8Encoding(false);
        // Keep at most one already loaded Mozilla worker for 15 seconds when
        // reversing direction or briefly trying Balanced in the selection popup.
        // Never start a spare or keep a Hy server as the standby.
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryInfo {
            internal uint Size,Load;
            internal ulong Total,Free,Commit,FreeCommit,Address,FreeAddress,Extended;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryInfo value);
#if QUICKGLOSS_TEST
        internal static bool DisableStandby;
#endif
        static bool CanRetain(bool loadingBalanced=false) {
#if QUICKGLOSS_TEST
            if(DisableStandby) return false;
#endif
            var info=new MemoryInfo { Size=(uint)Marshal.SizeOf(typeof(MemoryInfo)) };
            // Leave headroom for the model and runtime about to be loaded.
            ulong reserve=loadingBalanced?2048UL:0;
            return GlobalMemoryStatusEx(ref info) && info.Load<80 && info.Free>=(4096UL+reserve)*1024*1024 &&
                info.FreeCommit>=(2048UL+reserve)*1024*1024;
        }
        static Process standby;
        static string savedMode;
        static long standbyLimit;
        static readonly Timer expire=new Timer(delegate {
            lock(sync) {
                if(standby==null) return;
                long remaining=standbyLimit-Stopwatch.GetTimestamp();
                if(remaining>0) expire.Change((int)Math.Min(15000,1+remaining*1000/Stopwatch.Frequency),-1);
                else DropStandby();
            }
        });
        static void CloseWorker(Process child) {
            if(child==null) return;
            try {if(!child.HasExited) child.Kill();} catch {}
            child.Dispose();
        }
        static Process TakeStandby(string engine) {
            if(standby==null || savedMode!=engine || standby.HasExited || Stopwatch.GetTimestamp()>=standbyLimit) return null;
            var reuse=standby;
            standby=null;
            return reuse;
        }
        // A cache hit skips Start. Restore the previously used direction so it
        // won't expire while the user is reading the cached Fast translation.
        internal static void ResumeFastSelection(int direction) {
            if(!slot.Wait(0)) return;
            try {
                lock(sync) {
                    if(active!="hy3-cpu") return;
                    string engine="mozilla"+direction;
                    var reuse=TakeStandby(engine);
                    if(reuse==null) return;
                    Release();
                    worker=reuse;active=engine;
                    idle.Change(180000,-1);
                }
            } finally {slot.Release();}
        }
        static void DropStandby() {
            expire.Change(-1,-1);
            CloseWorker(standby); standby=null; savedMode=null;
        }
        internal static void Release() {
            lock(sync) {
                if(local!=null) {local.Dispose();local=null;}
                DropStandby();
                CloseWorker(worker); worker=null;
                active=null;ready=false;
            }
        }
        // Model startup needs no text. Overlap it with request preparation or
        // PDF layout without queueing behind or evicting an existing worker.
        static Process StartIfIdle(string engine,int direction,int timeout) {
            if(!slot.Wait(0)) return null;
            try {
                lock(sync) {
                    if(worker!=null || !CanRetain()) return null;
                    try {
                        var child=Start(engine,direction);
                        idle.Change(timeout,-1);
                        return child;
                    } catch(Exception) {
                        // The normal translation path will report startup errors.
                        Release();
                        return null;
                    }
                }
            } finally {slot.Release();}
        }
        internal static void PrepareFastSelection(int direction) {
            // If cancelled during preparation, release the unused worker early.
            // Actual inference takes over the normal idle timer.
            StartIfIdle("mozilla",direction,15000);
        }
        internal sealed class LayoutStartup : IDisposable {
            bool attempted;
            Process child;
            internal void Begin(Options options) {
                if(attempted) return;
                attempted=true;
                if(options.Local.Tier==Tier.Balanced) child=StartIfIdle("hy3",options.Direction,180000);
            }
            public void Dispose() {
                if(child==null || !slot.Wait(0)) return;
                try {
                    // No paragraph used it (cancelled, all cached or invalid).
                    lock(sync) if(worker==child && !ready) Release();
                } finally {slot.Release();}
            }
        }
        static Process Start(string id,int direction,bool keepFast=false) {
            bool native=id=="mozilla";
            string engine=native?id+direction:"hy3-cpu";
            lock(sync) {
                if(active==engine && worker!=null && !worker.HasExited) return worker;
                if((native || keepFast) && worker!=null && !worker.HasExited && active!=null && CanRetain(!native)) {
                    var reuse=native?TakeStandby(engine):null;
                    if(active.StartsWith("mozilla",StringComparison.Ordinal)) {
                        DropStandby();
                        standby=worker;savedMode=active;
                        standbyLimit=Stopwatch.GetTimestamp()+15*Stopwatch.Frequency;
                        expire.Change(15000,-1);
                        worker=null;active=null;
                    } else Release();
                    if(reuse!=null) {worker=reuse;active=engine;return reuse;}
                } else Release();
                if(!Catalog.Ready(id)) throw new Problem("请在组件管理中安装或修复 "+Catalog.Title(id)+"。");
                var cfg=new ProcessStartInfo {UseShellExecute=false, CreateNoWindow=true,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=utf8};
                if(native) {
                    cfg.FileName=typeof(LocalEngine).Assembly.Location;
                    cfg.WorkingDirectory=Catalog.Mozilla;
                    cfg.Arguments="--cpu-worker "+(direction==2?"zh-en":"en-zh");
                } else {
                    var port=new TcpListener(IPAddress.Loopback,0);
                    port.Start();
                    int number=((IPEndPoint)port.LocalEndpoint).Port;
                    port.Stop();
                    string secret=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
                    cfg.WorkingDirectory=Catalog.Items["cpu"].Target;
                    cfg.FileName=Path.Combine(cfg.WorkingDirectory,"llama-server.exe");
                    // Translation requests do not need a history of slot
                    // snapshots. A long read must not accumulate past text in
                    // the server's separate multi-GiB RAM/disk prompt cache.
                    foreach(string name in cfg.EnvironmentVariables.Keys.Cast<string>().ToArray())
                        if(name.StartsWith("LLAMA_ARG_",StringComparison.OrdinalIgnoreCase))
                            cfg.EnvironmentVariables.Remove(name);
                    cfg.EnvironmentVariables["LLAMA_API_KEY"]=secret;
                    cfg.Arguments="-m \""+Catalog.Items[id].Target+"\" --host 127.0.0.1 --port "+number+
                        " --offline --no-webui --log-disable --cache-ram 0 --no-warmup --no-mmproj --reasoning off -ngl 0 -c 8192 -b 512 -ub 256 -np 1 -t "+
                        Threads;
#if QUICKGLOSS_TEST
                    if(ProtocolAlias) cfg.Arguments+=" --alias fixture/Hy-MT3-1.8B-Q4_K_M";
                    if(ProtocolSampling) cfg.Arguments+=" --temp 0 --seed 14049";
#endif
                    local=new HttpClient(new HttpClientHandler {UseProxy=false,UseCookies=false,AllowAutoRedirect=false});
                    local.BaseAddress=new Uri("http://127.0.0.1:"+number+"/");
                    local.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",secret);
                    local.Timeout=Timeout.InfiniteTimeSpan;
                }
                worker=ChildProcesses.Start(cfg,!native);
                worker.BeginErrorReadLine();
                if(!native) worker.BeginOutputReadLine();
                active=engine;
                return worker;
            }
        }
        internal static async Task<string> Translate(Options o,Language input,string source,Action<string> progress,CancellationToken stop) {
            string id=o.Local.Active;
            await slot.WaitAsync(stop).ConfigureAwait(false);
            try {
                idle.Change(-1,-1);
                if(input.Direction==1 && o.ReadingText && !o.Explain && input.Personal.Count==0) {
                    string title=Lexicon.ReadingTitle(o,source);
                    if(title!=source) {
                        source=title;
                        input=Language.Section(o,input,source);
                    }
                }
                if(id=="hy3") return await Balanced(o,input,source,progress,stop).ConfigureAwait(false);
                if(id!="mozilla") throw new Problem("未知的离线档位。");
                var child=Start(id,input.Direction);
                {
                    using(stop.Register(Release)) {
                        source=input.NativeSource??source;
                        var result=new StringBuilder();
                        var fragments=PrepareBatch(o,input,source,stop);
                        for(int offset=0;offset<fragments.Count;offset+=12) {
                            stop.ThrowIfCancellationRequested();
                            var group=fragments.Skip(offset).Take(12).ToArray();
                            var requests=group.Where(f=>f.Ready==null).Select(f=>f.Protected).ToArray();
                            string[] translations=requests.Length==0?new string[0]:await NativeBatch(child,requests,stop).ConfigureAwait(false);
                            int next=0;
                            foreach(var fragment in group) {
                            if(fragment.Ready!=null) {result.Append(fragment.Ready);continue;}
                            stop.ThrowIfCancellationRequested();
                            var scope=fragment.Plan;
                            string line=fragment.Text,protectedLine=fragment.Protected;
                            var values=fragment.Values;
                            string translation=translations[next++];
#if QUICKGLOSS_TEST
                            if(o.RecordLocal!=null) o.RecordLocal(new {source=line,input=protectedLine,slots=values.ToArray(),retry=false},translation);
#endif
                            bool dense=input.Direction==1 && !o.Explain && scope.Personal.Count==0 && DenseCandidate(line) && !Magnitude.Present(line);
                            bool triedDense=false;
                            if(values.Count>0) {
                                string restored=RestoreSlots(translation,values,placeholder);
                                if(restored==null && input.Direction==1 && !o.Explain) restored=RestoreUnwrapped(fragment,translation);
                                if(dense && restored==null) {
                                    triedDense=true;
                                    restored=await RetryFigures(o,child,fragment,stop).ConfigureAwait(false);
                                }
                                if(restored==null) {
                                    string retry=placeholder.Replace(protectedLine,m=>"ZXQ"+m.Groups[1].Value.PadLeft(4,'0')+"XZ");
                                    restored=RestoreSlots(await NativeLine(o,child,retry,stop).ConfigureAwait(false),values,alternate);
                                }
                                if(restored==null && input.Direction==1 && !o.Explain && scope.Personal.Count==0 && line.Contains("]"))
                                    restored=RestoreEndnote(fragment,translation);
                                if(restored==null && input.Direction==1 && values.Count>=2) {
                                    var retry=CompactNotation(protectedLine,values);
                                    if(retry!=protectedLine) {
                                        string candidate=RestoreSlots(await NativeLine(o,child,retry,stop).ConfigureAwait(false),values,placeholder);
                                        if(candidate!=null && Language.Review(line,candidate)==null) restored=candidate;
                                    }
                                }
                                // Keep percentages grammatical when adjacent placeholders were dropped.
                                // Accept this pass only when all original values survive in order.
                                if(restored==null && scope.Terms.Count>0 &&
                                    values.Any(v=>Regex.IsMatch(v,@"^\d+(?:\.\d+)?[%％]$"))) {
                                    var fewer=new List<string>();
                                    string retry=placeholder.Replace(protectedLine,m=>{
                                        string v=values[int.Parse(m.Groups[1].Value)];
                                        if(Regex.IsMatch(v,@"^\d+(?:\.\d+)?[%％]$")) return v;
                                        fewer.Add(v);
                                        return "[QG"+(fewer.Count-1)+"]";
                                    });
                                    var candidate=RestoreSlots(await NativeLine(o,child,retry,stop).ConfigureAwait(false),fewer,placeholder);
                                    if(candidate!=null && Language.Review(line,candidate)==null) restored=candidate;
                                }
                                // Dense scientific clauses can lose a slot. Give the model the
                                // original identifiers and protect just the terminology on this pass.
                                if(restored==null && scope.Terms.Count>0 &&
                                    values.Count>1 && !line.Contains("QG") && !line.Contains("ZXQ")) {
                                    var words=new List<string>();
                                    string retry=placeholder.Replace(protectedLine,m=>{
                                        int index=int.Parse(m.Groups[1].Value);
                                        string v=values[index],sourceTerm=fragment.Originals[index];
                                        // An automatic slot can contain a translated predicate or
                                        // a converted unit. Always feed the worker original input.
                                        if(!scope.Terms.ContainsKey(sourceTerm)) return sourceTerm;
                                        words.Add(v);
                                        return "[QG"+(words.Count-1)+"]";
                                    });
                                    if(words.Count>0 && words.Count<values.Count) {
                                        string candidate=RestoreSlots(await NativeLine(o,child,retry,stop).ConfigureAwait(false),words,placeholder);
                                        if(candidate!=null && Language.Review(line,candidate)==null) restored=candidate;
                                    }
                                }
                                translation=restored??await NativeLine(o,child,line,stop).ConfigureAwait(false);
                                bool missingNumber=restored!=null && scope.Personal.Count==0 &&
                                    Regex.IsMatch(line,@"\d") && !TranslationAudit.ContainsCounts(line,restored);
                                bool lostSubject=restored!=null && input.Direction==2 && !o.Explain && scope.Personal.Count==0 &&
                                    StatisticalValues.LostClinicalSubject(line,restored);
                                if(restored!=null && (scope.Terms.Count==0 || missingNumber || lostSubject) && Language.Review(line,restored)!=null) {
                                    string original=await NativeLine(o,child,line,stop).ConfigureAwait(false);
                                    if(!String.IsNullOrWhiteSpace(original) && Language.Review(line,original)==null &&
                                        (!missingNumber || TranslationAudit.ContainsCounts(line,original)) &&
                                        (!lostSubject || Measurement.SameNumbers(line,original) && !StatisticalValues.LostClinicalSubject(line,original))) translation=original;
                                }
                            }
                            if(!o.Explain && scope.Personal.Count==0 &&
                                Magnitude.Present(line) && !Magnitude.Matches(line,translation)) {
                                // Most English amounts already translate naturally. Use
                                // a slot retry only when the ordinary result changes scale.
                                if(input.Direction==1 && !reserved.IsMatch(line)) {
                                    var money=new List<string>();
                                    string inline=Regex.Replace(line,Magnitude.EnglishScale,m=>{
                                        string amount=Magnitude.ToChinese(line,m);
                                        if(amount==m.Value) return m.Value;
                                        money.Add(amount);
                                        return "[QG"+(money.Count-1)+"]";
                                    });
                                    if(money.Count!=0) {
                                        var candidate=RestoreSlots(await NativeLine(o,child,inline,stop).ConfigureAwait(false),money,placeholder);
                                        if(Magnitude.Matches(line,candidate) && TranslationAudit.Semantic(line,candidate)==null &&
                                            !TranslationAudit.LostNegation(line,candidate)) translation=candidate;
                                    }
                                }
                                string expanded=Magnitude.ExpandForModel(line);
                                if(expanded!=line && !Magnitude.Matches(line,translation)) {
                                    var candidate=await NativeLine(o,child,expanded,stop).ConfigureAwait(false);
                                    if(Magnitude.Matches(line,candidate) && TranslationAudit.Semantic(line,candidate)==null &&
                                        !TranslationAudit.LostNegation(line,candidate)) translation=candidate;
                                }
                            }
                            if(dense && !triedDense &&
                                (!Measurement.SameNumbers(line,translation) || !Measurement.SameSymbols(line,translation) ||
                                    Regex.IsMatch(line,@"(?i)\baged\s+[<>≥≤]?\d+(?:[–—-]\d+)? years?\b") && !translation.Contains("岁"))) {
                                string guarded=await RetryFigures(o,child,fragment,stop).ConfigureAwait(false);
                                if(guarded!=null) translation=guarded;
                            }
                            if(input.Direction==2 && !o.Explain && scope.Personal.Count==0 && !o.Local.GeneralFirst &&
                               !o.Local.Disabled.Contains("quick") && !reserved.IsMatch(line) && line.Length<=420 &&
                               !String.IsNullOrWhiteSpace(translation)) {
                                var term=Lexicon.MissingName(line,translation);
                                if(term!=null && protectedLine.Contains(term.Source) && !Lexicon.Shadowed(line,scope.Terms.Keys,term.Source)) {
                                    foreach(var note in new[]{term.Source+"（"+term.Target+"）",term.Target+"（"+term.Source+"）"}) {
                                        string inline=protectedLine.Replace(term.Source,note);
                                        string probe=await NativeLine(o,child,inline,stop,values).ConfigureAwait(false);
                                        var fixedName=term.Confirm(translation,values.Count==0?probe:RestoreSlots(probe,values,placeholder));
                                        if(fixedName!=null) {translation=fixedName;break;}
                                    }
                                }
                            }
                            if(input.Direction==2 && !o.Explain && scope.Personal.Count==0 && !o.Local.GeneralFirst &&
                               !o.Local.Disabled.Contains("quick") && !reserved.IsMatch(line) &&
                               StatisticalValues.WrongRegression(line,translation)) {
                                var extra=new List<string>(values);
                                string retry=StatisticalValues.RegressionName.Replace(protectedLine,m=>{
                                    extra.Add(StatisticalValues.RegressionTerm(m.Value));
                                    return "[QG"+(extra.Count-1)+"]";
                                });
                                if(extra.Count>values.Count) {
                                    // Number the alternate slots in textual order,
                                    // including any pre-existing term and number.
                                    var ordered=new List<string>();
                                    retry=placeholder.Replace(retry,m=>{
                                        ordered.Add(extra[Int32.Parse(m.Groups[1].Value)]);
                                        return "ZXQ"+(ordered.Count-1).ToString("D4")+"XZ";
                                    });
                                    var revised=RestoreSlots(await NativeLine(o,child,retry,stop,ordered).ConfigureAwait(false),ordered,alternate);
                                    if(!String.IsNullOrWhiteSpace(revised) && Measurement.SameNumbers(line,revised) &&
                                       Language.Review(line,revised)==null) translation=revised;
                                }
                            }
                            if(input.Direction==1 && requests.Length>1 && scope.Personal.Count==0 &&
                               TranslationAudit.ReversedQuantity(line,translation)) {
                                // Re-evaluate this sentence alone. Require both
                                // positive evidence for the intended quantity
                                // and survival of the remaining checks.
                                string retry=await NativeLine(o,child,protectedLine,stop).ConfigureAwait(false);
                                string revised=values.Count>0?RestoreSlots(retry,values,placeholder):retry;
                                if(!String.IsNullOrWhiteSpace(revised) &&
                                   TranslationAudit.QuantityPolarity(revised)==-TranslationAudit.QuantityPolarity(translation) &&
                                   Language.Review(line,revised)==null) translation=revised;
                            }
                            if(input.Direction==1 && TranslationAudit.ReversedContrast(line,translation) && scope.Personal.Count==0) {
                                // Move a trailing concessive phrase before the
                                // subject only for this local retry. This gives
                                // the model no reason to invent a new predicate.
                                var clause=Regex.Match(line,@"(?i)^(?<subject>(?:neither |no |none |[a-z ].{0,72}\b(?:not|never|no)\b)[^.!?;]{4,180}),\s*(?<qualifier>even (?:after|before|with) [a-z][a-z -]{1,72})(?<stop>[.!]?)$");
                                if(clause.Success) {
                                    string retry="E"+clause.Groups["qualifier"].Value.Substring(1)+", "+
                                        clause.Groups["subject"].Value+clause.Groups["stop"].Value;
                                    string revised=await NativeLine(o,child,retry,stop).ConfigureAwait(false);
                                    if(!String.IsNullOrWhiteSpace(revised) && Language.Review(line,revised)==null &&
                                       (!Regex.IsMatch(line,@"(?i)\bstatistical significance\b") || revised.Contains("显著")))
                                        translation=revised;
                                }
                            }
                            if(input.Direction==1 && line.IndexOf(" of ",StringComparison.OrdinalIgnoreCase)>=0 &&
                                TranslationAudit.Ratios(line).Any() && !TranslationAudit.ContainsCounts(line,translation)) {
                                // If a number was dropped, try unambiguous inline fractions.
                                // Accept only an ordered match of every number and its role.
                                string retry=protectedLine;
                                foreach(var ratio in TranslationAudit.Ratios(line)) {
                                    if(line.IndexOf(ratio.Key,StringComparison.Ordinal)!=line.LastIndexOf(ratio.Key,StringComparison.Ordinal)) continue;
                                    retry=Regex.Replace(retry,@"(?<![a-zA-Z0-9.,+−-])"+Regex.Escape(ratio.Key)+@"(?![a-zA-Z0-9]|\.\d)",ratio.Value);
                                }
                                if(retry!=protectedLine) {
                                    string resubmitted=await NativeLine(o,child,retry,stop).ConfigureAwait(false);
                                    string candidate=values.Count==0?resubmitted:RestoreSlots(resubmitted,values,placeholder);
                                    if(!String.IsNullOrWhiteSpace(candidate) && TranslationAudit.ContainsCounts(line,candidate) && Language.Review(line,candidate)==null)
                                        translation=candidate;
                                }
                            }
                            // Empty optional attempts only reject that candidate. Do not discard a
                            // completed batch, restart a healthy worker, or return an empty passage.
                            if(String.IsNullOrWhiteSpace(translation) || (translation.Contains("\uFFFD") && !line.Contains("\uFFFD"))) throw new EmptyFragment();
                            if(input.Direction==1) {
                                translation=ChineseSpacing(translation);
                                if(!o.Explain && scope.Personal.Count==0) translation=RestoreLinkedNote(line,translation);
                                if(dense) translation=Measurement.AgeUnit(line,translation);
                                if(scope.Personal.Count==0 && !o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick"))
                                    translation=GlossaryTitle(scope,line)??StatisticalValues.LimitWording(line,DomainSenses(line,translation));
                                if(!Regex.IsMatch(translation,@"(?:https?://|www\.|@)"))
                                    translation=Regex.Replace(translation,@"(?<=[\u3400-\u9fff])[!?](?=\s|$)",m=>m.Value=="!"?"！":"？");
                            }
                            if(input.Direction==2 && scope.Personal.Count==0) {
                                translation=TranslationAudit.EnglishCounts(line,translation);
                                if(translation.Contains("%") && !Regex.IsMatch(translation,@"https?://|www\."))
                                    translation=Regex.Replace(translation,@"(?<=\d%)(?=[A-Za-z]{2,})"," ");
                                if(line.Contains("失访") && !o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick")) {
                                    translation=TranslationAudit.FollowUp(line,translation);
                                    if(!Regex.IsMatch(translation,@"(?i)lost to follow[- ]up|loss to follow[- ]up")) {
                                        var annotated=TranslationAudit.InlineFollowUp(line);
                                        if(annotated!=null) {
                                            var trial=await NativeLine(o,child,annotated,stop).ConfigureAwait(false);
                                            string checkedTrial=TranslationAudit.CountsOf(line,trial);
                                            if(Regex.Matches(checkedTrial,@"(?i)lost to follow[- ]up").Count==Regex.Matches(line,"失访").Count &&
                                                Measurement.SameNumbers(line,checkedTrial) && TranslationAudit.Semantic(line,checkedTrial)==null)
                                                translation=checkedTrial;
                                        }
                                    }
                                }
                            }
                            if(input.Direction==2 && scope.Personal.Count==0 && Regex.IsMatch(line,"(?:无|没有|不具有|未见)统计学(?:意义|显著性)") &&
                                translation.Contains("not statistically significant")) {
                                translation=Regex.Replace(translation,@"(?i)\b(the )?(differences?|results?|changes?|effects?|associations?) (still )?not statistically significant\b",
                                    m=>m.Groups[1].Value+m.Groups[2].Value+(m.Groups[2].Value.EndsWith("s")?" were ":" was ")+m.Groups[3].Value+"not statistically significant");
                            }
                            if(input.Direction==2 && scope.Terms.Values.Any(v=>
                                translation.StartsWith(v+" ",StringComparison.Ordinal) && Regex.IsMatch(v,@"^[a-z]+(?:[ -][a-z]+)+$"))) {
                                if(Regex.IsMatch(translation,@"^(?:primary|secondary) outcome (?:is|was) "))
                                    translation="The "+translation;
                                else translation=Char.ToUpperInvariant(translation[0])+translation.Substring(1);
                            }
                            if(fragment.Gap && result.Length>0 && !Char.IsWhiteSpace(result[result.Length-1]) &&
                                (input.Direction==2 || result[result.Length-1]<128)) result.Append(' ');
                            result.Append(translation.Trim());
                            progress(result.ToString());
                        }
                        }
                        return result.ToString();
                    }
                }
            } catch(EmptyFragment) {throw;}
            catch(Problem) {Release();throw;}
            catch(OutOfMemoryException) {Release();stop.ThrowIfCancellationRequested();throw new Problem("可用内存不足。请关闭其他应用或选择较小的模型。");}
            catch(Exception) {Release();stop.ThrowIfCancellationRequested();throw new Problem("本地翻译暂不可用，请检查组件管理。");}
            finally {idle.Change(180000,-1);slot.Release();}
        }

        // Only map a single explicit label to its original URL, inside
        // the same pair of parentheses. Leave the model's sentence and
        // all ambiguous, repeated, nested or partial references untouched.
        const string noteId=@"[A-Za-z]{0,2}\d{1,4}(?:\.\d{1,3})?[A-Za-z]?(?:[–—-](?:[A-Za-z]{0,2}\d{1,4}[A-Za-z]?|[A-Za-z]))?";
        const string figureCall=@"(?<![A-Za-z0-9_./:@-])(?i:Figs?\.)[ \t]*(?<picture>"+noteId+@")(?![A-Za-z0-9_]|[./][A-Za-z0-9])";
        static readonly Regex linkedNote=new Regex(
            @"\((?:(?<modifier>(?i:Supplementary|Supplemental|Appendix|Extended Data))[ \t]+)?"+
            @"(?<kind>(?i:Figures?|Figs?\.?|Tables?))[ \t]+(?<label>"+noteId+@")"+
            @"[,;][ \t]*(?<url>https?://[^\s()<>{}]{1,600})\)"+
            @"(?=[\s.,;:!?]|$)",RegexOptions.CultureInvariant);
        static readonly Regex noteWords=new Regex(
            @"^(?:(?:补充(?:材料|资料)?|附录|扩展数据|附加|补遗|Supplementary|Supplemental|Appendix|ExtendedData))?"+
            @"(?:表格?|图表?|Figures?|Figs?\.?|Tables?)[.。:：]?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string RestoreLinkedNote(string line,string result) {
            if(line.IndexOf("://",StringComparison.Ordinal)<0 || result.IndexOf("://",StringComparison.Ordinal)<0) return result;
            foreach(Match m in linkedNote.Matches(line)) {
                string url=m.Groups["url"].Value;
                int index=result.IndexOf(url,StringComparison.Ordinal);
                if(index<1 || index!=result.LastIndexOf(url,StringComparison.Ordinal) ||
                    line.IndexOf(url,StringComparison.Ordinal)!=line.LastIndexOf(url,StringComparison.Ordinal)) continue;
                int stop=index+url.Length;
                while(stop<result.Length && (result[stop]==' ' || result[stop]=='\t')) stop++;
                if(stop==result.Length || "）)".IndexOf(result[stop])<0) continue;
                int start=index-1;
                while(start>=0 && start>=index-48 && "（()）\r\n".IndexOf(result[start])<0) start--;
                if(start<0 || start<index-48 || "（(".IndexOf(result[start])<0) continue;
                if(start>0 && result.LastIndexOfAny(new[]{'(','（'},start-1)>
                    result.LastIndexOfAny(new[]{')','）'},start-1)) continue;
                string prior=result.Substring(start+1,index-start-1).Trim();
                string modifier=m.Groups["modifier"].Value.ToLowerInvariant();
                string intro=modifier==""?"":modifier=="appendix"?"附录":modifier=="extended data"?"扩展数据":"补充";
                string label=m.Groups["kind"].Value.StartsWith("T",StringComparison.OrdinalIgnoreCase)?"表":"图";
                string number=m.Groups["label"].Value;
                // A link in prose might have moved inside unrelated text.
                // Do not consume that text, other numbers or another link.
                string following=result.Substring(stop+1);
                bool extra=Regex.IsMatch(following,@"^[.。][)）]\z") && line.EndsWith(m.Value+".",StringComparison.Ordinal) &&
                    result.Count(c=>c==')' || c=='）')==1+result.Count(c=>c=='(' || c=='（');
                if(prior.Length!=0) {
                    string compact=Regex.Replace(prior,@"[ \t]","").TrimEnd(',', ';','，','；','、',':','：');
                    if(!extra && compact==intro+label+number) continue;
                    if(!compact.EndsWith(number,StringComparison.Ordinal) ||
                       !noteWords.IsMatch(compact.Substring(0,compact.Length-number.Length))) continue;
                }
                string note="（"+intro+label+number+"，"+url+"）";
                if(extra) following="。";
                if(Regex.IsMatch(following,@"^\.(?:\s|$)")) following="。"+following.Substring(1);
                result=result.Substring(0,start)+note+following;
            }
            return result;
        }
        static string AttachReference(string text,string note) {
            string result=text.TrimEnd();
            int pos=result.Length;
            while(pos>0 && "。！？.!?".IndexOf(result[pos-1])>=0) --pos;
            return result.Insert(pos,note);
        }
        // Only the final reference group may be absent. Verify every other
        // slot and the sentence, then reuse the existing response instead
        // of resampling with less context. Quantities keep the full retry.
        static readonly Regex unwrapped=new Regex(@"(?<![A-Za-z0-9_\[【［])QG(0|[1-9][0-9]{0,2})(?![A-Za-z0-9_\]】］])");
        // Avoid a second model pass only when the response has
        // retained every index, with exactly one ordinary Chinese term
        // missing its pair of delimiters. Never infer any missing index.
        static string RestoreUnwrapped(NativeFragment f,string response) {
            if(f.Values.Count<2 || !response.Contains("QG") || f.Text.Contains("QG") ||
               f.Plan.Personal.Count!=0 || f.Values.Count!=f.Originals.Count ||
               placeholder.Matches(response).Count+1!=f.Values.Count) return null;
            var bare=unwrapped.Matches(response);
            if(bare.Count!=1) return null;
            var m=bare[0];
            int i=Int32.Parse(m.Groups[1].Value);
            if(i>=f.Values.Count || !f.Plan.Terms.ContainsKey(f.Originals[i]) ||
               !Regex.IsMatch(f.Values[i],@"^[\u3400-\u9fff]{2,32}$") || response.Contains(f.Values[i])) return null;
            string fixedText=response.Insert(m.Index+m.Length,"]").Insert(m.Index,"[");
            string answer=RestoreSlots(fixedText,f.Values,placeholder);
            return answer!=null && Language.Review(f.Text,answer)==null?answer:null;
        }
        static string RestoreEndnote(NativeFragment fragment,string response) {
            var m=Regex.Match(fragment.Text,@"(?<refs>(?:\[\d{1,4}(?:[,\-–][ \t]*\d{1,4}){0,15}\][ \t]*){1,6})[.!?]?\z");
            if(!m.Success || m.Index==0) return null;
            string head=fragment.Text.Substring(0,m.Index).TrimEnd();
            if(!Regex.IsMatch(head,@"[A-Za-z]{3}") || Regex.IsMatch(head,@"(?:https?://\S+|[.!?])$")) return null;
            string refs=m.Groups["refs"].Value.TrimEnd();
            int retain=fragment.Values.Count-refs.Count(c=>c=='[');
            if(retain<0 || !fragment.Originals.Skip(retain).SequenceEqual(Regex.Matches(refs,@"\[[^\]]+\]").Cast<Match>().Select(n=>n.Value)))
                return null;
            var slots=fragment.Values.Take(retain).ToList();
            if(slots.Any(s=>Regex.IsMatch(s,@"\d"))) return null;
            string text=RestoreSlots(response,slots,placeholder);
            if(String.IsNullOrWhiteSpace(text) || !Regex.IsMatch(text,@"[\u3400-\u9fff]") ||
               Regex.IsMatch(text,@"[\[\]［］]") || !Measurement.SameNumbers(head,text)) return null;
            return AttachReference(text,refs);
        }
        sealed class NativeFragment {
            internal string Text,Protected,Ready;
            internal bool Gap;
            internal Language Plan;
            internal List<string> Values=new List<string>(),Originals=new List<string>();
        }
        static List<NativeFragment> PrepareBatch(Options o,Language input,string source,CancellationToken stop) {
            var output=new List<NativeFragment>();
            foreach(string block in Regex.Split(source,@"((?:\r?\n)+)")) {
                if(block.Length==0) continue;
                if(String.IsNullOrWhiteSpace(block)) {output.Add(new NativeFragment {Ready=block});continue;}
                int cap=input.Direction==2?148:520;
                // Short parallel clauses of opposite polarity can collapse
                // to one meaning in a joint translation. Preserve ordering and
                // make the native batch translate the sentences independently.
                var lines=block.Length<Math.Min(cap,180)?new[]{block}:ReadingLanguage.Bounded(block,input.Direction,cap,false).ToArray();
                if(input.Direction==1 && lines.Length==1 && block.Length<360 && input.Personal.Count==0 &&
                   Regex.IsMatch(block,@"(?i)^(?:(?:more|better|higher|faster|longer|greater)\b[^.!?]+[.!?]\s+(?:less|fewer|worse|lower|slower|shorter)|(?:less|fewer|worse|lower|slower|shorter)\b[^.!?]+[.!?]\s+(?:more|better|higher|faster|longer|greater))\b"))
                    lines=Regex.Split(block,@"(?i)(?<=[.!?])\s+(?=(?:more|better|higher|faster|longer|greater|less|fewer|worse|lower|slower|shorter)\b)");
                for(int i=0;i<lines.Length;i++) {
                    stop.ThrowIfCancellationRequested();
                    string line=lines[i];
                    var plan=source.Length>300 && line!=source?Language.Section(o,input,line):input;
                    if(input.Direction==1 && !o.Explain && plan.Personal.Count==0)
                        line=TranslationAudit.NativePhrasing(line);
                    if(input.Direction==2 && !o.Explain && plan.Personal.Count==0)
                        line=Regex.Replace(line,@"(?<=[。！？])(?=[\u3400-\u9fffA-Za-z0-9])"," ");
                    var f=new NativeFragment {Plan=plan,Text=line,Gap=i>0};
                    output.Add(f);
                    if(!o.ForceEngine && plan.Terms.TryGetValue(line,out f.Ready)) continue;
                    string pattern=String.Join("|",plan.Terms.Keys.OrderByDescending(x=>x.Length).Select(Regex.Escape));
                    if(pattern!="") pattern=@"(?<![a-zA-Z0-9])(?:"+pattern+@")(?![a-zA-Z0-9])|";
                    if(input.Direction==1 && plan.Personal.Count==0) {
                        if(!o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick")) {
                            pattern=TranslationAudit.Change+@"(?<changeNote> *"+statsGroup+")?|"+timeClause+"(?:"+periodNote+@"|(?<note> *"+statsGroup+"))?|"+pattern;
                            if(TranslationStyle.Research.IsMatch(line) || o.Biomedical ||
                                Regex.IsMatch(line,@"(?i)\b(?:followed|duration|observation|ages?|children|adults?|adolescents?|infants?|participants?|exposure|periods?)\b"))
                                pattern=durationRange+"|"+pattern;
                        }
                        pattern=statsGroup+"|"+pattern;
                        if(!o.Explain && line.IndexOf("fig",StringComparison.OrdinalIgnoreCase)>=0)
                            pattern=figureCall+"|"+pattern;
                    }
                    // Chinese predicates with negative significance often
                    // become the nonstandard English word "unstatistical".
                    // Only replace when the predicate is syntactically complete.
                    if(input.Direction==2 && plan.Personal.Count==0 && !o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick"))
                        pattern=@"(?<nonsig>(?<=仍|仍然|依然|尚|也|均|都|差异|变化|差别)(?:无|没有|不具有|未见)统计学(?:意义|显著性))(?=[。，；！]|$)|"+pattern;
                    if(input.Direction==2 && plan.Personal.Count==0 && Magnitude.ExplicitMoney(line))
                        pattern=Magnitude.Money+"|"+pattern;
                    if(input.Direction==2 && plan.Personal.Count==0 && Magnitude.Present(line))
                        pattern=Magnitude.Chinese+"|"+pattern;
                    if(plan.Personal.Count==0) {
                        if(line.Contains(".")) {
                            // The zh-en model already retains numbered names.
                            // Extra slots can displace the surrounding action.
                            bool dotted=input.Direction==2 || line.Contains("@") ||
                                Regex.IsMatch(line,@"(?i)\b(?:file(?:s|name)?|path|folder|directory|archive|variable|field|column|link)\b");
                            pattern=(line.Contains("@")?Language.Mail+"|":"")+
                                (input.Direction==1?Language.FileLabel+"|":"")+
                                (dotted?Language.DottedName+"|":"")+pattern;
                        }
                        if(input.Direction==2 && !o.Explain && (line.Contains("按钮") || line.Contains("菜单") ||
                           line.Contains("选项") || line.Contains("键") || line.Contains("工具栏")))
                            pattern+=@"(?<![A-Za-z0-9_])[A-Za-z][A-Za-z0-9_-]{1,31}(?=[”’」』】""]?\s*(?:按钮|菜单|选项|键|工具栏))|";
                        if(line.IndexOfAny(new[]{'⁻','⁺'})>=0)
                            pattern=@"(?<![A-Za-z])[A-Z][a-z]?[¹²³⁴⁵⁶⁷⁸⁹]?[⁺⁻]|"+pattern;
                    }
                    // A target-language caption, quoted string or name is
                    // already in Chinese. Passing it through the en-zh input
                    // vocabulary may turn it into unrelated Han characters.
                    if(input.Direction==1 && !o.Explain && Regex.IsMatch(line,@"[\u3400-\u9fff]") &&
                       !plan.Personal.Any(t=>Regex.IsMatch(t,@"[\u3400-\u9fff]")))
                        pattern+=@"[\u3400-\u9fff]+|";
                    pattern+=scientific;
                    f.Protected=(line.Contains("QG") || line.Contains("ZXQ"))?line:Regex.Replace(line,pattern,m=>{
                        if(Regex.IsMatch(m.Value,@"^\d+(?:\.\d+)?$")) return m.Value;
                        string replacement;
                        if(m.Groups["scaled"].Success) {
                            replacement=Magnitude.English(line,m);
                            if(replacement==m.Value) return m.Value;
                        }
                        else if(m.Groups["picture"].Success) replacement="图"+m.Groups["picture"].Value;
                        else if(m.Groups["cash"].Success) replacement=Magnitude.MoneyInEnglish(m);
                        else if(m.Groups["nonsig"].Success) replacement="not statistically significant";
                        else if(m.Groups["trend"].Success) replacement=TranslationAudit.Movement(m)+m.Groups["changeNote"].Value;
                        else if(m.Groups["period"].Success) replacement=RangeMeasurement(m,line);
                        else if(m.Groups["stat"].Success) replacement=TimeMeasurement(m);
                        else if(!plan.Terms.TryGetValue(m.Value,out replacement)) replacement=m.Value;
                        else if(input.Direction==1 && !plan.Personal.Contains(m.Value)) {
                            var names=Language.TechnicalName.Matches(m.Value).Cast<Match>().Select(x=>x.Value)
                                .Where(x=>!Language.ContainsSymbol(replacement,x)).Distinct().ToArray();
                            if(names.Length==1 && names[0]==m.Value && (Regex.IsMatch(m.Value,@"[\d\-⁺⁻]|RNA$") ||
                                Language.TechnicalName.IsMatch(replacement))) replacement=m.Value;
                            else if(names.Length>0) replacement+=" ("+String.Join("、",names)+")";
                        }
                        f.Values.Add(replacement);
                        f.Originals.Add(m.Value);
                        return "[QG"+(f.Values.Count-1)+"]";
                    });
                    if(input.Direction==1 && f.Values.Count>0 && plan.Personal.Count==0 && !line.Contains("QG"))
                        f.Protected=Regex.Replace(f.Protected,@",\s+(\[QG([0-9]+)\]),(?=\s)",m=>{
                            string original=f.Originals[int.Parse(m.Groups[2].Value)];
                            return Regex.IsMatch(original,@"(?i)^(?:but )?not (?:their|our|his|her|my|your)\b")?" "+m.Groups[1].Value:m.Value;
                        });
                }
            }
            return output;
        }
        static async Task<string> NativeLine(Options options,Process child,string text,CancellationToken stop,List<string> slots=null) {
            string result=(await NativeBatch(child,new[]{text},stop).ConfigureAwait(false))[0];
#if QUICKGLOSS_TEST
            if(options.RecordLocal!=null) {
                if(slots!=null) options.RecordLocal(new {input=text,retry=true,slots=slots.ToArray()},result);
                else options.RecordLocal(new {input=text,retry=true},result);
            }
#endif
            return result;
        }
        // Each field is base64, so tabs and newlines in the text cannot
        // alter the request framing. A one-item batch retains the old protocol.
        internal sealed class EmptyFragment:Problem {
            internal EmptyFragment():base("本地模型返回空译文，请连同上下文选取。") {}
        }
        static async Task<string[]> NativeBatch(Process child,string[] texts,CancellationToken stop) {
            string parts=String.Join("\t",texts.Select(s=>Convert.ToBase64String(utf8.GetBytes(s))));
            await child.StandardInput.WriteLineAsync(parts).ConfigureAwait(false);
            string data=await child.StandardOutput.ReadLineAsync().ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if(data==null) throw new Problem("本地翻译进程已结束，请重试或修复内置资源。");
            var result=data.Split('\t');
            if(result.Length!=texts.Length) throw new Problem("本地翻译批次返回的段落数不匹配。");
            return result.Select(x=>utf8.GetString(Convert.FromBase64String(x))).ToArray();
        }
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string name,IntPtr file,uint flags);
        [DllImport("bergamot.dll",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr translator_initialize(IntPtr[] configs,int count);
        [DllImport("bergamot.dll",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr translator_translate_multiple(IntPtr engine,IntPtr[] text,UIntPtr count,[MarshalAs(UnmanagedType.I1)]bool html);
        [DllImport("bergamot.dll",CallingConvention=CallingConvention.Cdecl)] static extern void translator_free_translations(IntPtr items);
        [DllImport("bergamot.dll",CallingConvention=CallingConvention.Cdecl)] static extern void translator_free(IntPtr engine);
        internal static int Worker(string direction) {
            SetErrorMode(3);
            if(direction!="zh-en" && direction!="en-zh") return 2;
            string wd=Path.GetFullPath(Catalog.Mozilla);
            Environment.CurrentDirectory=wd;
            // Resolve only the distribution's native library. Test workers run from the test build.
            if(!File.Exists(Path.Combine(wd,direction+".yml"))) return 3;
            if(LoadLibraryEx(Path.Combine(wd,"bergamot.dll"),IntPtr.Zero,0x900)==IntPtr.Zero) return 4;
            IntPtr path=Marshal.StringToHGlobalAnsi(direction+".yml"), engine=IntPtr.Zero;
            try {
                engine=translator_initialize(new[]{path},1);
                if(engine==IntPtr.Zero) return 5;
                string line;
                while((line=Console.ReadLine())!=null) {
                    var inputs=line.Split('\t');
                    if(inputs.Length>12 || line.Length>200000) return 9;
                    var pointers=new IntPtr[inputs.Length];
                    IntPtr output=IntPtr.Zero;
                    try {
                        for(int i=0;i<inputs.Length;i++) {
                            var bytes=Convert.FromBase64String(inputs[i]);
                            pointers[i]=Marshal.AllocHGlobal(bytes.Length+1);
                            Marshal.Copy(bytes,0,pointers[i],bytes.Length);Marshal.WriteByte(pointers[i],bytes.Length,0);
                        }
                        output=translator_translate_multiple(engine,pointers,new UIntPtr((uint)pointers.Length),false);
                        if(output==IntPtr.Zero) return 6;
                        for(int i=0;i<inputs.Length;i++) {
                            IntPtr ptr=Marshal.ReadIntPtr(output,i*IntPtr.Size);
                            if(ptr==IntPtr.Zero) return 7;
                            int n=0;
                            while(n<200000 && Marshal.ReadByte(ptr,n)!=0) n++;
                            var translated=new byte[n];Marshal.Copy(ptr,translated,0,n);
                            inputs[i]=Convert.ToBase64String(translated);
                        }
                        Console.WriteLine(String.Join("\t",inputs));
                    } finally {
                        foreach(var ptr in pointers) if(ptr!=IntPtr.Zero) Marshal.FreeHGlobal(ptr);
                        if(output!=IntPtr.Zero) translator_free_translations(output);
                    }
                }
                return 0;
            } catch {return 8;}
            finally {if(engine!=IntPtr.Zero) translator_free(engine);Marshal.FreeHGlobal(path);}
        }
    }
}
