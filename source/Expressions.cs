using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // Dialogue memory: exact utterances and productive frames are separate from
    // unambiguous phrases that may be paraphrased inside an English sentence.
    internal static class Expressions {
        static readonly Dictionary<string,string> pairs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,string> pivots=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,string> contexts=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static readonly Regex social=new Regex(@"(?i)\b(?:post|posts|comments?|thread|hot take|take|view|argument|headline|prediction|forecast|meme|tweet|review|opinion|advice|footnote|replies|reply|claim|word|data|reddit|viral|statement|quote|promise|rumor|that|this)\b");
        static readonly Regex computing=new Regex(@"(?i)\b(?:patch|releases?|versions?|setup|login|install(?:ed)?|updat(?:e[ds]?|ing)|app|software|drivers?|laptop|operating system|ios|android|windows|configuration|files?|firmware)\b");
        static readonly Regex inside;
        static readonly Regex denials=new Regex(@"(?i)\b(?:not|never|didn't|don't|can't|won't|couldn't|isn't)\b");
        static readonly Regex unsafeContext=new Regex(@"(?i)https?://|\b10\.\d{4,9}/|[<>={}@]|[“”""`]");
        static readonly Dictionary<string,string> invitations=new Dictionary<string,string> {
            {"let's ","我们{0}吧"},{"let us ","我们{0}吧"},{"please ","请{0}"},
            {"could you ","能{0}吗"},{"can you ","能{0}吗"},{"would you ","可以{0}吗"},
            {"could you please ","能请你{0}吗"},{"could we ","我们能{0}吗"},{"can we ","我们可以{0}吗"},
            {"can i ","我可以{0}吗"},{"could i ","我能{0}吗"},{"shall we ","我们要不要{0}"},
            {"i'll ","我会{0}"},{"we'll ","我们会{0}"},{"we should ","我们应该{0}"},{"you should ","你应该{0}"}
        };
        static readonly HashSet<string> verbs=new HashSet<string>("rain call take play ring slip keep give lend break cut get hit spill beat jump miss go put pull let learn find make move face sit hang sleep think throw lose save stay turn look cross be".Split(' '));
        static readonly Dictionary<string,string> inflections=new Dictionary<string,string> {
            {"raining cats and dogs","raining heavily"},{"rained cats and dogs","rained heavily"},{"rains cats and dogs","rains heavily"},
            {"called it a day","finished work for the day"},{"calling it a day","finishing work for the day"},
            {"broke the ice","eased the tension"},{"broken the ice","eased the tension"},
            {"broke even","covered costs"},{"hit the nail on the head","got it exactly right"},
            {"went the extra mile","made an extra effort"},{"went back to the drawing board","started over"},
            {"played it by ear","decided as we went along"},{"spilled the beans","revealed the secret"},
            {"gave me a hand","helped me"},{"made my day","made me very happy"},
            {"took a rain check","postponed our plans"},{"feeling under the weather","feeling slightly ill"},
            {"rings a bell","sounds familiar"},{"rang a bell","sounded familiar"},{"slipped my mind","escaped my memory"}
        };
        static Expressions() {
            using(var reader=new StreamReader(typeof(Expressions).Assembly.GetManifestResourceStream("Expressions.tsv"))) {
                string row;
                while((row=reader.ReadLine())!=null) {
                    if(row.Length==0 || row[0]=='#') continue;
                    var cols=row.Split('\t');
                    pairs.Add(cols[0],cols[1]);
                    if(cols.Length>=4) contexts[cols[0]]=cols[3];
                    if(cols.Length>=3 && cols[2].Length!=0) pivots.Add(cols[0],cols[2]);
                }
            }
            foreach(var item in inflections) if(!pivots.ContainsKey(item.Key)) pivots.Add(item.Key,item.Value);
            inside=new Regex(@"(?<![A-Za-z0-9_])(?:"+String.Join("|",pivots.Keys.OrderByDescending(x=>x.Length).Select(Regex.Escape))+@")(?![A-Za-z0-9_])",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        internal static int Count {get {return pairs.Count;}}
        static string Dialogue(string phrase) {
            string meaning;
            if(pairs.TryGetValue(phrase,out meaning)) return meaning;
            foreach(var form in invitations) {
                if(!phrase.StartsWith(form.Key,StringComparison.OrdinalIgnoreCase)) continue;
                string rest=phrase.Substring(form.Key.Length);
                if(!verbs.Contains(rest.Split(' ')[0]) || !pairs.TryGetValue(rest,out meaning) || meaning.Contains("……")) continue;
                if(meaning=="改天再约" && (form.Key=="can i " || form.Key=="could i ")) return "可以改天再约吗";
                return String.Format(form.Value,meaning);
            }
            var rain=Regex.Match(phrase,@"^it(?:'s| is| was| has been| had been) raining cats and dogs$");
            if(rain.Success) return phrase.StartsWith("it was") || phrase.Contains("had been")?"当时下着倾盆大雨":"外面正下着倾盆大雨";
            var ring=Regex.Match(phrase,@"^(?:it|that|this|the name) (?:really )?(?:rings|rang) a bell$");
            if(ring.Success) return (phrase.StartsWith("the name")?"这个名字":"")+"听起来有点耳熟";
            if(Regex.IsMatch(phrase,@"^(?:it|that) (?:just |completely )?slipped my mind$")) return "我一时忘了这件事";
            if(Regex.IsMatch(phrase,@"^(?:you|that|this) (?:really |just )?made my day$")) return "今天真是太开心了";
            var predicate=Regex.Match(phrase,@"^(it(?:'s| is| was)|that(?:'s| is| was)|i'm|i am|we're|we are|she is|he is|they are) (?:feeling )?(under the weather|on cloud nine|over the moon|in hot water|on the fence|on the same page|a piece of cake|up in the air)$");
            if(predicate.Success && pairs.TryGetValue(predicate.Groups[2].Value,out meaning)) {
                string who=predicate.Groups[1].Value.Split(' ','\'')[0];
                string prefix=who=="i"?"我":who=="we"?"我们":who=="they"?"他们":who=="she"?"她":who=="he"?"他":"这";
                if(meaning=="小菜一碟") return prefix+"是小菜一碟";
                return prefix+meaning;
            }
            return null;
        }
        static bool Applicable(string text,Match m) {
            string before=text.Substring(0,m.Index).Replace('’','\'');
            string condition;
            if(contexts.TryGetValue(m.Value,out condition)) {
                switch(condition) {
                    case "abbreviation":
                        return m.Index==0 && Regex.IsMatch(text.Substring(m.Length),@"^\s*[,:，：!]\s*[\w]");
                    case "visit":
                        return Regex.IsMatch(before,@"(?i)(?:\b(?:you|we|they|please|to|will|might|can|could|should|just)|'ll) $") &&
                            !Regex.IsMatch(text.Substring(m.Index+m.Length),@"^\s*(?:[\d%]|half|one|two|[a-z]+ percent)");
                    case "tech":return computing.IsMatch(text);
                    case "praise":
                        return Regex.IsMatch(before,@"(?i)\b(?:it|this|that|song|music|track|beat|album|tune|show|game|food|pizza|movie|film|trailer|design|soundtrack|remix|art|product|one) $") &&
                            Regex.IsMatch(text.Substring(m.Index+m.Length),@"(?i)^\s*(?:[!?,.;:]|$|(?:so )?hard\b)") &&
                            !Regex.IsMatch(text,@"(?i)\b(?:hand|face|cheek|palm|backhand|smack|punched?|officer|attack|violence|drum)\b");
                    case "plans":return !Regex.IsMatch(text,@"(?i)\b(?:stadium|restaurant|store|coupon|ticket|refund|voucher|merchandise|cashier|printed|receipt|canceled|cancelled|rainout|baseball)\b");
                    case "transit":return Regex.IsMatch(before,@"(?i)\b(?:train|bus|flight|tram|subway|coach|plane|ferry)(?:'s| is| was| has been) $");
                    case "social":
                        return social.IsMatch(text) && !Regex.IsMatch(text,@"(?i)\b(?:dairy|yogurt|cheese|aged wine|warehouse|construction|lifting equipment|injury|load|lift weights|gym|moving house|furniture|muscles?|crane|boxes|pump|cargo|farm|animal|refrigerator|milk powder)\b");
                    case "chat":return true;
                    default:return false;
                }
            }
            if(Regex.IsMatch(m.Value,@"(?i)^(a piece of cake|on the same page|on the fence|under the weather|on cloud nine|in hot water|over the moon|up in the air|on thin ice)$") &&
                !Regex.IsMatch(before,@"(?i)(?:\b(?:is|are|was|were|be|been|seems?|feels?|feeling|remain[s]?)|'s|'re|'m) (?:still |quite |a bit )?$")) return false;
            if(Regex.IsMatch(m.Value,@"(?i)\b(?:ice|straw|boat|books|towel|road|bucket|cloud nine)\b") &&
                Regex.IsMatch(text,@"(?i)\b(frozen|lake|water|winter|shelf|wet|beach|boat trip|dock|port|sailing|truck|bag|float|fell)\b")) return false;
            if(m.Value.Equals("on the fence",StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(text,@"(?i)\b(cat|bird|dog|perch\w*|wood\w*|gate|garden|paint|wire|wall|yard|balanc\w*)\b")) return false;
            return true;
        }
        // Reuse the local phrase list. Only offer unambiguous hints, never
        // override an explicitly selected literal style or personal glossary.
        internal static IEnumerable<KeyValuePair<string,string>> Hints(string text) {
            if(text.Length>720 || unsafeContext.IsMatch(text) || TranslationStyle.Research.IsMatch(text)) yield break;
            foreach(Match m in inside.Matches(text)) {
                if(!contexts.ContainsKey(m.Value) && !Regex.IsMatch(m.Value,@"(?i)^(?:on the fence|sleep on it|no hard feelings|take a rain check|under the weather)$")) continue;
                string value;
                if(!Applicable(text,m) || !pairs.TryGetValue(m.Value,out value) || !Regex.IsMatch(value,@"[\u3400-\u9fff]")) continue;
                if(Regex.IsMatch(m.Value,@"(?i)^(TBH|IMO|NGL|FYI|IDK|IMHO)$")) continue;
                yield return new KeyValuePair<string,string>(m.Value,value);
            }
        }
        internal static string Rewrite(Language plan,string text) {
            if(text.Length==0 || unsafeContext.IsMatch(text)) return text;
            string normalized=Regex.Replace(text.Trim().Replace('’','\''),@"[ \t]+"," ");
            string phrase=normalized.TrimEnd('.','?','!','。','？','！').TrimEnd().ToLowerInvariant();
            string meaning=contexts.ContainsKey(phrase) && contexts[phrase]=="abbreviation"?null:Dialogue(phrase);
            if(meaning!=null && (plan.Direction==2)==Regex.IsMatch(phrase,@"[\u3400-\u9fff]")) {
                string tail=normalized.EndsWith("!") || normalized.EndsWith("！")?"!":
                    normalized.EndsWith("?") || normalized.EndsWith("？") || meaning.EndsWith("吗")?"?":
                    normalized.EndsWith(".") || normalized.EndsWith("。")?".":"";
                if(plan.Direction==1) tail=tail.Replace(".","。").Replace("!","！").Replace("?","？");
                else meaning=Char.ToUpperInvariant(meaning[0])+meaning.Substring(1);
                plan.Hit=meaning+tail;
                return text;
            }
            if(plan.Direction!=1) return text;
            // Don't let a negation in another sentence disable every idiom,
            // and never rewrite an expression inside a negated clause.
            return inside.Replace(text,m=>{
                int start=text.LastIndexOfAny(new[]{'.','?','!','\n'},m.Index)+1;
                int end=text.IndexOfAny(new[]{'.','?','!','\n'},m.Index);
                string context=text.Substring(start,(end<0?text.Length:end)-start);
                if(denials.IsMatch(context) || !Applicable(text,m)) return m.Value;
                string pivot=pivots[m.Value];
                return Char.IsUpper(m.Value[0])?Char.ToUpperInvariant(pivot[0])+pivot.Substring(1):pivot;
            });
        }
    }
}
