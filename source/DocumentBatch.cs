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
    internal sealed partial class DocumentBatch {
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
                // Review only at handoff. A contextual warning must never
                // trigger an extra model call or rewrite an ambiguous result.
                if(reason==null)reason=ReadingLanguage.ContextReview(source,answer);
                lock(Review) Record(source,answer,reason);
            }
            void Record(string source,string answer,string reason) {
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
        internal Func<Task<bool>> RetryInterrupted;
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
        // A stand-alone field can be a variable name. Keep it verbatim
        // only on an explicit marker-only reply. A file using a repeated
        // field still needs its own warning, even within the same batch.
        const string FieldNotice="云端只返回了结束标记，已保留短字段原文，请核对";
        static readonly Regex singleField=new Regex(@"\A[ \t]*[A-Za-z][A-Za-z0-9_]{0,15}[ \t]*\z");
        readonly HashSet<string> retainedFields=new HashSet<string>();
        // Different layout tokens can enclose the exact same model input.
        // Only the answer is shared. Each caller still restores its own
        // markers and runs the normal checks. All caches die with this batch.
        readonly Dictionary<string,PdfReply> parts=new Dictionary<string,PdfReply>();
        readonly Dictionary<string,Task<PdfReply>> requests=new Dictionary<string,Task<PdfReply>>();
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
        const string AddressStart=@"(?<![A-Za-z0-9_])(?:(?i:https?://|www\.)|10\.[0-9]{4,9}/)";
        const string AddressEnd=MathGlyph+"(?:"+AddressChar+"|"+MathGlyph+")*(?<![.,;])";
        const string AddressSlot=AddressStart+AddressChar+"*"+AddressEnd;
        static readonly Regex markedAddress=new Regex(AddressSlot);
        // A typesetter can add a space after the scheme or between
        // clusters of a linked file name. Preserve the spelling verbatim.
        // Accept fragmented names only with a domain and path, plus a
        // definite file suffix or a terminal query parameter.
        const string BrokenScheme=@"(?<![A-Za-z0-9_])(?i:https?://)[ \t]{1,2}";
        const string BrokenPath=BrokenScheme+@"[a-zA-Z0-9. \t-]{1,64}\.[ \t]?[a-zA-Z]{2,6}/[a-zA-Z0-9./_ \t-]{1,96}";
        const string BrokenLink=@"(?:"+BrokenPath+@"(?:\?[ \t]?[A-Za-z0-9_]{1,12}"+MathGlyph+
            @"(?=[,;.\s]|$)|"+MathGlyph+@"[A-Za-z0-9_/-]{1,32}\.[ \t]?(?i:pdf|docx?|csv|xlsx?)(?![a-zA-Z0-9]))|"+
            BrokenScheme+@"[a-zA-Z0-9.-]+\.[a-zA-Z]{2,12}/"+AddressChar+"*"+AddressEnd+@"(?=[.,;]?(?:\s|$)))";
        static readonly Regex brokenLink=new Regex(@"\A"+BrokenLink+@"\z");

        const string SlotBody=AddressSlot+@"|\(?(?:"+Compound+@"|(?:"+IndexedName+@"|"+LeftAtom+@")"+MathGlyph+@"(?:"+Fraction+@")?)\)?[,;]?|</b[0-9]+>(?:"+Fraction+@")?|<b[0-9]+>";
        internal static readonly Regex Slots=new Regex("("+SlotBody+")");
        static readonly Regex linkedSlots=new Regex("("+BrokenLink+"|"+SlotBody+")");
        internal static string[] SplitAddresses(string text,string[] ordinary) {
            // A URL can end just before a formula. Never absorb the first
            // character of a larger protected token into the link.
            var links=linkedSlots.Matches(text);
            int j=0;
            foreach(Match slot in Slots.Matches(text)) {
                while(j<links.Count && links[j].Index+links[j].Length<=slot.Index)j++;
                if(j==links.Count || links[j].Index>slot.Index ||
                    links[j].Index+links[j].Length<slot.Index+slot.Length)return ordinary;
            }
            return linkedSlots.Split(text);
        }
        // Decimal points in tables can be raised. A range, percentage
        // or significance mark does not need a translation by itself.
        // Never strip symbols out of a cell that also contains words.
        static readonly char[] tableSigns="·⋅*†‡≤≥≈".ToCharArray();
        static readonly Regex numericCell=new Regex(
            @"\A[0-9\s.,·⋅;:()\[\]<>≤≥=≈±%％+\-–−×/°*†‡]+\z",RegexOptions.CultureInvariant);
        internal static bool NumericCell(string text) {
            return text.Length<=160 && text.IndexOfAny(tableSigns)>=0 &&
                numericCell.IsMatch(text) && text.Any(Char.IsDigit);
        }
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
        // A PDF line break may leave a space inside a URL. A model can join
        // the two pieces, creating what looks like a new protected link.
        // Only undo an exact whitespace join, then re-run the strict checks.
        static readonly Regex wrappedAddress=new Regex(AddressStart+AddressChar+@"*(?<=[./-])[ \t]{1,4}"+
            AddressChar+"+"+AddressEnd);
        static string RestoreAddressSpacing(string original,string translated) {
            if(!original.Contains("{v")) return translated;
            var links=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(Match split in wrappedAddress.Matches(original)) {
                string key=split.Value.Replace(" ","").Replace("\t","");
                string other;
                if(links.TryGetValue(key,out other) && other!=split.Value)links[key]=null;
                else links[key]=split.Value;
            }
            if(links.Count==0) return translated;
            return markedAddress.Replace(translated,m=>{
                string value;
                return links.TryGetValue(m.Value,out value) && value!=null ? value : m.Value;
            });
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
        async Task<PdfReply> Request(Options options,string part,CancellationToken token,PdfContinuation continuation) {
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(TimeSpan.FromSeconds(options.Cloud?105:360));
                try {
                    var reply=new PdfReply {Continuation=continuation};
                    reply.Text=await api.Translate(options,part,options.DefaultMode,delegate{},limit.Token,reply).ConfigureAwait(false);
                    return reply;
                }
                catch(OperationCanceledException cancelled) {
                    token.ThrowIfCancellationRequested();
                    // A quota response cancels other tickets on this account.
                    // Preserve that cause so the group makes one handoff decision.
                    if(PlanAccess.Limited(options,cancelled)) throw;
                    if(options.Cloud && limit.IsCancellationRequested)
                        throw new InterruptedRequest("片段翻译超时，请稍后重试。");
                    throw new Problem("片段翻译超时，请稍后重试。");
                }
            }
        }
        async Task<PdfReply> Part(Options options,string part,CancellationToken token,PdfContinuation continuation=PdfContinuation.Plain) {
            token.ThrowIfCancellationRequested();
            if(options.ForceEngine || options.Explain) return await Request(options,part,token,continuation).ConfigureAwait(false);
            string key=options.CacheId+(continuation==PdfContinuation.Plain?"":"|"+continuation)+"\n"+part;
            Task<PdfReply> pending;
            bool owner=false;
            lock(memory) {
                PdfReply cached;
                if(parts.TryGetValue(key,out cached)) return cached;
                if(!requests.TryGetValue(key,out pending)) {
                    requests[key]=pending=Request(options,part,token,continuation);
                    owner=true;
                }
            }
            try {
                PdfReply result=await pending.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(owner && !String.IsNullOrWhiteSpace(result.Text) && !Marker.IsMatch(result.Text))
                    lock(memory) if(parts.Count<1024) parts[key]=result;
                return result;
            } finally {
                if(owner) lock(memory) requests.Remove(key);
            }
        }
        async Task<string> LocalSentence(Options options,string request,CancellationToken token) {
            if(Language.Prepare(options,request,TranslationMode.Auto).Personal.Count!=0)return null;
            try {return (await Part(options,request,token).ConfigureAwait(false)).Text;}
            catch(LocalEngine.EmptyFragment) {token.ThrowIfCancellationRequested();return null;}
        }
        // A marked byline is already an identifier. Guessing the spelling
        // of a person's name from its romanization can misidentify them.
        const string FullName=@"\p{Lu}[\p{L}'’-]{1,29}\s+(?:[A-Z]\.\s+)?\p{Lu}[\p{L}'’-]{1,29}";
        static readonly Regex starredAuthors=new Regex(
            @"\A\s*(?:"+FullName+@"(?:\s*\*)?\s*,\s*){1,18}"+FullName+@"(?:\s*\*)?(?:\s*,)?\s+and\s+"+FullName+@"(?:\s*\*)?\s*\z");
        // A PDF text layer may put the digits in one run and their
        // decimal points in another. Guessing the positions can change
        // the reported statistics. Route that block to the review panel.
        internal static bool DetachedPoints(string text) {
            if(text.IndexOf(". .",StringComparison.Ordinal)<0)return false;
            if(text.Contains("CI") && Regex.IsMatch(text,@"%\s*CI\s+\.\s+\.\s*\)") &&
                Regex.IsMatch(text,@"\b\d{1,3}[ \t]+\d{2,4}(?:[,;]?[ \t]+\d{1,4}){4,12}\s+\."))return true;
            return Regex.IsMatch(text,@"(?:\.[ \t]+){3,}\.") &&
                Regex.IsMatch(text,@"\b[0-9][ \t][0-9]{2,4}(?:[,;]?[ \t]{1,3}[0-9][ \t][0-9]{2,4}){2,}\b");
        }
        // PDF superscripts often delimit affiliations. Require several
        // multi-word names and no prose, heading or institution tokens.
        static readonly Regex affiliation=new Regex(@",\s*"+MathGlyph+@"(?:\s*,\s*"+MathGlyph+@")*");
        static readonly Regex authorName=new Regex(
            @"\A\p{Lu}[\p{L}'’-]{1,29}(?: +\p{Lu}[\p{L}'’-]{1,29}){1,3}\z");
        static bool NameList(string text) {
            if(!text.Contains("{v") || !text.Contains("and "))return false;
            var names=affiliation.Split(text);
            if(names.Length<3 || names.Length>22)return false;
            for(int i=0;i<names.Length;i++) {
                string name=names[i].Trim();
                if(i==names.Length-1) {
                    if(!name.StartsWith("and ",StringComparison.Ordinal))return false;
                    name=name.Substring(4).TrimStart();
                }
                if(i==0 && name.Length>0 && Char.IsLower(name[0]))
                    name=Char.ToUpperInvariant(name[0])+name.Substring(1);
                if(!authorName.IsMatch(name) || Regex.IsMatch(name,@"\b(?:School|University|Institute|Department|College|Center|Centre)\b"))return false;
            }
            return true;
        }
        static bool SuperscriptNames(string text) {
            if(text.Length<36 || text.IndexOf('*')<0 || !text.Contains("{v"))return false;
            var parts=Regex.Split(text,MathGlyph);
            if(parts.Length<5 || parts.Length>26 || parts[parts.Length-1].Trim('*',' ','.')!="")return false;
            for(int i=0;i+1<parts.Length;i++) {
                string name=parts[i].Trim(' ',',','*');
                if(!Regex.IsMatch(name,@"\A"+FullName+@"\z") ||
                   Regex.IsMatch(name,@"\b(?:Institute|Hospital|School|University|Department|Centre|Center|Research|Data|Figure|Table)\b"))
                    return false;
            }
            return true;
        }
        internal static bool MarkedByline(string text) {
            return text.Length<=560 && ((text.Contains("*") && starredAuthors.IsMatch(text)) || NameList(text) || SuperscriptNames(text));
        }
        // Handle only complete, unstyled labels. A numerical result can
        // have a footnote letter before its standard error. A range keeps
        // both endpoints in source order, even when it descends.
        const string Statistic=@"[-−–+]?[0-9]{1,10}\.[0-9]{1,10}";
        static readonly Regex intervalCell=new Regex(
            @"\A"+Statistic+@" \("+Statistic+@" to "+Statistic+@"\)[*†‡]{0,3}\z");
        static readonly Regex labelCell=new Regex(
            @"\A(?:"+Statistic+@"[a-z] \("+Statistic+@"\)|"+Statistic+@"[eE][+−-][0-9]{1,4}|"+
            @"(?:[0-9]{1,8} )?\(n(?: | ?= ?)[0-9]{1,9}\))\z");
        static readonly Regex pageFraction=new Regex(
            @"\A(?<page>Page )?(?<index>[1-9][0-9]{0,5}) of (?<count>[1-9][0-9]{0,5})\z");
        // A variable and the scale in parentheses are identifiers. A
        // domain-specific expansion would be guesswork in a table cell.
        static readonly Regex scaleId=new Regex(
            @"\A(?:[A-Za-z]\d{0,3} \([A-Z]{2,7}\)|[0-9]{1,2}[-–] [A-Z]{2,7}|Boot(?:SE|[UL]LCI|SD|CI)\.?|[UL]LCI\.?)\z");
        static readonly Regex seriesId=new Regex(@"\A[A-Z]{1,3}[0-9]{1,4}[-–][0-9]{1,4}\z");
        // Preserve a compact running citation. Volume, e-location and
        // separators are layout objects, not words to expand independently.
        static readonly Regex citationFooter=new Regex(
            @"\A[A-Z][A-Za-z.]{0,15}(?: [A-Z][A-Za-z.]{0,15}){1,5} \{v1\}vol\. \{v2\}e\{v3\}p\. (?<page>[1-9][0-9]{0,4})\z");
        internal static string ShortLabel(string text,int pages) {
            if(text.Length>100 || text.Length<4)return null;
            // In a materials table, the unit distinguishes a mole fraction
            // from the legal sense of "incorporation".
            if(text.IndexOf("mol",StringComparison.Ordinal)>=0 &&
               Regex.IsMatch(text,@"\A[Ii]ncorporation(?:"+MathGlyph+@"| )\(mol ?%\)\z"))
                return "掺入量"+text.Substring(13);
            if(text=="XSL{v1}FO RenderX")return text;
            if(pages>0 && text.Contains("}vol.")) {
                var citation=citationFooter.Match(text);
                if(citation.Success && Int32.Parse(citation.Groups["page"].Value)<=pages)return text;
            }
            if(labelCell.IsMatch(text) || seriesId.IsMatch(text) || scaleId.IsMatch(text))return text;
            if(text.Contains(" to ") && intervalCell.IsMatch(text))return text.Replace(" to "," 至 ");
            if(pages>0 && text.Contains(" of ")) {
                var m=pageFraction.Match(text);
                if(m.Success && Int32.Parse(m.Groups["count"].Value)==pages &&
                   Int32.Parse(m.Groups["index"].Value)<=pages) {
                    string fraction=m.Groups["index"].Value+"/"+m.Groups["count"].Value;
                    return m.Groups["page"].Success?"第 "+fraction+" 页":fraction;
                }
            }
            return null;
        }
        internal async Task<string> TranslateText(Item item,Options options,string original,CancellationToken token) {
            if(String.IsNullOrWhiteSpace(original)) return original;
            TextRules.CheckSecrets(original,options);
            if(KeepReference(item,original)) return original;
            if(options.Cloud && item.Direction==1 && !item.Patent && !options.ForceEngine && !options.Explain) {
                // Page counts are document-specific. Resolve before looking
                // in the cache shared across files in the same job.
                string label=ShortLabel(original,item.Pages);
                if(label!=null && !PersonalTerms(options,original))return label;
                if(MarkedByline(original) && !PersonalTerms(options,original))return original;
            }
            var key=options.CacheId+(item.Patent?"|patent":"")+"\n"+original;
            string cached;
            bool retained;
            lock(memory) {
                if(memory.TryGetValue(key,out cached)) return cached;
                retained=retainedFields.Contains(key);
            }
            if(retained) {
                token.ThrowIfCancellationRequested();
                item.Flag(original,original,FieldNotice);
                return original;
            }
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
            } else if(translated==null) {
                try {translated=await TranslatePieces(item,options,original,token).ConfigureAwait(false);}
                catch(InterruptedRequest error) {
                    token.ThrowIfCancellationRequested();
                    // Do not substitute a sentence, a piece of a marked
                    // expression or a term the user asked us to translate.
                    if(!error.MarkerOnly || !options.Cloud || options.Explain || options.ForceEngine ||
                        item.Patent || item.Direction!=1 || original.Length>32 ||
                        !singleField.IsMatch(original) || PersonalTerms(options,original))throw;
                    lock(memory) if(retainedFields.Count<1024)retainedFields.Add(key);
                    item.Flag(original,original,FieldNotice);
                    return original;
                }
            }
            if(!Preserved(original,translated)) {
                translated=RestoreAddressSpacing(original,translated);
                if(!Preserved(original,translated)) throw new Problem("公式或格式标记发生变化，已中止此文档。");
            }
            if(DetachedPoints(original))
                item.Flag(original,translated,"提取的数字和小数点可能分离，请对照原页核对数值");
            lock(memory) if(memory.Count<3000) memory[key]=translated;
            return translated;
        }
        // The typesetter can isolate a numeric value from its unit or
        // leave a decimal outside a slot. Only join unambiguous neighbours.
        // The entire original slot remains verbatim for Preserved().
        static readonly Regex agePrefix=new Regex(
            @"(?i)\b(?:(?:and|were|was)\s+)?aged\s*$",RegexOptions.CultureInvariant);
        static readonly Regex openingAge=new Regex(@"\(\s*(?i:aged)\s*\z",RegexOptions.CultureInvariant);
        static readonly Regex closingAge=new Regex(
            @"\A\s*(?:[-–—]|(?i:to)\s+)\s*(?<max>[1-9]\d?|1[01]\d|12[0-5])\s+(?i:years?)\s*\)",
            RegexOptions.CultureInvariant);
        static readonly Regex ageUnit=new Regex(
            @"(?i)^\s*years?\b(?!-)(?<age>\s+(?:of age|old))?",RegexOptions.CultureInvariant);
        static readonly Regex ageGroup=new Regex(
            @"(?i)^\s*year[- ]age group\b",RegexOptions.CultureInvariant);
        static readonly Regex startBand=new Regex(
            @"(?<delimiter>[(;])\s*(?<lower>0|[1-9]\d?|1[01]\d|12[0-5])(?<months>\s+months?)?\s*[-–]\s*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex endBand=new Regex(
            @"\A\s*(?:(?:to\s+(?<upper>[1-9]\d?|1[01]\d|12[0-5])\s+years? old)|(?<months>months?)|years?|yrs)\s*(?<delimiter>[);])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex lifeStage=new Regex(
            @"\b(?:age groups?|neonates?|infants?|toddlers?|childhood|children|adolescents?|adults?)\s*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // Keep both bounds next to a partial formula, including a change
        // of unit from months to years. Exclude durations and study years.
        static bool BindBand(string[] pieces,int i) {
            var start=startBand.Match(pieces[i-1]);
            if(!start.Success)return false;
            var end=endBand.Match(pieces[i+1]);
            if(!end.Success)return false;
            string lead=pieces[i-1].Substring(0,start.Index);
            bool open=start.Groups["delimiter"].Value=="(";
            bool close=end.Groups["delimiter"].Value==")";
            string upper=end.Groups["upper"].Value;
            if(upper.Length==0 && (!open || !close || !lifeStage.IsMatch(lead)))return false;
            string lower=start.Groups["lower"].Value;
            if(start.Groups["months"].Success)lower+="个月";
            pieces[i-1]=lead.TrimEnd();
            pieces[i]=(open?"（":"；")+lower+"–"+pieces[i]+(upper.Length>0?"至"+upper:"")+
                (end.Groups["months"].Success?"个月":"岁")+(close?"）":"");
            pieces[i+1]=pieces[i+1].Substring(end.Length-(close?0:1));
            return true;
        }
        static readonly Regex ageRange=new Regex(
            @"(?i)\((?:aged\s+)?(?<range>[0-9]{1,3}\s*[-–]\s*[0-9]{1,3})\s+and\s*$",RegexOptions.CultureInvariant);
        // A formula may contain only the index of a chemical symbol or
        // just the whole-number part of a value. Keep the adjacent spelling
        // intact rather than asking a model to complete the formula.
        static readonly Regex chemicalPrefix=new Regex(
            @"(?<![A-Za-z0-9])(?:(?:Al|Si|Ti|Li|Ca|Mg|Ni|Nb|Sn|Mo|Mn|Fe|Zn|Cu|Ga|Co|Sr|Pb|Ta|Zr|Cr|Ru|In|Ge|Ag|Cd|Na|Pt|Au)[ONS]|(?:Mg|Ti|Al|Zr|Ni|Ca|Fe)B)\z");
        static readonly Regex materialLayer=new Regex(
            @"\A/(?:Si|Ge|Au|Ag|Al|Cu|Pt|Pd|Ti|GaAs|GaN|SiC)(?![A-Za-z0-9])",RegexOptions.CultureInvariant);
        // The value and the exponent of kg/m² may be separate PDF
        // glyphs. Bind only an exact unit, including a short layout gap.
        const string MassUnit=@"[ \t]{0,2}kg/[ \t]{0,2}m[ \t]{0,2}";
        static readonly Regex massSlot=new Regex(
            @"\A"+MathGlyph+MassUnit+@"(?:"+MathGlyph+@"|2|²)\z");
        static readonly Regex massSuffix=new Regex(
            @"\A"+MassUnit+@"[2²](?![0-9A-Za-z/])");
        static readonly Regex exponentUnit=new Regex(
            @"(?<![A-Za-z0-9])kg/[ \t]{0,2}m[ \t]{0,2}\z");
        static readonly Regex measurementEnd=new Regex(@"\b(?:BMI|(?i:body mass index))\z",RegexOptions.CultureInvariant);
        static readonly Regex percentSlot=new Regex(@"\A"+MathGlyph+@"[ \t]{0,2}[%％]\z");
        static readonly Regex percentSuffix=new Regex(@"\A[ \t]{0,2}[%％](?![%％/0-9])");
        static readonly Regex splitUnit=new Regex(@"\A[ \t]{0,2}kg/[ \t]{0,2}(?:m[ \t]{0,2})?\z");
        static readonly Regex exponentSlot=new Regex(@"\Am?"+MathGlyph+@"\)?[,;]?\z");
        static bool BindMass(string[] pieces,int i) {
            string right=pieces[i+1];
            if(i+2<pieces.Length && splitUnit.IsMatch(right) && exponentSlot.IsMatch(pieces[i+2])) {
                // The splitter can attach a single m to the exponent.
                string joint=pieces[i]+right+pieces[i+2];
                if(massSlot.IsMatch(joint.TrimEnd(',', ';', ')'))) {
                    pieces[i]=joint;
                    pieces[i+1]=pieces[i+2]="";
                    return true;
                }
            }
            var suffix=massSuffix.Match(right);
            if(!suffix.Success)suffix=percentSuffix.Match(right);
            if(!suffix.Success)return false;
            pieces[i]+=suffix.Value;
            pieces[i+1]=right.Substring(suffix.Length);
            return true;
        }
        // The value and the square sign may both be protected, leaving
        // a bare "W/" or "F/" between them. Never translate that fraction
        // separately or move its numerator away from the exponent.
        const string SurfaceUnit=@"[fpnµμmkM]?[WCF]/[cnmµμ]?m";
        static readonly Regex surfacePair=new Regex(
            @"\A(?:[0-9]{1,12}\.)?"+MathGlyph+@"[ \t]{0,2}"+SurfaceUnit+MathGlyph+@"\)?[,;]?\z");
        static readonly Regex surfaceAmount=new Regex(
            @"(?<![0-9A-Za-z.+−-])[+−-]?[0-9]{1,12}(?:\.[0-9]{1,12})?[ \t]{0,2}"+SurfaceUnit+@"\z");
        static readonly Regex surfaceIndex=new Regex(
            @"\A(?<denom>[cnmµμ]?m)"+MathGlyph+@"\)?[,;]?\z");
        static bool BindSurfaceUnit(string[] pieces,int i) {
            string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
            if(right.Length<=7 && i+2<pieces.Length && right.Contains("/") && pieces[i+2].Length<=21) {
                string pair=slot+right+pieces[i+2];
                if(surfacePair.IsMatch(pair)) {
                    pieces[i]=pair;
                    pieces[i+1]=pieces[i+2]="";
                    return true;
                }
            }
            if(!left.EndsWith("/",StringComparison.Ordinal))return false;
            var index=surfaceIndex.Match(slot);
            if(!index.Success)return false;
            var amount=surfaceAmount.Match(left+index.Groups["denom"].Value);
            if(!amount.Success)return false;
            pieces[i-1]=left.Substring(0,amount.Index);
            pieces[i]=left.Substring(amount.Index)+slot;
            return true;
        }
        // Keep degrees with their original endpoint. An isolated degree
        // sign can otherwise elicit a guessed numeric value. A complete
        // Celsius or Fahrenheit measurement is a different construction.
        static readonly Regex secondAngle=new Regex(
            @"\A° and (?<other>[-−+]?[0-9]{1,3}(?:\.[0-9]{1,8})?°)(?= (?:latitude|longitude)\b)");
        static readonly Regex degreePair=new Regex(
            @"\A"+MathGlyph+@"° 至 (?:"+MathGlyph+@"|[-−+]?[0-9]{1,3}(?:\.[0-9]{1,8})?)°\z");
        static readonly Regex definition=new Regex(
            @"\A(?:is|are|was|were) (?:the |a |an |[A-Z]{2,8}\b)");
        static readonly Regex indexedVariable=new Regex(@"\b[A-Z]{3,8}\z");
        static readonly Regex indexLabel=new Regex(@"\A(?:[A-Z]{2,5}|phase|mean|obs|mod)\b");
        static bool BindCoordinates(string[] pieces,int i) {
            string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
            if(right.Length==0 || slot.Length==0 || slot[slot.Length-1]!='}')return false;
            if(right[0]=='°' && Regex.IsMatch(slot,@"\A\(?"+MathGlyph+@"\z")) {
                if(right=="° to " && i+3<pieces.Length && Regex.IsMatch(pieces[i+2],@"\A"+MathGlyph+@"\z") &&
                   Regex.IsMatch(pieces[i+3],@"\A°(?= (?:latitude|longitude)\b)")) {
                    pieces[i]=slot+"° 至 "+pieces[i+2]+"°";
                    pieces[i+1]=pieces[i+2]="";
                    pieces[i+3]=pieces[i+3].Substring(1);
                    return true;
                }
                var last=secondAngle.Match(right);
                if(last.Success && Regex.IsMatch(left,@"\bbetween[ \t]*\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) {
                    pieces[i]=slot+"° 至 "+last.Groups["other"].Value;
                    pieces[i+1]=right.Substring(last.Length);
                    return true;
                }
                if(right.StartsWith("°)",StringComparison.Ordinal)) {
                    pieces[i]=slot+"°)";
                    pieces[i+1]=right.Substring(2);
                    return true;
                }
            }
            // A case-sensitive index attached to an all-capital variable
            // can have an unrelated expansion as a stand-alone acronym.
            if(left.Length<3 || !Char.IsUpper(left[left.Length-1]) || !indexedVariable.IsMatch(left) ||
               !Regex.IsMatch(slot,@"\A"+MathGlyph+@"\z"))return false;
            var index=indexLabel.Match(right);
            if(!index.Success)return false;
            var variable=indexedVariable.Match(left);
            pieces[i]=variable.Value+slot+index.Value;
            pieces[i-1]=left.Substring(0,variable.Index);
            pieces[i+1]=right.Substring(index.Length);
            return true;
        }
        // A value that carries its own prefix (e.g. a protected micro
        // sign) must keep the unit printed immediately to its right.
        // A single m, v or L in a formula is ambiguous without this context.
        static readonly Regex physicalRange=new Regex(
            @"\b(?:lengths?|widths?|distances?|thickness(?:es)?|heights?|overlaps?|resistances?|voltages?) "+
            @"(?:(?:range|ranging) )?from [-−+]?[0-9]{1,9}(?:\.[0-9]{1,6})?(?: ?(?:[cµμmn]?m|[mµμn]?[Vv]))? to[ \t]*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex resistanceLead=new Regex(
            @"\bresistances? (?:of|is|was|(?:is |was )?(?:determined|found) to be|below|above)[ \t]*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex rangeUnit=new Regex(@"\A[ \t]{0,2}(?:[µμmnck]?m|[µμmnk]?[Vv])(?![0-9a-zA-Z/²³])");
        static readonly Regex dimensionSymbol=new Regex(@"\b(?:[Ff]or|[Ww]ith|of|and|or) (?<axis>[LWH] )\z");
        static readonly Regex dimensionPart=new Regex(@"\A[LWH] "+MathGlyph+LengthUnit+@"\z");
        static readonly Regex frequencyPart=new Regex(@"\A[fF]"+MathGlyph+@"\z");
        static readonly Regex frequencyEnd=new Regex(@"\A[ \t]{0,2}[kMG]?Hz(?![A-Za-z0-9/])");
        static readonly Regex printedVoltage=new Regex(@"\A"+MathGlyph+@"[ \t]{0,2}[µμmnkM]?[Vv]\z");
        // The first digits of a decimal sometimes sit outside a math
        // span. Keep its attached suffix verbatim. A lone SI prefix
        // requires a preceding quantity and a complete trailing unit.
        static readonly Regex decimalSpan=new Regex(@"\A[0-9]{1,8}\."+MathGlyph+@"\z");
        static readonly Regex decimalUnit=new Regex(@"\A(?:[µμmnck]?m|[µμmnk]?[Vv])(?![0-9a-zA-Z/²³])");
        static readonly Regex prefixedSpan=new Regex(@"\A[kMGµμ]"+MathGlyph+@"\z");
        static readonly Regex printedDecimal=new Regex(@"\A[0-9]{1,8}\."+MathGlyph+@"(?:[µμmnck]?m|[µμmnk]?[Vv])\z");
        static readonly Regex attachedSymbol=new Regex(
            @"\A(?:[µμncmk]m|[kMG]?Hz)(?![A-Za-z0-9/²³])");
        static readonly Regex valueOrAxis=new Regex(@"\A(?:\(?|[Rd])"+MathGlyph+@"\z");
        static readonly Regex parenthesisMeasure=new Regex(@"\A\("+MathGlyph+@"\z");
        static readonly Regex endDimension=new Regex(
            @"(?:\([0-9]{1,6}(?:\.[0-9]{1,6})?\)|(?:^|,)[ \t]*[LWH]|[0-9]{1,4}-)[ \t]*\z");
        // Keep an arithmetic suffix with the bit count it completes.
        // Otherwise "minus 1 bit" can start a new translation and be
        // read as the length of the whole sequence.
        static readonly Regex dataLength=new Regex(
            @"\A(?<delta>[ \t]{0,2}[+−–-][ \t]{0,2}[0-9]{1,5})[ \t]+(?<unit>bits?|bytes?) each(?=[ ,.;:]|\z)");
        static readonly Regex dataSeries=new Regex(
            @"\b(?:blocks|words|packets|frames|sequences|subsequences|groups|chunks|strings) of \z");
        static readonly Regex parameterTail=new Regex(
            @"\A[.:][0-9]{1,5}[ \t]{0,2}dB(?:m|W)?(?![a-zA-Z0-9/])");
        static readonly Regex parameterLead=new Regex(
            @"\b(?:with|at|for|setting) (?<name>[A-Za-z] )\z");
        static readonly Regex countedValue=new Regex(
            @"\A(?:[kK] "+MathGlyph+@" 折|[A-Za-z] "+MathGlyph+@"[.:][0-9]{1,5}[ \t]{0,2}dB(?:m|W)?)\z");
        static bool BindDiscreteValue(string[] pieces,int i) {
            string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
            if(slot.IndexOf('.')>=0 && Regex.IsMatch(slot,@"\A(?:[A-Za-z] )?"+MathGlyph+@"\.[0-9]{1,5}\z")) {
                var unit=Regex.Match(right,@"\A[ \t]{0,2}dB(?:m|W)?(?![a-zA-Z0-9/])");
                if(!unit.Success)return false;
                if(slot[0]=='{') {
                    var variable=parameterLead.Match(left);
                    if(!variable.Success)return false;
                    slot=variable.Groups["name"].Value+slot;
                    pieces[i-1]=left.Substring(0,variable.Groups["name"].Index);
                } else if(!Regex.IsMatch(left,@"\b(?:with|at|for|setting) \z"))return false;
                pieces[i]=slot+unit.Value;
                pieces[i+1]=right.Substring(unit.Length);
                return true;
            }
            if(right.Length<4 || !Regex.IsMatch(slot,@"\A"+MathGlyph+@"\z"))return false;
            if(dataSeries.IsMatch(left)) {
                var count=dataLength.Match(right);
                if(count.Success) {
                    pieces[i-1]=left.Substring(0,left.Length-4);
                    pieces[i]="（每个"+slot+count.Groups["delta"].Value+
                        (count.Groups["unit"].Value.StartsWith("bit",StringComparison.Ordinal)?" 比特）":" 字节）");
                    pieces[i+1]=right.Substring(count.Length);
                    return true;
                }
            }
            // In cross-validation the variable belongs to a count of
            // folds, not the regression method that precedes it.
            if(Regex.IsMatch(left,@"\b(?:trained|validated|tested) [^.;?!\r\n]{0,65}\bon [kK] \z") &&
               Regex.IsMatch(right,@"\Afolds(?=[ ,.;:]|\z)")) {
                pieces[i-1]=left.Substring(0,left.Length-2);
                pieces[i]=left.Substring(left.Length-2)+slot+" 折";
                pieces[i+1]=right.Substring(5);
                return true;
            }
            if(right[0]=='.' || right[0]==':') {
                var tail=parameterTail.Match(right);
                if(!tail.Success)return false;
                var source=parameterLead.Match(left);
                if(!source.Success)return false;
                var name=source.Groups["name"];
                pieces[i-1]=left.Substring(0,name.Index);
                pieces[i]=name.Value+slot+tail.Value;
                pieces[i+1]=right.Substring(tail.Length);
                return true;
            }
            return false;
        }
        static bool BindPhysicalValue(string[] pieces,int i) {
            string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
            if(slot.IndexOf('.')>0 && decimalSpan.IsMatch(slot)) {
                var suffix=decimalUnit.Match(right);
                if(!suffix.Success)return false;
                pieces[i]+=suffix.Value;
                pieces[i+1]=right.Substring(suffix.Length);
                return true;
            }
            if(right.StartsWith("cm",StringComparison.Ordinal) && prefixedSpan.IsMatch(slot) &&
                Regex.IsMatch(left,@"[0-9][ \t]{0,2}\z") && decimalUnit.IsMatch(right)) {
                pieces[i]+="cm";
                pieces[i+1]=right.Substring(2);
                return true;
            }
            // Even a complete symbol can otherwise be sent on its own
            // as a word (e.g. "mm" was translated as an interjection).
            // Keep compound units and words out of this single-unit rule.
            if(right.Length>0 && valueOrAxis.IsMatch(slot)) {
                var attached=attachedSymbol.Match(right);
                if(attached.Success) {
                    if(attached.Value.EndsWith("m",StringComparison.Ordinal) && slot[0]=='{' &&
                       dimensionLead.IsMatch(left))return BindDimension(pieces,i);
                    pieces[i]+=attached.Value;
                    pieces[i+1]=right.Substring(attached.Length);
                    return true;
                }
                if((parenthesisMeasure.IsMatch(slot) && Regex.IsMatch(right,@"\A[mV]\)") ||
                   (slot[0]=='{' && right[0]=='m' && decimalUnit.IsMatch(right) &&
                    (endDimension.IsMatch(left) || Regex.IsMatch(right,@"\Am- ?thick\b") ||
                     (left=="." && i>=3 && pieces[i-2].EndsWith("}",StringComparison.Ordinal) &&
                      Regex.IsMatch(pieces[i-3],@"\b(?:L|W|H) \z")))))) {
                    pieces[i]+=right[0];
                    pieces[i+1]=right.Substring(1);
                    return true;
                }
            }
            if(frequencyPart.IsMatch(slot)) {
                var freq=frequencyEnd.Match(right);
                if(!freq.Success)return false;
                pieces[i]+=freq.Value;
                pieces[i+1]=right.Substring(freq.Length);
                return true;
            }
            if(!Regex.IsMatch(slot,@"\A"+MathGlyph+@"\z"))return false;
            var unit=rangeUnit.Match(right);
            if(!unit.Success)return false;
            if(physicalRange.IsMatch(left) || (unit.Value.Trim()=="cm" && resistanceLead.IsMatch(left))) {
                pieces[i]+=unit.Value;
                pieces[i+1]=right.Substring(unit.Length);
                return true;
            }
            var symbol=dimensionSymbol.Match(left);
            if(!symbol.Success || !unit.Value.EndsWith("m",StringComparison.Ordinal))return false;
            pieces[i-1]=left.Substring(0,symbol.Groups["axis"].Index);
            pieces[i]=symbol.Groups["axis"].Value+slot+unit.Value;
            pieces[i+1]=right.Substring(unit.Length);
            return true;
        }
        // In a product of units the exponent can be a separate glyph.
        // Protect the coefficient, both units and the terminal exponent
        // together. Never consume the next sentence or a slash in a URL.
        static readonly Regex unitCoefficient=new Regex(
            @"(?<![a-zA-Z0-9./])[-−+]?[0-9]{1,8}(?:\.[0-9]{1,8})? ?[kµμmn]?g[ ·⋅]\z");
        static readonly Regex perUnit=new Regex(@"\A(?:mol|[kµμmn]?[Ll])"+MathGlyph+@"[),;]?\z");
        static readonly Regex isotopeSpectrum=new Regex(@"\A(?:H|C|N|P|F|Si|B|O|Li) NMR\b");
        static readonly Regex namedIsomer=new Regex(
            @"\A-(?:lactide|lactate|alanine|glucose|leucine|proline|serine|isomer|enantiomer)s?\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex elementTail=new Regex(
            @"\b(?:[A-Z][a-z]?\([A-Z][a-z]{1,3}\)|(?:[CHDNOFS]){2,4}(?:Cl|Br))\z");
        static readonly Regex solventName=new Regex(@"\b(?:MeOH|EtOH|THF|DMSO|DMF|CHCl|EtOAc|MeCN)\z");
        static readonly Regex waterLabel=new Regex(@"\A[HD]"+MathGlyph+@"O[),;]?\z");
        static readonly Regex logarithm=new Regex(@"\b(?:[Ll]og|ln|exp|[Ss]in|[Cc]os)\z");
        static readonly Regex unarySymbol=new Regex(@"\A\([a-zA-Z]"+MathGlyph+@"\)\z");
        static bool BindTechnicalLabel(string[] pieces,int i) {
            string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
            if(slot.Length<4)return false;
            if(right.StartsWith(" NMR",StringComparison.Ordinal) && Regex.IsMatch(right,@"\A NMR\b") &&
                Regex.IsMatch(slot,@"\A[a-z]?"+MathGlyph+@"(?:H|C|N|P|F|Si|B|Li)\z")) {
                pieces[i]+=" NMR";pieces[i+1]=right.Substring(4);
                return true;
            }
            if(perUnit.IsMatch(slot)) {
                var number=unitCoefficient.Match(left);
                if(!number.Success)return false;
                pieces[i-1]=left.Substring(0,number.Index);
                pieces[i]=number.Value+slot;
                return true;
            }
            if(slot[0]=='(' && unarySymbol.IsMatch(slot)) {
                var symbol=logarithm.Match(left);
                if(!symbol.Success)return false;
                pieces[i-1]=left.Substring(0,symbol.Index);
                pieces[i]=symbol.Value+slot;
                return true;
            }
            if(!Regex.IsMatch(slot,@"\A\(?"+MathGlyph+@"[),;]?\z"))return false;
            if(slot.EndsWith("}",StringComparison.Ordinal)) {
                var nmr=isotopeSpectrum.Match(right);
                var isomer=nmr.Success?nmr:namedIsomer.Match(right);
                if(isomer.Success) {
                    pieces[i]+=isomer.Value;
                    pieces[i+1]=right.Substring(isomer.Length);
                    return true;
                }
                if(i+2<pieces.Length) {
                    bool pair=Regex.IsMatch(right,@"\A[kµμmn]?g[ ·⋅]\z") && perUnit.IsMatch(pieces[i+2]);
                    var solvent=solventName.Match(left);
                    if(!pair && right.Length==0 && waterLabel.IsMatch(pieces[i+2]) && solvent.Success) {
                        pieces[i-1]=left.Substring(0,solvent.Index);
                        slot=solvent.Value+slot;
                        pair=true;
                    }
                    if(pair) {
                        pieces[i]=slot+right+pieces[i+2];
                        pieces[i+1]=pieces[i+2]="";
                        return true;
                    }
                }
            }
            if(slot[0]!='{' || left.Length<3)return false;
            var prefix=elementTail.Match(left);
            if(!prefix.Success)return false;
            pieces[i-1]=left.Substring(0,prefix.Index);
            pieces[i]=prefix.Value+slot;
            return true;
        }
        // Some PDF fonts encode the accent before a word's final
        // letter as a math span. Keep that spelling in proper names.
        static readonly Regex accentedStem=new Regex(
            @"\b(?!(?:Figure|Table|Volume|Case|Sample|Group|Formula|Value|Variable|Type|Model)\b)[A-Z][a-z]{1,20}[aeiou]\z");
        static readonly Regex nameSuffix=new Regex(
            @"\A(?!and\b|are\b|but\b|for\b|was\b|were\b|from\b|with\b|can\b|have\b|had\b|has\b|not\b|is\b|the\b|or\b|if\b|no\b|on\b|to\b|as\b|at\b|of\b|in\b|by\b)"+
            @"[a-z]{2,6}(?=[,;] (?:[A-Z][.,;]|[0-9]{4}\b)| [0-9]{4}[,;]| [A-Z][a-z]{2,}| \([A-Z][a-z]+\))");
        static readonly Regex accentedTail=new Regex(
            @"\A(?:[bcdfghjklmnpqrstvwxyz](?=[,;]| [A-Z][,;])|o(?= [A-Z][a-z]))");
        static readonly Regex indexedMolecule=new Regex(@"\b(?:[A-Z][a-z]?){2,5}\z");
        static readonly Regex modeAcronym=new Regex(@"\A[a-z]- ?[a-z]?[A-Z][a-z]?[A-Z][A-Za-z]{0,4}\b");
        static readonly Regex valueList=new Regex(@"\A(?:[0-9]{1,6},[ \t]{0,2}){2,12}\z");
        static bool BindInterruptedWord(string[] pieces,int i) {
            string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
            if(right.Length==0 || slot.Length<4 || slot[slot.Length-1]!='}')return false;
            if(!Regex.IsMatch(slot,@"\A"+MathGlyph+@"\z"))return false;
            // Mode notation next to a chemical formula belongs with
            // that material. Avoid separating them with translated text.
            if(right.Length>=4 && right[1]=='-') {
                var code=modeAcronym.Match(right);
                var formula=indexedMolecule.Match(left);
                if(code.Success && formula.Success) {
                    pieces[i-1]=left.Substring(0,formula.Index);
                    pieces[i]=formula.Value+slot+code.Value;
                    pieces[i+1]=right.Substring(code.Length);
                    return true;
                }
            }
            if(right=="m" && valueList.IsMatch(left)) {
                pieces[i]+="m";pieces[i+1]="";return true;
            }
            if(right.Length<2 || left.Length<3 || !Char.IsLower(right[0]))return false;
            bool single=accentedTail.IsMatch(right) && (right[0]!='o' || left.EndsWith("a",StringComparison.Ordinal));
            int count=single?1:nameSuffix.Match(right).Length;
            // A journal name may be followed by a styled separator and
            // another title-cased word. Require evidence of a second accent.
            if(count==0 && i+5<pieces.Length && Regex.IsMatch(right,@"\A[a-z]{3,6}\z") &&
               Regex.IsMatch(pieces[i+2],@"\A"+MathGlyph+@"\z") &&
               accentedStem.IsMatch(pieces[i+3]) && nameSuffix.IsMatch(pieces[i+5]))count=right.Length;
            if(count==0)return false;
            var stem=accentedStem.Match(left);
            if(!stem.Success)return false;
            pieces[i-1]=left.Substring(0,stem.Index);
            pieces[i]=stem.Value+slot+right.Substring(0,count);
            pieces[i+1]=right.Substring(count);
            return true;
        }
        // Ring locants can straddle several protected glyphs. Keep a
        // contiguous systematic name instead of translating isolated
        // pieces as prose. Require both locant groups and the terminal ring.
        static readonly Regex ringPrefix=new Regex(
            @"\b(?:di|tri|tetra)?(?:naphtho|benzo|thieno|pyrido|furo)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex ringName=new Regex(
            @"\A"+MathGlyph+@"- ?[a-h]:[0-9]{1,2}[′']?,[0-9]{1,2}[′']?- ?[a-h]"+MathGlyph+
            @"(?:thieno|pyrido|benzo|furo)"+MathGlyph+@"- ?[a-h]"+MathGlyph+
            @"(?:thiophene|pyridine|benzene|furan)\b");
        static bool CompleteRing(string part) {
            int n=part.IndexOf('{');
            if(n<4 || n>16 || !ringPrefix.IsMatch(part.Substring(0,n)))return false;
            var m=ringName.Match(part.Substring(n));
            return m.Success && n+m.Length==part.Length;
        }
        static bool BindRing(string[] pieces,int i) {
            if(i+7>=pieces.Length || !pieces[i+1].StartsWith("-",StringComparison.Ordinal))return false;
            var prefix=ringPrefix.Match(pieces[i-1]);
            if(!prefix.Success)return false;
            string part=String.Concat(pieces.Skip(i).Take(8));
            var match=ringName.Match(part);
            if(!match.Success || match.Length<=part.Length-pieces[i+7].Length)return false;
            pieces[i-1]=pieces[i-1].Substring(0,prefix.Index);
            pieces[i]=prefix.Value+match.Value;
            for(int j=i+1;j<i+7;j++)pieces[j]="";
            pieces[i+7]=part.Substring(match.Length);
            return true;
        }
        static readonly Regex voltageLead=new Regex(
            @"\bvoltages? (?:of|is|was|below|above|no greater than|up to(?: about)?)[ \t]*\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex volt=new Regex(@"\A[ \t]{0,2}[µμmnkM]?[Vv](?![a-zA-Z0-9/])");
        const string MeasureSymbol=@"[mkMG]?e[Vv]|[mkMµμn]?V|[µμnmck]?m|[mkµμ]?g|[mkµμ]?mol|ppm|[mkMG]?Hz|[mkMG]?W|[mkM]?Pa";
        // Protect only explicit dimensions. A bare m with a subscript
        // could be a variable in an equation, unrelated to a length.
        const string LengthUnit=@"[ \t]{0,2}[µμnmck]?m";
        static readonly Regex dimensionLead=new Regex(
            @"\b(?:dimensions?|size|length|width|height|thickness|area|diameter|radius|volume|depth|overlaps?|lengths|widths) (?:of|is|was|(?:must be |is )?(?:below|above|less than|greater than))[ \t]*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex dimensionValue=new Regex(
            @"\A"+MathGlyph+LengthUnit+@"(?:"+MathGlyph+@"|[23²³])?\z");
        static readonly Regex dimensionSuffix=new Regex(
            @"\A"+LengthUnit+@"[23²³]?(?![0-9A-Za-z/²³])");
        static readonly Regex betweenLead=new Regex(@"\bbetween[ \t]*\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        const string UpperMeasure=@"[-+−]?[0-9]{1,12}(?:\.[0-9]{1,12})?[ \t]{0,2}(?:"+MeasureSymbol+@")";
        static readonly Regex bothBounds=new Regex(@"\A"+MathGlyph+Fraction+@" 至 "+UpperMeasure+@"\z");
        static readonly Regex secondBound=new Regex(
            @"\A[ \t]+and[ \t]+(?<end>"+UpperMeasure+@")(?![0-9A-Za-z/²³])");
        static bool BindDimension(string[] pieces,int i) {
            string right=pieces[i+1];
            if(right.Length<=2 && i+2<pieces.Length) {
                string joint=pieces[i]+right+pieces[i+2];
                if(dimensionValue.IsMatch(joint)) {
                    pieces[i]=joint;
                    pieces[i+1]=pieces[i+2]="";
                    return true;
                }
            }
            var suffix=dimensionSuffix.Match(right);
            if(!suffix.Success)return false;
            pieces[i]+=suffix.Value;
            pieces[i+1]=right.Substring(suffix.Length);
            return true;
        }
        static readonly Regex quantityUnit=new Regex(
            @"\A[ \t]{0,2}(?<unit>"+MeasureSymbol+@")(?:/(?:kg|[mdµμ]?L|[cmn]?m|s|h))?(?![A-Za-z0-9/])");
        static readonly Regex fragmentValue=new Regex(MathGlyph+Fraction+@"\z");
        static readonly Regex listPrefix=new Regex(@"\((?<n>\d+(?:\.\d+)?)\s+(?<join>and|or)\s+\z");
        static readonly Regex listClose=new Regex(@"^"+MathGlyph+@"\)[,;]?$");
        static readonly Regex energyToken=new Regex(@"^E"+MathGlyph+@"\z");
        static readonly Regex distanceUnit=new Regex(@"\Am\s+(?:away\s+from|from|per\s+[0-9]+)\b");
        static readonly Regex distanceEnd=new Regex(
            @"\b(?:[Ss]cale bars?,?|[0-9]+(?:\.[0-9]+)? \([0-9]+(?:\.[0-9]+)?\))[ \t]*\z");
        static readonly Regex yearStart=new Regex(
            @"(?i)\b(?:(?:during\s+|from\s+)?(?<start>(?:18|19|20)[0-9]{2})\s+to|between\s+(?<start>(?:18|19|20)[0-9]{2})\s+and)\s*$",
            RegexOptions.CultureInvariant);
        static readonly Regex decimalAge=new Regex(
            @"(?i)\((?<stat>mean|median)\s+age(?:\s+of)?\s+(?<digits>\d{1,3}·)\z",
            RegexOptions.CultureInvariant);
        static readonly Regex decimalAgeEnd=new Regex(
            @"(?i)\A(?<digits>·\d{1,3})\s+years?\)",
            RegexOptions.CultureInvariant);
        static readonly Regex trendBeforeRange=new Regex(
            @"(?i)\b(?:decreased|increased|declined|rose|fell|dropped|grew|peaked|remained stable)\s+\z",
            RegexOptions.CultureInvariant);
        static readonly Regex intervalBefore=new Regex(
            @"\([^()]{0,46}\b[1-9]\d?(?:\.\d{1,3})?[ \t]*%[ \t]*(?:CI|CrI|confidence interval|credible interval)[ \t]*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex surveyed=new Regex(
            @"\b(?:participants?|respondents?|patients?|subjects?|volunteers?)\s+(?:were|included|consisted of)\s+"+
            @"[^.!?();]{0,90}\b(?:adults?|adolescents?|children|students?|spouses?|parents?|men|women|boys?|girls?)\s*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex ageYears=new Regex(@"\A\s*years?\s*\)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex sampleCount=new Regex(@"\([Nn][ \t]{0,2}"+MathGlyph+@"\)\z");
        const string SampleShare=@"(?:100(?:\.0{1,6})?|[0-9]{1,2}(?:\.\d{1,6})?)%";
        static readonly Regex adjacentCategory=new Regex(
            @"\A[ \t]*(?<label>[a-zA-Z][a-zA-Z-]{0,24}(?:[ \t]+[a-zA-Z][a-zA-Z-]{0,24}){0,4})"+
            @"(?<join>,|[ \t]+and|[ \t]+or)[ \t]+(?<ratio>"+SampleShare+@"[ \t]*)\z");
        // Parallel survey answers may have long verb phrases between
        // adjacent sample counts. Keep the next percentage outside the
        // preceding clause, with its own n and predicate. Reject ranges,
        // mixed numbers and comparisons instead of guessing boundaries.
        static readonly Regex parallelResponse=new Regex(
            @"\A[ \t]+(?<clause>[A-Za-z][A-Za-z'’-]{0,32}(?:[ \t]+[A-Za-z][A-Za-z'’-]{0,32}){1,31})"+
            @",?[ \t]+and[ \t]+(?<ratio>"+SampleShare+@"[ \t]*)\z",
            RegexOptions.CultureInvariant);
        static readonly Regex priorPercent=new Regex(@"(?:^|[ ,;])"+SampleShare+@"[ \t]*\z");
        static readonly Regex unfinishedRange=new Regex(
            @"(?i)\b(?:between|from|versus|compared|against|by|of|and|or|to|than)\s*\z",
            RegexOptions.CultureInvariant);
        // Two percentages on either side of a short category name may
        // have their sample sizes encoded separately. The next percentage
        // must not be translated as the value of the previous category.
        static bool BindSample(string[] pieces,int index) {
            if(index<3 || !sampleCount.IsMatch(pieces[index]) || !sampleCount.IsMatch(pieces[index-2]))return false;
            var m=adjacentCategory.Match(pieces[index-1]);
            if(!m.Success) {
                if(index+1>=pieces.Length || !priorPercent.IsMatch(pieces[index-3]) ||
                   !Regex.IsMatch(pieces[index+1],@"\A[ \t]+[A-Za-z]") ||
                   pieces[index-1].Length>240)return false;
                var pair=parallelResponse.Match(pieces[index-1]);
                if(!pair.Success || unfinishedRange.IsMatch(pair.Groups["clause"].Value))return false;
                pieces[index-1]=pair.Groups["clause"].Value;
                pieces[index]="，"+pair.Groups["ratio"].Value+pieces[index];
                return true;
            }
            if(unfinishedRange.IsMatch(m.Groups["label"].Value))return false;
            string conjunction=m.Groups["join"].Value.Trim();
            pieces[index-1]=m.Groups["label"].Value;
            pieces[index]=(conjunction==","?"，":conjunction=="and"?"和":"或")+m.Groups["ratio"].Value+pieces[index];
            return true;
        }
        static readonly Regex trailingFigure=new Regex(
            @"\A(?<separator>\.?;)?[ \t]*(?<type>Fig\.|Figure|Table)[ \t]*(?<id>S?[1-9]\d{0,2}[a-z]?)\)");
        static readonly Regex rangeEnd=new Regex(
            @"(?i)^[ \t]+to[ \t]+(?<max>[-+−]?\d{1,12}(?:\.\d{1,12})?[%％]?)\)",RegexOptions.CultureInvariant);
        static readonly Regex fieldName=new Regex(
            @"\A(?:(?:[A-Za-z][A-Za-z0-9]{0,15}"+MathGlyph+@"){3,10}[A-Za-z][A-Za-z0-9]{0,15}"+
            @"|[A-Z][A-Z0-9]{2,10}(?:"+MathGlyph+@"[A-Z][a-zA-Z0-9]{1,36}| [A-Z][a-zA-Z0-9]{1,36}"+MathGlyph+@")"+
            @"|(?:[a-z0-9]{2,14} ){2,7}[a-z](?: [a-z]{2,14})?"+MathGlyph+@")\z");
        static bool PersonalTerms(Options o,string text) {
            if(!Lexicon.HasEntries())return false;
            var personal=new HashSet<string>();
            foreach(var term in Lexicon.Terms(o,text,1,personal)) if(personal.Count>0)return true;
            return personal.Count>0;
        }
        // A year followed by an activity denotes exposure, not age. Bind
        // only explicit units and a complete duration or short numeric list.
        static readonly Regex durationUnit=new Regex(
            @"\A\s*years? of (?<activity>(?:night shift |shift |night )?work|employment|schooling|education|follow-up|exposure)\b(?![-/])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex quantityList=new Regex(
            @"\A(?:\s*[-–]\s*[0-9]{1,3}|[ \t]{1,3}[0-9]{1,3}\s*[-–]\s*[0-9]{1,3}),?\s+and\s*\z");
        static readonly Regex frequencyUnit=new Regex(@"\A\s*times?/(?<period>day|week|month|year)\b(?!/)",RegexOptions.CultureInvariant);
        static bool BindDuration(string[] pieces,int i) {
            string value=pieces[i],right=pieces[i+1];
            bool single=Regex.IsMatch(value,@"\A"+MathGlyph+@"\z");
            if(!single && !Regex.IsMatch(value,@"\A"+MathGlyph+@",\z"))return false;
            var rate=frequencyUnit.Match(right);
            if(single && rate.Success) {
                string unit;
                switch(rate.Groups["period"].Value) {
                    case "day":unit="天";break;
                    case "week":unit="周";break;
                    case "month":unit="月";break;
                    default:unit="年";break;
                }
                pieces[i]=value+"次/"+unit;
                pieces[i+1]=right.Substring(rate.Length);
                return true;
            }
            int tail=i;
            if(i+3<pieces.Length && quantityList.IsMatch(right) &&
                Regex.IsMatch(pieces[i+2],@"\A"+MathGlyph+@"\z")) {
                tail=i+2;
                value+=right.Replace("and","和")+pieces[tail];
            } else if(!single)return false;
            var m=durationUnit.Match(pieces[tail+1]);
            if(!m.Success)return false;
            string activity;
            switch(m.Groups["activity"].Value.ToLowerInvariant()) {
                case "night shift work":case "night work":activity="夜班工作";break;
                case "shift work":activity="轮班工作";break;
                case "work":activity="工作";break;
                case "employment":activity="就业";break;
                case "schooling":case "education":activity="受教育";break;
                case "follow-up":activity="随访";break;
                case "exposure":activity="暴露";break;
                default:return false;
            }
            var low=Regex.Match(pieces[i-1],@"(?<=\()[0-9]{1,3}[ \t]*[-–][ \t]*\z");
            if(low.Success) {
                pieces[i-1]=pieces[i-1].Substring(0,low.Index);
                value=low.Value+value;
            }
            pieces[i]=activity+value+"年";
            if(tail!=i)pieces[i+1]=pieces[i+2]="";
            pieces[tail+1]=pieces[tail+1].Substring(m.Length);
            return true;
        }
        static bool ActivitySlot(string value) {
            return value.EndsWith("年",StringComparison.Ordinal) && value.Contains("{v") &&
                Regex.IsMatch(value,@"\A[\u3400-\u9fff]{2,6}"+MathGlyph);
        }
        // A sequence of survey counts labelled by school year may
        // encode just the ordinal as a protected superscript object.
        static readonly Regex enrolment=new Regex(
            @"\b(?:school|enroll?ed|graduates?|graduated|academic|stage of training)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex surveyYear=new Regex(
            @",\s*(?<and>and\s+)?(?<n>[0-9]{1,7})\s*\((?<ratio>(?:100|[0-9]{1,2})(?:\.[0-9]{1,4})?%)\)\s+"+
            @"(?<prep>(?:were\s+)?in the|during)\s*\z");
        static readonly Regex schoolUnit=new Regex(@"\A[ \t]*year(?=[.,;])");
        static void BindSchoolYears(string[] pieces) {
            if(pieces.Length<5 || !pieces.Any(t=>t.Contains("%)")) ||
                pieces.Count(t=>schoolUnit.IsMatch(t))<2 || !pieces.Any(t=>enrolment.IsMatch(t)) ||
                !pieces.Any(t=>Regex.IsMatch(t,@"(?i)\bstudents?\b")) ||
                pieces.Any(t=>Regex.IsMatch(t,@"(?i)\b(?:follow[- ]?up|exposure|fiscal|calendar|subsequent)\b")))return;
            for(int i=1;i+1<pieces.Length;i+=2) {
                var unit=schoolUnit.Match(pieces[i+1]);
                if(!unit.Success || !Regex.IsMatch(pieces[i],@"\A"+MathGlyph+@"\z"))continue;
                var sample=surveyYear.Match(pieces[i-1]);
                if(!sample.Success)continue;
                pieces[i-1]=pieces[i-1].Substring(0,sample.Index);
                pieces[i]="，"+(sample.Groups["and"].Success?"另有":"")+sample.Groups["n"].Value+
                    "人（"+sample.Groups["ratio"].Value+"）在"+pieces[i]+
                    (sample.Groups["prep"].Value=="during"?"学年":"年级");
                pieces[i+1]=pieces[i+1].Substring(unit.Length);
            }
        }
        // A decimal in a statistical journal can use a raised dot.
        // The placeholder may contain the leading zero or the middle of
        // a mean and its deviation. Keep the digit group indivisible.
        static readonly Regex dotSlot=new Regex(@"\A\(?(?:[pPrR][ \t]{0,2})?"+MathGlyph+@"\z");
        const string DotNumber=@"[−–+-]?[0-9]{0,6}·[0-9]{1,8}";
        static readonly Regex dotAfter=new Regex(
            @"\A"+DotNumber+@"(?:[–−-][ \t]{0,2}"+DotNumber+@")?(?:[ \t]{0,2}%)?(?![0-9a-zA-Z·%–−-])");
        static readonly Regex dotBefore=new Regex(@"(?<![a-zA-Z0-9·.])[-−+]?[0-9]{1,9}·\z");
        static readonly Regex dotCode=new Regex(@"\A(?:[ \t]+[A-Z]{2,7}[);,.]{1,2}[ \t]*|[,;][ \t]+[A-Z]{2,7}[ \t]*)\z");
        static void BindDecimals(string[] pieces) {
            for(int i=1;i+1<pieces.Length;i+=2) {
                string slot=pieces[i],right=pieces[i+1];
                if(right.IndexOf('·')<0 || !dotSlot.IsMatch(slot))continue;
                // A pair of parenthesized deviations has its own rule.
                if(pairValue.IsMatch(right.Trim()) || pairValue.IsMatch(pieces[i-1].Trim()))continue;
                var digits=dotAfter.Match(right);
                if(!digits.Success)continue;
                if(pieces[i-1].EndsWith("·",StringComparison.Ordinal)) {
                    var start=dotBefore.Match(pieces[i-1]);
                    if(slot[0]!='{' || !start.Success || !right.StartsWith("·",StringComparison.Ordinal))continue;
                    pieces[i-1]=pieces[i-1].Substring(0,start.Index);
                    slot=start.Value+slot;
                }
                string rest=right.Substring(digits.Length);
                if(slot.StartsWith("(",StringComparison.Ordinal) && rest.StartsWith(")",StringComparison.Ordinal)) {
                    pieces[i]=slot+digits.Value+")";
                    pieces[i+1]=rest.Substring(1);
                } else if(rest.Length<=14 && dotCode.IsMatch(rest)) {
                    pieces[i]=slot+right;
                    pieces[i+1]="";
                } else {
                    pieces[i]=slot+digits.Value;
                    pieces[i+1]=rest;
                }
            }
        }
        internal static void BindUnits(string[] pieces) {
            BindSchoolYears(pieces);
            for(int i=1;i+1<pieces.Length;i+=2) {
                if(BindElements(pieces,i) || BindSample(pieces,i) || BindRing(pieces,i) ||
                   BindCoordinates(pieces,i) || BindTechnicalLabel(pieces,i) ||
                   BindDiscreteValue(pieces,i) || BindPhysicalValue(pieces,i) ||
                   BindInterruptedWord(pieces,i))continue;
                string left=pieces[i-1],slot=pieces[i],right=pieces[i+1];
                if(Regex.IsMatch(slot,@"^(?:18|19|20)[0-9]{2}\."+MathGlyph+"$")) {
                    var date=yearStart.Match(left);
                    if(date.Success) {
                        pieces[i-1]=left.Substring(0,date.Index).TrimEnd();
                        // Keep an interval beside a trend distinct from the
                        // amount of change. Never detach the reference slot.
                        string first=date.Groups["start"].Value;
                        bool interval=date.Value.StartsWith("between ",StringComparison.OrdinalIgnoreCase) &&
                            trendBeforeRange.IsMatch(left.Substring(0,date.Index));
                        pieces[i]=interval?"（"+first+"年至"+slot+"）":first+"至"+slot;
                    } else {
                        // The year and its reference form one protected
                        // object. Keep a stated deadline beside the date.
                        var deadline=targetDate.Match(left);
                        if(deadline.Success) {
                            pieces[i-1]=left.Substring(0,deadline.Groups["prep"].Index).TrimEnd();
                            pieces[i]="（期限为"+slot+"）";
                        }
                    }
                    continue;
                }
                // A citation at the end of a statistic belongs to the
                // preceding result. Otherwise a short fragment beginning
                // with "; Fig. ..." can be omitted from the next clause.
                if(right.Length>=5 && (right.IndexOf("Fig",StringComparison.Ordinal)>=0 ||
                   right.IndexOf("Table",StringComparison.Ordinal)>=0)) {
                    var figure=trailingFigure.Match(right);
                    if(figure.Success && (figure.Groups["separator"].Success || slot.EndsWith(";",StringComparison.Ordinal))) {
                        pieces[i]=slot+figure.Groups["separator"].Value+
                            (figure.Groups["type"].Value=="Table"?"表":"图")+figure.Groups["id"].Value+"）";
                        pieces[i+1]=right.Substring(figure.Length);
                        continue;
                    }
                }
                // A formula can stop inside the first decimal. Bind the
                // entire "between X and Y unit" range as a single value.
                if(fragmentValue.IsMatch(slot) && !slot.EndsWith("%",StringComparison.Ordinal) &&
                    !slot.EndsWith("％",StringComparison.Ordinal) && betweenLead.IsMatch(left)) {
                    var high=secondBound.Match(right);
                    if(high.Success && (high.Length!=right.Length || i+2>=pieces.Length)) {
                        pieces[i]=slot+" 至 "+high.Groups["end"].Value;
                        pieces[i+1]=right.Substring(high.Length);
                        continue;
                    }
                }
                // An age immediately after an explicitly described group
                // of respondents differs from the duration of follow-up.
                if(slot.StartsWith("(",StringComparison.Ordinal) && Regex.IsMatch(slot,@"\A\("+MathGlyph+@"\z")) {
                    var yearsEnd=ageYears.Match(right);
                    if(yearsEnd.Success && surveyed.IsMatch(left)) {
                        pieces[i]=slot+"岁)";
                        pieces[i+1]=right.Substring(yearsEnd.Length);
                        continue;
                    }
                }
                if(Regex.IsMatch(slot,MathGlyph+Fraction+"$") &&
                    (slot.StartsWith("(",StringComparison.Ordinal) || intervalBefore.IsMatch(left))) {
                    var end=rangeEnd.Match(right);
                    if(end.Success) {
                        pieces[i]=slot+" 至 "+end.Groups["max"].Value+")";
                        pieces[i+1]=right.Substring(end.Length);
                    }
                    continue;
                }
                if((right.IndexOf("year",StringComparison.OrdinalIgnoreCase)>=0 ||
                    right.IndexOf("time/",StringComparison.Ordinal)>=0 || right.IndexOf("times/",StringComparison.Ordinal)>=0 ||
                    (i+3<pieces.Length && pieces[i+3].IndexOf("year",StringComparison.OrdinalIgnoreCase)>=0)) &&
                    BindDuration(pieces,i)) continue;
                if(BindSurfaceUnit(pieces,i))continue;
                if(exponentSlot.IsMatch(slot)) {
                    string label=left+(slot[0]=='m'?"m":"");
                    var exponent=exponentUnit.Match(label);
                    if(exponent.Success) {
                        pieces[i]=left.Substring(exponent.Index)+slot;
                        pieces[i-1]=left.Substring(0,exponent.Index);
                        continue;
                    }
                }
                if(Regex.IsMatch(slot,"^"+MathGlyph+"$")) {
                    if(BindMass(pieces,i) || BindPopulation(pieces,i) || BindBand(pieces,i) ||
                       (dimensionLead.IsMatch(left) && BindDimension(pieces,i)))continue;
                    if(voltageLead.IsMatch(left)) {
                        var value=volt.Match(right);
                        if(value.Success) {
                            pieces[i]=slot+value.Value;
                            pieces[i+1]=right.Substring(value.Length);
                            continue;
                        }
                    }
                    var compound=chemicalPrefix.Match(left);
                    if(compound.Success) {
                        pieces[i-1]=left.Substring(0,compound.Index);
                        var layer=materialLayer.Match(right);
                        pieces[i]=compound.Value+slot+layer.Value;
                        pieces[i+1]=right.Substring(layer.Length);
                        continue;
                    }
                }
                if(listClose.IsMatch(slot)) {
                    var list=listPrefix.Match(left);
                    if(list.Success) {
                        pieces[i-1]=left.Substring(0,list.Index).TrimEnd();
                        pieces[i]="（"+list.Groups["n"].Value+(list.Groups["join"].Value=="and"?"和":"或")+slot;
                        continue;
                    }
                }
                var symbol=quantityUnit.Match(right);
                if(symbol.Success && (fragmentValue.IsMatch(slot) ||
                    (energyToken.IsMatch(slot) && Regex.IsMatch(symbol.Groups["unit"].Value,@"e[Vv]$")) ||
                    (Regex.IsMatch(slot,"^"+MathGlyph+"$") && (distanceUnit.IsMatch(right) ||
                        (right.StartsWith("m",StringComparison.Ordinal) && distanceEnd.IsMatch(left)))))) {
                    pieces[i]=slot+symbol.Value;
                    pieces[i+1]=right.Substring(symbol.Length);
                    continue;
                }
                if(!Regex.IsMatch(slot,"^"+MathGlyph+"$"))continue;
                if(left.EndsWith("·",StringComparison.Ordinal) && right.StartsWith("·",StringComparison.Ordinal)) {
                    var start=decimalAge.Match(left);
                    var end=decimalAgeEnd.Match(right);
                    if(start.Success && end.Success) {
                        bool mean=String.Equals(start.Groups["stat"].Value,"mean",StringComparison.OrdinalIgnoreCase);
                        pieces[i-1]=left.Substring(0,start.Index).TrimEnd();
                        pieces[i]=(mean?"（平均年龄":"（中位年龄")+start.Groups["digits"].Value+
                            slot+end.Groups["digits"].Value+"岁）";
                        pieces[i+1]=right.Substring(end.Length);
                        continue;
                    }
                }
                // Both parentheses and an explicit age qualifier are required.
                // A bare "years" could just as well refer to follow-up time.
                var open=openingAge.Match(left);
                if(open.Success) {
                    var close=closingAge.Match(right);
                    if(close.Success) {
                        pieces[i-1]=left.Substring(0,open.Index).TrimEnd();
                        pieces[i]="（"+slot+"–"+close.Groups["max"].Value+"岁）";
                        pieces[i+1]=right.Substring(close.Length);
                        continue;
                    }
                }
                var years=ageUnit.Match(right);
                if(!years.Success)continue;
                var aged=agePrefix.Match(left);
                var group=ageGroup.Match(right);
                var range=ageRange.Match(left);
                string unit;
                int cut=years.Length;
                if(aged.Success && (aged.Index==0 || Regex.IsMatch(left,@"(?i)\b(?:adults?|patients?|partici(?:- )?pants?|individuals?|persons?|people|men|women|males?|females?|children|boys?|girls?|infants?|popu(?:- )?lation|those|residents?|subjects?|students?)\b[^.!?]{0,96}$"))) {
                    left=left.Substring(0,aged.Index).TrimEnd();
                    unit=left.Length==0?"年龄为"+slot+"岁":"（"+slot+"岁）";
                } else if(range.Success && right.Length>cut && right[cut]==')' &&
                    (range.Value.IndexOf("aged",StringComparison.OrdinalIgnoreCase)>=0 ||
                     Regex.IsMatch(left,@"(?i)\b(?:age|older|oldest|youngest|elderly)\b"))) {
                    left=left.Substring(0,range.Index).TrimEnd();
                    unit="（"+range.Groups["range"].Value+"岁和"+slot+"岁）";
                    cut++;
                } else if(group.Success) {
                    cut=group.Length;
                    unit=slot+"岁年龄组";
                } else if(years.Groups["age"].Success ||
                    Regex.IsMatch(left,@"(?i)\b(?:age|age groups?|mean age of|adults|children|infants|popu(?:- )?lation)\s*$"))
                    unit=slot+"岁";
                else continue; // Follow-up or exposure time is not an age.
                if(right.Length>cut) {
                    int p=".,;:".IndexOf(right[cut]);
                    if(p>=0) {unit+="。，；："[p];cut++;}
                }
                pieces[i-1]=left;
                pieces[i]=unit;
                pieces[i+1]=right.Substring(cut);
            }
            BindDecimals(pieces);
            BindRelations(pieces);
        }
        // An inline object may itself be a ratio or a material with a
        // phase prefix. Keep the complete expression at the insertion
        // point, including its second protected layout object.
        static readonly Regex pairTail=new Regex(
            @"\A"+MathGlyph+@"(?:[ \t]{0,2}[/-][ \t]{0,2}[A-Za-z]{0,4}|[和或])"+MathGlyph+@"\z");
        static readonly Regex phaseTail=new Regex(@"\A[A-Z][a-z]?[A-Z][a-z]?"+MathGlyph+@"\z");
        static readonly Regex plainMath=new Regex(@"\A"+MathGlyph+@"\z");
        static readonly Regex pairedAxis=new Regex(
            @"\A\s*(?:axes|angles|directions|planes|components|coordinates)\b",RegexOptions.CultureInvariant);
        static readonly Regex voltageLabel=new Regex(@"\AV"+MathGlyph+@"\.[0-9]{1,8}\z");
        static readonly Regex lowerVolt=new Regex(@"\AV"+MathGlyph+@"\.[0-9]{1,8} v\z");
        static readonly Regex trendStart=new Regex(@"(?:\A|(?<=[.!?])\s+)As\s+\z");
        static readonly Regex trendEnd=new Regex(
            @"\A\s*(?<verb>increases|rises|decreases|falls),\s+(?=[a-zA-Z])");
        static readonly Regex varying=new Regex(@"\A(?:[A-Za-z]{1,2})?"+MathGlyph+@"\z");
        // Two measurements with explicit settings. Preserve the settings
        // next to their own values. Do not apply this to an open range.
        const string PointValue=@"(?<amount>[0-9]{1,9}(?:\.[0-9]{1,9})? (?<unit>[cnmµμ]?m|[mk]?W|[mk]?A|[kmMG]?Hz)) at \z";
        static readonly Regex firstSetting=new Regex(
            @"\b(?:increases?|increased|grows?|grew|rises?|rose|decreases?|decreased|fell|falls?) (?<start>from )"+PointValue,
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex nextSetting=new Regex(@"\A to "+PointValue);
        static readonly Regex settingValue=new Regex(@"\AV"+MathGlyph+@"(?:\.[0-9]{1,8})? [µμmk]?[vV]\z");
        static readonly Regex printedMass=new Regex(@"\A"+MassUnit+MathGlyph+@"\z");
        const string PrintedLimit=@"[0-9]{1,4}(?:\.[0-9]{1,4})?(?:[-–][0-9]{1,4}(?:\.[0-9]{1,4})?)?";
        static readonly Regex presentLimit=new Regex(
            @"\b(?:at|below|above|of|than) (?<quantity>"+PrintedLimit+@"[ \t]{0,2})\z",RegexOptions.CultureInvariant);
        static readonly Regex literalMass=new Regex(@"\A"+PrintedLimit+MassUnit+MathGlyph+@"\z");
        internal static void BindRelations(string[] pieces) {
            for(int i=1;i+1<pieces.Length;i+=2) {
                string a=pieces[i],between=pieces[i+1];
                if(a.Length==0)continue;
                string b=i+2<pieces.Length?pieces[i+2]:"";
                if(plainMath.IsMatch(a) && b.Length>0 && between.Length<=6) {
                    bool axis=plainMath.IsMatch(b) && (between.Trim()=="and" || between.Trim()=="or") &&
                        i+3<pieces.Length && pairedAxis.IsMatch(pieces[i+3]);
                    if(axis || (between.Trim()=="/" && plainMath.IsMatch(b)) ||
                        (between.Trim()=="-" && phaseTail.IsMatch(b))) {
                        string op=axis?(between.Trim()=="and"?"和":"或"):between;
                        if(pairTail.IsMatch(a+op+b)) {
                            pieces[i]=a+op+b;
                            pieces[i+1]=pieces[i+2]="";
                            continue;
                        }
                    }
                }
                if(printedMass.IsMatch(a) && !between.StartsWith("/",StringComparison.Ordinal)) {
                    var value=presentLimit.Match(pieces[i-1]);
                    if(value.Success && literalMass.IsMatch(value.Groups["quantity"].Value+a)) {
                        pieces[i-1]=pieces[i-1].Substring(0,value.Groups["quantity"].Index);
                        pieces[i]=value.Groups["quantity"].Value+a;
                        continue;
                    }
                }
                if(voltageLabel.IsMatch(a) && Regex.IsMatch(between,@"\A v(?=[.,;:]|\z)")) {
                    pieces[i]+=" v";
                    pieces[i+1]=between.Substring(2);
                    continue;
                }
                if(varying.IsMatch(a)) {
                    var start=trendStart.Match(pieces[i-1]);
                    var end=trendEnd.Match(between);
                    if(start.Success && end.Success) {
                        string verb=end.Groups["verb"].Value;
                        pieces[i-1]=pieces[i-1].Substring(0,start.Index);
                        pieces[i]="随着"+a+((verb=="increases" || verb=="rises")?"增大":"减小")+"，";
                        pieces[i+1]=between.Substring(end.Length);
                        continue;
                    }
                }
                if(!settingValue.IsMatch(a) || !settingValue.IsMatch(b))continue;
                var first=firstSetting.Match(pieces[i-1]);
                var last=nextSetting.Match(between);
                if(!first.Success || !last.Success ||
                    first.Groups["unit"].Value!=last.Groups["unit"].Value)continue;
                pieces[i-1]=pieces[i-1].Substring(0,first.Groups["start"].Index).TrimEnd();
                pieces[i]="，从"+first.Groups["amount"].Value+"（"+a+"）至"+last.Groups["amount"].Value+"（"+b+"）";
                pieces[i+1]=pieces[i+2]="";
            }
        }
        // The leading period after a protected URL can disappear during
        // translation. Restore only the original separator in front of an
        // unchanged numbered reference, never any part of a URL or label.
        static readonly Regex nextReference=new Regex(@"\A\.[ \t]{1,4}(?<ref>[0-9]{1,4}\.)[ \t]");
        static string SeparateReference(string text,string answer) {
            var m=nextReference.Match(text);
            if(!m.Success)return answer;
            string label=m.Groups["ref"].Value;
            int dot=answer.StartsWith(".",StringComparison.Ordinal)?1:0;
            if(answer.Length<=dot+label.Length ||
                String.CompareOrdinal(answer,dot,label,0,label.Length)!=0 ||
                !Char.IsWhiteSpace(answer[dot+label.Length]))return answer;
            return text.Substring(0,m.Groups["ref"].Index)+answer.Substring(dot);
        }
        static readonly Regex firstNoun=new Regex(@"\b(?i:for|in|with|to|by|among|of|from|about|on)\s+(?i:both)\s+[A-Za-z]{3,24}\z",RegexOptions.CultureInvariant);
        static readonly Regex nextNoun=new Regex(@"\A\s*(?i:and)\s+[A-Za-z]{3,24}\b",RegexOptions.CultureInvariant);
        internal static bool NounPair(string part,string[] pieces,int index) {
            return index+2<pieces.Length && firstNoun.IsMatch(part) &&
                Regex.IsMatch(pieces[index+1],"^"+MathGlyph+"$") && nextNoun.IsMatch(pieces[index+2]);
        }
        static readonly Regex metricQualifier=new Regex(
            @"(?i)\b(?:highest|lowest|largest|smallest|maximum|minimum|greater|lower|higher|small|smaller|large|larger)(?:\s+(?:adjusted|normalized|mean|median))?\z",
            RegexOptions.CultureInvariant);
        static readonly Regex populationUnit=new Regex(
            @"\A\s*per\s+(?<base>[1-9][0-9]{1,6}|[1-9][0-9]{0,2},[0-9]{3})\s+(?<unit>live births|births|people|persons|residents|person-years)\b(?![-/])",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        static bool BindPopulation(string[] pieces,int i) {
            var m=populationUnit.Match(pieces[i+1]);
            if(!m.Success)return false;
            string unit;
            switch(m.Groups["unit"].Value.ToLowerInvariant()) {
                case "live births":unit="例活产";break;
                case "births":unit="例出生";break;
                case "residents":unit="名居民";break;
                case "person-years":unit="人年";break;
                default:unit="人";break;
            }
            pieces[i]="每"+m.Groups["base"].Value+unit+pieces[i];
            pieces[i+1]=pieces[i+1].Substring(m.Length);
            return true;
        }
        static readonly Regex populationSlot=new Regex(@"\A每[0-9,]{2,7}(?:例活产|例出生|名居民|人年|人)"+MathGlyph+@"\z");
        static readonly Regex targetDate=new Regex(
            @"(?i)\b(?:achieve|reach|attain)\b[^.;?!]{1,90}%[^.;?!]{0,56}\s+(?<prep>by)\s+\z",RegexOptions.CultureInvariant);
        static readonly Regex objectSlot=new Regex(
            @"\A[A-Za-z]{0,4}"+MathGlyph+@"(?:"+Fraction+@")?(?:[ \t]{0,2}(?:"+MeasureSymbol+@")|岁(?:年龄组)?)?\z");
        static readonly Regex indexedLetter=new Regex(@"\A[A-Z][a-z]?"+MathGlyph+@"\z");
        static readonly Regex indexedSeries=new Regex(@"\A(?:[A-Z][a-z]?"+MathGlyph+@"){1,8}\z");
        // Multiple adjacent elements can each have their own protected index.
        // Reordering the first one alone would put prose inside the formula.
        static bool BindElements(string[] pieces,int index) {
            if(index+2>=pieces.Length || pieces[index+1].Length!=0 ||
                !indexedSeries.IsMatch(pieces[index]))return false;
            int end=index;
            while(end+2<pieces.Length && pieces[end+1].Length==0 && indexedSeries.IsMatch(pieces[end+2]))
                end+=2;
            if(end==index || end-index>14)return false;
            string run=String.Concat(pieces.Skip(index).Take(end-index+1));
            if(!indexedSeries.IsMatch(run))return false;
            pieces[index]=run;
            for(int i=index+2;i<=end;i+=2) {
                pieces[i]="";
            }
            return true;
        }
        static readonly Regex equationLead=new Regex(
            @"\b(?:(?:increases?|decreases?|grows?|decays?|falls?|rises?|scales?|varies|vary|increasing|decreasing) as|(?:provided that|if and only if|on condition that)[^.;?!]{1,68}|(?:for which|which|that)[^.;?!]{1,44}\b(?:predicts?|estimates?|indicates?|implies|yields?))\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex quantumTopic=new Regex(@"\b(?:quantum|qubits?|entangled|entanglement|unitary evolution|Hilbert space|POVMs?|wavefunctions?)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static PdfContinuation FormulaContext(string paragraph,string fragment) {
            if(equationLead.IsMatch(fragment) || (Regex.IsMatch(fragment,@"\A(?:is|are) (?:the |a |an )?[^!?;]{3,56} (?:and|or)\z") &&
                Regex.IsMatch(paragraph,@"\b(?:where|denotes?|represents?)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)))
                return PdfContinuation.Expression;
            if(fragment.Length<=140 && Regex.IsMatch(fragment,@"\b(?:(?i:states?|bas[ie]s)|[A-Z]{2,8}s?)\b") &&
                quantumTopic.IsMatch(paragraph))return PdfContinuation.Quantum;
            return PdfContinuation.Plain;
        }
        // A comparison may be isolated between two protected standard
        // deviations. In this position v. means versus, not volume.
        static readonly Regex pairValue=new Regex(
            @"\A[-−–+]?(?:[0-9]{1,9}|[0-9]{0,9}[.·][0-9]{1,9})\)\s+vs?\.\s+[-−–+]?[0-9]{1,9}(?:[.·][0-9]{1,9})?\z");
        static bool BeforeCondition(string part,string[] pieces,int current) {
            return current+2<pieces.Length && part.Length>=25 &&
                Regex.IsMatch(part,@"\b(?:when|if|provided that)\z") &&
                !part.EndsWith("as if",StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(pieces[current+1],@"\A"+MathGlyph+@"\z") &&
                Regex.IsMatch(pieces[current+2],@"\A\s*(?:(?:is|are)\s+(?:assumed|taken|allowed|defined|set|held)|satisf(?:y|ies))\b");
        }
        // A list of names in a comparison can be separated by citation
        // glyphs. A lone acronym could mean something else in isolation.
        // Require two adjacent identifiers with mixed case in at least one.
        static readonly Regex listID=new Regex(
            @"\A(?:[A-Z]{3,8}|[A-Z][a-z]{1,16}[A-Z][A-Za-z0-9]{0,14}|[A-Z]{2,6}[a-z]{2,16}(?:[A-Z][a-z]{1,10})?)\z");
        // A list of covariates reports a count of years, not a claim
        // that the person is experienced. Match only an entire list entry
        // between two citations. A preceding number changes the meaning.
        static readonly Regex yearsLabel=new Regex(
            @"\Ayears of (?<field>clinical |work |professional |nursing |teaching )?experience(?<end> and| or)?\z");
        internal static string ExperienceLabel(string[] pieces,int index,string text) {
            if(index<2 || index+1>=pieces.Length || !text.StartsWith("years of ",StringComparison.Ordinal) ||
               !Regex.IsMatch(pieces[index-2],@"[a-zA-Z],[ \t]*\z") ||
               !Regex.IsMatch(pieces[index-1],@"\A"+MathGlyph+@"\z") ||
               !Regex.IsMatch(pieces[index+1],@"\A"+MathGlyph+@"\z"))return null;
            var entry=yearsLabel.Match(text);
            if(!entry.Success)return null;
            string field=entry.Groups["field"].Value;
            string topic=field=="clinical "?"临床":field=="work "?"工作":field=="professional "?"专业":
                field=="nursing "?"护理":field=="teaching "?"教学":"";
            string tail=entry.Groups["end"].Value;
            return topic+"经验年数"+(tail==" and"?"及":tail==" or"?"或":"");
        }
        internal static bool IdentifierPair(string[] pieces,int index,string text) {
            if(text.Length<3 || text.Length>32 || !listID.IsMatch(text))return false;
            for(int other=index-2;other<=index+2;other+=4) {
                if(other<0 || other>=pieces.Length || pieces[other].Length>36 ||
                    !Regex.IsMatch(pieces[(index+other)/2],@"\A"+MathGlyph+@"\z"))continue;
                string name=pieces[other].Trim();
                if(listID.IsMatch(name) && (text.Any(Char.IsLower) || name.Any(Char.IsLower)))return true;
            }
            return false;
        }
        internal static string BetweenIndices(string[] pieces,int index,string text) {
            if(index<1 || index+1>=pieces.Length)return null;
            string before=pieces[index-1],after=pieces[index+1];
            // In arXiv references the classification can fall between two
            // protected fields of the same citation. It is an identifier.
            if(index>=2 && text.Length<=31 && Regex.IsMatch(before,@"\A\d{4}\."+MathGlyph+@"\z") &&
               Regex.IsMatch(pieces[index-2],@"(?i)\barxiv\s*:\s*\z") &&
               Regex.IsMatch(text,@"\A[a-zA-Z]{2,16}(?:[-.][ \t]?[a-zA-Z]{1,12})?\z"))return text;
            if(text.Length<=60 && text.Contains("v") && pairValue.IsMatch(text) &&
               Regex.IsMatch(before,@"\A\("+MathGlyph+@"\z") && Regex.IsMatch(after,@"\A\("+MathGlyph+@"\z"))
                return Regex.Replace(text,@"vs?\.","对比");
            // A field subscript and the relation to a measured value
            // may be separate PDF objects. Require both the symbol and unit.
            if(text=="irr" && index+2<pieces.Length &&
               Regex.IsMatch(before,@"\A[BH]"+MathGlyph+@"\z") &&
               Regex.IsMatch(after,@"\A"+MathGlyph+@"\z") &&
               Regex.IsMatch(pieces[index+2],@"\A\s*(?:[munµμ]?T|[kM]?A/m)\b"))return text;
            if(text=="approaches" && indexedLetter.IsMatch(before) && indexedLetter.IsMatch(after))
                return "趋近于";
            // A formula containing a division can be broken into the
            // numerator, the fraction bar with its divisor, and the power.
            if(text.Length<=16 && text.StartsWith("/",StringComparison.Ordinal) &&
                Regex.IsMatch(before,@"\A\("+MathGlyph+@"\z") &&
                Regex.IsMatch(after,@"\A"+MathGlyph+@"\z") &&
                Regex.IsMatch(text,@"\A/[0-9]{0,4}[A-Za-zΑ-Ωα-ω]\)\z"))return text;
            return null;
        }
        // Slots includes the comma in a coordinate such as "{v1},".
        // Sending it with the next clause would make reinsertion depend
        // on both the model's punctuation and the surrounding whitespace.
        static readonly Regex coordinateSlot=new Regex(@"\A"+MathGlyph+@",\z");
        static bool Coordinate(string[] pieces,int index) {
            return index>0 && coordinateSlot.IsMatch(pieces[index]) &&
                pieces[index-1].EndsWith("at position ",StringComparison.OrdinalIgnoreCase);
        }
        static bool PlaceObject(PdfReply reply,string[] pieces,int next,ref string answer) {
            if(reply==null || reply.Gap<0 || next>=pieces.Length ||
                answer!=reply.Text || !(objectSlot.IsMatch(pieces[next]) || massSlot.IsMatch(pieces[next]) || literalMass.IsMatch(pieces[next]) ||
                    indexedSeries.IsMatch(pieces[next]) || bothBounds.IsMatch(pieces[next]) ||
                    (pieces[next].EndsWith("}",StringComparison.Ordinal) && surfacePair.IsMatch(pieces[next])) ||
                    dimensionValue.IsMatch(pieces[next]) || dimensionPart.IsMatch(pieces[next]) ||
                    printedVoltage.IsMatch(pieces[next]) || printedDecimal.IsMatch(pieces[next]) ||
                    degreePair.IsMatch(pieces[next]) || countedValue.IsMatch(pieces[next]) ||
                    CompleteRing(pieces[next]) || pairTail.IsMatch(pieces[next]) || lowerVolt.IsMatch(pieces[next]) ||
                    percentSlot.IsMatch(pieces[next]) || brokenLink.IsMatch(pieces[next]) ||
                    Coordinate(pieces,next) || ActivitySlot(pieces[next]) || populationSlot.IsMatch(pieces[next])))return false;
            if(next+2<pieces.Length && pieces[next+1].Length==0 && pieces[next+2].Length>0)
                return false;
            answer=answer.Remove(reply.Gap,1).Insert(reply.Gap,pieces[next]);
            return true;
        }
        // In "a [value] diameter tube", translating the two halves
        // independently can attach the value to the previous measurement.
        // Send a complete noun phrase in one request with a neutral alias.
        // Only the caller holds the original object and can restore it.
        static readonly Regex modifierLead=new Regex(
            @"\b(?:a|an|the|and|or|with|of|for|in|along|at|near|by|to|via|from) +\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex modifierNoun=new Regex(
            @"\A[ \t]*-?[ \t]*(?:core|fib(?:er|re)s?|directions?|axes|axis|diameters?|widths?|lengths?|thickness(?:es)?|heights?|depths?|distances?|wavelengths?|frequenc(?:y|ies)|amplitudes?|temperatures?|pressures?|doses?|concentrations?|radii|radius|channels?|modes?|profiles?|ranges?|layers?|films?|particles?|samples?|regions?|intervals?|angles?|components?|fields?|coordinates?|tests?)\b",
            RegexOptions.CultureInvariant);
        static readonly Regex percentValue=new Regex(@"\A"+MathGlyph+@"(?:\.[0-9]{1,8})?%\z");
        static readonly Regex sentenceBreak=new Regex(
            @"(?:(?<=[a-z]{3}|[A-Z]{2})[.!?](?=\s+[A-Z]|\s*\z)|(?<=[a-z]);(?= +(?:and|or) +\())");
        // When the exponent was its own layout object BindMass left
        // an empty pair. Never skip a separate adjacent object.
        internal static int ClauseTail(string[] p,int i) {
            int next=i+2;
            return next+2<p.Length && p[next].Length==0 && p[next+1].Length==0 ? next+2 : next;
        }
        static readonly Regex groupTail=new Regex(
            @"\A(?:at (?:trial end|baseline)|at (?:trial end|baseline) \(\d+(?:\.\d+)?%\)|group)(?= (?:than|compared)\b)");
        // Comparative metrics often place an indexed symbol between
        // a predicate and the other selection criterion. Keep both.
        static readonly Regex nextCriterion=new Regex(
            @"\A\s*(?:and|or)\s+(?:the\s+)?(?:highest|lowest|largest|smallest|maximum|minimum)\s+[A-Za-z]",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        internal static string ModifierText(string left,string right) {
            return left.Trim()+" QZX"+(right.StartsWith("-",StringComparison.Ordinal)?"":" ")+right.Trim();
        }
        internal static string ModifiedClause(string[] p,int i) {
            if(i+2>=p.Length || i%2!=0 || p[i].Length<14 || p[i].Length>900)return null;
            int last=ClauseTail(p,i);
            string right=p[last];
            bool mass=(massSlot.IsMatch(p[i+1]) && measurementEnd.IsMatch(p[i].TrimEnd())) ||
                literalMass.IsMatch(p[i+1]);
            bool criteria=metricQualifier.IsMatch(p[i].TrimEnd()) && indexedLetter.IsMatch(p[i+1]) &&
                nextCriterion.IsMatch(right);
            if(!mass && !criteria) {
                if(!modifierLead.IsMatch(p[i]))return null;
                bool proportion=percentValue.IsMatch(p[i+1]) && Regex.IsMatch(right,@"\A\s+of\s+[a-z]");
                if(!proportion && (!plainMath.IsMatch(p[i+1]) || !modifierNoun.IsMatch(right)))return null;
            } else if(!Regex.IsMatch(right,@"\A\s*[a-zA-Z]"))return null;
            if(last+1<p.Length || right.Length+p[i].Length>1100) {
                var end=sentenceBreak.Match(right);
                if(end.Success)right=right.Substring(0,end.Index+1);
                else {
                    var group=groupTail.Match(right);
                    if(!mass || !group.Success)return null;
                    right=group.Value;
                }
            }
            if(p[i].Length+right.Length>1100 || right.Length==0)return null;
            string request=ModifierText(p[i],right);
            if(PdfReply.HasAlias(p[i]+right) || PdfReply.HasStop(request) ||
                Regex.IsMatch(request,@"://|[{}<>]") ||
                Passage.Parts(request.Trim()).Count()!=1)return null;
            return right;
        }
        // A standalone title has no final full stop. It should not
        // ask the model to handle an incomplete phrase. Never apply
        // this exception to pieces split at an inline object.
        static readonly Regex titlePhrase=new Regex(
            @"\A[A-Z][A-Za-z]{1,31} (?:(?:[A-Z][A-Za-z]{1,31}|and|or|of|for|to|in|with|as|by|an?|the|on|at|from) ){2,15}[A-Z][A-Za-z]{1,31}\z",
            RegexOptions.CultureInvariant);
        static readonly Regex relation=new Regex(@" (?:of|for|in|to|with|from|by|on) ",RegexOptions.CultureInvariant);
        async Task<string> TranslatePieces(Item item,Options options,string original,CancellationToken token) {
            if(String.IsNullOrWhiteSpace(original))return original;
            // Keep every layout delimiter out of model input. Adjacent standalone
            // variables and quantities must stay on the same side of the formula.
            var result=new StringBuilder();
            bool styled=Marker.IsMatch(original),formula=item.Direction==1 && styled;
            bool endsWithLink=false,afterAddress=false;
            var pieces=styled?Slots.Split(original):new[]{original};
            bool join=formula && options.Cloud && !item.Patent && !options.Explain && !options.ForceEngine &&
                original.Contains("{v") && !PersonalTerms(options,original);
            if(join) {
                // Compact indexed identifiers are not lists of words.
                if(fieldName.IsMatch(original))return original;
                if(original.Contains(":// ") || original.Contains("://\t"))pieces=SplitAddresses(original,pieces);
                BindUnits(pieces);
            }
            // Inserting a formula changes where it is rendered, not the
            // subject of the next clause. Keep its source slot intact for
            // all later decisions, even if the service omitted the alias.
            int renderedSlot=-1;
            for(int i=0;i<pieces.Length;i++) {
                token.ThrowIfCancellationRequested();
                if(i==renderedSlot)continue;
                string piece=pieces[i];
                if(styled && Marker.IsMatch(piece)) {
                    if(item.Direction==2 && result.Length>0 && Char.IsLetterOrDigit(result[result.Length-1]) &&
                       result[result.Length-1]<128 && markedAddress.IsMatch(piece))result.Append(' ');
                    afterAddress=markedAddress.IsMatch(piece);
                    endsWithLink=item.Direction==2 && afterAddress;
                    result.Append(piece);continue;
                }
                if(piece.Length==0)continue;
                string tail=join && !afterAddress?ModifiedClause(pieces,i):null;
                if(tail!=null) {
                    string value=pieces[i+1];
                    string request=ModifierText(piece,tail);
                    string source=piece+value+tail;
                    var response=await Part(options,request,token,PdfContinuation.Modifier).ConfigureAwait(false);
                    string answer=PdfReply.InsertModifier(response.Text,value);
                    if(answer==null || !Preserved(source,answer)) {
                        // Never guess the location, lose the object, or bill a second request.
                        result.Append(source);
                        item.Flag(source,source,"云端未准确保留句中的量，请对照原页核对这段原文");
                    } else {
                        result.Append(piece.Substring(0,piece.Length-piece.TrimStart().Length));
                        result.Append(answer);
                        result.Append(tail.Substring(tail.TrimEnd().Length));
                        item.Flag(source,answer,ReadingLanguage.ReviewPassage(source,answer));
                    }
                    pieces[i+1]="";
                    int last=ClauseTail(pieces,i);
                    pieces[last]=pieces[last].Substring(tail.Length);
                    afterAddress=endsWithLink=false;
                    continue;
                }
                bool citation=afterAddress && item.Direction==1 && options.Cloud &&
                    !options.Explain && !item.Patent && nextReference.IsMatch(piece);
                afterAddress=false;
                if(endsWithLink && Char.IsLetterOrDigit(piece[0]))result.Append(' ');
                endsWithLink=false;
                string clean=piece.Trim();
                string link=formula?(FormulaLink(clean)??MethodNote(options,clean)):null;
                if(link==null && formula && options.Cloud && !options.Explain && !item.Patent && !options.ForceEngine)
                    link=IdentifierPair(pieces,i,clean) && !PersonalTerms(options,clean)?clean:BetweenIndices(pieces,i,clean);
                if(link==null && formula && options.Cloud && !options.Explain && !item.Patent && !options.ForceEngine &&
                    clean.StartsWith("years of ",StringComparison.Ordinal) && !PersonalTerms(options,clean))
                    link=ExperienceLabel(pieces,i,clean);
                if(link==null && item.Patent && item.Direction==1) link=ReadingLanguage.PatentHeading(clean);
                if(link==null && options.Cloud && !options.Explain && !options.ForceEngine &&
                   !item.Patent && NumericCell(clean))link=clean;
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
                var fragments=parts.ToArray();
                for(int j=0;j<fragments.Length;j++) {
                    string part=fragments[j],answer;
                    PdfReply reply=null;
                    bool fallback=false;
                    try {
                        var continuation=PdfContinuation.Plain;
                        if(!styled && item.Direction==1 && options.Cloud && !item.Patent && !options.Explain &&
                            !options.ForceEngine && fragments.Length==1 && part==original.Trim() &&
                            part.Length>=16 && part.Length<=160 && relation.IsMatch(part) && titlePhrase.IsMatch(part))
                            continuation=PdfContinuation.Title;
                        if(formula && options.Cloud && !item.Patent && !options.Explain && !options.ForceEngine &&
                            j+1==fragments.Length && i+1<pieces.Length) {
                            if((measurementEnd.IsMatch(part) && massSlot.IsMatch(pieces[i+1])) ||
                                (metricQualifier.IsMatch(part) && objectSlot.IsMatch(pieces[i+1])) ||
                                (dimensionLead.IsMatch(part) && dimensionValue.IsMatch(pieces[i+1])) ||
                                bothBounds.IsMatch(pieces[i+1]) || countedValue.IsMatch(pieces[i+1]))
                                continuation=PdfContinuation.Measurement;
                            else if(ActivitySlot(pieces[i+1]) && Regex.IsMatch(part,@"(?i)\b(?:with|after|having|for|of|over|from|by|during)\z"))
                                continuation=PdfContinuation.Duration;
                            else if((physicalRange.IsMatch(part) || resistanceLead.IsMatch(part) ||
                                    voltageLead.IsMatch(part)) && (dimensionValue.IsMatch(pieces[i+1]) ||
                                    printedVoltage.IsMatch(pieces[i+1]) || printedDecimal.IsMatch(pieces[i+1])))
                                continuation=PdfContinuation.Measurement;
                            else if(BeforeCondition(part,pieces,i))continuation=PdfContinuation.Condition;
                            else if(NounPair(part,pieces,i))continuation=PdfContinuation.NounPair;
                            else continuation=FormulaContext(original,part);
                        }
                        // A lowercase predicate immediately after a protected
                        // subject is a statement, even if the request starts with "is".
                        if(continuation==PdfContinuation.Plain && formula && options.Cloud &&
                           !options.Explain && !item.Patent && !options.ForceEngine && i>0 && j==0 &&
                           original.IndexOf('?')<0 && Marker.IsMatch(pieces[i-1]) &&
                           definition.IsMatch(part))continuation=PdfContinuation.Predicate;
                        reply=await Part(options,part,token,continuation).ConfigureAwait(false);
                        answer=reply.Text;
                    }
                    catch(LocalEngine.EmptyFragment) {
                        token.ThrowIfCancellationRequested();
                        if(part.Length>56) throw;
                        answer=part;fallback=true;
                        item.Flag(part,answer,"短片段没有独立译文，已保留原文");
                    }
                    if(!fallback) {
                        if(first && citation && !PersonalTerms(options,part))
                            answer=SeparateReference(piece,answer);
                        string raw=answer;
                        if(options.Cloud && !options.Explain && item.Direction==1 &&
                           (raw.EndsWith("#+#+",StringComparison.Ordinal) || raw.EndsWith("】【",StringComparison.Ordinal) ||
                            raw.EndsWith("】【。",StringComparison.Ordinal) ||
                            (raw.Length>1 && Char.IsLowSurrogate(raw[raw.Length-1]))) &&
                           !PersonalTerms(options,part))
                            answer=ReadingLanguage.ReviewCloudFragment(part,raw);
                        string reason=ReadingLanguage.ReviewPassage(part,answer);
                        if(answer!=raw)reason=(reason==null?"":reason+"。")+"已移除云端多出的异常结尾，请核对断句";
                        if(reason==null && !options.Cloud && options.Local.Tier==Tier.Balanced &&
                           Regex.IsMatch(answer,@"…|\.{3}") && !Regex.IsMatch(part,@"…|\.{3}"))
                            reason="译文多出省略号，请核对公式或分页处是否有缺字";
                        bool check=reply.Check;
                        if(!check && reply.Gap>=0) {
                            if(j+1==fragments.Length && PlaceObject(reply,pieces,i+1,ref answer)) {
                                renderedSlot=i+1;
                                if(Coordinate(pieces,renderedSlot) && reply.Gap+1<reply.Text.Length)
                                    reason=(reason==null?"":reason+"。")+"位置标记随译文移入句中，请核对逗号处的断句";
                            }
                            else check=true;
                        }
                        if(check)reason=(reason==null?"":reason+"。")+"原文在句中断开，请核对相邻片段";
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
        sealed class Fragment {
            internal string Source,Answer;
            internal Exception Error;
            internal async Task Translate(DocumentBatch batch,Item item,Options profile,CancellationTokenSource group) {
                Error=null;
                try {Answer=await batch.TranslateText(item,profile,Source,group.Token).ConfigureAwait(false);}
                catch(Exception error) {
                    // Disposing sibling HTTP streams during cancellation may
                    // throw before the token is checked by the stream parser.
                    // Keep the original provider or validation error visible.
                    Error=group.IsCancellationRequested && error is ObjectDisposedException?
                        new OperationCanceledException("Cancelled sibling stream",error,group.Token):error;
                    // Stop sibling work on a provider failure, including any
                    // remaining subfragments of a formatted paragraph.
                    if(!PlanAccess.Limited(profile,error)) group.Cancel();
                }
            }
        }
        static Fragment[] Fragments(Dictionary<string,object> msg,int width) {
            if((string)msg["event"]=="translate")
                return new[]{new Fragment{Source=(string)msg["text"]}};
            object payload;
            var texts=msg.TryGetValue("texts",out payload)?payload as System.Collections.IList:null;
            if(texts==null || texts.Count<2 || texts.Count>width || texts.Cast<object>().Any(s=>!(s is string)))
                throw new Problem("文档组件返回了无效的段落组。");
            // A running header can occur twice in a single window. Keep one
            // translation and review per exact source, but retain every slot
            // for layout, progress and any remaining-work estimate.
            var rows=new Dictionary<string,Fragment>(StringComparer.Ordinal);
            return texts.Cast<string>().Select(s=>{
                Fragment row;
                if(!rows.TryGetValue(s,out row)) rows.Add(s,row=new Fragment{Source=s});
                return row;
            }).ToArray();
        }
        async Task<Options> TranslateGroup(Item item,Options profile,Fragment[] group,CancellationToken stop) {
            var pending=group;
            bool switched=false;
            while(pending.Length>0) {
                stop.ThrowIfCancellationRequested();
                if(pending.Length>1) foreach(var part in pending) TextRules.CheckSecrets(part.Source,profile);
                using(var window=CancellationTokenSource.CreateLinkedTokenSource(stop)) {
                    var tasks=new List<Task>(pending.Length);
                    bool serial=api.DocumentWidth(profile)==1;
                    foreach(var part in pending.Length==1?pending:pending.Distinct()) {
                        if(window.IsCancellationRequested) break;
#if QUICKGLOSS_TEST
                        if(BeforeTranslate!=null) BeforeTranslate(item);
#endif
                        // A handoff to the CPU can happen inside a cloud group.
                        // Keep that single engine on its ordinary serial path.
                        if(serial) await part.Translate(this,item,profile,window).ConfigureAwait(false);
                        else tasks.Add(part.Translate(this,item,profile,window));
                    }
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                stop.ThrowIfCancellationRequested();
                var errors=pending.Where(p=>p.Error!=null && !PlanAccess.Limited(profile,p.Error)).ToArray();
                if(errors.Length>0) {
                    var primary=errors.FirstOrDefault(p=>!(p.Error is OperationCanceledException));
                    // All outstanding streams have drained. Only a new, explicit
                    // decision can replay an interrupted group. Never fold a
                    // rate, quota, validation or privacy error into this path.
                    bool transient=primary!=null && profile.Cloud && RetryInterrupted!=null &&
                        errors.Length==pending.Count(p=>p.Error!=null) &&
                        errors.All(p=>p.Error is InterruptedRequest || p.Error is HttpRequestException ||
                                      p.Error is OperationCanceledException);
                    if(!transient) throw (primary??errors[0]).Error;
                    bool retry=await RetryInterrupted().ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    if(!retry) throw primary.Error;
                    // A synchronous failure can prevent a later sibling from
                    // starting at all. Its Error and Answer are both null.
                    foreach(var part in pending.Where(p=>p.Answer!=null)) item.Done(part.Source);
                    pending=pending.Where(p=>p.Answer==null).ToArray();
                    continue;
                }
                foreach(var part in pending.Where(p=>p.Error==null)) item.Done(part.Source);
                pending=pending.Where(p=>p.Error!=null).ToArray();
                if(pending.Length==0) break;
                // One decision covers only the still-untranslated entries.
                // Never replay a successful sibling against a metered model.
                if(switched) throw pending[0].Error;
                var next=await SwitchRemaining(profile,pending[0].Error,item,
                    String.Join("\n",pending.Select(p=>p.Source)),stop).ConfigureAwait(false);
                if(next==null) throw pending[0].Error;
                profile=next;
                switched=true;
            }
            return profile;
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
                            // Keep the bridge capacity available. The sender
                            // rechecks a temporary slowdown for every group.
                            int width=o.Cloud?TranslationClient.DocumentConcurrency:1;
                            await Send(p,new {cmd="render",folder=item.Folder,output=Output,window=width},stop).ConfigureAwait(false);
                            using(var warm=new LocalEngine.LayoutStartup())
                            for(;;) {
                                var msg=await Receive(p,stop).ConfigureAwait(false);
                                string kind=(string)msg["event"];
                                if(kind=="progress") {
                                    // Let the filter finish loading before starting CPU model I/O.
                                    if(item.Pages!=item.Plates) warm.Begin(o);
                                    Update(item,Math.Max(1,Math.Min(99,Number(msg,"percent"))),Stage((string)msg["stage"]));
                                }
                                else if(kind=="translate" || kind=="translate_many") {
                                    interrupted=true;
                                    // A drawings-only item has no billable text and no approval.
                                    if(item.Pages==item.Plates) throw new Problem("附图页出现意外的翻译请求，已停止。");
                                    var group=Fragments(msg,width);
                                    Problem fragmentError=null;
                                    try {
                                        o=await TranslateGroup(item,o,group,stop).ConfigureAwait(false);
                                        if(msg.ContainsKey("rechecked") && msg["rechecked"] is bool && (bool)msg["rechecked"])
                                            item.Flag(group[0].Source,group[0].Answer,"扫描题名已用本地 OCR 补字或分词，请核对原页");
#if QUICKGLOSS_TEST
                                        if(item.TraceLayout!=null) foreach(var part in group) item.TraceLayout(part.Source,part.Answer);
#endif
                                    } catch(Problem failure) {fragmentError=failure;}
                                    if(fragmentError!=null) {
                                        stop.ThrowIfCancellationRequested();
                                        // Provider failures stop the batch to protect the budget.
                                        // A local bad fragment should affect only this PDF.
                                        if(!Profile.Cloud && item!=Files.Last()) {
                                            await RejectCurrent(p,stop).ConfigureAwait(false);
                                            interrupted=false;
                                        }
                                        throw fragmentError;
                                    }
                                    if(group.Length==1) await Send(p,new {text=group[0].Answer},stop).ConfigureAwait(false);
                                    else await Send(p,new {texts=group.Select(f=>f.Answer).ToArray()},stop).ConfigureAwait(false);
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
                BabelRuntime.Release();memory.Clear();parts.Clear();requests.Clear();retainedFields.Clear();
            }
            }
        }
    }
}
