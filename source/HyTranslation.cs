using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    // Hy-MT3 is a translation model. Its native template has no default system
    // message. Keep the reference terms, instruction and source in a single turn.
    internal static class HyTranslation {
        internal static IEnumerable<string> Segments(string text,int direction) {
            int cap=direction==2?650:1250;
            // The density of one table-like paragraph should not force a
            // whole article into sentence-by-sentence decoding. Bound each
            // original paragraph first, then decide for that group alone.
            if(text.Length<=cap && !Separate(text,direction)) {yield return text;yield break;}
            foreach(var line in Regex.Split(text,@"\r?\n+").Where(l=>!String.IsNullOrWhiteSpace(l)))
                foreach(var block in ReadingLanguage.Bounded(line,direction,cap,true)) {
                    if(!Separate(block,direction)) {yield return block;continue;}
                    foreach(var part in ReadingLanguage.Bounded(block,direction,cap,false)) yield return part;
                }
        }
        static bool Separate(string text,int direction) {
            if(direction!=1 || text.Length<365) return false;
            int quantities=Regex.Matches(text,@"\d+(?:\.\d+)?").Count;
            // About one measurement every 7–9 English words. Also isolate
            // long lists of coded identifiers with adjacent measurements.
            return quantities>=8 && 50L*quantities>=text.Length && Regex.IsMatch(text,@"\d\s*%|[≥<≤>−]|\d,\d{3}\b") ||
                quantities>=3 && Measurement.Symbols(text).Take(5).Count()==5 &&
                Regex.IsMatch(text,@"[A-Z]{2,}/[A-Z]{2,}|\d\s*\(\d+%");
        }
        static bool Careful(Options o,Language plan,string text) {
            if(plan.Direction!=1 || o.Explain) return false;
            if(text.Length>=90 && Regex.IsMatch(text,@"\b[a-z]{3,}\b") &&
                Measurement.Symbols(text).Take(3).Count()==3) return true;
            return Measurement.Dense(text) && Regex.IsMatch(text,@"\d\s*%|[≥<≤>−]|\d,\d{3}\b|\d\s*\(");
        }
        // A paper's subject does not make each title, citation fragment
        // or chart label a numerical finding. Mentioning specific statistics
        // without any corresponding input can cause them to appear in output.
        static readonly Regex statistics=new Regex(
            // "Means" often names a device or method in a patent.
            @"(?i)\b(?:medians?|mean|average|confidence intervals?|CI|IQR|SD|quartiles?|percentiles?|standard deviations?|p[ -]?value)\b"+
            @"|\b(?:arithmetic|geometric|pooled|harmonic|sample|population|group|least[- ]squares|adjusted|estimated|weighted|marginal)\s+means\b"+
            @"|\bmeans\s*(?:[±=]|(?:of\s+(?:the\s+)?(?:group|sample|cohort)s?|and\s+(?:variances|standard errors)|were\s+compared)\b)"+
            @"|(?:中位|平均|均值|置信区间|显著性|百分位|标准差|四分位)");
        internal static string Instruction(Options o,Language plan,string text) {
            bool chinese=plan.Direction==1;
            var prompt=new StringBuilder();
            if(o.Explain && !String.IsNullOrWhiteSpace(o.Context)) {
                prompt.Append("〖背景信息〗\n").Append(o.Context.Substring(0,Math.Min(o.Context.Length,800)))
                    .Append("\n仅翻译待翻译文本中所选词语，按背景信息确定词义。\n");
            }
            var ratios=chinese && !o.Explain?TranslationAudit.Ratios(text).Take(8).ToArray():new KeyValuePair<string,string>[0];
            var hints=plan.Hints(text,true).Where(t=>t.Value.Length<120 && !t.Value.Contains("；"));
            // A negated contrast is a relation, not a list of glossary
            // replacements. Preserve its grammar and the user's own terms.
            if(o.ReaderRetry || (chinese && Regex.IsMatch(text,@"(?i),\s*(?:but )?not (?:the )?[A-Za-z-]+,|\bneither\b.+\bnor\b")))
                hints=hints.Where(t=>plan.Personal.Contains(t.Key));
            if(chinese && !o.Explain && !o.Biomedical && plan.StyleHint==TranslationMode.Extended && plan.Requested!=TranslationMode.Literal)
                hints=hints.Concat(Expressions.Hints(text).Where(t=>!plan.Terms.Keys.Any(k=>t.Key.IndexOf(k,StringComparison.OrdinalIgnoreCase)>=0 ||
                    k.IndexOf(t.Key,StringComparison.OrdinalIgnoreCase)>=0)).Take(4));
            var terms=ratios.Length==0?hints.Take(12).ToArray():
                hints.Where(t=>plan.Personal.Contains(t.Key)).Concat(o.ReaderRetry?Enumerable.Empty<KeyValuePair<string,string>>():ratios).Take(12).ToArray();
            // A short measurement such as an SD and its number is one
            // immutable span in a table or result. Keeping the span together
            // also avoids a redundant local retry for a missing label.
            if(chinese && !o.Explain && !o.ReaderRetry && plan.Personal.Count==0) {
                var labels=Regex.Matches(text,@"(?<![A-Za-z0-9])(?:SD|SE|SEM)\s*(?:[=:,]\s*)?[−+-]?\d+(?:\.\d+)?(?![0-9]|[.,]\d|[eE][-+]?\d)")
                    .Cast<Match>().Select(m=>m.Value).Where(s=>s.Length<=24).Distinct().Take(4)
                    .Select(s=>new KeyValuePair<string,string>(s,s));
                terms=terms.Concat(labels).ToArray();
            }
            bool careful=Careful(o,plan,text);
            if(careful && !o.ReaderRetry) {
                var symbols=Measurement.Symbols(text).Where(t=>t.Length<=24 && !plan.Personal.Contains(t)).Distinct().Take(8)
                    .Select(t=>new KeyValuePair<string,string>(t,t));
                terms=terms.Concat(symbols).Take(20).ToArray();
            }
            if(chinese && o.ReaderPassage && !o.Explain && !o.ReaderRetry && plan.Personal.Count==0) {
                // The translation model's native term template can protect
                // an identifier without spelling it out. Never displace a
                // custom term or an existing glossary entry.
                var clinical=ReadingFormat.ClinicalTerms(text).Distinct().Take(6).ToArray();
                var literal=ReadingFormat.Symbols(text).Where(code=>code.Length<=15 &&
                    !clinical.Any(t=>t.Key.EndsWith(" "+code,StringComparison.Ordinal)) &&
                    !terms.Any(t=>t.Key==code || t.Value.Contains(code))).Take(8)
                    .Select(code=>new KeyValuePair<string,string>(code,code)).ToArray();
                terms=clinical.Concat(terms).Concat(literal)
                    .Take(26).ToArray();
            }
            string year=chinese && !o.Explain?TranslationAudit.YearUnit(text):null;
            if(year!=null && terms.Any(t=>t.Key.IndexOf(year,StringComparison.OrdinalIgnoreCase)>=0)) year=null;
            if(o.ReaderRetry && chinese && !o.Explain && plan.Personal.Count==0 &&
                !o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick") && text.IndexOf("median",StringComparison.OrdinalIgnoreCase)>=0) {
                var label=Regex.Match(text,@"(?i)\bmedian(?: age)?\b");
                if(label.Success)terms=terms.Concat(new[]{new KeyValuePair<string,string>(label.Value,
                    label.Value.Contains(" ")?"中位年龄":"中位数")}).ToArray();
            }
            if(terms.Length!=0 || year!=null) {
                prompt.Append("参考下面的翻译：\n");
                if(year!=null) prompt.Append(year).Append(" 翻译成 年\n");
                foreach(var t in terms) prompt.Append(t.Key).Append(" 翻译成 ").Append(t.Value.Replace("\r"," ").Replace("\n"," ")).Append('\n');
            }
            if(o.ReaderRetry) prompt.Append("核对主客体和否定词，逐项保留原文的数量、比较符号及缩写。\n");
            else if(careful) {
                if(text.Contains("%")) prompt.Append("括号里的百分比、各组人数和区间均须逐一保留。");
                prompt.Append("照录英文缩写、数值、单位和符号，保留否定和不确定性。\n");
            }
            else if(o.ReadingText && !statistics.IsMatch(text)) {
                // Prefer the model's basic translation template on headings.
                if(text.Length>=45 && Regex.IsMatch(text,@"\d"))
                    prompt.Append("原文中的数字、单位和缩写保持不变。\n");
            }
            else if(o.Biomedical || TranslationStyle.Research.IsMatch(text) || Regex.IsMatch(text,@"\d")) {
                prompt.Append("准确保留数字、单位、统计符号与缩写，区分均值和中位数，保留否定和不确定性。\n");
                if(Regex.IsMatch(text,@"(?i)\b(?:intervals?|CI)\b|区间"))
                    prompt.Append("区间包含或排除的数值是统计界值，不是人数。\n");
            }
            if(o.TableCell || o.ReaderHeading) prompt.Append(o.TableCell?"保持表格单元格简洁。\n":"保持标题简洁。\n");
            else if(plan.Requested!=TranslationMode.Auto)
                prompt.Append(plan.StyleHint==TranslationMode.Extended?"忠实原意，表达自然地道。\n":"尽量保留原句结构和用词。\n");
            prompt.Append(chinese?"将以下文本翻译为简体中文":"将以下文本翻译为英语")
                .Append("，注意只需要输出翻译后的结果，不要额外解释：\n\n");
            return prompt.ToString();
        }
        internal static object Payload(Options o,Language plan,string text) {
            // Reusing the previous selection's KV prefix changed the raw
            // translation when the same inputs were submitted in reverse.
            // Cache complete results by document/style instead.
            return new {stream=true,cache_prompt=false,temperature=(o.ReaderRetry || Careful(o,plan,text)?0.0:o.Biomedical || TranslationStyle.Research.IsMatch(text) || Regex.IsMatch(text,@"\d")?0.2:0.7),top_p=0.6,top_k=20,repeat_penalty=1.05,seed=42,
                max_tokens=Math.Min(4096,Math.Max(128,128+text.Length*(plan.Direction==2?3:2))),
                messages=new[]{new {role="user",content=Instruction(o,plan,text)+text}}};
        }
        static readonly string[] meta={"括号里的百分比、各组人数","照录英文缩写、数值","准确保留数字","逐项保留原文","核对主客体","将以下文本翻译为","注意只需要输出","参考下面的翻译",
            "区间包含或排除的数值","仅翻译待翻译文本","忠实原意，表达自然","尽量保留原句结构",
            "Translate the following text into","Return the translation only","保留否定和不确定性","不要额外解释"};
        // In the reverse direction a translation model sometimes translates
        // its instructions into English, even merging them with the first
        // source sentence. Never splice that sentence or infer the missing text.
        static readonly string[] openings={"preserve","preserving","retain","keep","maintain",
            "please ","accurately ","carefully ","strictly ","exactly "};
        static readonly Regex numericIntro=new Regex(
            @"\A(?:(?:please|accurately|carefully|strictly|exactly)\s+){0,2}"+
            @"(?:preserv(?:e|ing)|retain(?:ing)?|keep(?:ing)?|maintain(?:ing)?)\s+"+
            @"(?:(?:all|the|original|following)\s+){0,3}(?:numbers?|numerical values?|digits?|figures?|values?)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex numericList=new Regex(
            @"\bunits?\b.{0,35}\bstatistical (?:symbols?|signs?|notation)\b.{0,28}\babbreviations?\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex quotedNumbers=new Regex(
            @"统计(?:学)?(?:符号|标记|记号)|(?:保留|保持|保全|照录|保存|保有|不得更改).{0,20}(?:数字|数值|缩写|单位)"+
            @"|\bstatistical (?:symbols?|signs?|notation)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // Avoid delaying ordinary prose beginning with "Please" or "Keep".
        // The final token in a streaming message may be only part of a word.
        static readonly string[] introWords={"please","accurately","carefully","strictly","exactly",
            "preserve","preserving","retain","retaining","keep","keeping","maintain","maintaining",
            "all","the","original","following","number","numbers","numerical","value","values",
            "digit","digits","figure","figures","unit","units","statistical","symbol","symbols",
            "sign","signs","notation","and","abbreviation","abbreviations"};
        static bool NumericEcho(string original,string start,bool partial) {
            if(start[0]>127) return false;
            bool possible=false;
            foreach(string word in openings) {
                if(partial && word.StartsWith(start,StringComparison.OrdinalIgnoreCase)) return true;
                if(start.StartsWith(word,StringComparison.OrdinalIgnoreCase)) {possible=true;break;}
            }
            if(!possible) return false;
            var intro=numericIntro.Match(start);
            if(intro.Success && numericList.IsMatch(start.Substring(intro.Length,Math.Min(140,start.Length-intro.Length))))
                return !quotedNumbers.IsMatch(original);
            if(!partial || start.Length>120 || Regex.IsMatch(start,@"[^A-Za-z\s,;:、，]")) return false;
            var tokens=Regex.Matches(start,"[A-Za-z]+");
            for(int i=0;i<tokens.Count;i++) {
                string token=tokens[i].Value;
                if(i==tokens.Count-1) return introWords.Any(w=>w.StartsWith(token,StringComparison.OrdinalIgnoreCase));
                if(!introWords.Contains(token,StringComparer.OrdinalIgnoreCase)) return false;
            }
            return false;
        }
        internal static bool Echo(string original,string answer,bool partial=false) {
            if(String.IsNullOrWhiteSpace(answer)) return false;
            string start=answer.TrimStart();
            if(NumericEcho(original,start,partial)) return true;
            bool fragment=start.Contains("单位、统计符号") || start.Contains("原文中的数字、单位和缩写保持不变") ||
                start.Contains("区分均值和中位数，保留否定") || partial && start.Length<18 &&
                ("严格保留数字、单位、统计符号".StartsWith(start,StringComparison.Ordinal) ||
                "数字、单位、统计符号".StartsWith(start,StringComparison.Ordinal) ||
                "保留数字、单位、统计符号".StartsWith(start,StringComparison.Ordinal) ||
                "原文中的数字、单位和缩写保持不变".StartsWith(start,StringComparison.Ordinal));
            if(fragment && !Regex.IsMatch(original,@"(?i)\b(?:statistical (?:signs|symbols|notation)|preserv(?:e|ing)|retain(?:ing)?)\b|统计符号|保留(?:原文|数字|数值)"))
                return true;
            foreach(string p in meta) {
                if(!(start.Contains(p) || partial && p.StartsWith(start,StringComparison.Ordinal)) || original.Contains(p)) continue;
                // A source can itself quote a translation instruction.
                if(p=="Translate the following text into" && Regex.IsMatch(original,@"(?:请)?(?:将|把)?(?:以下|下面|下列).{0,12}翻译(?:为|成)")) continue;
                if(p=="Return the translation only" && Regex.IsMatch(original,@"(?:只|仅).{0,8}(?:译文|翻译结果|翻译后的结果)")) continue;
                return true;
            }
            return false;
        }
        internal static async Task<string> Translate(HttpClient client,Options o,Language plan,string text,Action<string> progress,CancellationToken stop) {
            if(plan.Direction==1 && !o.Explain && plan.Personal.Count==0)
                text=TranslationAudit.ScopeDisclosure(text);
            bool careful=Careful(o,plan,text);
            var notes=careful && !o.ReaderRetry && plan.Personal.Count==0?new AnchoredNotes(text):null;
            string raw=null;
            if(notes!=null && notes.Request!=text) {
                var answer=await Request(client,o,plan,notes.Request,p=>progress(notes.Present(p,true)),stop).ConfigureAwait(false);
                if(!Echo(text,answer)) raw=notes.Restore(answer);
                if(raw!=null) progress(raw);
            }
            if(raw==null) raw=await Request(client,o,plan,text,progress,stop).ConfigureAwait(false);
            if(Echo(text,raw)) {
                raw=await Request(client,o,plan,text,progress,stop,true).ConfigureAwait(false);
                if(Echo(text,raw)) throw new Problem("本地模型没有返回有效译文，请缩短原文或换用其他本地档位。");
            }
            if(!o.ReaderRetry && !o.Explain && plan.Direction==1 && plan.Personal.Count==0 &&
               !o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick")) {
                string revised=raw.Contains("个")?StatisticalValues.LimitWording(text,raw):raw;
                if(o.ReaderPassage) revised=KeepLabel(plan,text,revised);
                if(revised!=raw) {raw=revised;progress(raw);}
            }
            // Keep the usual translation context on the first try.
            // A suspect scale can be retried locally using an equivalent
            // unscaled decimal, even if it involves billions or trillions.
            if(!o.ReaderRetry && !o.Explain && plan.Personal.Count==0 && (Magnitude.Present(text) || plan.Direction==2 && Magnitude.ExplicitMoney(text)) && !Magnitude.Matches(text,raw)) {
                string expanded=Magnitude.ExpandForModel(text);
                if(expanded!=text) {
                    var retry=o.Select(o.Snapshot());
                    retry.ReaderRetry=true;
#if QUICKGLOSS_TEST
                    retry.RecordLocal=o.RecordLocal;
#endif
                    try {
                        var target=await Request(client,retry,plan,expanded,delegate{},stop).ConfigureAwait(false);
                        if(!Echo(text,target) && Magnitude.Matches(text,target) && TranslationAudit.Semantic(text,target)==null &&
                           !TranslationAudit.LostNegation(text,target)) {progress(target);return target;}
                    } catch(Problem) {stop.ThrowIfCancellationRequested();}
                }
            }
            if(!o.ReaderRetry && !o.Explain && plan.Direction==1 && (TranslationAudit.Ratios(text).Any() && !TranslationAudit.ContainsCounts(text,raw) ||
                MissingIdentifier(text,raw,plan) || careful && !Measurement.Equivalent(text,raw) || TranslationAudit.ReversedContrast(text,raw) ||
                plan.Personal.Count==0 && !o.Local.GeneralFirst && !o.Local.Disabled.Contains("quick") &&
                    TranslationAudit.MissingMedian(text,raw))) {
                // The second attempt is local, never an additional paid call.
                var retry=o.Select(o.Snapshot());
                retry.ReaderRetry=true;
#if QUICKGLOSS_TEST
                retry.RecordLocal=o.RecordLocal;
#endif
                try {
                    var next=await Request(client,retry,plan,text,delegate{},stop).ConfigureAwait(false);
                    // A reader may otherwise send the same deterministic repair
                    // twice, even when this validated second choice was declined.
                    if(o.ReaderPassage) o.ReaderCorrectionTried=true;
                    if(!Echo(text,next) && !MissingIdentifier(text,next,plan) && TranslationAudit.ContainsCounts(text,next) &&
                        (Language.Review(text,next)==null || careful && (!Measurement.Equivalent(text,raw) || !Measurement.SameSymbols(text,raw)) &&
                            Measurement.Equivalent(text,next) && Measurement.SameSymbols(text,next) &&
                            !TranslationAudit.LostNegation(text,next) && TranslationAudit.Semantic(text,next)==null)) {
                        progress(next);return next;
                    }
                } catch(Problem) {stop.ThrowIfCancellationRequested();}
            }
            return raw;
        }
        // The model sometimes translates the entire term but drops
        // the short label. Require a single plain abbreviation already
        // present in both the input and the chosen glossary entry. Do
        // not infer its expansion or relocate any numerical suffix.
        internal static string KeepLabel(Language plan,string source,string answer) {
            if(plan.Direction!=1 || plan.Personal.Count>0 || plan.Terms.Count==0 ||
                source.Length>1800 || !plan.Terms.Values.Any(s=>s.EndsWith("）",StringComparison.Ordinal))) return answer;
            var names=Language.TechnicalName.Matches(source);
            if(names.Count!=1 || !Regex.IsMatch(names[0].Value,@"^[A-Z]{2,7}$") ||
                answer.IndexOf(names[0].Value,StringComparison.OrdinalIgnoreCase)>=0 ||
                Language.TechnicalName.IsMatch(answer)) return answer;
            var code=names[0].Value;
            var suffix="（"+code+"）";
            foreach(var pair in plan.Terms) {
                if(!pair.Value.EndsWith(suffix,StringComparison.Ordinal) || pair.Key.IndexOf(' ')<0 ||
                    !pair.Key.Contains(code) || !source.Contains(pair.Key)) continue;
                var term=pair.Value.Substring(0,pair.Value.Length-suffix.Length);
                if(!Regex.IsMatch(term,@"^[\u3400-\u9fff、]{4,36}$")) continue;
                int i=answer.IndexOf(term,StringComparison.Ordinal);
                if(i<0 || i!=answer.LastIndexOf(term,StringComparison.Ordinal) ||
                    Regex.IsMatch(answer.Substring(i+term.Length),@"^\s*[(（\[【A-Za-z]")) continue;
                return answer.Insert(i+term.Length,suffix);
            }
            return answer;
        }
        static bool MissingIdentifier(string text,string answer,Language plan) {
            if(text.Length>1800 || !TranslationStyle.Research.IsMatch(text) && !Regex.IsMatch(text,@"\d")) return false;
            return Language.TechnicalName.Matches(text).Cast<Match>()
                .Any(m=>Regex.IsMatch(m.Value,@"\d|RNA|Ig[A-Z]|^[A-Z]{2,7}$") && !plan.Personal.Contains(m.Value) &&
                    !Language.ContainsSymbol(answer,m.Value));
        }
        static async Task<string> Request(HttpClient client,Options o,Language plan,string text,Action<string> progress,CancellationToken stop,bool simple=false) {
            object body=Payload(o,plan,text);
            if(simple) {
                var fallback=new StringBuilder();
                foreach(var t in plan.Hints(text,true).Where(t=>plan.Personal.Contains(t.Key)).Take(12)) {
                    if(fallback.Length==0) fallback.Append("参考下面的翻译：\n");
                    fallback.Append(t.Key).Append(" 翻译成 ").Append(t.Value.Replace("\r"," ").Replace("\n"," ")).Append('\n');
                }
                fallback.Append("Translate the following text into ").Append(plan.Direction==1?"Simplified Chinese":"English")
                    .Append(". Return the translation only:\n\n").Append(text);
                body=new {stream=true,cache_prompt=false,temperature=0.0,top_p=0.6,top_k=20,repeat_penalty=1.05,seed=42,max_tokens=4096,
                    messages=new[]{new {role="user",content=fallback.ToString()}}};
            }
            using(var request=new HttpRequestMessage(HttpMethod.Post,"v1/chat/completions")) {
                request.Content=new StringContent(new JavaScriptSerializer().Serialize(body),Encoding.UTF8,"application/json");
                using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false))
                using(stop.Register(response.Dispose)) {
                    if(!response.IsSuccessStatusCode) throw new Problem("均衡模型未能处理这段文字，请缩短后重试。");
                    using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var reader=new StreamReader(stream,Encoding.UTF8)) {
                        bool pending=false;
                        var answer=await TranslationClient.ReadChat(reader,p=>{
                            pending=Echo(text,p,true);
                            if(!pending) progress(p);
                        },stop).ConfigureAwait(false);
                        if(pending && !Echo(text,answer)) progress(answer);
#if QUICKGLOSS_TEST
                        if(o.RecordLocal!=null) o.RecordLocal(body,answer);
#endif
                        return answer;
                    }
                }
            }
        }
    }
    internal static partial class LocalEngine {
        static bool ready;
        internal static string Device {get {lock(sync) return active==null?"未加载":"CPU";}}
        // This Windows distribution ships only the CPU runtime on demand.
        // Vulkan stays in the separate benchmark matrix until it improves latency.
        internal static int Threads {get {return Math.Max(1,Math.Min(4,Environment.ProcessorCount/2));}}
        static async Task WaitForServer(Process child,CancellationToken stop) {
            if(ready) return;
            HttpClient client=local;
            using(var startup=CancellationTokenSource.CreateLinkedTokenSource(stop)) {
                startup.CancelAfter(TimeSpan.FromSeconds(60));
                while(!child.HasExited) {
                    startup.Token.ThrowIfCancellationRequested();
                    try {
                        using(var status=await client.GetAsync("health",startup.Token).ConfigureAwait(false))
                            if(status.IsSuccessStatusCode) {ready=true;return;}
                    } catch(HttpRequestException) {}
                    await Task.Delay(90,startup.Token).ConfigureAwait(false);
                }
            }
            throw new Problem("Hy-MT3 进程启动失败，请检查内存和组件版本。");
        }
        static async Task<string> Balanced(Options o,Language plan,string text,Action<string> progress,CancellationToken stop) {
            if(!Catalog.Ready("hy3")) throw new Problem("请在组件管理中安装 Hy-MT3。");
            stop.ThrowIfCancellationRequested();
            var child=Start("hy3",plan.Direction,o.KeepFastWorker);
            await WaitForServer(child,stop).ConfigureAwait(false);
            var pieces=HyTranslation.Segments(text,plan.Direction).ToArray();
            if(pieces.Length<=1) return await HyTranslation.Translate(local,o,plan,text,progress,stop).ConfigureAwait(false);
            var answer=new StringBuilder();
            int pos=0;
            foreach(string part in pieces) {
                stop.ThrowIfCancellationRequested();
                int at=text.IndexOf(part,pos,StringComparison.Ordinal);
                if(answer.Length>0) {
                    string gap=at>=pos?text.Substring(pos,at-pos):"";
                    if(gap.Contains("\n")) answer.Append(gap);
                    else if(plan.Direction==2 || answer[answer.Length-1]<128) answer.Append(' ');
                }
                pos=at<0?pos:at+part.Length;
                var section=Language.Section(o,plan,part);
                string prefix=answer.ToString();
                answer.Append(await HyTranslation.Translate(local,o,section,part,s=>progress(prefix+s),stop).ConfigureAwait(false));
            }
            return answer.ToString();
        }
    }
}
