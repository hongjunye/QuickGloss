using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        sealed class MarkChoice {
            internal Passage Row;
            internal bool Right;
            internal int Start,Length;
            internal string Text;
            internal TextMark Existing;
        }
        MarkChoice choice;
        Passage pendingRow;
        TextMark pendingMark;
        readonly SemaphoreSlim aligner=new SemaphoreSlim(1,1);
        readonly System.Windows.Threading.DispatcherTimer matchTipTimer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(5)};
        CancellationTokenSource matching;
        void InitMarks() {
            Btn("Marker").Click+=delegate { ApplyMark(false); };
            Btn("LinkMark").Click+=delegate { ApplyMark(true); };
            var toggle=Find<CheckBox>("AutoMatch");
            toggle.IsChecked=false;
            toggle.Checked+=delegate {
                if(options==null) toggle.IsChecked=false;
                else {
                    history.Smart=true;
                    RepairMarks();
                }
                matchTipTimer.Stop();
                Find<Border>("MatchTip").Visibility=Visibility.Visible;
                matchTipTimer.Start();
            };
            toggle.Unchecked+=delegate {
                history.Smart=false;
                EndMatching();
            };
            matchTipTimer.Tick+=delegate { HideMatchTip(); };
            Btn("CloseMatch").Click+=delegate { HideMatchTip(); };
        }
        void HideMatchTip() {
            matchTipTimer.Stop();
            Find<Border>("MatchTip").Visibility=Visibility.Collapsed;
        }
        void EndMatching() {
            HideMatchTip();
            if(matching!=null) {matching.Cancel(); matching.Dispose(); matching=null;}
            DismissMatch();
        }
        void DismissMatch() { pendingRow=null; pendingMark=null; }
        void OfferMark(Passage row,bool right,int offset,string value) {
            if(selected==null || (right && !row.Done) || String.IsNullOrWhiteSpace(value)) return;
            string text=right?row.Output:row.Source;
            int start=offset+value.Length-value.TrimStart().Length;
            string phrase=value.Trim();
            if(start<0 || phrase.Length>text.Length-start || String.CompareOrdinal(text,start,phrase,0,phrase.Length)!=0)
                start=TextMark.Locate(text,phrase);
            if(start<0) return;
            var old=row.Marks==null?null:row.Marks.FirstOrDefault(m=>m.Overlaps(right,start,phrase.Length));
            choice=new MarkChoice {Row=row,Start=start,Length=phrase.Length,Right=right,Text=text,Existing=old};
            var pen=Btn("Marker");
            Find<System.Windows.Shapes.Path>("PenShape").Visibility=Visible(old==null);
            Find<System.Windows.Shapes.Path>("EraseShape").Visibility=Visible(old!=null);
            var tip=old==null?"浅黄色标记":history.Smart && old.Complete?"移除双侧标记":"移除此侧标记";
            pen.ToolTip=tip;
            AutomationProperties.SetName(pen,tip);
            bool resume=history.Smart && old!=null && !old.Complete && row.Done;
            bool link=resume || (pendingRow==row && pendingMark!=null && pendingMark.Start(right)<0 && old==null);
            Btn("LinkMark").ToolTip=resume?"继续配对":"与对侧标记配对";
            double x=Math.Max(2,Math.Min(Canvas.GetLeft(selectionIcon),selectionLayer.ActualWidth-(link?98:65)));
            Canvas.SetLeft(selectionIcon,x);
            Canvas.SetLeft(pen,x+32);
            Canvas.SetTop(pen,Canvas.GetTop(selectionIcon));
            pen.Visibility=Visibility.Visible;
            Canvas.SetLeft(Btn("LinkMark"),x+64);
            Canvas.SetTop(Btn("LinkMark"),Canvas.GetTop(selectionIcon));
            Btn("LinkMark").Visibility=Visible(link);
        }
        void ApplyMark(bool link) {
            var c=choice;
            if(c==null || (c.Right?c.Row.Output:c.Row.Source)!=c.Text) {ClearSelection();return;}
            var row=c.Row;
            ClearSelection();
            if(row.Marks==null) row.Marks=new List<TextMark>();
            if(link) {
                if(!history.Smart) return;
                if(c.Existing!=null && !c.Existing.Complete && row.Done) {
                    pendingRow=row; pendingMark=c.Existing; return;
                }
                if(pendingRow!=row || pendingMark==null || pendingMark.Start(c.Right)>=0) return;
                pendingMark.Put(c.Right,c.Start,c.Length);
                pendingMark.LocalOnly=false;
                pendingMark.Manual=true;
                DismissMatch();
            } else if(c.Existing!=null) {
                if(!history.Smart && c.Existing.Complete) {
                    c.Existing.Put(c.Right,-1,0); c.Existing.LocalOnly=true;
                } else row.Marks.Remove(c.Existing);
                if(pendingMark==c.Existing) DismissMatch();
            } else {
                var mark=new TextMark {LocalOnly=!history.Smart};
                mark.Put(c.Right,c.Start,c.Length);
                row.Marks.Add(mark);
                if(row.Done && history.Smart) Pair(row,mark);
            }
            MarkChanged(row);
        }
        void MarkChanged(Passage row) {
            row.NotifyMarks();
            if(!IsWeb) foreach(var sheet in sheets.Values)
                if(sheet.Lines!=null && sheet.Lines.Contains(row)) sheet.PaintMarks();
            ScheduleSave();
        }
        // Reuse a previously confirmed correspondence only when it is
        // consistent in this document and unambiguous in this paragraph.
        void MatchKnownPhrase(Passage row,TextMark mark) {
            bool right=mark.Right>=0;
            string phrase=(right?row.Output:row.Source).Substring(mark.Start(right),mark.Length(right));
            string other=right?row.Source:row.Output;
            string match=null;
            foreach(var p in book.AllRows) {
                if(!p.Done || p.Marks==null) continue;
                foreach(var m in p.Marks) {
                    if(!m.Complete || m.Length(right)!=phrase.Length) continue;
                    if((right?p.Output:p.Source).Substring(m.Start(right),m.Length(right))!=phrase) continue;
                    string candidate=(right?p.Source:p.Output).Substring(m.Start(!right),m.Length(!right));
                    if(match!=null && candidate!=match) return;
                    match=candidate;
                }
            }
            int at=TextMark.Locate(other,match);
            if(at>=0) mark.Put(!right,at,match.Length);
        }
        // Repair unresolved marks from older documents locally. Reopening a
        // favorite must never trigger translation or paid alignment requests.
        void RepairMarks() {
            if(!history.Smart || book==null) return;
            foreach(var row in book.AllRows.Where(p=>p.Done && p.Marks!=null)) {
                bool changed=false;
                foreach(var mark in row.Marks) changed|=mark.Repair(row.Source,row.Output);
                if(changed) MarkChanged(row);
            }
        }
        void MatchAfterTranslation(Passage row) {
            if(row.Marks==null || !history.Smart) return;
            if(row==pendingRow && (pendingMark.Complete || !row.Marks.Contains(pendingMark))) DismissMatch();
            foreach(var mark in row.Marks.Where(m=>!m.Complete && !m.LocalOnly).ToList()) Pair(row,mark);
            row.NotifyMarks();
        }
        void Pair(Passage row,TextMark mark) {
            if(!history.Smart || options==null) return;
            mark.Match(row.Source,row.Output);
            if(!mark.Complete) MatchKnownPhrase(row,mark);
            if(mark.Complete) return;
            pendingRow=row; pendingMark=mark;
            if(paused || row.Source.Length+row.Output.Length>12000) return;
            if(matching==null) matching=new CancellationTokenSource();
            SmartMatch(row,mark,matching.Token);
        }
        // Local dictionary alignment is exact and conservative. If the two
        // sides contain several plausible senses, leave the link to the reader.
        internal static string DictionaryMatch(Options profile,string phrase,string other) {
            if(phrase.Length<2 || phrase.Length>100 || other.Length==0) return null;
            var card=Lexicon.Find(profile,phrase);
            if(card==null) return null;
            var senses=card.CustomTerm && !String.IsNullOrWhiteSpace(card.ReadingTerm)?card.ReadingTerm:card.Primary;
            var candidates=senses.Split(new[]{'；',';','\n','\r'},StringSplitOptions.RemoveEmptyEntries)
                .Select(s=>s.Trim()).Where(s=>s.Length>=2 && TextMark.Locate(other,s)>=0).Distinct().Take(2).ToArray();
            return candidates.Length==1?candidates[0]:null;
        }
        // Rapid strokes queue independently. Switching off or leaving the document
        // cancels the queue. Only the specific unchanged mark can receive the result.
        async void SmartMatch(Passage row,TextMark mark,CancellationToken token) {
            string old=row.Output;
            bool right=mark.Right>=0;
            string a=right?old:row.Source,b=right?row.Source:old;
            try {
                await aligner.WaitAsync(token);
                try {
                    if(token.IsCancellationRequested || row.Output!=old || !row.Marks.Contains(mark) || mark.Complete) return;
                    MatchKnownPhrase(row,mark);
                    if(!mark.Complete) {
                        int pos=mark.Start(right),len=mark.Length(right);
                        if(pos<0 || len<1 || len>a.Length-pos) return;
                        var local=new Options {Local=options.Local.Copy()};
                        string phrase=a.Substring(pos,len);
                        string sense=await Task.Run(()=>DictionaryMatch(local,phrase,b),token);
                        if(token.IsCancellationRequested || row.Output!=old || !row.Marks.Contains(mark) || mark.Complete ||
                            mark.Start(right)!=pos || mark.Length(right)!=len || !history.Smart) return;
                        int hit=TextMark.Locate(b,sense);
                        if(hit>=0) mark.Put(!right,hit,sense.Length);
                        else if(paused || !options.Cloud || !options.Ready) return;
                    }
                    if(!mark.Complete) using(var op=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        op.CancelAfter(TimeSpan.FromSeconds(25));
                        string answer=(await api.MatchPhrase(options,a,b,mark.Start(right),mark.Length(right),op.Token)).Trim();
                        if(op.IsCancellationRequested || row.Output!=old || !row.Marks.Contains(mark) || mark.Complete) return;
                        mark.AlignAnswer(a,b,right,answer);
                        if(!mark.Complete) return;
                    }
                    if(pendingMark==mark) DismissMatch();
                    MarkChanged(row);
                } finally { aligner.Release(); }
            } catch(Exception e) {
            if(!token.IsCancellationRequested && PlanAccess.Limited(options,e))
                Note("订阅额度已用完，智能匹配已暂停。可手动关联两侧选文，或在设置中切换阅读模型。");
            // Keep the initial mark. Its link action still permits manual pairing.
            }
        }

        internal sealed partial class PdfSheet {
            readonly List<Border> inkBoxes=new List<Border>();
            // Map glyphs in reading order to the extracted paragraph. Allow only
            // whitespace and discretionary hyphens to disappear at line breaks.
            static Point Middle(Rect r) {return new Point(r.X+r.Width/2,r.Y+r.Height/2);}
            IEnumerable<KeyValuePair<int,Rect>> Glyphs(Passage row) {
                int offset=0;
                foreach(var run in Runs) {
                    var center=Middle(run.Box);
                    if(!row.Bounds.Contains(center) && !row.Continuation.Contains(center)) continue;
                    for(int i=0;i<run.Text.Length;i++) {
                        char c=run.Text[i];
                        if(Char.IsWhiteSpace(c)) continue;
                        while(offset<row.Source.Length && Char.IsWhiteSpace(row.Source[offset])) offset++;
                        if(offset>=row.Source.Length) yield break;
                        if(row.Source[offset]!=c) {
                            if(c=='-' || c=='\u00ad') continue;
                            yield break;
                        }
                        Rect box=run.Edges==null?run.Box:new Rect(new Point(run.Edges[i],run.Box.Top),new Point(run.Edges[i+1],run.Box.Bottom));
                        yield return new KeyValuePair<int,Rect>(offset++,box);
                    }
                }
            }
            internal void OfferPdfMark(string value) {
                if(range.Count==0 || Lines==null || Runs==null || String.IsNullOrWhiteSpace(value)) return;
                var first=(Rect)range[0].Tag;
                var center=Middle(first);
                foreach(var row in Lines) {
                    if(!row.Bounds.Contains(center) && !row.Continuation.Contains(center)) continue;
                    foreach(var pair in Glyphs(row)) {
                        if(!first.Contains(Middle(pair.Value))) continue;
                        reader.OfferMark(row,false,pair.Key,value);
                        return;
                    }
                }
            }
            internal void PaintMarks() {
                foreach(var part in inkBoxes) Overlay.Children.Remove(part);
                inkBoxes.Clear();
                if(Runs==null || Lines==null) return;
                foreach(var row in Lines.Where(p=>p.Marks!=null && p.Marks.Count!=0)) {
                    foreach(var mark in row.Marks.Where(m=>m.Left>=0)) {
                        Rect area=Rect.Empty;
                        foreach(var glyph in Glyphs(row)) {
                            if(glyph.Key<mark.Left) continue;
                            if(glyph.Key>=mark.Left+mark.LeftLength) break;
                            if(!area.IsEmpty && (Math.Abs(area.Y-glyph.Value.Y)>.001 || glyph.Value.X>area.Right+.02)) {
                                AddInk(area); area=Rect.Empty;
                            }
                            area.Union(glyph.Value);
                        }
                        if(!area.IsEmpty) AddInk(area);
                    }
                }
            }
            void AddInk(Rect area) {
                var part=new Border {Tag=area,Background=Brushes.Gold,Opacity=.34,IsHitTestVisible=false};
                inkBoxes.Add(part); Overlay.Children.Add(part); PositionMark(part);
            }
        }
    }
}
