using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal sealed class PdfEstimate {
        internal long Input, Output;
        internal bool Remaining;
        internal int Pages, Scans, Plates, Forms;
        internal void Add(int pages,int scans,int english,int chinese,int blocks,int direction,int plates=0,int forms=0) {
            if(plates<0 || plates>scans || scans>pages || forms<0 || forms>1 || forms+plates>scans)
                throw new Problem("文档组件返回了无效的扫描页统计。");
            Pages+=pages;Scans+=scans;Plates+=plates;Forms+=forms;
            if(plates==pages) return;
            // This is a local estimate. Repeated short cells, OCR and the
            // provider tokenizer can significantly change the invoice.
            Input+=(long)Math.Ceiling(english/3.6+chinese*1.2)+Math.Max(blocks,pages-plates)*150L;
            Output+=(long)Math.Ceiling(direction==2?chinese*1.65+english/3.4:english/2.35+chinese*1.1);
        }
        internal static bool Rates(Options o,out decimal input,out decimal output) {
            input=output=0;
            if(!PriceBook.Supported(o.Service)) return false;
            var price=PriceBook.Get(o.Service).Find(o.Model,o.FastTier!="");
            if(price==null) return false;
            input=price.Input;output=price.Output;return true;
        }
        internal decimal Cost(decimal input,decimal output) {return (input*Input+output*Output)/1000000m;}
    }
    internal sealed class DocumentBatch {
        internal sealed class Item {
            internal string File, Folder;
            internal int Direction, Scans, Warnings, Plates, Forms, Pages;
            internal int English,Chinese,Blocks,DoneEnglish,DoneChinese,DoneBlocks;
            internal void Done(string text) {
                int han=text.Count(c=>c>='\u3400' && c<='\u9fff');
                DoneEnglish+=text.Length-han;DoneChinese+=han;DoneBlocks++;
            }
            internal readonly List<string[]> Review=new List<string[]>();
            int reviewChars;
            internal void Flag(string source,string answer,string reason) {
#if QUICKGLOSS_TEST
                if(Trace!=null) Trace(source,answer,reason);
#endif
                if(reason==null) return;
                Warnings++;
                // Store text only. The dialog materializes one page of controls.
                // Keep a contiguous prefix with a per-file memory ceiling.
                if(Warnings>Review.Count+1 || Review.Count>=2500) return;
                long chars=(long)reason.Length+source.Length+answer.Length;
                if(chars>1500000-reviewChars) return;
                reviewChars+=(int)chars;
                Review.Add(new[]{reason,source,answer});
            }
#if QUICKGLOSS_TEST
            internal Action<string,string,string> Trace;
            internal Action JoinedFormula;
            internal Action<string> Citation;
            internal Action<object,string> TraceModel;
            internal Action<string,string> TraceRepair,TraceLayout;
#endif
            internal bool Biomedical, Patent;
            internal string Error;
            internal readonly List<string> Saved=new List<string>();
        }
        internal readonly List<Item> Files=new List<Item>();
        internal string Destination,Pages,Output;
        internal Options Profile;
        internal Action<Item,int,string> Update=delegate{};
        internal Func<PdfEstimate,Task<bool>> Confirm;
        // A subscription can stop halfway through a PDF. Keep the filter
        // process at its current request while the owner decides. A second,
        // independent consent is mandatory before any metered continuation.
        internal Func<Options,Task<SceneChoice>> SwitchAfterLimit;
        internal Func<Options,PdfEstimate,Task<bool>> ApproveRemaining;
        internal PdfEstimate Remainder(Item first,string pending) {
            var budget=new PdfEstimate {Remaining=true};
            int han=pending.Count(c=>c>='\u3400' && c<='\u9fff');
            foreach(var part in Files.SkipWhile(r=>r!=first).Where(r=>r.Error==null && r.Saved.Count==0)) {
                int english=Math.Max(0,part.English-part.DoneEnglish),chinese=Math.Max(0,part.Chinese-part.DoneChinese);
                if(part==first) {
                    english=Math.Max(english,pending.Length-han);
                    chinese=Math.Max(chinese,han);
                }
                budget.Add(part.Pages,part.Scans,english,chinese,Math.Max(0,part.Blocks-part.DoneBlocks),
                    part.Direction,part.Plates,part.Forms);
            }
            return budget;
        }
        internal async Task<Options> SwitchRemaining(Options from,Exception failure,Item item,string text,CancellationToken stop) {
            if(!PlanAccess.Limited(from,failure) || SwitchAfterLimit==null) return null;
            stop.ThrowIfCancellationRequested();
            var picked=await SwitchAfterLimit(from).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if(picked==null || (picked.Tier!=Tier.Balanced && !picked.Paid)) return null;
            var next=from.Resolve(Scene.Printing,picked);
            if(next.Cloud) {
                next.Validate(true);
                next.Usage=new ApiUsage();
                var remaining=Remainder(item,text);
                if(remaining.Pages==0 || ApproveRemaining==null ||
                    !await ApproveRemaining(next,remaining).ConfigureAwait(false)) return null;
            } else if(!Catalog.Ready(next.Local.Active)) return null;
            stop.ThrowIfCancellationRequested();
            Profile=Profile.Resolve(Scene.Printing,picked);
            Profile.Usage=next.Usage;
            Update(item,1,"已切换至 "+picked.Label+"，继续剩余内容");
            return next;
        }

#if QUICKGLOSS_TEST
        internal bool SeparateFormulas,SeparateUnits;
        internal Action<Item> BeforeTranslate;
#endif
        readonly TranslationClient api;
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly Dictionary<string,string> memory=new Dictionary<string,string>();
        internal DocumentBatch(TranslationClient client) {api=client;}
        internal static string Range(string input) {
            string value=Regex.Replace((input??"").Trim().Replace('，',',').Replace('、',',').Replace('–','-').Replace('—','-'),@"\s*([,\-])\s*","$1");
            if(value=="") return "";
            if(value.Length>512 || !Regex.IsMatch(value,@"\A[1-9][0-9]{0,5}(?:-[1-9][0-9]{0,5})?(?:,[1-9][0-9]{0,5}(?:-[1-9][0-9]{0,5})?)*\z"))
                throw new Problem("页码请用 1,3-5 的格式，留空表示全文。");
            foreach(var item in value.Split(',')) {
                var a=item.Split('-');
                if(a.Length==2 && int.Parse(a[0])>int.Parse(a[1])) throw new Problem("结束页不能小于开始页。");
            }
            return value;
        }
        static readonly Regex Marker=new Regex(@"(\{v[0-9]+\}|</?b[0-9]+>)");
        // Some layouts turn only the middle of a number into a formula.
        // Keep each adjoining numeric span at its original boundary. The
        // model cannot reliably translate an isolated half of a decimal.
        const string Fraction=@"[0-9]{0,16}\.[0-9]{1,24}(?:[eE][+\-−]?\d{1,4})?[%％]?";
        // A PDF may substitute just the middle glyph of a label, such as
        // the Greek letter in a protein name. Keep the letters attached
        // on both sides. A following word still goes to the translator.
        const string MathGlyph=@"\{v[0-9]+\}";
        const string Dash=@"[-‐‑–]";
        const string Compound=@"(?:(?<![A-Z0-9])[A-Z][A-Z0-9]{0,6}"+Dash+
            @"|(?<![A-Za-z0-9])(?:[a-z]"+Dash+@")?[A-Za-z])"+
            @"(?:"+MathGlyph+@"(?:[A-Z][0-9]{0,2}|[b-z]|[A-Z][A-Za-z](?="+MathGlyph+@"))(?![A-Za-z0-9])"+
            @"(?:"+Dash+@"[A-Za-z]?[0-9]{1,3}(?![A-Za-z0-9]))?){1,6}"+
            @"(?:"+MathGlyph+@"(?:"+Fraction+@")?)?";
        // A and I may be ordinary words. Only keep them on a lone left
        // boundary with evidence of a joined suffix or closing punctuation.
        const string AmbiguousAtom=@"[AI](?="+MathGlyph+@"(?:[a-z]{2}|[.,:;)]))";
        // A superscript or subscript may be a single protected glyph.
        // A measurement, ion or operator immediately before the glyph
        // belongs to the notation. Never absorb a longer word or cross a gap
        // between a label and its index. Include a preceding measurement
        // only with a recognised unit and a complete number.
        const string IndexedUnit=@"(?:[fpnµμmcdkMGT]m|[npµμmk]g|[µμmcd]?mol|[mkMG]?Hz|[µμmc]L|Pa|kPa|MPa|[mkM]W)";
        const string IndexedIon=@"(?:Li|Na|Mg|Al|Si|Cl|Ar|Ca|Ti|Cr|Mn|Fe|Co|Ni|Cu|Zn|Se|Br|Rb|Sr|Ag|Cd|Sn|Cs|Ba|Pt|Au|Hg|Pb|CH|CO|NO|NH|SO|PO|OH|ClO|HCO|HPO)";
        const string IndexedName=@"(?<![A-Za-z0-9_.])(?:"+
            @"[+−-]?[0-9]{1,16}(?:[.,][0-9]{1,12})?(?:[Ee][+−-]?[0-9]{1,3})?[ \t]{0,2}(?:"+IndexedUnit+@"|[mgLs])"+
            @"|"+IndexedUnit+@"|"+IndexedIon+@"|(?:log|ln|lg|sin|cos|tan|sinh|cosh|tanh|exp)(?="+MathGlyph+@"(?![a-z]{2})))";
        const string LeftAtom=@"(?:(?<![a-zA-Z0-9.])(?:[0-9]{1,16}\.|[pPnN][ \t]{1,3}|[A-Z][A-Za-z0-9]{1,6}"+Dash+@"|[b-zB-HJ-Z]|"+AmbiguousAtom+@"))?";
        // The PDF layer may extract a character anywhere inside a link.
        // Keep the whole address as a single slot. A translated word
        // inserted between a slash and the slot would break the target.
        const string AddressChar=@"[A-Za-z0-9_~./#%:!$&'()*+,;=?@-]";
        const string AddressSlot=@"(?<![A-Za-z0-9_])(?:(?i:https?://|www\.)|10\.[0-9]{4,9}/)"+
            AddressChar+"*"+MathGlyph+"(?:"+AddressChar+"|"+MathGlyph+")*(?<![.,;])";
        static readonly Regex markedAddress=new Regex(AddressSlot);
        internal static readonly Regex Slots=new Regex("("+AddressSlot+@"|\(?(?:"+Compound+@"|(?:"+IndexedName+@"|"+LeftAtom+@")"+MathGlyph+@"(?:"+Fraction+@")?)\)?[,;]?|</b[0-9]+>(?:"+Fraction+@")?|<b[0-9]+>)");
        static readonly Regex Code=new Regex(@"^(?:[\d\s.,<>=±%％+\-–−×/°:()[\]α-ω⁻⁰¹²³⁴⁵⁶⁷⁸⁹₀-₉]+|[A-Za-z]{1,2}|[A-Z]{2,8}[-\d]+\+?|https?://[^\s。！？；，：]+|10\.\d{4,9}/[^\s。！？；，：]+)$");
        static readonly Dictionary<string,string> formulaLinks=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"and","和"},{"or","或"},{"where","其中"},{"if","若"},{"when","当"},{"from","从"},{"to","至"},{"with","与"},
            {"for","对于"},{"in","在"},{"is","为"},{"are","为"},{"then","则"},{"otherwise","否则"},{"respectively","分别"},
            {"versus","与"},{"vs","与"},{"vs.","与"}
        };
        // The layout engine can isolate a conjunction and one variable
        // between two protected spans. Translating the variable as a word
        // may either change the notation or produce an empty neural result.
        internal static string FormulaLink(string text) {
            if(text.Length>32) return null;
            var match=Regex.Match(text,@"^([A-Za-z]+\.?)(\s+[A-Za-zΑ-Ωα-ω](?:[0-9₀-₉₊₋⁺⁻′″]{0,4}))?([,.;:]?)$");
            string value;
            if(!match.Success || !formulaLinks.TryGetValue(match.Groups[1].Value,out value)) return null;
            return value+match.Groups[2].Value+match.Groups[3].Value;
        }
        // A subordinate method name after an equation is not an author
        // byline. Only use an exact, enabled glossary entry for the method.
        internal static string MethodNote(Options options,string text) {
            if(text.Length>92) return null;
            var m=Regex.Match(text,@"(?i)^by\s+(?:an?\s+|the\s+)?(?<name>[a-zA-Z][a-zA-Z0-9 '\-’]{1,64}\s+(?:test|analysis|assay|method|regression|model))(?<end>[.]?)$");
            if(!m.Success) return null;
            var entry=Lexicon.Find(options,m.Groups["name"].Value);
            if(entry==null || String.IsNullOrEmpty(entry.ReadingTerm)) return null;
            return "（"+entry.ReadingTerm+"）"+(m.Groups["end"].Length>0?"。":"");
        }
        internal static bool Preserved(string original,string answer) {
            if(!Marker.Matches(original).Cast<Match>().Select(m=>m.Value).SequenceEqual(Marker.Matches(answer).Cast<Match>().Select(m=>m.Value))) return false;
            if(!Marker.IsMatch(original)) return true;
            if((original.Contains("/") || original.IndexOf("www.",StringComparison.OrdinalIgnoreCase)>=0) &&
                !markedAddress.Matches(original).Cast<Match>().Select(m=>m.Value).SequenceEqual(
                markedAddress.Matches(answer).Cast<Match>().Select(m=>m.Value)))return false;
            int offset=0;
            foreach(Match slot in Slots.Matches(original)) {
                int found=answer.IndexOf(slot.Value,offset,StringComparison.Ordinal);
                if(found<0) return false;
                offset=found+slot.Length;
            }
            return true;
        }
        static bool KeepReference(Item item,string text) {
            bool keep=ReadingLanguage.Reference(text);
#if QUICKGLOSS_TEST
            if(keep && item.Citation!=null && !ReadingLanguage.SingleReference(text))item.Citation(text);
#endif
            return keep;
        }
        // A formula can be the object of a verb or preposition. Keep an
        // eligible sentence in one balanced-mode request. The decoder only
        // sees temporary letter codes, never PDF layout syntax.
        internal sealed class FormulaSentence {
            static readonly Regex alias=new Regex(@"(?<![A-Za-z0-9])QZ[A-Z](?![A-Za-z0-9])");
            static readonly Regex count=new Regex(@"[0-9]+(?:[.][0-9]+)?");
            static readonly Regex needsObject=new Regex(@"(?i)\b(?:of|an?|the|to|by|in|on|for|with|from|between|than|at|as|without|different|separate|equal)\s*$",RegexOptions.CultureInvariant);
            internal readonly string Source,Request;
            readonly List<string> values=new List<string>();
            readonly List<string> gaps=new List<string>();
            FormulaSentence(string text) {
                Source=text;
                StringBuilder input=new StringBuilder();
                bool join=false;
                int start=0;
                foreach(Match slot in Slots.Matches(text)) {
                    if(values.Count==6 || slot.Index<start || slot.Value.EndsWith(";") ||
                       slot.Value.Contains("(")!=slot.Value.Contains(")") ||
                       Regex.IsMatch(slot.Value,@"[0-9]\.|\.\d|[pPnN]\s+\{"))return;
                    int left=slot.Index,right=slot.Index+slot.Length;
                    string before=text.Substring(start,left-start);
                    // Keep attached mathematical labels with their subscript.
                    if(left>start && Char.IsLetterOrDigit(text[left-1]) && !needsObject.IsMatch(before))return;
                    if(right<text.Length && Char.IsDigit(text[right]))return;
                    if(needsObject.IsMatch(before))join=true;
                    if(right<text.Length && text[right]=='-' && !Regex.IsMatch(text.Substring(right),@"^-[a-z]{3,}(?![A-Za-z0-9])")) {
                        var suffix=Regex.Match(text.Substring(right),@"^-[a-zA-Z]{1,12}[0-9]{0,3}(?![A-Za-z0-9])");
                        if(!suffix.Success)return;
                        right+=suffix.Length;
                    }
                    input.Append(before);
                    if(input.Length>0 && !Char.IsWhiteSpace(input[input.Length-1]))input.Append(' ');
                    input.Append("QZ").Append((char)('A'+values.Count));
                    if(slot.Value.EndsWith(","))input.Append(',');
                    if(right<text.Length && !Char.IsWhiteSpace(text[right]) && ",.;:!?)]-".IndexOf(text[right])<0)input.Append(' ');
                    values.Add(text.Substring(left,right-left));
                    gaps.Add(before);
                    start=right;
                }
                if(!join || values.Count==0)return;
                gaps.Add(text.Substring(start));
                string clean=input.Append(text.Substring(start)).ToString();
                if(Regex.Matches(clean,@"[a-zA-Z]{3,}").Count<values.Count+3 || Marker.IsMatch(clean))return;
                Request=clean;
            }
            internal static IEnumerable<string> Clauses(string text) {
                if(text.Length<240 || text.IndexOf(';')<0 || Marker.Matches(text).Count<6) {
                    yield return text;yield break;
                }
                foreach(string part in Regex.Split(text,@"(?<=;)")) {
                    string clause=part.Trim();
                    if(clause.Length!=0)yield return clause;
                }
            }
            internal static FormulaSentence Create(string sentence) {
                if(sentence.Length<22 || sentence.Length>700 || !sentence.Contains("{v") ||
                    Regex.IsMatch(sentence,@"(?i)QZ|</?b[0-9]+>|https?://|[\u3400-\u9fff]|…|\.\.\."))return null;
                if(markedAddress.IsMatch(sentence))return null;
                var plan=new FormulaSentence(sentence);
                return plan.Request==null?null:plan;
            }
            static IEnumerable<string> Digits(string text) {
                return count.Matches(text).Cast<Match>().Select(m=>m.Value);
            }
            // Only accept reversed digits when an entire part/whole pair
            // is recognized in this interval. Nothing can cross a formula.
            static bool SameCounts(string before,string after) {
                if(Digits(before).SequenceEqual(Digits(after))) {
                    if(!Regex.IsMatch(before,@"(?i)\d (?:out )?of (?:the )?\d") ||
                       !Regex.IsMatch(after,@"\d\s*[\u3400-\u9fff ]{0,14}中.{0,4}\d"))return true;
                }
                return TranslationAudit.AlignCounts(ref before,ref after) &&
                    !count.IsMatch(before) && !count.IsMatch(after);
            }
            internal string Restore(string answer) {
                if(String.IsNullOrWhiteSpace(answer) || Marker.IsMatch(answer) ||
                   Regex.IsMatch(answer,@"\.{3}|…") || !Regex.IsMatch(answer,@"[\u3400-\u9fff]"))return null;
                int n=0,start=0;
                var output=new StringBuilder();
                foreach(Match code in alias.Matches(answer)) {
                    if(code.Index<start || n>=values.Count || code.Value[2]!='A'+n)return null;
                    string gap=answer.Substring(start,code.Index-start);
                    if(!SameCounts(gaps[n],gap))return null;
                    start=code.Index+code.Length;
                    if(values[n].EndsWith(",")) {
                        if(start==answer.Length || ",，、".IndexOf(answer[start])<0)return null;
                        start++;
                    }
                    output.Append(gap).Append(values[n++]);
                }
                string tail=answer.Substring(start);
                if(n!=values.Count || !SameCounts(gaps[n],tail))return null;
                string restored=output.Append(tail).ToString();
                if(restored.IndexOf("QZ",StringComparison.OrdinalIgnoreCase)>=0 ||
                   !Preserved(Source,restored) || ReadingLanguage.ReviewPassage(Request,answer)!=null)return null;
                if(Regex.IsMatch(restored,@"[,，、]\s*[,，、]"))return null;
                return restored;
            }
        }
        // Some PDF quantities are a single layout object, e.g. the complete
        // mixed number followed by the word "inches". A letter code often
        // reads like a product name and leaves the unit without a quantity.
        // Use an internal decimal token only for a single, otherwise
        // digit-free local sentence. Never expose this candidate while
        // streaming. Discard it unless the entire token and its unit agree.
        internal sealed class UnitSentence {
            const string Number="3.75";
            static readonly Dictionary<string,string> units=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                {"inch","英寸"},{"inches","英寸"},{"feet","英尺"},{"yards","码"},{"miles","英里"},
                {"meters","米|公尺"},{"metres","米|公尺"},{"millimeters","毫米"},{"millimetres","毫米"},
                {"kilometers","千米|公里"},{"kilometres","千米|公里"},{"micrometers","微米"},{"micrometres","微米"},
                {"centimeters","厘米|公分"},{"centimetres","厘米|公分"},{"watts","瓦特|瓦"},
                {"kilograms","千克|公斤"},{"grams","克"},{"milligrams","毫克"},
                {"seconds","秒钟|秒"},{"minutes","分钟"},{"hours","小时"},
                {"days","天|日"},{"weeks","周|星期"},{"months","个月"},{"years","年"},{"percent","%|％"}
            };
            static readonly Regex quantity=new Regex(@"(?<!\S)(?<tag>"+MathGlyph+@")[ \t]{0,3}(?<unit>[A-Za-z]+)\b");
            internal readonly string Request;
            readonly string original,marker,unit;
            UnitSentence(string text,Match match,string expected) {
                marker=match.Groups["tag"].Value;
                unit=expected;
                original=text;
                Request=text.Substring(0,match.Index)+Number+" "+text.Substring(match.Groups["unit"].Index);
            }
            internal static UnitSentence Create(string text) {
                if(text.Length<18 || text.Length>320 || !text.Contains("{v") || Marker.Matches(text).Count!=1)return null;
                var m=quantity.Match(text);
                string expected;
                if(!m.Success || !units.TryGetValue(m.Groups["unit"].Value,out expected))return null;
                string plain=text.Remove(m.Index,m.Groups["tag"].Length);
                if(Regex.IsMatch(plain,@"[\p{N}{}<>=/:@±~≈≤≥−+％%–—\u3400-\u9fff…]|[.?!]\s+\S|\.{3}|\b(?i:around|about|roughly|nearly|approx\w*|over|under|between|than|within|per|plus|minus|up to|at least|at most|more|less|exceed(?:s|ed)?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|hundred|thousand|million|half|quarter|twice)\b") ||
                    Regex.Matches(plain,@"[A-Za-z]{2,}").Count<3)return null;
                return new UnitSentence(text,m,expected);
            }
            internal string Restore(string answer) {
                if(String.IsNullOrWhiteSpace(answer) || Marker.IsMatch(answer))return null;
                int index=answer.IndexOf(Number,StringComparison.Ordinal);
                if(index<0 || !Regex.IsMatch(answer.Substring(index+Number.Length),@"^\s*(?:"+unit+@")(?!\s*(?:[a-zA-Z/／多余每≈~]|以上|以下|以外|以内|左右|上下))"))return null;
                string rest=answer.Remove(index,Number.Length);
                if(Regex.IsMatch(rest,@"[\p{N}{}<>=±~≈≤≥…]|\.{3}|约|多于|少于|多达|超过|不足|将近|接近|左右|大概|至少|至多|[一二两三四五六七八九十百千万零〇]点[零一二三四五六七八九]") ||
                   (index>0 && Regex.IsMatch(answer.Substring(0,index),@"[a-zA-Z+.＋－\-−–—±几数近余多约负正]\s*$")) ||
                   !Regex.IsMatch(rest,@"[\u3400-\u9fff]") || ReadingLanguage.ReviewPassage(Request,answer)!=null)return null;
                string restored=answer.Substring(0,index)+marker+answer.Substring(index+Number.Length);
                return Preserved(original,restored)?restored:null;
            }
        }
        // For short local passages, keep the context on both sides of a URL.
        // The normal splitter remains the fallback for mixed math, tags,
        // user terminology or any change to the temporary name.
        internal sealed class AddressLine {
            static readonly Regex link=new Regex(@"(?:<b(?<style>[0-9]+)>"+AddressSlot+@"</b\k<style>>|"+AddressSlot+")");
            const string Ext=@"\.(?i:jpe?g|png|gif|tiff?|bmp|svg|webp|csv|tsv|xls[xm]?|pptx?|docx?|pdf|json|mp4)";
            static readonly Regex extension=new Regex(Ext+@"(?:</b\d+>)?$");
            static readonly Regex alias=new Regex(
                @"(?<![A-Za-z0-9_/#@%=&.-])(?<label>QZ[A-Z](?:"+Ext+@")?)(?![A-Za-z0-9_/#@%=&-]|[.?][A-Za-z0-9])(?:[ \t]+(?=[。，；！？]))?");
            readonly List<string> codes=new List<string>();
            internal string Request;
            int target;
            readonly List<string> values=new List<string>();
            internal static AddressLine Create(string text,int direction) {
                if(text.Length>768 || !text.Contains("{v") || text.IndexOf("QZ",StringComparison.OrdinalIgnoreCase)>=0)return null;
                if(!text.Contains("/") && text.IndexOf("www.",StringComparison.OrdinalIgnoreCase)<0)return null;
                var p=new AddressLine{target=direction};
                p.Request=link.Replace(text,m=>{
                    p.values.Add(m.Value);
                    string code="QZ"+(char)('A'+p.values.Count-1);
                    var suffix=extension.Match(m.Value);
                    if(suffix.Success)code+=suffix.Value.Split('<')[0];
                    p.codes.Add(code);
                    return code;
                });
                if(p.values.Count==0 || p.values.Count>4 || Marker.IsMatch(p.Request) ||
                    alias.Matches(p.Request).Count!=p.values.Count ||
                    Regex.Matches(p.Request,direction==1?@"\b[A-Za-z]{2,}\b":@"[\u3400-\u9fff]").Count<
                        (direction==1?p.values.Count+2:5))return null;
                return p;
            }
            internal string Restore(string answer) {
                if(String.IsNullOrWhiteSpace(answer) || Marker.IsMatch(answer) ||
                    Regex.IsMatch(answer,@"…|\.{3}") || ReadingLanguage.ReviewPassage(Request,answer)!=null)return null;
                if(!Regex.IsMatch(alias.Replace(answer,""),target==1?@"[\u3400-\u9fff]":@"[A-Za-z]{2,}"))return null;
                int n=0;
                string restored=alias.Replace(answer,m=>{
                    if(n>=values.Count || !m.Groups["label"].Value.Equals(codes[n],StringComparison.OrdinalIgnoreCase))return m.Value;
                    return values[n++];
                });
                if(n!=values.Count || restored.IndexOf("QZ",StringComparison.OrdinalIgnoreCase)>=0)return null;
                return restored;
            }
        }
        async Task<string> LocalSentence(Options options,string request,CancellationToken token) {
            if(Language.Prepare(options,request,TranslationMode.Auto).Personal.Count!=0)return null;
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(TimeSpan.FromSeconds(360));
                try {return await api.Translate(options,request,delegate{},limit.Token).ConfigureAwait(false);}
                catch(LocalEngine.EmptyFragment) {token.ThrowIfCancellationRequested();return null;}
                catch(OperationCanceledException) {token.ThrowIfCancellationRequested();throw new Problem("片段翻译超时，请稍后重试。");}
            }
        }
        internal async Task<string> TranslateText(Item item,Options options,string original,CancellationToken token) {
            if(String.IsNullOrWhiteSpace(original)) return original;
            TextRules.CheckSecrets(original,options);
            if(KeepReference(item,original)) return original;
            var key=options.CacheId+(item.Patent?"|patent":"")+"\n"+original;
            string cached;
            if(memory.TryGetValue(key,out cached)) return cached;
            string translated=null;
            if(!options.Cloud && !options.Explain && !item.Patent) {
                var address=AddressLine.Create(original,item.Direction);
                if(address!=null) {
                    translated=address.Restore(await LocalSentence(options,address.Request,token).ConfigureAwait(false));
                    if(translated!=null)item.Flag(original,translated,null);
                }
            }
            if(translated==null && !options.Cloud && !options.Explain && !item.Patent && item.Direction==1) {
                var measure=UnitSentence.Create(original);
#if QUICKGLOSS_TEST
                if(SeparateUnits)measure=null;
#endif
                if(measure!=null) {
                    translated=measure.Restore(await LocalSentence(options,measure.Request,token).ConfigureAwait(false));
                    if(translated!=null)item.Flag(original,translated,null);
                }
            }
            bool contextual=!options.Cloud && !options.Explain && !item.Patent && item.Direction==1 && options.Local.Tier==Tier.Balanced &&
                original.Length<=8192 && original.Contains("{v") && !Regex.IsMatch(original,@"</?b[0-9]+>");
#if QUICKGLOSS_TEST
            contextual=contextual && !SeparateFormulas;
#endif
            if(translated==null && contextual) {
                var sentences=ReadingLanguage.Chunks(original,1).SelectMany(FormulaSentence.Clauses).Select(FormulaSentence.Create).Where(p=>p!=null).ToArray();
                var combined=new StringBuilder();
                int previous=0,cursor=0;
                foreach(var sentence in sentences) {
                    int at=original.IndexOf(sentence.Source,cursor,StringComparison.Ordinal);
                    if(at<0)break;
                    cursor=at+sentence.Source.Length;
                    token.ThrowIfCancellationRequested();
                    string response=sentence.Restore(await LocalSentence(options,sentence.Request,token).ConfigureAwait(false));
                    if(response==null)continue;
                    combined.Append(await TranslatePieces(item,options,original.Substring(previous,at-previous),token).ConfigureAwait(false));
                    item.Flag(sentence.Source,response,null);
#if QUICKGLOSS_TEST
                    if(item.JoinedFormula!=null)item.JoinedFormula();
#endif
                    combined.Append(response);
                    previous=cursor;
                }
                combined.Append(await TranslatePieces(item,options,original.Substring(previous),token).ConfigureAwait(false));
                translated=combined.ToString();
            } else if(translated==null) translated=await TranslatePieces(item,options,original,token).ConfigureAwait(false);
            if(!Preserved(original,translated)) throw new Problem("公式或格式标记发生变化，已中止此文档。");
            if(memory.Count<3000) memory[key]=translated;
            return translated;
        }
        async Task<string> TranslatePieces(Item item,Options options,string original,CancellationToken token) {
            if(String.IsNullOrWhiteSpace(original))return original;
            // Keep every layout delimiter out of model input. Adjacent standalone
            // variables and quantities must stay on the same side of the formula.
            var result=new StringBuilder();
            bool styled=Marker.IsMatch(original),formula=item.Direction==1 && styled;
            bool endsWithLink=false;
            foreach(string piece in styled?Slots.Split(original):new[]{original}) {
                token.ThrowIfCancellationRequested();
                if(styled && Marker.IsMatch(piece)) {
                    if(item.Direction==2 && result.Length>0 && Char.IsLetterOrDigit(result[result.Length-1]) &&
                       result[result.Length-1]<128 && markedAddress.IsMatch(piece))result.Append(' ');
                    endsWithLink=item.Direction==2 && markedAddress.IsMatch(piece);
                    result.Append(piece);continue;
                }
                if(piece.Length==0)continue;
                if(endsWithLink && Char.IsLetterOrDigit(piece[0]))result.Append(' ');
                endsWithLink=false;
                string clean=piece.Trim();
                string link=formula?(FormulaLink(clean)??MethodNote(options,clean)):null;
                if(link==null && item.Patent && item.Direction==1) link=ReadingLanguage.PatentHeading(clean);
                if(link==null && ReadingLanguage.Notation(clean)) {
                    link=clean;
                    if(clean.Contains("\uFFFD")) item.Flag(clean,clean,"提取到无法识别的字符，已保留原标记");
                }
                if(link!=null) {
                    var hit=Lexicon.Find(options,clean);
                    if(hit!=null && hit.CustomTerm) link=hit.ReadingTerm;
                    result.Append(piece.Substring(0,piece.Length-piece.TrimStart().Length));
                    result.Append(link);result.Append(piece.Substring(piece.TrimEnd().Length));continue;
                }
                if(String.IsNullOrEmpty(clean) || Code.IsMatch(clean) || KeepReference(item,clean) ||
                    Regex.IsMatch(clean,@"^[\d\[\]. ]+[A-Z][a-z]+ [A-Z], .+\b(?:19|20)\d\d\b")) {
                    result.Append(piece);continue;
                }
                result.Append(piece.Substring(0,piece.Length-piece.TrimStart().Length));
                bool first=true;
                string suffix="";
                if(item.Direction==1) clean=ReadingLanguage.RunningTitle(clean,out suffix);
                var parts=Passage.Parts(clean);
                if(!options.Cloud) parts=parts.SelectMany(t=>ReadingLanguage.LocalParts(t,item.Direction,options.Local.Tier));
                foreach(var part in parts) {
                    string answer;
                    bool fallback=false;
                    using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        limit.CancelAfter(TimeSpan.FromSeconds(options.Cloud?105:360));
                        try {answer=await api.Translate(options,part,delegate{},limit.Token).ConfigureAwait(false);}
                        catch(LocalEngine.EmptyFragment) {
                            token.ThrowIfCancellationRequested();
                            if(part.Length>56) throw;
                            answer=part;fallback=true;
                            item.Flag(part,answer,"短片段没有独立译文，已保留原文");
                        }
                        catch(OperationCanceledException) {token.ThrowIfCancellationRequested();throw new Problem("片段翻译超时，请稍后重试。");}
                    }
                    if(!fallback) {
                        string reason=ReadingLanguage.ReviewPassage(part,answer);
                        if(reason==null && !options.Cloud && options.Local.Tier==Tier.Balanced &&
                           Regex.IsMatch(answer,@"…|\.{3}") && !Regex.IsMatch(part,@"…|\.{3}"))
                            reason="译文多出省略号，请核对公式或分页处是否有缺字";
                        item.Flag(part,answer,reason);
                    }
                    if(!first && (item.Direction==2 || (result.Length>0 && Char.IsLetterOrDigit(result[result.Length-1]) && result[result.Length-1]<128))) result.Append(' ');
                    result.Append(answer);first=false;
                }
                result.Append(suffix);result.Append(piece.Substring(piece.TrimEnd().Length));
            }
            return result.ToString();
        }
        static void Kill(Process p) {
            try {if(!p.HasExited) p.Kill();} catch {}
        }
        static int Number(Dictionary<string,object> msg,string key) {return Convert.ToInt32(msg[key],CultureInfo.InvariantCulture);}
        static string Error(string code) {
            switch(code) {
                case "locked":return "PDF 已加密或格式无效。";
                case "pages":return "指定页码超出文档范围。";
                case "ocr":return "扫描页识别失败，请检查内置 OCR 数据。";
                case "empty":return "所选页面未提取到可翻译文本。";
                default:return "PDF 解析或排版失败，请检查文件与文档组件。";
            }
        }
        static string Stage(string name) {
            string key=name.ToLowerInvariant();
            if(key.Contains("ocr") || key.Contains("scan")) return "本地文字识别";
            if(key.Contains("translat")) return "正在翻译";
            if(key.Contains("paragraph") || key.Contains("layout")) return "分析版面";
            if(key.Contains("formula")) return "识别公式";
            if(key.Contains("typeset") || key.Contains("font")) return "正在排版";
            if(key.Contains("pdf") || key.Contains("save")) return "生成 PDF";
            return "处理文档";
        }
        static string Save(string source,string dest,string name,string kind,CancellationToken token) {
            var tmp=Path.Combine(dest,".qg-"+Guid.NewGuid().ToString("N")+".tmp");
            try {
                using(var input=File.OpenRead(source)) using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)) {
                    byte[] data=new byte[131072];
                    int n=input.Read(data,0,data.Length);
                    if(n<5 || Encoding.ASCII.GetString(data,0,5)!="%PDF-") throw new Problem("输出文件不完整。");
                    while(n>0) {
                        token.ThrowIfCancellationRequested();
                        output.Write(data,0,n);n=input.Read(data,0,data.Length);
                    }
                }
                for(int i=1;;i++) {
                    var path=Path.Combine(dest,name+" · "+(kind=="dual"?"双语对照":"译文")+(i==1?"":" ("+i+")")+".pdf");
                    token.ThrowIfCancellationRequested();
                    try {File.Move(tmp,path);return path;} catch(IOException) {if(!File.Exists(path) || i>=1000) throw;}
                }
            } finally {if(File.Exists(tmp)) File.Delete(tmp);}
        }
        static Process OpenFilter(string scratch) {
            var dir=Catalog.Items["babel"].Target;
            var script=BabelRuntime.Bridge;
            if(!Catalog.Ready("babel") || script==null || BabelRuntime.Digest(script)!=Catalog.Items["bridge"].ScriptHash)
                throw new Problem("缺少 BabelDOC 或 PDF 适配器，请安装组件并使用完整发行包。");
            var start=new ProcessStartInfo(Path.Combine(dir,"python.exe"),"-I -B -u \""+script+"\"") {
                WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
            start.EnvironmentVariables["TEMP"]=scratch;
            start.EnvironmentVariables["TMP"]=scratch;
            var child=ChildProcesses.Start(start);
            child.BeginErrorReadLine();
            return child;
        }
        async Task Send(Process p,object record,CancellationToken stop) {
            byte[] data=Encoding.UTF8.GetBytes(json.Serialize(record)+"\n");
            await p.StandardInput.BaseStream.WriteAsync(data,0,data.Length,stop).ConfigureAwait(false);
            await p.StandardInput.BaseStream.FlushAsync(stop).ConfigureAwait(false);
        }
        // A terminal error event leaves the filter ready for its next job.
        // An interrupted pipe or an incompatible protocol cannot be reused.
        sealed class FilterError:Problem {
            internal FilterError(string reason):base(Error(reason)) {}
        }
        async Task RejectCurrent(Process p,CancellationToken stop) {
            await Send(p,new {cancel=true},stop).ConfigureAwait(false);
            try {
                for(;;) {
                    var reply=await Receive(p,stop).ConfigureAwait(false);
                    if((string)reply["event"]!="progress") throw new Problem("文档组件未终止当前文件。");
                }
            } catch(FilterError) {}
        }
        async Task<Dictionary<string,object>> Receive(Process p,CancellationToken stop) {
            using(var idle=CancellationTokenSource.CreateLinkedTokenSource(stop))
            using(idle.Token.Register(()=>Kill(p))) {
                idle.CancelAfter(TimeSpan.FromMinutes(6));
                string line=await p.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                if(line==null) throw new Problem("文档进程未响应或已退出。");
                var message=json.Deserialize<Dictionary<string,object>>(line);
                if((string)message["event"]=="error") throw new FilterError((string)message["reason"]);
                return message;
            }
        }
        internal async Task Run(CancellationToken stop) {
            Pages=Range(Pages);
            if(!new[]{"dual","mono","both"}.Contains(Output)) throw new Problem("请选择输出格式。");
            if(Files.Count==0) throw new Problem("请添加 PDF。");
            if(!Profile.Local.AllowsDocument(Profile.Local.Tier)) throw new Problem("请为文档翻译选择均衡或云端，极速翻译默认关闭。");
            if(Profile.Cloud) {Profile.Validate(true);Profile.Usage=new ApiUsage();}
            if(!Catalog.Ready(Profile.Local.Active)) throw new Problem("请先安装所选翻译引擎。");
            Directory.CreateDirectory(Destination);
            using(var workspace=new DocumentWorkspace()) {
            string scratch=workspace.Folder;
            var budget=new PdfEstimate();
            BabelRuntime.Acquire();
            try {
                using(var p=OpenFilter(scratch))
                using(stop.Register(()=>Kill(p))) try {
                    foreach(var item in Files) {
                        stop.ThrowIfCancellationRequested();
                        try {
                            Update(item,0,"检查页码和文本");
                            item.Folder=Path.Combine(scratch,Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(item.Folder);
                            var input=Path.Combine(item.Folder,"input.pdf");
                            using(var file=File.OpenRead(item.File)) using(var copy=File.Create(input))
                                await file.CopyToAsync(copy,131072,stop).ConfigureAwait(false);
                            await Send(p,new {cmd="analyze",file=input,folder=item.Folder,ocr=Path.Combine(Catalog.Root,"Ocr"),pages=Pages,direction=Profile.Direction},stop).ConfigureAwait(false);
                            for(;;) {
                                var msg=await Receive(p,stop).ConfigureAwait(false);
                                if((string)msg["event"]=="progress") {Update(item,0,Stage((string)msg["stage"]));continue;}
                                if((string)msg["event"]!="estimate") throw new Problem("无法检查文档。");
                                item.Direction=Number(msg,"direction");item.Scans=Number(msg,"scans");
                                item.Pages=Number(msg,"pages");item.Plates=Number(msg,"plates");item.Forms=Number(msg,"form");
                                item.Patent=item.Forms>0 || (msg.ContainsKey("patent") && msg["patent"] is bool && (bool)msg["patent"]);
                                object sample;
                                if(msg.TryGetValue("sample",out sample) && sample is string)
                                    item.Biomedical=TranslationStyle.Research.Matches((string)sample).Count>=3;
                                item.English=Number(msg,"english");item.Chinese=Number(msg,"chinese");item.Blocks=Number(msg,"blocks");
                                budget.Add(item.Pages,item.Scans,item.English,item.Chinese,item.Blocks,item.Direction,item.Plates,item.Forms);
                                Update(item,0,"等待翻译");break;
                            }
                        } catch(Exception e) {
                            stop.ThrowIfCancellationRequested();
                            item.Error=e is Problem?e.Message:"无法读取 PDF。";Update(item,0,item.Error);
                            if(p.HasExited) throw;
                        }
                    }
                    if(budget.Pages==0) return;
                    if(Profile.Cloud && budget.Pages!=budget.Plates && (Confirm==null || !await Confirm(budget).ConfigureAwait(false)))
                        throw new OperationCanceledException();
                    foreach(var item in Files.Where(it=>it.Error==null)) {
                        stop.ThrowIfCancellationRequested();
                        var o=Profile.Select(Profile.Snapshot());
                        o.ReadingText=true;o.Direction=item.Direction;o.Biomedical=item.Biomedical;
#if QUICKGLOSS_TEST
                        o.RecordLocal=item.TraceModel;
                        o.RecordRepair=item.TraceRepair;
#endif
                        bool interrupted=false;
                        try {
                            Update(item,1,item.Pages==item.Plates?"保留原图":"载入版面模型");
                            await Send(p,new {cmd="render",folder=item.Folder,output=Output},stop).ConfigureAwait(false);
                            for(;;) {
                                var msg=await Receive(p,stop).ConfigureAwait(false);
                                string kind=(string)msg["event"];
                                if(kind=="progress") Update(item,Math.Max(1,Math.Min(99,Number(msg,"percent"))),Stage((string)msg["stage"]));
                                else if(kind=="translate") {
                                    // A drawings-only item has no billable text and no approval.
                                    if(item.Pages==item.Plates) throw new Problem("附图页出现意外的翻译请求，已停止。");
                                    string reply=null;
                                    Exception fragmentError=null;
                                    interrupted=true;
                                    try {
#if QUICKGLOSS_TEST
                                        if(BeforeTranslate!=null) BeforeTranslate(item);
#endif
                                        var fragment=(string)msg["text"];
                                        try {reply=await TranslateText(item,o,fragment,stop).ConfigureAwait(false);}
                                        catch(Exception error) {
                                            if(!PlanAccess.Limited(o,error)) throw;
                                            fragmentError=error;
                                        }
                                        if(fragmentError!=null) {
                                            var resumed=await SwitchRemaining(o,fragmentError,item,fragment,stop).ConfigureAwait(false);
                                            if(resumed==null) throw fragmentError;
                                            o=resumed;fragmentError=null;
                                            reply=await TranslateText(item,o,fragment,stop).ConfigureAwait(false);
                                        }
                                        if(msg.ContainsKey("rechecked") && msg["rechecked"] is bool && (bool)msg["rechecked"])
                                            item.Flag((string)msg["text"],reply,"扫描题名已用本地 OCR 补字或分词，请核对原页");
#if QUICKGLOSS_TEST
                                        if(item.TraceLayout!=null) item.TraceLayout((string)msg["text"],reply);
#endif
                                    } catch(Problem failure) {fragmentError=failure;}
                                    if(fragmentError!=null) {
                                        stop.ThrowIfCancellationRequested();
                                        // Provider failures stop the batch to protect the budget.
                                        // A local bad fragment should affect only this PDF.
                                        if(!o.Cloud && item!=Files.Last()) {
                                            await RejectCurrent(p,stop).ConfigureAwait(false);
                                            interrupted=false;
                                        }
                                        throw fragmentError;
                                    }
                                    await Send(p,new {text=reply},stop).ConfigureAwait(false);
                                    item.Done((string)msg["text"]);
                                    interrupted=false;
                                } else if(kind=="done") break;
                                else throw new Problem("文档组件协议不兼容。");
                            }
                            foreach(var kind in Output=="both"?new[]{"dual","mono"}:new[]{Output})
                                item.Saved.Add(Save(Path.Combine(item.Folder,kind+".pdf"),Destination,Path.GetFileNameWithoutExtension(item.File),kind,stop));
                            Update(item,100,"已完成"+(item.Scans>0?" · OCR "+item.Scans+" 页":"")+
                                (item.Forms>0?" · 首页译题名和摘要":"")+(item.Plates>0?" · 保留附图 "+item.Plates+" 页":"")+
                                (item.Warnings>0?" · "+item.Warnings+" 段建议核对":""));
                        } catch(Exception e) {
                            stop.ThrowIfCancellationRequested();
                            item.Error=e is Problem?e.Message:"处理失败，请检查输出目录或服务连接。";
                            Update(item,0,item.Error);
                            if(interrupted || p.HasExited || e is HttpRequestException) throw;
                        }
                    }
                    await Send(p,new {cmd="exit"},stop).ConfigureAwait(false);
                    p.WaitForExit(4000);
                } finally {Kill(p);try {p.WaitForExit(3000);} catch {}}
            } finally {
                BabelRuntime.Release();memory.Clear();
            }
            }
        }
    }
}
