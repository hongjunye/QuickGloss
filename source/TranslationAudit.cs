using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // Only change the notation of an equivalent value. Missing or contradictory
    // measurements must stay visible for review instead of being reconstructed.
    internal static class TranslationAudit {
        // Preserve each independent sample denominator. Ignore dates, numbered
        // sections, and ordinal references such as "page 2 of 4".
        static readonly Regex pair=new Regex(@"(?<![A-Za-z0-9.,+−-])([0-9]{1,6}) (?:out )?of (?:(?<article>the) )?([0-9]{1,6})(?![A-Za-z0-9]|[.,]\d|-\w)",RegexOptions.IgnoreCase);
        internal static IEnumerable<KeyValuePair<string,string>> Ratios(string text,bool reading=false) {
            if(!reading && !Regex.IsMatch(text,@"(?i)\b(?:patients?|adults?|children|events?|participants?|cent(?:er|re)s?|cases?|samples?|sites?|reviews?|visits?|groups?|clinics?|subjects?|respondents?|trials?|studies|measurements?|observations?|reports?|records?|tests?|majority|minority|proportion|responses?|treatment|placebo|findings?)\b")) yield break;
            var seen=new HashSet<string>();
            foreach(Match m in pair.Matches(text)) {
                if(m.Groups["article"].Success && !reading) continue;
                if(Ordinal(text,m)) continue;
                string a=m.Groups[1].Value,b=m.Groups[2].Value;
                if(int.Parse(a)>int.Parse(b) || int.Parse(b)==0 || !seen.Add(m.Value)) continue;
                yield return new KeyValuePair<string,string>(m.Value,a+"/"+b);
            }
        }
        internal static bool ContainsCounts(string text,string output) {
            var actual=Regex.Matches(output,@"\d+(?:\.\d+)?").Cast<Match>().Select(m=>m.Value).ToList();
            return Regex.Matches(text,@"\d+(?:\.\d+)?").Cast<Match>().All(m=>actual.Remove(m.Value));
        }
        static readonly Regex years=new Regex(@"(?i)(?<![\w.])\d+(?:\.\d+)?\s+(years?)\b");
        static readonly Regex explicitAge=new Regex(@"(?i)\b(?:ag(?:e|ed|es|ing)|old|older|young(?:er|est)?|birthdays?|child(?:ren)?|adolescents?|adults?|infants?|teenagers?|elderly|pediatric|paediatric|under|over|turned|turns)\b");
        internal static string YearUnit(string text) {
            var m=years.Match(text);
            return m.Success && !explicitAge.IsMatch(text)?m.Groups[1].Value:null;
        }
        static readonly Dictionary<string,string> aliases=new Dictionary<string,string> {
            {"个月","month"},{"月","month"},{"星期","week"},{"周","week"},{"年","year"},{"天","day"},{"日","day"},
            {"小时","hour"},{"分钟","minute"},{"秒","second"},{"例患者","patient"},{"名患者","patient"},
            {"名受试者","participant"},{"名参与者","participant"},{"个百分比点","percentage point"},{"个百分点","percentage point"}
        };
        static readonly Regex original=new Regex(@"(?i)(?<![\dA-Za-z.])([1-9]\d?)[ -]+(month|week|day|year|hour|minute|second|patient|participant|percentage point)s?\b");
        static readonly Regex localized=new Regex(@"(?<![零〇一二三四五六七八九十百千两第点\d])([一二三四五六七八九两]?十[一二三四五六七八九]?|[一二三四五六七八九两])\s*("+
            String.Join("|",aliases.Keys.OrderByDescending(k=>k.Length))+")");
        static readonly Regex prefixes=new Regex(@"^(?:译文|翻译结果|翻译|Translation|Translated text)\s*[:：]\s*",RegexOptions.IgnoreCase);
        static int Numeral(string word) {
            word=word.Replace('两','二');
            int tens=word.IndexOf('十');
            const string digits="零一二三四五六七八九";
            if(tens<0) return digits.IndexOf(word[0]);
            return (tens==0?1:digits.IndexOf(word[0]))*10+(tens==word.Length-1?0:digits.IndexOf(word[tens+1]));
        }
        internal static string Normalize(string source,string answer,int direction,bool generated) {
            if(String.IsNullOrWhiteSpace(answer)) return answer;
            if(generated && !prefixes.IsMatch(source)) answer=prefixes.Replace(answer.Trim(),String.Empty,1);
            if(direction==2 && !generated && Regex.IsMatch(source,@"[。！？][^。！？]") &&
                !Regex.IsMatch(answer,@"(?i)(?:https?://|www\.|@|10\.\d+/)"))
                answer=Regex.Replace(answer,@"(?<=[a-z]{3}[.!?])(?=[A-Z][a-z]{2,}\b)"," ");
            if(direction!=1 || !Regex.IsMatch(source,@"\d")) return answer;
            var values=original.Matches(source).Cast<Match>().Select(m=>m.Groups[1].Value+" "+m.Groups[2].Value.ToLowerInvariant()).ToList();
            if(values.Count>0) answer=localized.Replace(answer,m=>{
                int n=Numeral(m.Groups[1].Value);
                string unit=m.Groups[2].Value;
                if(!values.Remove(n+" "+aliases[unit])) return m.Value;
                // Do not touch a calendar month, e.g. "三月".
                if(unit=="月" || unit=="日") return m.Value;
                return n+" "+unit;
            });
            // Preserve compound dose notation; a denominator is part of a unit.
            foreach(var pair in new[]{new[]{"mg/kg","毫克/千克"},new[]{"mg/kg","毫克/公斤"},new[]{"mg/dL","毫克/分升"},
                new[]{"mg/mL","毫克/毫升"},new[]{"ng/mL","纳克/毫升"},new[]{"μg/mL","微克/毫升"}}) {
                if(!source.Contains(pair[0]) || !answer.Contains(pair[1])) continue;
                answer=Regex.Replace(answer,@"(?<![\d.])(\d+(?:\.\d+)?)\s*"+Regex.Escape(pair[1]),m=>
                    Regex.IsMatch(source,@"(?<![\d.])"+Regex.Escape(m.Groups[1].Value)+@"\s*"+Regex.Escape(pair[0])+@"(?![a-zA-Z/])")?
                    m.Groups[1].Value+" "+pair[0]:m.Value);
            }
            return answer;
        }
        // Normalize a copy for comparison only. Keep the original numeral in
        // the source. "三月" and "十日" could be dates so leave those alone.
        internal static string CompareRegister(string text,string opposite) {
            // Preserve the warning for undefined abbreviations, wrong
            // discounts, and any language where the equivalence is unclear.
            if(Regex.IsMatch(text,@"^(?:TBH|IMO|IMHO|NGL|FYI|IDK)\s*[,，:：]")) {
                text=Regex.Replace(text,@"^(TBH|IMO|IMHO|NGL|FYI|IDK)(?=\s*[,，:：])",m=>{
                    string expected=m.Value=="FYI"?"供你参考|提醒一下|顺便说|提一下":
                        m.Value=="IDK"?"我也?不(?:清楚|知道|确定)":m.Value.EndsWith("O")?"我看|我觉得|我认为|依我|我个人":"说实话|坦白说|说真|老实说";
                    return Regex.IsMatch(opposite,@"^\s*(?:"+expected+")")?String.Empty:m.Value;
                });
            }
            if(text.Contains("折") && opposite.Contains("%")) {
                text=Regex.Replace(text,@"(?<![一二三四五六七八九十零\d.])([一二三四五六七八九1-9])([一二三四五六七八九1-9]?)\s*折",m=>{
                    const string digits="零一二三四五六七八九";
                    Func<string,int> number=s=>s.Length==0?0:Char.IsDigit(s[0])?s[0]-'0':digits.IndexOf(s[0]);
                    int saved=100-number(m.Groups[1].Value)*10-number(m.Groups[2].Value);
                    return Regex.IsMatch(opposite,@"(?i)\bsave\s+"+saved+@"\s*%|(?<![\d.])"+saved+@"\s*%\s+off\b")?saved+"%":m.Value;
                });
            }
            return text;
        }
        static readonly string[] countWords="zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen twenty".Split(' ');
        static readonly Regex wordCount=new Regex(@"(?i)(?<![A-Za-z-])("+String.Join("|",countWords)+@")(?=\s+(?:patients?|participants?|subjects?|samples?|groups?|events?|trials?|studies|sites?|cases?|cohorts?|treatments?|visits?|cent(?:er|re)s?)\b)");
        // A small cardinal can turn into an English word. Keep the input
        // notation only for an existing, unambiguous equivalent followed by
        // a count noun. Never guess a quantity or rewrite part of a compound.
        static readonly Regex EnglishCount=new Regex(@"(?i)(?<![A-Za-z\d-])("+String.Join("|",countWords.Skip(1))+@")(?=\s+(?:(?:additional|duplicate|new|missing|other|original|eligible|independent|serious|adverse|clinical|separate|related|unrelated) +){0,2}(?:patients?|participants?|subjects?|samples?|groups?|events?|trials?|studies|sites?|cases?|cohorts?|treatments?|visits?|cent(?:er|re)s?|records?|papers?|reports?|results?|documents?|tests?|sets?|files?|readers?|questions?|reviews?|of them|observations?|errors?|mistakes?|lectures?|sessions?|meetings?|respondents?|volunteers?|tickets?|seats?|copies|books?|messages?|surveys?|data points?|measurements?|deaths?|doses?|devices?|vehicles?|teams?|classes|trips?)\b)");
        // A visit that was never made and a participant lost to follow-up
        // have different meanings. Match both the clinical predicate and
        // the corresponding subject count, not all uses of "visit".
        internal static string FollowUp(string source,string english) {
            if(!source.Contains("失访") || Regex.IsMatch(source,"未访|没有访|未就诊|未复诊|没有复诊")) return english;
            const string amount=@"(?<![\d.])(?<count>\d{1,3}(?:,\d{3})+|\d+)";
            const string percentage=@"(?:\s*[（(]\s*(?<pct>\d+(?:\.\d+)?)\s*[%％]\s*[)）])?";
            var lost=Regex.Matches(source,amount+@"\s*(?:[位名例]?(?:患者|受试者|参与者|病人)|人|例)"+percentage+@"\s*(?:已|均)?失访(?=[，、。；\s]|$)").Cast<Match>().ToArray();
            if(lost.Length==0) return english;
            return Regex.Replace(english,amount+@"(?<who>\s+(?:people|patients?|participants?|subjects?|cases?))?"+percentage+@"\s+(?:was|were) not visited\b",m=>{
                string n=m.Groups["count"].Value.Replace(",","");
                if(lost.Count(x=>x.Groups["count"].Value.Replace(",","")==n && x.Groups["pct"].Value==m.Groups["pct"].Value)!=1) return m.Value;
                return Regex.Replace(m.Value,@"(?:was|were) not visited$",n=="1"?"was lost to follow-up":"were lost to follow-up");
            });
        }
        static readonly Regex attrition=new Regex(@"(?<![\d.])(?<n>\d{1,3}(?:,\d{3})+|\d+)\s*(?:[位名例]?(?:患者|受试者|参与者|病人)|人|例)(?:\s*[（(]\s*\d+(?:\.\d+)?\s*[%％]\s*[)）])?\s*(?:已|均)?(?=失访(?:[，、。；\s]|$))");
        internal static string InlineFollowUp(string text) {
            if(!text.Contains("失访") || Regex.IsMatch(text,@"(?:没有|不足|未满|少于|多于|超过|至多|至少|不到)\s*\d+\s*(?:人|例|名患者)失访")) return null;
            int pos=0;
            var result=new System.Text.StringBuilder();
            foreach(Match m in attrition.Matches(text)) {
                result.Append(text.Substring(pos,m.Index-pos)).Append(m.Value.TrimEnd());
                result.Append(m.Groups["n"].Value=="1"?" was lost to follow-up":" were lost to follow-up");
                pos=m.Index+m.Length+2;
            }
            if(pos==0) return null;
            result.Append(text.Substring(pos));
            return result.ToString();
        }
        internal static string CountsOf(string source,string target) {
            return Regex.Replace(target,@"(?i)\b("+String.Join("|",countWords.Skip(1))+@")(?= of (?:the )?\d)",m=>{
                string n=Array.IndexOf(countWords,m.Value.ToLowerInvariant()).ToString();
                if(!Regex.IsMatch(source,@"(?<!\d)"+n+@"\s*(?:人|例|名)")) return m.Value;
                return n;
            });
        }
        static readonly Dictionary<string,string> gerunds=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"removing","remove"},{"detaching","detach"},{"disconnecting","disconnect"},{"opening","open"},{"closing","close"},
            {"loosening","loosen"},{"interrupting","interrupt"},{"replacing","replace"},{"dismantling","dismantle"},
            {"breaking","break"},{"disassembling","disassemble"},{"separating","separate"},{"rotating","rotate"},
            {"changing","change"},{"restarting","restart"},{"deleting","delete"},{"modifying","modify"}
        };
        // In a contrast with two scopes of negation the small local
        // models can invert the whole predicate. Move the information
        // restriction to the head of the clause, leaving both noun phrases,
        // their order, the recipient, and the tense unchanged. Keep any
        // qualified or more complex sentence on the ordinary path.
        static readonly Regex disclosure=new Regex(
            @"(?i)^(?<only>only )?(?<a>[^.,:;!?()\r\n]{2,70}),\s+(?<b>(?:(?:but )?not |rather than |as opposed to )[^.,:;!?()\r\n]{2,70}),\s+"+
            @"(?<tense>was|were|is|are) (?<verb>withheld from|not (?:provided|disclosed|released|reported|shown) to|not shared with) "+
            @"(?<to>(?:(?:the|an?|our|their) )?(?:(?:independent|review|ethics|audit|expert|safety|selection|trial|medical|external|steering|advisory) ){0,2}"+
            @"(?:public|reviewers?|council|committees?|staff|audience|participants?|investigators?|assessors?|observers?|patients?|readers?|members?|panels?|teams?|board|judges?|monitors?|researchers?|analysts?|physicians?))(?<stop>[.!]?)$");
        internal static string ScopeDisclosure(string source) {
            if(source.Length>280 || source.IndexOf(',')<0) return source;
            var m=disclosure.Match(source);
            if(!m.Success || !Regex.IsMatch(m.Groups["a"].Value,@"(?i)\b(?:information|names?|identit(?:y|ies)|results?|outcomes?|observations?|data|scores?|details?|estimates?|assignments?|findings?|reports?|measurements?|records?|statistics|evidence|figures?|labels?|allocations?|dates?)\b") ||
                Regex.IsMatch(m.Groups["a"].Value,@"(?i)\b(?:only|never|no|not|neither|if|unless|none)\b")) return source;
            string verb=m.Groups["verb"].Value.ToLowerInvariant();
            string link=Regex.IsMatch(m.Groups["tense"].Value,@"(?i)^w")?" was ":" is ";
            return (m.Groups["only"].Success?"The only information ":"The information ")+
                (verb=="withheld from"?"not disclosed to":verb)+" "+m.Groups["to"].Value+link+
                m.Groups["a"].Value+", "+m.Groups["b"].Value+m.Groups["stop"].Value;
        }
        internal static string NativePhrasing(string source) {
            source=ScopeDisclosure(source);
            if(Regex.IsMatch(source,@"(?i)\b(?:information|results?|data|reports?|findings?|identities|names?|records?|scores?|details?)\b"))
                source=Regex.Replace(source,@"(?i)\b(was|were|is|are) withheld from (?=(?:the |a )?(?:reviewers?|panel|committee|participants?|patients?|researchers?|investigators?|assessors?|observers?|readers?|public)\b)","$1 not disclosed to ");
            if(source.IndexOf("without",StringComparison.OrdinalIgnoreCase)>=0 &&
                Regex.IsMatch(source,@"(?i)\b(?:can be|may be|possible to|permits?|allows?|capable of|removable|adjustable|accessible|replaceable|operable)\b") &&
                !Regex.IsMatch(source,@"(?i)\b(?:cannot|not|never|can.t|unable)\b"))
                source=Regex.Replace(source,@"(?i)\bwithout ([a-z]+ing)\b",m=>{
                    string verb;
                    return gerunds.TryGetValue(m.Groups[1].Value,out verb)?"without having to "+verb:m.Value;
                });
            return source;
        }
        internal static string EnglishCounts(string source,string answer) {
            const string classifier=@"\s*[名位组例项起个份家次所种人处场台门张条本卷节章套辆封支剂队]";
            if(!Regex.IsMatch(source,@"[0-9]"+classifier)) return answer;
            var matches=EnglishCount.Matches(answer).Cast<Match>().ToArray();
            if(matches.Length==0) return answer;
            return EnglishCount.Replace(answer,m=>{
                int n=Array.IndexOf(countWords,m.Value.ToLowerInvariant());
                if(Regex.IsMatch(answer,@"(?<!\d)"+n+@"(?!\d)") ||
                    matches.Count(x=>String.Equals(x.Value,m.Value,StringComparison.OrdinalIgnoreCase))!=1 ||
                    Regex.IsMatch(answer.Substring(0,m.Index),@"(?i)(?:\b(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundred|thousand|million)(?: and)?\s+|\bpoint\s+)$")) return m.Value;
                return Regex.Matches(source,@"(?<![A-Za-z\d.,±−+-])"+n+classifier).Count==1?n.ToString():m.Value;
            });
        }
        internal static string CompareCounts(string text,string opposite) {
            if(Regex.IsMatch(opposite,@"\d")) {
                text=wordCount.Replace(text,m=>{
                    int n=Array.IndexOf(countWords,m.Value.ToLowerInvariant());
                    return Regex.IsMatch(opposite,@"(?<![\d.])"+n+@"(?![\d.])\s*(?:名|位|组|例|项|起|个|份|家|次|所|种|人)")?n.ToString():m.Value;
                });
                text=Regex.Replace(text,@"(?<![零〇一二三四五六七八九十百千两第点\d])([一二三四五六七八九两]?十[一二三四五六七八九]?|[一二三四五六七八九两])(?=名|位|组|例|项|起|份|家|次|所|种)",m=>{
                    int n=Numeral(m.Value);
                    return Regex.IsMatch(opposite,@"(?i)(?<![\d.])"+n+@"\s+(?:patients?|participants?|subjects?|samples?|groups?|events?|trials?|studies|sites?|cases?|cohorts?|treatments?|visits?|cent(?:er|re)s?)\b")?n.ToString():m.Value;
                });
            }
            // English plural suffixes need not be repeated after a Chinese classifier.
            return Regex.Replace(text,@"(?<![A-Za-z0-9])([A-Z]{2,9})s(?![A-Za-z0-9])",m=>
                Regex.IsMatch(opposite,@"(?<![A-Za-z0-9])"+m.Groups[1].Value+@"(?![A-Za-z0-9])")?m.Groups[1].Value:m.Value);
        }
        internal static string CompareDurations(string text,string opposite) {
            if(!Regex.IsMatch(text,"[一二三四五六七八九十两]") || !Regex.IsMatch(opposite,@"\d")) return text;
            return localized.Replace(text,m=>{
                string unit=m.Groups[2].Value;
                if(!Regex.IsMatch(unit,@"^(?:秒|分钟|小时|天|周|星期|个月|年)$")) return m.Value;
                int n=Numeral(m.Groups[1].Value);
                if(!Regex.IsMatch(opposite,@"(?i)(?<![\d.])"+n+@"\s+"+aliases[unit]+@"s?\b")) return m.Value;
                return n+" "+aliases[unit]+" ";
            });
        }
        internal static string SharedDuration(string text,string opposite) {
            if(text.IndexOf(" and ",StringComparison.OrdinalIgnoreCase)<0) return text;
            return Regex.Replace(text,@"(?i)(?<![a-z\d.,+-])(\d+(?:\.\d+)?) and (\d+(?:\.\d+)?) (years|months|days|weeks)\b",m=>{
                string a=m.Groups[1].Value,b=m.Groups[2].Value;
                string zh=new Dictionary<string,string>{{"years","年"},{"months","个月"},{"days","天"},{"weeks","周"}}[m.Groups[3].Value.ToLowerInvariant()];
                if(!Regex.IsMatch(opposite,@"(?<![\d.])"+Regex.Escape(a)+@"\s*"+zh+@"\s*(?:和|及|与|、)\s*"+Regex.Escape(b)+@"\s*"+zh)) return m.Value;
                return a+" "+m.Groups[3].Value+" and "+b+" "+m.Groups[3].Value;
            });
        }
        const string groupLead=@"\s*(?:个|份|例|名|次|位|家|项|人|所|个可用)?(?:[\u3400-\u9fff ]{0,14}?)中[，,]?\s*";
        const string groupVerb=@"(?:的|仅有|有|仅|则有|只有|共有|共|已有|仍有|尚有|现有|就有)\s*";
        const string groupText=groupLead+"(?:"+groupVerb+")?";
        static bool Ordinal(string text,Match m) {
            string before=text.Substring(Math.Max(m.Index-18,0),Math.Min(m.Index,18));
            return Regex.IsMatch(before,@"(?i)\b(?:vol(?:ume)?|part|page|chapter|panel|appendix|unit|phase|stage|day|week|month|year|step|item|figure|table|section|number|version|grade|wave|group|visit|dose|trial|case)\s+$");
        }
        // If a translation states "a out of b" as "in a there were b",
        // raw numbers can still be in exactly the source order. Never
        // approve the inverted relation on the strength of the digits.
        static bool ReversedCount(string text,string answer) {
            if(!answer.Contains("中") || text.IndexOf(" of ",StringComparison.OrdinalIgnoreCase)<0) return false;
            int checkedPairs=0;
            foreach(Match count in pair.Matches(text)) {
                if(++checkedPairs>24) break;
                string n=count.Groups[1].Value,d=count.Groups[2].Value;
                if(Ordinal(text,count) || int.Parse(n)>=int.Parse(d)) continue;
                if(Regex.IsMatch(answer,@"(?<![a-zA-Z\d.,+−-])"+n+groupLead+groupVerb+d+@"(?![\d%％]|[.,]\d|[年月日天周岁])"))
                    return true;
            }
            return false;
        }
        // Canonicalize count pairs for comparison only. Retain their
        // positions relative to rates, units and neighbouring data.
        internal static bool AlignCounts(ref string source,ref string answer) {
            if(source.IndexOf(" of ",StringComparison.OrdinalIgnoreCase)<0 || !Regex.IsMatch(answer,@"[\u3400-\u9fff]")) return false;
            string original=source;
            var counts=pair.Matches(original).Cast<Match>().Where(m=>!Ordinal(original,m)).Take(25).ToArray();
            if(counts.Length==0 || counts.Length>24) return false;
            int start=0;
            var spans=new List<Match>();
            foreach(var count in counts) {
                string n=count.Groups[1].Value,d=count.Groups[2].Value;
                if(int.Parse(n)>int.Parse(d) || int.Parse(d)==0) return false;
                var value=new Regex(@"(?<![a-zA-Z\d.+−-])(?:"+n+@"\s*[/／]\s*"+d+"|"+d+groupText+n+@")(?!\d|[.,]\d)");
                var span=value.Match(answer,start);
                if(!span.Success) return false;
                start=span.Index+span.Length;spans.Add(span);
            }
            for(int i=counts.Length-1;i>=0;i--) {
                // A site number or date often moves before a count in
                // Chinese. Only rates assigned across multiple groups
                // need positional anchors in the residual comparison.
                string anchor=counts.Length>1 && source.IndexOfAny(new[]{'%','％'})>=0?
                    " "+counts[i].Groups[1].Value+"/"+counts[i].Groups[2].Value+" ":" ";
                source=source.Remove(counts[i].Index,counts[i].Length).Insert(counts[i].Index,anchor);
                answer=answer.Remove(spans[i].Index,spans[i].Length).Insert(spans[i].Index,anchor);
            }
            return true;
        }
        // Absolute levels ("to") and changes ("by") are different even
        // when they have the same value. Only match a complete percent, never
        // a fragment of a range, tied level, or percentage-point expression.
        internal const string Change=
            @"(?i:\b(?<trend>rose|increased|grew|climbed|fell|decreased|declined|dropped)\s+(?<rel>by|to)\s+(?<quantity>\d+(?:\.\d+)?\s*[%％])(?:(?:,\s*|\s+)not\s+(?<contrast>by|to)\s+(?<comparison>\d+(?:\.\d+)?\s*[%％]))?)(?![\dA-Za-z%％]|\s*(?:[-–—±]|to\s+\d))";
        internal static string Movement(Match m) {
            bool up=Regex.IsMatch(m.Groups["trend"].Value,@"(?i)^(?:rose|increased|grew|climbed)$");
            bool to=m.Groups["rel"].Value.Equals("to",StringComparison.OrdinalIgnoreCase);
            var label=up?"上升":"下降";
            string value=label+(to?"至":"了")+m.Groups["quantity"].Value;
            if(m.Groups["comparison"].Success) value+="，而非"+label+
                (m.Groups["contrast"].Value.Equals("to",StringComparison.OrdinalIgnoreCase)?"至":"了")+m.Groups["comparison"].Value;
            return value;
        }
        static bool WrongChange(string text,string output) {
            if(text.IndexOfAny(new[]{'%','％'})<0 || !Regex.IsMatch(output,@"[\u3400-\u9fff]")) return false;
            foreach(Match m in Regex.Matches(text,Change)) {
                bool to=m.Groups["rel"].Value.Equals("to",StringComparison.OrdinalIgnoreCase);
                string value=Regex.Escape(m.Groups["quantity"].Value.TrimEnd('%','％').TrimEnd())+@"\s*[%％]";
                var position=Regex.Match(output,@"(?:增|升|降|减|长|跌|涨|落|低|少|高)(?<p>至|到|了)\s*"+value);
                if(position.Success && (position.Groups["p"].Value!="了")!=to) return true;
            }
            return false;
        }
        // A single affirmative comparative clause cannot reverse a
        // leading quantity. Skip comparisons that name both directions or
        // turn a limit into a negative (no more than, not less than).
        internal static bool ReversedQuantity(string text,string output) {
            if(text.Length>250 || String.IsNullOrEmpty(output) ||
                !Regex.IsMatch(text,@"(?i)^\s*(?:less|fewer|more) +[a-z]") ||
                Regex.IsMatch(text,@"(?i)\b(?:than|not|no|without|never)\b")) return false;
            bool less=Regex.IsMatch(text,@"(?i)\b(?:less|fewer)\b");
            bool more=Regex.IsMatch(text,@"(?i)\bmore\b");
            if(less==more) return false;
            return QuantityPolarity(output)==(less?1:-1);
        }
        internal static int QuantityPolarity(string output) {
            bool lower=Regex.IsMatch(output,"更少|较少|减少|降低|更低|节省|更短|缩短|变少|更小|减轻|省下|少些|少一点|少花");
            bool higher=Regex.IsMatch(output,"更多|较多|增加|升高|更高|更长|延长|变多|更大|多些|多一点|多花");
            return lower==higher?0:lower?-1:1;
        }
        internal static bool ReversedContrast(string text,string output) {
            if(Regex.IsMatch(text,@"(?i)\b(?:neither\b|not\b|never\b|no\b).{1,160}\beven (?:after|before|with|when)\b") &&
                Regex.IsMatch(output,@"(?:未|没有|不|无)[^。！？]{0,70}(?:即使|尽管|哪怕)[^，。！？]{0,20}(?:仍|还|依然|也)(?:然|会|可|能|有可能|已|将)*(?:达到|具有|存在|出现|观察到|发生|增加|降低|显著)"))
                return true;
            return Regex.IsMatch(text,@"(?i),\s*(?:but )?not (?:the )?[A-Za-z-]+,") &&
                Regex.IsMatch(output.TrimStart(),@"^(?:而非|而不是|并非|非但|但非|而不包括)");
        }
        internal static bool LostNegation(string source,string answer) {
            return Regex.IsMatch(source,@"(?i)\b(not|never|no|without|neither|didn.t)\b") && !Regex.IsMatch(answer,"别(?=担心|着急|介意|生气|紧张|往心里去)|未(?!来)|不(?!良|同|确定性)|无|否|没|缺(?!陷)|非(?!常)|勿");
        }
        internal static bool MissingMedian(string text,string answer) {
            return text.IndexOf("median",StringComparison.OrdinalIgnoreCase)>=0 &&
                Regex.IsMatch(text,@"(?i)\bmedian\b") && Regex.IsMatch(text,@"\d") &&
                Regex.IsMatch(answer,@"均值|均数|平均") && !Regex.IsMatch(answer,"中位|中值");
        }
        internal static string Semantic(string text,string output) {
            if(Regex.IsMatch(text,@"\b(?i:last|next) (?:January|February|March|April|May|June|July|August|September|October|November|December)\b") &&
               !Regex.IsMatch(text,@"(?i)\b(?:this year|current year|\d{4})\b") &&
               Regex.IsMatch(output,@"今年[一二三四五六七八九十\d ]+月")) return "请核对相对月份及其所属年份";
            if(text.Length<280 && disclosure.IsMatch(text) && ScopeDisclosure(text)!=text &&
                (!Regex.IsMatch(output,@"(?:未|没|不)[^。；，]{0,18}(?:披露|公开|提供|分享|共享|透露|告知|报告|公布|送交|展示|显示|获知|传达|递交|接收|收到|通知|知悉|发布)|隐瞒|保密") ||
                 Regex.IsMatch(output,@"(?:未|没|不)[^。；，]{0,15}(?:隐瞒|保密)"))) return "请核对哪些信息未被披露";
            if(text.Contains("失访") && Regex.IsMatch(output,@"(?i)\b(?:lost (?:their |the )?access|not visited|was missed|were missed|missed (?:the |a |their )?(?:visit|appointment)s?)\b"))
                return "请核对失访与访视记录";
            if(Regex.IsMatch(text,@"(?i)\bwithout (?:disconnecting|detaching|removing|opening|separating|disassembling|replacing)\b") &&
                !Regex.IsMatch(text,@"(?i)\b(?:cannot|not|never|unable)\b") && Regex.IsMatch(output,@"(?:不可|不能|无法)(?:被|直接|自行|正常)?(?:拆|分离|移除|取下|打开|断开|更换)"))
                return "请核对“无需”和“无法”的区别";
            if(ReversedCount(text,output)) return "请核对总数与其中人数或项数是否颠倒";
            if(ReversedQuantity(text,output)) return "请核对比较方向是否相反";
            var unitReview=StatisticalValues.Review(text,output);
            if(unitReview!=null) return unitReview;
            if(StatisticalValues.ChangedInterval(text,output)) return "请区分贝叶斯可信区间和置信区间";
            if(StatisticalValues.Swapped(text,output)) return "请核对统计指标与数值的对应关系";
            if(WrongChange(text,output)) return "请核对变动幅度和变动后的数值";
            if(ReversedContrast(text,output)) return "请核对否定关系及比较对象";
            if(Regex.IsMatch(text,"无统计学意义|不具有统计学显著性|没有统计学意义") &&
                !Regex.IsMatch(output,@"(?i)\b(?:not|no|non-?|lack\w*|insignificant|without|failed|didn.t|wasn.t|weren.t|nonsignificant)\b"))
                return "请核对译文的统计显著性";
            if(output.Contains("\uFFFD") && !text.Contains("\uFFFD")) return "译文出现无法识别的字符，请核对";
            foreach(Match m in Regex.Matches(text,@"(?<![A-Za-z0-9])(?:[αβγρτΔδ]|χ²|R²|r|t|z|F)\s*(?:[<>]=?|=|≥|≤|≈)\s*[−+-]?\d+(?:\.\d+)?")) {
                if(!Regex.Replace(output,@"\s+","").Replace('−','-').Contains(Regex.Replace(m.Value,@"\s+","").Replace('−','-')))
                    return "请核对统计参数及比较符号";
            }
            if(Regex.IsMatch(text,@"(?i)\bbut not (?!only\b|necessarily\b)(?:the )?[A-Za-z-]+") &&
                Regex.IsMatch(output,@"(?:但|而|不过)(?:是|却)?[这该本那]?(?:些|名)?(?:患者|病人|受试者|治疗组|对照组|安慰剂组|评审者|评估者|研究者|研究人员|研究人员组|调查人员)[)）]"))
                return "请核对两组的否定关系";
            if(output.Contains("岁") && (YearUnit(text)!=null ||
               Regex.IsMatch(output,@"(?:随访|追踪|观察|随诊)(?:时长|时间|年限|期|期限|年龄)?[为达约共了是 ]{0,5}\d+(?:\.\d+)?\s*岁")))
                return "请核对年龄与时间长度";
            if(Regex.IsMatch(text,@"(?i)\b(?:confidence|credible|prediction) interval(?:s)? (?:excluded?|excludes?|included?|includes?|crossed|spanned|contained?)\s+(?:0|1)\b") &&
                Regex.IsMatch(output,@"(?:区间|范围)[^。；，\n]{0,15}[01]\s*(?:例|个病例|名|位)")) return "请核对区间界值，可能误译为病例数";
            if(Regex.IsMatch(text,@"(?i)\b(?:(?:lack|absence) of statistical significance|not statistically significant|did not reach statistical significance|no statistically significant)\b") &&
                !Regex.IsMatch(output,@"(?:不|未|无|没有|缺乏|并非)[^。！？；\n]{0,9}(?:显著|统计学)|差异不大|统计学上并?不显著"))
                return "请核对统计显著性与否定关系";
            if(MissingMedian(text,output)) return "请核对中位数与均值";
            if(Regex.IsMatch(text,@"(?i)\b(?:arithmetic mean|mean\s+(?:was|is|of|age|value|±|=))") &&
                Regex.IsMatch(output,@"中位|中值") && !Regex.IsMatch(output,"均值|均数|平均")) return "请核对均值与中位数";
            if(Regex.IsMatch(text,@"(?i)\bpercentage points?\b") && Regex.IsMatch(output,"[\u3400-\u9fff]") &&
                !Regex.IsMatch(output,"百分点|百分比点")) return "请核对百分点与百分比";
            if(text.Length>=24 && String.Equals(text.Trim(),output.Trim(),StringComparison.OrdinalIgnoreCase) &&
                Regex.Matches(text,@"[a-zA-Z]{3,}|[\u3400-\u9fff]").Count>=4) return "译文与原文相同，请核对漏译";
            if(output.Length>22 && output.Length<24001) {
                var parts=Regex.Split(output,@"[。！？\n]|(?<=\.)\s+").Select(s=>s.Trim()).Where(s=>s.Length>=9).ToArray();
                for(int i=1;i<parts.Length;i++)
                    if(parts[i-1]==parts[i] && !Regex.IsMatch(text,@"(.{9,100}[.!?。！？])\s*\1"))
                        return "译文出现重复语句，请核对";
            }
            return null;
        }
    }
}
