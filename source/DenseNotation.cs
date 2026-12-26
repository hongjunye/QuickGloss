using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    // Compare the data in a single translation unit. The prose can change
    // order. A percentage and a threshold must retain their sign and value.
    internal static class Measurement {
        internal const string Digits=@"(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?";
        static readonly Regex number=new Regex(Digits);
        static readonly Regex signed=new Regex(@"(?:(?:[≤≥<>]=?|±|−)\s*)?"+Digits+@"(?:[ \t]*[%％])?");
        static readonly Regex symbol=new Regex(@"(?<![A-Za-z0-9])[A-Z]{2,}(?:/[A-Z]{2,})*(?:-\d+)?(?![A-Za-z0-9])");
        static readonly Regex grouped=new Regex(@"(?<![A-Za-z\d.])\d{1,3},\d{3}(?!\d)|\d\s*\(\s*\d+(?:\.\d+)?\s*%\s*\)|\d\s*% *\(\d+(?:\.\d+)?% *CI\b");
        internal static bool Dense(string s) {
            return grouped.IsMatch(s) || (s.Length>=110 && (number.Matches(s).Count>=5 || (Regex.IsMatch(s,@"[<>≥≤±−]") && number.Matches(s).Count>=2)));
        }
        internal static IEnumerable<string> Symbols(string s) {
            return symbol.Matches(s).Cast<Match>().Select(m=>m.Value);
        }
        static string[] Quantities(string text) {
            text=Regex.Replace(text,@"(?<![a-zA-Z0-9])-(?=\d)","−");
            return signed.Matches(text).Cast<Match>().Select(m=>Regex.Replace(m.Value.Replace('％','%'),@"[,\s]","")).ToArray();
        }
        internal static bool SameNumbers(string source,string target) {
            if(String.IsNullOrWhiteSpace(target)) return false;
            var a=Quantities(source);var b=Quantities(target);
            if(a.Length!=b.Length) return false;
            // Check the series independently of duration-first word order.
            if(!a.Where(v=>v.EndsWith("%")).SequenceEqual(b.Where(v=>v.EndsWith("%")))) return false;
            Array.Sort(a,StringComparer.Ordinal);Array.Sort(b,StringComparer.Ordinal);
            return a.SequenceEqual(b);
        }
        // An English month name can legitimately introduce a Chinese
        // month number. A written count can become an Arabic numeral.
        // Only allow the matching extra value, never a missing source
        // value, percentage or gene/protein designation.
        static readonly string[] months={"January","February","March","April","May","June","July","August","September","October","November","December"};
        static readonly string[] small={"zero","one","two","three","four","five","six","seven","eight","nine","ten","eleven","twelve"};
        static readonly Regex coded=new Regex(@"(?<![a-zA-Z0-9])(?:[A-Z]\d+){2,}(?![A-Za-z0-9])");
        internal static bool Equivalent(string source,string target) {
            if(String.IsNullOrWhiteSpace(target)) return false;
            foreach(var m in coded.Matches(source).Cast<Match>().GroupBy(x=>x.Value)) {
                if(Regex.Matches(target,@"(?<![a-zA-Z0-9])"+Regex.Escape(m.Key)+@"(?![A-Za-z0-9])").Count!=m.Count()) return false;
            }
            if(SameNumbers(source,target)) return true;
            var a=Quantities(source);var b=Quantities(target).ToList();
            if(a.Length>=b.Count || !a.Where(v=>v.EndsWith("%")).SequenceEqual(b.Where(v=>v.EndsWith("%")))) return false;
            foreach(string token in a) if(!b.Remove(token)) return false;
            foreach(Match m in Regex.Matches(source,@"\b("+String.Join("|",months)+@")(?=\s+(?:\d{1,2}(?:st|nd|rd|th)?|\d{4})\b)")) {
                string number=(Array.IndexOf(months,m.Value)+1).ToString();
                if(Regex.IsMatch(target,@"(?<!\d)"+number+@"\s*月")) b.Remove(number);
            }
            foreach(Match m in Regex.Matches(source,@"(?i)\b("+String.Join("|",small)+@")(?=\s+(?:\(\d|(?:from|of|for|groups?|participants?|patients?|events?|children|adults?|sites?|cent(?:er|re)s?|trials?|cases?|subjects?|animals?|samples?|days?|visits?|hours?|weeks?|months?|years?)\b))"))
                b.Remove(Array.IndexOf(small,m.Value.ToLowerInvariant()).ToString());
            return b.Count==0;
        }
        // Only when this exact threshold appears once and explicitly
        // qualifies an age. A follow-up duration in years must stay 年.
        internal static string AgeUnit(string source,string result) {
            if(String.IsNullOrWhiteSpace(result) || !result.Contains("年") || source.IndexOf("year",StringComparison.OrdinalIgnoreCase)<0) return result;
            foreach(Match m in Regex.Matches(source,@"(?i)\b(?:ag(?:e|es|ed)|adults?|children|adolescents?|patients?)\s+((?:[<>≤≥]=?\s*)?\d{1,3}(?:[–—-]\d{1,3})?)\s+years?\b")) {
                string n=m.Groups[1].Value;
                string pattern=@"(?<![\d.])"+Regex.Escape(n);
                if(Regex.Matches(source,pattern+@"\s+years?\b",RegexOptions.IgnoreCase).Count!=1) continue;
                if(Regex.Matches(result,pattern+@"\s*[年岁]").Count!=1) continue;
                result=Regex.Replace(result,pattern+@"\s*年(?!龄)",n+"岁");
            }
            return result;
        }
        internal static bool SameSymbols(string source,string target) {
            return Symbols(source).OrderBy(v=>v,StringComparer.Ordinal).SequenceEqual(
                Symbols(target).OrderBy(v=>v,StringComparer.Ordinal));
        }
    }

    // A count and its parenthetical percentage form one datum. A list of
    // estimates also often has a confidence interval attached to each one.
    // Send only unique labels to the model and keep their source annotations
    // locally, exactly as we keep a PDF's inline formula. Duplicate labels,
    // lost labels, reordering, new numbers or ambiguous units all invalidate
    // the attempt. The caller retries with the complete original sentence.
    internal sealed class AnchoredNotes {
        const string decimalNumber=@"\d+(?:\.\d+)?";
        const string bound=@"[−\-+]?"+decimalNumber+@"%?";
        const string interval=@"\d+(?:\.\d+)?%[ \t]*CI[ \t]*[,=:]?[ \t]*"+bound+@"[ \t]*(?:to|[–—-])[ \t]*"+bound;
        static readonly Regex pair=new Regex(@"(?<![A-Za-z\d.,+\-−])(?<key>"+Measurement.Digits+@"%?)[ \t]*\((?<note>"+decimalNumber+@"%|"+interval+@")\)");
        static readonly Regex token=new Regex(@"(?<![A-Za-z\d.])"+Measurement.Digits+@"[%％]?(?![A-Za-z\d]|\.\d)");
        internal readonly string Source;
        internal readonly string Request;
        readonly Dictionary<string,string> notes=new Dictionary<string,string>();
        readonly List<string> order=new List<string>();
        static string Key(string label) {return label.Replace(",","").Replace('％','%');}
        internal AnchoredNotes(string text) {
            Source=text;
            if(!text.Contains("%") || !text.Contains("(")) {Request=text;return;}
            var labels=token.Matches(text).Cast<Match>().Select(m=>Key(m.Value)).ToLookup(x=>x);
            Request=pair.Replace(text,m=>{
                string n=m.Groups["key"].Value,k=Key(n),note=m.Groups["note"].Value;
                if(labels[k].Count()!=1 || notes.ContainsKey(k) || n.EndsWith("%")!=note.Contains("CI")) return m.Value;
                string preceding=text.Substring(Math.Max(0,m.Index-8),Math.Min(m.Index,8));
                if(Regex.IsMatch(preceding,@"[.−\-±><≤≥/]\s*$")) return m.Value;
                order.Add(k);
                notes.Add(k,"（"+note.Replace(" to ","至")+"）");
                return n;
            });
        }
        internal string Present(string candidate,bool partial=false) {
            if(notes.Count==0) return candidate;
            return token.Replace(candidate,m=>{
                if(partial && (m.Index+m.Length==candidate.Length ||
                   Regex.IsMatch(candidate.Substring(m.Index+m.Length),@"^[,.]\d{0,2}$"))) return m.Value;
                string note;
                return notes.TryGetValue(Key(m.Value),out note)?m.Value+note:m.Value;
            });
        }
        internal string Restore(string translated) {
            if(notes.Count==0) return translated;
            if(!Measurement.Equivalent(Request,translated)) return null;
            var actual=token.Matches(translated).Cast<Match>().Select(m=>Key(m.Value)).Where(notes.ContainsKey);
            if(!actual.SequenceEqual(order)) return null;
            string full=Present(translated);
            return Measurement.Equivalent(Source,full)?full:null;
        }
    }

    internal static partial class LocalEngine {
        // For a difficult list of estimates use separate keys for quantities
        // and for names. A bare term placeholder can lose its grammatical
        // role in a chain of counts. Give the native model a quantity in a
        // quantity position. No key is ever exposed to the UI, and no value
        // is filled in from the position of a missing key.
        const string annotation=@"\((?=[^()\r\n]{1,94}\))(?:(?:CrI|to|[A-Zp])|[\d \t,:.;%％+−–—/<>≤≥±=\-]){1,94}\)";
        const string countValue=@"(?<![a-zA-Z0-9.])(?<value>(?:[<>≤≥]=?\s*|[±−])?"+Measurement.Digits+@"(?:\s*[–—]\s*"+Measurement.Digits+@")?)(?<pc>[%％])?(?<tail>[ \t]*"+annotation+@")?(?![a-zA-Z0-9])";
        const string standalone=@"(?<name>\(\s*\d+(?:[,\-–]\s*\d+)+\s*\)|\((?=[^()]{0,96}\bCI\b)(?=[^()]{1,96}[%％])(?:(?:to|CrI)|[A-Zp\d \t,:.;%％+−–—/<>≤≥±=\-]){1,94}\)|(?:[A-Z]\.){2,}(?=[ \t])|[A-Z]\([A-Z]\d+[A-Z]\d+\)(?:[a-z]+\d+)?|[A-Z]/[A-Za-z]+/\d+/\d+)|";
        const string special=@"(?<name>https?://[^\s，。)]+(?<![.,;])|\b(?:19|20)\d{2}[–—-](?:(?:19|20)\d{2}|\d{2})\s+[A-Z]{2,}(?:-\d+)?(?![\w])|(?<![A-Za-z0-9])[A-Z]{2,}(?:/[A-Z]{2,})*(?:-\d+)?(?![a-zA-Z0-9]))";
        static readonly Regex numericFormula=new Regex(@"\(\s*\d+(?:\.\d+)?\s*[+−\-]\s*(?:(?:adjusted|unadjusted|log|mean|median)\s+)?[A-Z]{1,5}\s*\)\s*[x×*]\s*\d+(?:\.\d+)?%?");
        static readonly Regex code=new Regex(@"L(\d+)X");
        static readonly Regex reserved=new Regex(@"(?i)QG|ZXQ|L\d+X");
        sealed class MarkedQuantities {
            internal readonly Dictionary<string,string> Values=new Dictionary<string,string>();
            internal readonly List<string> Words=new List<string>();
            internal readonly string Request;
            internal readonly string Original;
            static readonly Regex Tokens=new Regex(@"(?<![A-Za-z0-9.])(?:"+Measurement.Digits+@")[%％]?(?![A-Za-z0-9]|\.\d)");
            readonly HashSet<string> duration=new HashSet<string>();
            readonly bool list;
            internal MarkedQuantities(NativeFragment data,bool shortNames) {
                Original=data.Text;
                list=Regex.IsMatch(Original,@"(?<!\S)1\)\s[^;]*(?:,\s+(?:and |or )?|;\s+(?:and |or )?)2\)\s");
                string terms=String.Join("|",data.Plan.Terms.Keys.Where(k=>!Measurement.Symbols(k).Any() && !Regex.IsMatch(k,@"\d"))
                    .OrderByDescending(k=>k.Length).Select(Regex.Escape));
                if(shortNames && data.Plan.Personal.Count==0) terms="";
                if(terms.Length>0) terms=@"(?<![a-zA-Z0-9])(?<term>"+terms+@")(?![a-zA-Z0-9])|";
                int start=shortNames?21:43;
                Request=Regex.Replace(Original,"(?<formula>"+numericFormula+")|"+terms+standalone+special+"|"+countValue,m=>{
                    if(m.Groups["formula"].Success) {
                        Words.Add(Regex.Replace(m.Value,@"\b(?:adjusted|unadjusted|mean|median)\b",t=>
                            t.Value=="adjusted"?"调整后":t.Value=="unadjusted"?"未调整":t.Value=="mean"?"平均":"中位").Replace(" x "," × "));
                        return "L"+Words.Count+"X";
                    }
                    if(m.Groups["term"].Success || m.Groups["name"].Success) {
                        string word=m.Value;
                        if(m.Groups["term"].Success) word=data.Plan.Terms[word];
                        else if(shortNames && Regex.IsMatch(word,@"^[A-Z/]+$")) return word;
                        Words.Add(word);
                        return "L"+Words.Count+"X";
                    }
                    var n=m.Groups["value"].Value;
                    if(Regex.IsMatch(n,@"^\d+(?:\.\d+)?$") && !m.Groups["tail"].Success) return m.Value;
                    string key=null;
                    string clean=n.Replace(",","");
                    if(Regex.IsMatch(clean,@"^\d+(?:\.\d+)?$") &&
                       Regex.Matches(Original,@"(?<!\d)"+Regex.Escape(n)+@"(?!\d)").Count==1 &&
                       !Values.ContainsKey(clean+m.Groups["pc"].Value)) key=clean;
                    while(key==null && start<99) {
                        string next=(start++).ToString();
                        if(!Original.Contains(next)) {key=next;break;}
                    }
                    if(key==null) return m.Value;
                    key+=m.Groups["pc"].Value;
                    var unit=Regex.Match(Original.Substring(m.Index+m.Length),@"(?i)^\s*(?:years?|months?|weeks?|days?|hours?|minutes?|seconds?)\b");
                    if(unit.Success) duration.Add(key);
                    Values.Add(key,m.Value);
                    return key;
                });
                if(list) {
                    Request=Regex.Replace(Request,@"(?<!\S)([1-9]\))(?=\s)","($1");
                    // Keep each point and its conjunction visible. A subject
                    // before a numbered chain otherwise swallows the first
                    // label and can turn later labels into measurements.
                    var startOfList=Regex.Match(Request,@"(?i)\bif (they|it|we|he|she) (?=\(1\) )");
                    if(startOfList.Success && Regex.IsMatch(Request,@"[,;] (?:or|and) \([2-9]\) ")) {
                        string pronoun=startOfList.Groups[1].Value;
                        var body=Request.Substring(startOfList.Index+startOfList.Length);
                        body=Regex.Replace(body,@", (?=(?:or |and )?\([2-9]\) )","; ");
                        body=Regex.Replace(body,@"(?<!\S)(\([1-9]\)) ","$1 "+pronoun+" ");
                        Request=Request.Substring(0,startOfList.Index)+"in the following cases: "+body;
                    }
                    if(!shortNames) Request=Regex.Replace(Request,@"(?i)\b(visits|records|measurements|values|responses|reports|dates|data) were missing\b","$1 were not recorded");
                }
            }
            internal string Restore(string candidate) {
                if(String.IsNullOrWhiteSpace(candidate) || candidate.Contains("\uFFFD")) return null;
                var used=new HashSet<string>();
                bool bad=false;
                string restored=Tokens.Replace(candidate,m=>{
                    string value;
                    string k=m.Value.Replace(",","");
                    if(!Values.TryGetValue(k,out value)) return m.Value;
                    if(!used.Add(k)) bad=true;
                    if(!duration.Contains(k) && Regex.IsMatch(candidate.Substring(m.Index+m.Length),@"^\s*(?:岁|年|天|周|个月|小时|分钟|秒)")) bad=true;
                    return value.Contains("CI")?value.Replace(" to ","至"):value;
                });
                if(bad || used.Count!=Values.Count) return null;
                var names=new HashSet<int>();
                restored=code.Replace(restored,m=>{
                    int i;
                    if(!int.TryParse(m.Groups[1].Value,out i) || i<1 || i>Words.Count || !names.Add(i)) {
                        bad=true;return m.Value;
                    }
                    string word=Words[i-1];
                    if(Regex.IsMatch(word,@"^\(.*\bCI\b")) word=word.Replace(" to ","至");
                    return m.Index>0 && Char.IsDigit(restored[m.Index-1]) && Char.IsDigit(word[0])?" "+word:word;
                });
                if(bad || names.Count!=Words.Count || reserved.IsMatch(restored)) return null;
                if(list && Regex.Matches(restored,@"[（(]\d[)）]").Count<Regex.Matches(Original,@"(?<!\S)\d\)(?=\s)").Count) return null;
                if(!Measurement.SameNumbers(Original,restored) || !Measurement.SameSymbols(Original,restored)) return null;
                return restored;
            }
        }
        static bool DenseCandidate(string source) {
            return Measurement.Dense(source) || source.Length>96 &&
                Measurement.Symbols(source).Take(3).Count()==3;
        }
        static async Task<string> RetryFigures(Options o,Process child,NativeFragment data,CancellationToken stop) {
            if(reserved.IsMatch(data.Text) || data.Plan.Personal.Count>0 || data.Text.Length>600) return null;
            var tries=new List<MarkedQuantities>();
            foreach(bool shorter in new[]{false,true}) {
                var v=new MarkedQuantities(data,shorter);
                if(v.Request!=data.Text && tries.All(k=>k.Request!=v.Request)) tries.Add(v);
            }
            if(tries.Count==0) return null;
            var result=await NativeBatch(child,tries.Select(x=>x.Request).ToArray(),stop).ConfigureAwait(false);
            string choice=null;
            for(int i=0;i<tries.Count;i++) {
#if QUICKGLOSS_TEST
                if(o.RecordLocal!=null) o.RecordLocal(new {input=tries[i].Request,retry=true,keys=tries[i].Values,names=tries[i].Words},result[i]);
#endif
                var target=tries[i].Restore(result[i]);
                if(target==null || TranslationAudit.Semantic(data.Text,target)!=null ||
                    TranslationAudit.LostNegation(data.Text,target) ||
                    Regex.IsMatch(data.Text,@"(?i)\b(?:were|was|are|is) missing\b") && !Regex.IsMatch(target,@"[未无缺漏]|没有|丢失")) continue;
                if(choice==null || Language.Review(data.Text,choice)!=null && Language.Review(data.Text,target)==null) choice=target;
            }
            return choice;
        }
    }
}
