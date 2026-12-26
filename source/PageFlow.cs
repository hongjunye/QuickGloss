using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Web.Script.Serialization;

namespace QuickGloss {
    // These edges are view hints, never a change to the physical page.
    // Page-only translation, annotations, export, search and favourites
    // retain their existing page and source offsets in either visit order.
    internal sealed class PageJoin {
        internal readonly Passage First,Second;
        internal readonly int Page;
        readonly string caption;
        internal readonly Passage[] Extra;
        internal bool IsCaption {get {return caption!=null;}}
        PageJoin(Passage first,Passage second,int number,string text=null,Passage[] extra=null) {
            First=first;Second=second;Page=number;caption=text;Extra=extra;
        }
        internal string Range {get {return "第 "+Page+"–"+(Page+1)+" 页";}}
        internal string Together() {
            if(IsCaption) return caption;
            var text=new StringBuilder(First.Source);
            PdfSource.AppendLine(text,Second.Source);
            return text.ToString();
        }
        static readonly Regex publication=new Regex(
            @"(?i)^(?:https?://doi\.org/\S{1,110}|doi:?\s*10\.\d{4,8}/\S{1,110}|\(\d{4}\)\s*\d+[:/]\d+|[.·…]{6,}|\(?(?:(?:table|tab\.)\s+\d+ )?(?:continued|continues) (?:on|from) .{1,18}page\)?)$");
        static readonly Regex notProse=new Regex(
            @"(?i)^(?:©|https?://|www\.|doi[.:]|(?:received|revised|accepted|published|copyright|correspondence|citation|references|index|appendix)\b|how to cite |fig(?:ure)?\.?\s*[s]?\d|table\s*\d|[¹²³⁴⁵⁶⁷⁸⁹]+\s*\p{Lu}|\(?table\b.*continu|[•◦◆⇒]|\[?\d{1,3}[\].)]\s+)");
        static readonly Regex stop=new Regex(@"[.!?。！？:：;；][”’""\])⁰¹²³⁴⁵⁶⁷⁸⁹,–-]*$");
        static readonly Regex nonText=new Regex(@"[  ]{2,}·|\p{Cc}|\ufffd|@|https?://|(?i)\bvol\.?\s+\d+\s+no\.");
        // Keep notes in place. They need not become the other half of
        // a split sentence just because they sit below a floating table.
        static readonly Regex artReference=new Regex(
            @"(?i)^(?:(?:full[- ]size\s+)?doi:\s*10\.\d{4,9}/\S+|the online version of this article includes? the following (?:source data|figure supplement|supplementary)|(?:figure supplement|source data)\s+\d+[.: ]|fig(?:ure)?\.?\s*\d+\s*[:.]\s*\(?continued)");
        static readonly Regex noteStart=new Regex(
            @"^(?:[†‡*¹²³⁴⁵⁶⁷⁸⁹]|[a-z]\p{Lu}[a-z]{2,}|[a-z](?:,[a-z])+\p{Lu}|[A-Za-z0-9-]{1,10}\s+(?:indicates?|denotes?|signifies?)\s|"+
            @"[A-Z][A-Za-z0-9/-]{1,10}(?:\s*=\s*[a-z]|,\s+[a-z][a-z-]+(?:[^.]{0,90};|[^.]{4,76}\.$))|"+
            @"(?i:notes?[.:]|abbreviations?:|(?:all )?(?:data|values) (?:in parentheses )?are (?:n\b|mean\b|expressed\b|presented\b|shown\b|given\b|\d+%)|"+
            @"bold(?:face| values) indicate|[a-z]{3,}-highlighted (?:sections|rows|cells)[: ]))");
        static readonly Regex bibliography=new Regex(
            @"^(?:[A-ZÀ-ÖØ-Þ][\p{L}'’.-]+,\s*(?:[A-Z]\.){1,4}\s+[A-Z]\.|(?:\p{Lu}[\p{L}'’-]{2,}\s+[A-Z]{1,3},\s+){2})");
        static bool Aside(List<Passage> rows,int index,bool tail) {
            var value=rows[index].Source;
            if(String.IsNullOrEmpty(value) || value.Length>1800) return false;
            if(tail && value.Length<500 && Regex.IsMatch(value,
                @"(?i)^(?:creative commons\b|.*?\bcreative commons attribution\b|(?:copyright\s*)?©\s*\d{4}\b|.*?\buniversity press\b.*?\bvol\.?\s+\d)")) return true;
            bool caption=false;
            for(int i=index-1;i>=0 && i>=index-7;i--) {
                var earlier=rows[i];
                if(earlier.HasFigure) {caption=true;break;}
                if(String.IsNullOrWhiteSpace(earlier.Source)) continue;
                if(!noteStart.IsMatch(earlier.Source) && !artReference.IsMatch(earlier.Source)) break;
            }
            if(!caption) return false;
            if(artReference.IsMatch(value)) return true;
            if(!noteStart.IsMatch(value)) return false;
            if(Char.IsLower(value[0]) && value.Length>1 && Char.IsUpper(value[1])) {
                // A lowercase footnote letter is ambiguous with words
                // such as mRNA. Require a real sequence of table notes.
                int before=index-1,after=index+1;
                return (before>=0 && Regex.IsMatch(rows[before].Source,@"^[a-z]\p{Lu}[a-z]{2,}") && rows[before].Source[0]==value[0]-1) ||
                    (after<rows.Count && Regex.IsMatch(rows[after].Source,@"^[a-z]\p{Lu}[a-z]{2,}") && rows[after].Source[0]==value[0]+1);
            }
            return true;
        }
        static bool Lead(string text) {
            // A sentence about a table is different from a caption.
            if(!notProse.IsMatch(text)) return true;
            return Regex.IsMatch(text,@"(?i)^(?:fig(?:ure)?\.?|table)\s*s?\d+[a-z]?\s+(?:shows?|illustrates?|reports?|summari[sz]es?|compares?|presents?|describes?|depicts?|examines?|investigates?|lists?|provides?)\b");
        }
        static bool Continues(string a,string b) {
            if(b[0]>='a' && b[0]<='z' && !Char.IsUpper(b[1])) return true;
            if(a.Length<42 || b.Length<28) return false;
            // Data series, proper names and abbreviations often begin
            // the next page. Require evidence from the preceding clause.
            bool open=a.LastIndexOf('(')>a.LastIndexOf(')');
            bool unfinished=Regex.IsMatch(a,@"(?i)(?:\b(?:a|an|the|of|at|with|and|or|to|in|from|by|over|for|on|into|as|among|including|between|than|were|was|during|days?|median|mean|underwent)|,|[-‐])$");
            if(b[0]=='(') return !stop.IsMatch(a) && (unfinished || (a.Length>=72 &&
                Regex.IsMatch(b,@"^\((?:[a-z]|[A-Za-z]{2,} et al\.|[A-Z]{2,}\)|[A-Z]{2,},|(?:Supplementa\w* )?(?:Figure|Fig\.?|Table)\s*\d)")));
            if(!unfinished && !open) return false;
            if(a.Length<76 && a.EndsWith(",") && !open && b.IndexOf(',')>=0 && Char.IsUpper(b[0])) return false;
            if(bibliography.IsMatch(b) || bibliography.IsMatch(a) ||
                Regex.IsMatch(b,@"^(?:[A-Z][\p{L}'’.-]+,\s+(?:[A-Z]\.){1,3}(?:\s|,)|\d{1,2}\b[^()]{1,25}\))") && !open)
                return false;
            if(!open && Regex.IsMatch(b,@"^[A-Z][a-z]{3,},\s+[A-Z][a-z]{2,},\s+[A-Z][a-z]{2,},") &&
                Regex.IsMatch(a,@"(?:Writing|Validation|Investigation|Supervision|Conceptualization),")) return false;
            if(Regex.IsMatch(b,@"^(?:[≥≤<>±#][ ]*)?[0-9]")) return !Regex.IsMatch(b,@"^\d{1,3}[.)]\s+[A-Z]");
            return Char.IsUpper(b[0]) || Regex.IsMatch(b,@"^[a-z][A-Z]{2,}");
        }
        static Passage Edge(List<Passage> rows,bool tail) {
            if(rows==null) return null;
            int length=rows.Count;
            // A compact publication block can occupy two columns under
            // an abstract. Preserve its rows without continuing its last
            // notice into the first sentence on the next physical page.
            if(tail && rows.Take(3).Any(r=>r.Level==1 || r.Byline!=null)) {
                int at=rows.FindIndex(r=>r.Source!=null &&
                    Regex.IsMatch(r.Source,@"(?i)^(?:submitted|received)[: ]+\d{1,2} [a-z]{3,10} \d{4}[;,]?\s+accepted\b"));
                if(at>0 && length-at<=18 && rows.Skip(at).Any(r=>r.Source.Contains("©") ||
                    Regex.IsMatch(r.Source,@"(?i)\b(?:doi\.org|copyright|creative commons|all rights reserved)\b")))
                    length=at;
            }
            for(int d=0;d<Math.Min(length,9);d++) {
                int index=tail?length-1-d:d;
                var row=rows[index];
                if(row.HasFigure || !row.Translatable) continue;
                if(Aside(rows,index,tail)) continue;
                if(row.Heading || row.Byline!=null) return null;
                string s=row.Source;
                if(s.Length<=250 && publication.IsMatch(s)) continue;
                if(!tail && d>0 && rows.Take(d).Any(r=>r.HasFigure) &&
                    Regex.IsMatch(s.Substring(0,Math.Min(60,s.Length)),@"^(?:\*|[†‡]|[A-Za-z%]{1,8}\s+(?:indicates?|denotes?|signifies?)\s|[Aa]bbreviations?:)")) continue;
                if(tail) {
                    if(s.Length<=125 && Regex.IsMatch(s,@"(?i)^(?:received|revised|accepted|published)\s*:.*\b(?:19|20)\d\d\b")) continue;
                    var first=s.Substring(0,Math.Min(s.Length,250));
                    if(Regex.IsMatch(first,@"(?i)(?:\bpress\b.*\bvol\.?\s+\d+\s+no\.|^\*.*contributed equally|^how to cite (?:the|this) (?:paper|article))")) continue;
                    if(Regex.IsMatch(first,@"^[¹²³⁴⁵⁶⁷⁸⁹]") && Regex.IsMatch(first,
                        @"(?i)\b(?:hospital|college|laborator(?:y|ies)|institut\w*|universit\w*|department|school|academy|center|centre|division|faculty|research)\b")) continue;
                }
                return row;
            }
            return null;
        }
        // Require positive English sentence-continuation evidence on
        // both sides. Titles, lists, table notes and citations are poor
        // candidates even when the preceding page lacks a period.
        internal static bool Fits(Passage first,Passage second) {
            if(first==null || second==null || first.Heading || second.Heading || first.HasFigure || second.HasFigure ||
                !first.Translatable || !second.Translatable || first.Byline!=null || second.Byline!=null) return false;
            string a=first.Source,b=second.Source;
            if(Math.Min(a.Length,b.Length)<15 || Math.Max(a.Length,b.Length)<70 ||
                Math.Max(a.Length,b.Length)>4600 || a.Length+b.Length>5600) return false;
            bool parenthesis=a.EndsWith(";") && a.LastIndexOf('(')>a.LastIndexOf(')') &&
                Regex.IsMatch(b,@"^\d{1,6}\s+[^()]{1,38}\)");
            if(!Continues(a,b) || (!parenthesis && (
                !Regex.IsMatch(a,@"[\p{L}\p{N},)\]–\-‐\u00ad%’+⁺]$") || stop.IsMatch(a)))) return false;
            string begin=a.Substring(0,Math.Min(140,a.Length)),end=a.Substring(Math.Max(0,a.Length-105));
            string next=b.Substring(0,Math.Min(140,b.Length));
            if(Regex.IsMatch(next,@"^(?:[a-z] [A-Z][a-z-]+\s+[A-Z][a-z-]+[. ]|[a-z](?:,[a-z])+\p{Lu})")) return false;
            if(!Lead(begin) || notProse.IsMatch(next) || nonText.IsMatch(end) || nonText.IsMatch(next) ||
                Regex.IsMatch(next,@"^(?:doi\b|www\.|https?\b|et al\b|[a-z]+[/.:]\d)") ||
                Regex.IsMatch(begin,@"(?i)\b(?:doi|issn|[a-z] et al\.)\b|[.,]\s*\d{4}[;,:]|\b(?:19|20)\d{2};\d+")) return false;
            if(Regex.IsMatch(begin,@"(?i)\b(?:[a-z]\.\s+[a-z-]+,\s+){2}") &&
                Regex.IsMatch(next,@"\b(?:19|20)\d{2}\.")) return false;
            if(Regex.IsMatch(begin,@"(?i)\b(?:note|abbreviations)\s*:") ||
                Regex.IsMatch(begin,@"^.*\b(?:Fig|Table)\.?\s*\d+\s+.+(?i:continued)$")) return false;
            if(a.Length<72 && Regex.IsMatch(a,@"^(\p{Lu}[\w-]+(?:\s+|$)|\d{1,3}(?:\s+|$)){4,}$")) return false;
            return begin.Count(Char.IsLower)>=9 && next.Count(Char.IsLower)>=9;
        }
        // Join only an explicitly numbered continuation, never a figure
        // reference in ordinary prose. The PDF page and stored source text
        // are unchanged. Linked text is composed on the reader's request.
        const string figureNumber=@"^\s*fig(?:ure)?\.?\s*(?<n>S?\d{1,3}[a-z]?)(?![a-z0-9])";
        const string dots=@"[.\s…]*";
        const string continued=@"(?:continued|cont[.'’]?d|continuation)";
        const RegexOptions figureCase=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        static readonly Regex figureStart=new Regex(figureNumber,figureCase);
        static readonly Regex captionTail=new Regex(@"\s*[(\[]"+dots+@"(?:continued|continues) on (?:the )?(?:next|following) page"+dots+@"[)\]]\s*$",figureCase);
        static readonly Regex continuation=new Regex(figureNumber+@"[ .:–—-]*"+
            @"(?:[(\[]"+dots+continued+@"(?: from (?:the )?previous page)?"+dots+@"[)\]]|"+continued+@"\b)[.:\s–—-]*",figureCase);
        static readonly Regex panel=new Regex(@"^\(([A-Z])\)\s");
        static bool CaptionText(Passage r) {
            return r!=null && r.Translatable && !r.HasTable && !r.FormulaImage &&
                !(r.HasFigure && r.Figure.TableVisual) && r.Byline==null && !r.DisplayMath;
        }
        static PageJoin CaptionLink(List<Passage> left,List<Passage> right,int page) {
            if(left==null || right==null || left.Count==0 || right.Count==0) return null;
            var marker=right[0];
            if(!CaptionText(marker)) return null;
            Match resume=continuation.Match(marker.Source);
            if(!resume.Success) return null;
            string label=resume.Groups["n"].Value;
            int last=left.Count-1;
            while(last>0 && last>left.Count-4 && !left[last].HasFigure) {
                string s=left[last].Source??"";
                if(s.Length>125 || (!publication.IsMatch(s) &&
                    !Regex.IsMatch(s,@"(?i)^full[- ]size DOI\s*:") &&
                    !(s.Length<85 && s.Any(Char.IsUpper) && !s.Any(Char.IsLower)))) return null;
                last--;
            }
            var first=left[last];
            if(!first.HasFigure || !CaptionText(first) || first.Source.Length<48 || first.Source.Length>6000) return null;
            var start=figureStart.Match(first.Source);
            if(!start.Success || !String.Equals(start.Groups["n"].Value,label,StringComparison.OrdinalIgnoreCase)) return null;
            var second=marker;
            string tail=marker.Source.Substring(resume.Length).Trim();
            var end=captionTail.Match(first.Source);
            int index=0;
            if(tail.Length==0) {
                // A loose heading may also label an image with no caption.
                // Require an explicit forward pointer for detached text.
                if(!end.Success || marker.HasFigure || right.Count<2 || !CaptionText(right[1]) ||
                    right[1].HasFigure || right[1].Heading) return null;
                index=1;
                second=right[1];
                tail=second.Source;
            } else if(!marker.HasFigure && (!end.Success || marker.Heading)) return null;
            if(tail.Length<15 || tail.Length+first.Source.Length>6400 || nonText.IsMatch(tail) ||
                notProse.IsMatch(tail) || bibliography.IsMatch(tail)) return null;
            if(first.Following!=null)
                return first.Following.Second==second && first.Following.IsCaption?first.Following:null;
            if(second.Preceding!=null) return null;
            var text=new StringBuilder(first.Source.Substring(0,end.Success?end.Index:first.Source.Length).TrimEnd());
            PdfSource.AppendLine(text,tail);
            var rest=new List<Passage>();
            // Some text layers split the following panels into separate
            // rows. Carry a consecutive (E) -> (F), never an unlabelled row.
            for(int i=index+1;i<right.Count && rest.Count<5;i++) {
                var extra=right[i];
                if(!CaptionText(extra) || extra.HasFigure || extra.Heading || extra.Preceding!=null ||
                    extra.Source.Length+text.Length>6400 || nonText.IsMatch(extra.Source)) break;
                Match next=panel.Match(extra.Source);
                if(!next.Success) break;
                char letter=next.Groups[1].Value[0];
                if(letter=='A' || text.ToString().LastIndexOf("("+((char)(letter-1))+")",StringComparison.Ordinal)<0 ||
                    text.ToString().Contains("("+letter+")")) break;
                rest.Add(extra);
                PdfSource.AppendLine(text,extra.Source);
            }
            var link=new PageJoin(first,second,page,text.ToString(),rest.ToArray());
            first.Following=link; second.Preceding=link;
            foreach(var extra in rest) {extra.Preceding=link;extra.NotifyLink("EarlierPart");}
            first.NotifyLink("NextPart");
            second.NotifyLink("EarlierPart");
            return link;
        }
        // Call on the dispatcher when both neighbours are ready. No
        // document lookup, model loading or network operation on hover.
        internal static PageJoin Link(List<Passage> left,List<Passage> right,int page) {
            var caption=CaptionLink(left,right,page);
            return ParagraphLink(left,right,page)??caption;
        }
        static PageJoin ParagraphLink(List<Passage> left,List<Passage> right,int page) {
            var first=Edge(left,true);
            var second=Edge(right,false);
            if(!Fits(first,second)) return null;
            int at=right.IndexOf(second);
            // A leading chart node followed by sample counts, or the
            // first line of a table note, can resemble a proper name.
            if(Char.IsUpper(second.Source[0]) && (right.Take(at).Any(r=>r.HasTable || r.HasFigure &&
                (r.Figure.Label??"").StartsWith("Table",StringComparison.OrdinalIgnoreCase)) ||
                (at+1<right.Count && Regex.IsMatch(right[at+1].Source??"",@"(?i)^\(\s*n\s*=")) ||
                (at>0 && right.Take(at).Any(r=>r.HasFigure) && Regex.IsMatch(second.Source,
                    @"^(?:[A-Z][a-z]+ )?(?:proportional )?(?:models?|values?|data|statistics|analyses) (?:were|are|was|is) ")))) return null;
            if(first.Following!=null)
                return first.Following.Second==second?first.Following:null;
            if(second.Preceding!=null) return null;
            var link=new PageJoin(first,second,page);
            first.Following=link; second.Preceding=link;
            first.NotifyLink("NextPart");
            second.NotifyLink("EarlierPart");
            return link;
        }
    }

