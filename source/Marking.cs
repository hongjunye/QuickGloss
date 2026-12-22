using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace QuickGloss {
    // Offsets are UTF-16 positions in the two original strings. A missing end
    // is allowed, e.g. while the user reads an untranslated page.
    internal sealed class TextMark {
        public bool LocalOnly;
        public int Left=-1,LeftLength=0,Right=-1,RightLength=0;
        internal TextMark Copy() {return (TextMark)MemberwiseClone();}
        internal int Start(bool right) { return right?Right:Left; }
        internal int Length(bool right) { return right?RightLength:LeftLength; }
        internal void Put(bool right,int start,int length) {
            if(right) {Right=start; RightLength=length;}
            else {Left=start; LeftLength=length;}
        }
        internal bool Complete {get { return Left>=0 && Right>=0; }}
        internal bool Overlaps(bool right,int start,int length) {
            return Start(right)>=0 && Start(right)<start+length && Start(right)+Length(right)>start;
        }
        static bool Latin(char c) {return c<128 && (Char.IsLetterOrDigit(c) || c=='_');}
        internal static int Locate(string destination,string phrase) {
            if(String.IsNullOrWhiteSpace(phrase) || String.IsNullOrEmpty(destination)) return -1;
            int pos=destination.IndexOf(phrase,StringComparison.Ordinal);
            if(pos<0 || destination.IndexOf(phrase,pos+1,StringComparison.Ordinal)>=0) return -1;
            int end=pos+phrase.Length;
            if(pos>0 && Latin(phrase[0]) && Latin(destination[pos-1])) return -1;
            if(end<destination.Length && Latin(phrase[phrase.Length-1]) && Latin(destination[end])) return -1;
            return pos;
        }
        // Keep offsets in the original strings. A normalized match may have
        // a different length (e.g. plural suffixes, counters, CJK spacing).
        static readonly Regex Abbreviation=new Regex(@"^(?:(?<count>\d{1,8})\s*(?:种|个|项|例|名|款|组|次)?\s*)?(?<term>[A-Z][A-Z0-9-]{1,18})s?$");
        static readonly Regex Lymphocyte=new Regex(@"^([TB])(?:[-\s]+lymphocytes?|\s*淋巴细胞)$",RegexOptions.IgnoreCase);
        static bool InBrackets(string text,int start,int end) {
            while(start>0 && Char.IsWhiteSpace(text[start-1])) start--;
            while(end<text.Length && Char.IsWhiteSpace(text[end])) end++;
            return start>0 && end<text.Length && "(（[".Contains(text[start-1]) && ")）]".Contains(text[end]);
        }
        // Resolve a repeated phrase only if both paragraphs have the same
        // sentence boundaries by count and the aligned sentence has one hit.
        static readonly Regex SentenceBreak=new Regex(@"(?:[。！？!?]+|\.(?=\s)|\r?\n)\s*(?=\S)");
        bool FindCandidate(bool right,string a,string b,string expression) {
            var candidates=Regex.Matches(b,expression,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200)).Cast<Match>()
                .Where(m=>(m.Index==0 || !Latin(m.Value[0]) || !Latin(b[m.Index-1])) &&
                    (m.Index+m.Length==b.Length || !Latin(m.Value[m.Length-1]) || !Latin(b[m.Index+m.Length]))).ToList();
            if(candidates.Count>1 && InBrackets(a,Start(right),Start(right)+Length(right)))
                candidates=candidates.Where(m=>InBrackets(b,m.Index,m.Index+m.Length)).ToList();
            if(candidates.Count>1) {
                var left=SentenceBreak.Matches(a).Cast<Match>().ToArray();
                var rightBreaks=SentenceBreak.Matches(b).Cast<Match>().ToArray();
                if(left.Length==0 || left.Length!=rightBreaks.Length) return false;
                int sentence=left.Count(m=>m.Index+m.Length<=Start(right));
                int from=sentence==0?0:rightBreaks[sentence-1].Index+rightBreaks[sentence-1].Length;
                int to=sentence==rightBreaks.Length?b.Length:rightBreaks[sentence].Index;
                candidates=candidates.Where(m=>m.Index>=from && m.Index+m.Length<=to).ToList();
            }
            if(candidates.Count!=1) return false;
            Put(!right,candidates[0].Index,candidates[0].Length);
            return true;
        }
        internal void AlignAnswer(string a,string b,bool right,string result) {
            string phrase=result.Trim().Trim('"','“','”','「','」','\u0060').Trim();
            if(phrase.Length==0 || phrase=="NONE") return;
            int pos=Locate(b,phrase);
            if(pos>=0) { Put(!right,pos,phrase.Length); return; }
            if(phrase.Length>160) return;
            // The provider may omit a space between Latin and CJK letters.
            string pattern=Regex.Replace(phrase,@"(?<=[A-Za-z0-9])\s*(?=[\u3400-\u9fff])|(?<=[\u3400-\u9fff])\s*(?=[A-Za-z0-9])"," ");
            pattern=String.Join(@"\s*",Regex.Split(pattern,@"\s+").Select(Regex.Escape));
            try { FindCandidate(right,a,b,pattern); } catch(RegexMatchTimeoutException) { }
        }
        internal void Match(string source,string target) {
            if(Complete || String.IsNullOrEmpty(target) || (Left<0 && Right<0)) return;
            bool right=Right>=0;
            string a=right?target:source,b=right?source:target;
            int start=Start(right),length=Length(right);
            if(start<0 || length<=0 || length>a.Length-start) return;
            if(a==b) { Put(!right,start,length); return; }
            string part=a.Substring(start,length);
            if(part==a.Trim()) {Put(!right,0,b.Length);return;}
            int found=Locate(b,part);
            if(found>=0) {Put(!right,found,length); return;}
            if(part.Length>160) return;
            var acronym=Abbreviation.Match(part);
            var cells=Lymphocyte.Match(part);
            try {
                if(acronym.Success) {
                    string number=acronym.Groups["count"].Value;
                    string prefix=number.Length==0?"":number+@"\s*(?:种|个|项|例|名|款|组|次)?\s*";
                    FindCandidate(right,a,b,prefix+Regex.Escape(acronym.Groups["term"].Value)+"s?");
                } else if(cells.Success) {
                    FindCandidate(right,a,b,cells.Groups[1].Value.ToUpperInvariant()+
                        (part.Contains("淋巴")?@"[-\s]+(?i:lymphocytes?)":@"\s*淋巴细胞"));
                } else if(b.Contains(part)) FindCandidate(right,a,b,Regex.Escape(part));
            } catch(RegexMatchTimeoutException) { }
        }
    }

    internal sealed partial class Passage {
        internal List<TextMark> Marks;
        internal bool ShowingCaptionTranslation {get {return Done && !showOriginal;}}
        internal void ReconcileMarks(string output,bool done) {
            if(Marks==null) return;
            foreach(var mark in Marks) {
                if(mark.Right>=0 && Output!=output) {
                    string word=Output.Substring(mark.Right,mark.RightLength);
                    int at=done?TextMark.Locate(output,word):-1;
                    mark.Put(true,at,at<0?0:word.Length);
                }
            }
            Marks.RemoveAll(m=>m.Left<0 && m.Right<0);
        }
        internal void NotifyMarks() {
            if(PropertyChanged==null) return;
            foreach(string key in new[]{"SourceInk","TargetInk","CaptionInk","DisplayInk"})
                PropertyChanged(this,new PropertyChangedEventArgs(key));
        }
        object Styled(string text,bool right) {
            if(Marks==null || text==null || !Marks.Any(m=>m.Start(right)>=0)) return text;
            return new InkContent {Text=text,Marks=Marks,Right=right};
        }
        public object SourceInk {get {return Styled(Source,false);}}
        public object TargetInk {get {return Styled(Output,true);}}
        public object DisplayInk {get {return Output==null?SourceInk:TargetInk;}}
        public object CaptionInk {get {return ShowingCaptionTranslation?TargetInk:SourceInk;}}
    }

    internal sealed class InkContent {
        internal string Text;
        internal bool Right;
        internal List<TextMark> Marks;
    }

    // Loose WPF templates bind this property to each paragraph. Real text runs
    // keep selection, copy, reflow, scaling and line breaks intact.
    public static class Ink {
        public static readonly DependencyProperty ContentProperty=DependencyProperty.RegisterAttached(
            "Content",typeof(object),typeof(Ink),new PropertyMetadata(null,Render));
        public static object GetContent(DependencyObject obj) {return obj.GetValue(ContentProperty);}
        public static void SetContent(DependencyObject obj,object value) {obj.SetValue(ContentProperty,value);}
        static readonly Brush Yellow=new SolidColorBrush(Color.FromRgb(255,241,161));
        static void Render(DependencyObject d,DependencyPropertyChangedEventArgs e) {
            var p=(Paragraph)d;
            var data=e.NewValue as InkContent;
            string text=data==null?(e.NewValue as string??""):data.Text;
            p.Inlines.Clear();
            int cursor=0;
            if(data!=null) foreach(var mark in data.Marks.OrderBy(m=>m.Start(data.Right))) {
                int start=mark.Start(data.Right),end=start+mark.Length(data.Right);
                if(start<0 || end>text.Length || end<=cursor) continue;
                if(cursor<start) p.Inlines.Add(new Run(text.Substring(cursor,start-cursor)));
                start=Math.Max(start,cursor);
                var run=new Run(text.Substring(start,end-start)){Background=Yellow};
                if(!mark.LocalOnly && !mark.Complete)
                    run.ToolTip="尚未配对。开启智能匹配后，选中标记，点链接图标，再在同段另一侧选词配对。";
                p.Inlines.Add(run);
                cursor=end;
            }
            if(cursor<text.Length) p.Inlines.Add(new Run(text.Substring(cursor)));
        }
    }
}