    internal sealed partial class Passage {
        internal PageJoin Preceding,Following;
        [ScriptIgnore] public string EarlierPart {get {return Preceding==null?null:"接第 "+Preceding.Page+" 页  ·  "+(Preceding.IsCaption?"图注连读":"连读");}}
        [ScriptIgnore] public string NextPart {get {return Following==null?null:"续至第 "+(Following.Page+1)+" 页  ·  "+(Following.IsCaption?"图注连读":"连读");}}
        [ScriptIgnore] public string MissingGlyphs {get {return Source!=null && Source.IndexOf('\ufffd')>=0?
            "文本层含未识别字符（�），请对照 PDF 原图。":null;}}
        [ScriptIgnore] public bool ShowPageNotes {get {return Preceding!=null || Following!=null || MissingGlyphs!=null;}}
        internal void NotifyLink(string key) {
            if(PropertyChanged!=null) {
                PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs(key));
                PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("ShowPageNotes"));
            }
        }
    }

    internal sealed partial class DocumentReader {
        Passage joined;
        Border joinPanel;
        Button joinAnchor;
        void InitJoin() {
            joinPanel=Find<Border>("JoinPanel");
            Btn("CloseJoin").Click+=delegate {CloseJoin();};
            Btn("TranslateJoin").Click+=delegate {
                if(joined==null) return;
                if(translation!=null && working==joined) {
                    CancelTranslation();
                    Update();
                } else TranslateJoin();
            };
            Window.PreviewKeyDown+=(s,e)=>{
                if(joined!=null && e.Key==Key.Escape) {e.Handled=true;CloseJoin();}
            };
        }
        void ShowJoin(Button anchor,PageJoin pair) {
            if(pair==null || book==null || book.Pdf==null || loading!=null || translation!=null || joined!=null) return;
            ClearSelection();
            HaltAhead();
            HideChapters(); HideShelf(); HideExport();
            joined=new Passage(1,pair.Together());
            joinAnchor=anchor;
            // Both columns in the overlay are equally wide. Honour the reading
            // size regardless of how the facsimile divider was positioned.
            joinPanel.Resources["JoinFont"]=font;
            joinPanel.Resources["JoinLeading"]=Math.Round(font*1.52);
            joinPanel.DataContext=joined;
            Label("JoinTitle").Text=pair.Range+(pair.IsCaption?"  ·  跨页图注":"  ·  跨页连读");
            Label("JoinTip").Text=options.Cloud?(options.Subscription?
                "合译会将左侧原文发送给 OpenAI，使用 ChatGPT 订阅额度或点数。":
                "合译会将左侧原文发送给 "+SceneChoice.ServiceName(options.Service)+"，可能产生 API 费用。"):
                (options.Local.Tier==Tier.Fast?PreferencesData.FastWarning:"点击合译只在本机处理左侧原文，不会改动原来的分页译文。");
            var act=Btn("TranslateJoin");
            act.Content="合译  ·  "+Catalog.TierName(options.Local.Tier);
            act.IsEnabled=!paused;
            joinPanel.Visibility=Visibility.Visible;
            Find<TextBox>("JoinOriginal").ScrollToHome();
            Find<TextBox>("JoinResult").ScrollToHome();
            Btn("CloseJoin").Focus();
        }
        void ReleaseJoin() {
            if(joined==null) return;
            joined=null;
            joinPanel.Visibility=Visibility.Collapsed;
            joinPanel.DataContext=null;
            joinAnchor=null;
        }
        void CloseJoin() {
            var anchor=joinAnchor;
            if(joined!=null && working==joined) {
                CancelTranslation();
                Update();
            }
            ReleaseJoin();
            if(anchor!=null && anchor.IsVisible) anchor.Focus();
        }
        async void TranslateJoin() {
            if(joined==null || joined.Done || translation!=null || loading!=null || paused || book==null ||
                !options.Local.AllowsDocument(options.Local.Tier)) return;
            var pair=joined;
            var saved=options;
            var profile=saved.ForDocument(saved.Local.Tier);
            if(!profile.Cloud && !Catalog.Ready(profile.Local.Active) && !Panels.Ensure(Window,profile.Local.Active)) return;
            if(saved!=options || pair!=joined || translation!=null || paused) return;
            if(!profile.Ready) {
                Label("JoinTip").Text="请返回正文，在设置中配置云端翻译。";
                return;
            }
            profile.Document=book.Identity;
            profile.Biomedical=pair.ResearchSignal;
            var act=Btn("TranslateJoin");
            using(var op=new CancellationTokenSource()) {
                translation=op;working=pair;progressText="正在合译跨页段落";
                act.Content="停止";pair.Set("正在合译…");
                Label("JoinTip").Text=profile.Engine+"  ·  仅处理左侧原文";
                Update();
                try {
                    for(;;) {
                        try {
                            await pair.Translate(api,profile,op.Token,book.Memory);
                            break;
                        } catch(Exception failure) {
                            if(op.IsCancellationRequested || !PlanAccess.Limited(profile,failure)) throw;
                            var target=Panels.OnLimit(Window,profile,Scene.Reading,"本次跨页合译");
                            op.Token.ThrowIfCancellationRequested();
                            if(target==null || pair!=joined || saved!=options) throw;
                            profile=profile.Resolve(Scene.Reading,target);
                            Label("JoinTip").Text="本次使用 "+target.Label+" 重试，默认档位不变。";
                        }
                    }
                    op.Token.ThrowIfCancellationRequested();
                    act.Content="已合译";act.IsEnabled=false;
                    Label("JoinTip").Text=pair.ReviewTip??"连读译文仅供当前窗口查看，不改动分页译文和批注。";
                } catch(Exception ex) {
                    if(!op.IsCancellationRequested) {
                        pair.Set();
                        act.Content="重试  ·  "+Catalog.TierName(profile.Local.Tier);
                        Label("JoinTip").Text=ex is Problem?ex.Message:TranslationClient.Describe(ex);
                    }
                } finally {
                    if(translation==op) {working=null;translation=null;Update();}
                }
            }
        }
    }
}
