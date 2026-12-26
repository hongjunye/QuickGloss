using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;

namespace QuickGloss {
    // Edges are PDF glyph positions in page coordinates, not character counts
    // inferred from the rendered width. A rotated word is one selection unit.
    internal sealed class PdfRun {
        internal string Text;
        internal Rect Box;
        internal float[] Edges;
        int Caret(double x) {
            if(Edges==null) return x<Box.Left+Box.Width/2?0:Text.Length;
            for(int i=0;i<Text.Length;i++) {
                if(x<(Edges[i]+Edges[i+1])*.5)
                    return i>0 && Char.IsLowSurrogate(Text[i])?i-1:i;
            }
            return Text.Length;
        }
        static int Nearest(List<PdfRun> runs,Point p,bool strict) {
            int hit=-1;
            double best=strict ? .008*.008 : Double.MaxValue;
            for(int i=0;i<runs.Count;i++) {
                var b=runs[i].Box;
                double dx=Math.Max(0,Math.Max(b.Left-p.X,p.X-b.Right));
                double dy=Math.Max(0,Math.Max(b.Top-p.Y,p.Y-b.Bottom));
                double d=dx*dx+dy*dy*3;
                if(d<best) {hit=i;best=d;}
                if(d==0) break;
            }
            return hit;
        }
        static bool Word(char c) {return Char.IsLetterOrDigit(c) || c=='-' || c=='\'' || c=='’' || c=='_';}
        internal static string Select(List<PdfRun> runs,Point start,Point end,bool word,List<Rect> boxes) {
            if(runs==null || runs.Count==0) return "";
            int a=Nearest(runs,start,true);
            if(a<0) return "";
            int b=word?a:Nearest(runs,end,false);
            int from=runs[a].Caret(start.X),to=runs[b].Caret(end.X);
            if(word) {
                var line=runs[a];
                var s=line.Text;
                if(s.Length==0) return "";
                if(line.Edges==null) { from=0;to=s.Length; }
                else {
                    if(from>0 && start.X<line.Edges[from]) from--;
                    from=Math.Min(s.Length-1,from);
                    if(from>0 && Char.IsLowSurrogate(s[from])) from--;
                    to=from+(Char.IsSurrogatePair(s,from)?2:1);
                    if(Word(s[from])) {
                        while(from>0 && Word(s[from-1])) from--;
                        while(to<s.Length && Word(s[to])) to++;
                    }
                }
            }
            if(a>b || (a==b && from>to)) {
                int t=a;a=b;b=t; t=from;from=to;to=t;
            }
            var result=new StringBuilder();
            for(int i=a;i<=b;i++) {
                var run=runs[i];
                int left=i==a?from:0,right=i==b?to:run.Text.Length;
                while(left<right && Char.IsWhiteSpace(run.Text[left])) left++;
                while(right>left && Char.IsWhiteSpace(run.Text[right-1])) right--;
                if(left>=right) continue;
                var box=run.Box;
                if(run.Edges!=null)
                    box=new Rect(new Point(run.Edges[left],box.Top),new Point(run.Edges[right],box.Bottom));
                boxes.Add(box);
                PdfSource.AppendLine(result,run.Text.Substring(left,right-left));
                if(result.Length>TextRules.Limit) break;
            }
            return result.ToString();
        }
    }

    // Serialized by Reading.Page. The view owns its list, while the
    // immutable glyph runs may be shared. Bound dense and long documents
    // by both page count and approximate total character/edge storage.
    internal sealed class PdfHitCache {
        sealed class Layer {
            internal int Index,Cost;
            internal PdfRun[] Runs;
        }
        const int Budget=120000;
        int used;
        readonly LinkedList<Layer> recent=new LinkedList<Layer>();
        internal bool Visit(int index,List<PdfRun> layer) {
            for(var item=recent.First;item!=null;item=item.Next) {
                if(item.Value.Index!=index) continue;
                recent.Remove(item); recent.AddFirst(item);
                layer.AddRange(item.Value.Runs);
                return true;
            }
            return false;
        }
        // Called only after a miss or first extraction.
        internal void Add(int index,List<PdfRun> runs) {
            if(runs==null || runs.Count>1600) return;
            int cost=0;
            foreach(var run in runs) {
                cost+=run.Text.Length+32;
                if(cost>Budget/3) return;
            }
            while(recent.Count>=6 || used+cost>Budget) {
                used-=recent.Last.Value.Cost;
                recent.RemoveLast();
            }
            recent.AddFirst(new Layer {Index=index,Cost=cost,Runs=runs.ToArray()});
            used+=cost;
        }
        internal void Clear() {recent.Clear();used=0;}
    }

    internal sealed partial class DocumentReader {
        internal Action<string,System.Drawing.Point> TranslateSelection;
        internal Action ConfigureSelection;
        internal string SelectedContext;
        internal string CurrentId {get {return book==null?"":book.Identity;}}
        Button selectionIcon;
        Canvas selectionLayer;
        string selected;
        PdfSheet selectedSheet;
        void InitSelection(Action settings) {
            InitMarks();
            selectionIcon=Btn("TranslateSelection");
            selectionLayer=Find<Canvas>("SelectionLayer");
            Find<Image>("SelectionLogo").Source=UI.Mark;
            selectionIcon.Click+=delegate {
                if(paused || String.IsNullOrEmpty(selected)) return;
                var source=selected;
                SelectedContext="";
                if(choice!=null && choice.Text!=null && choice.Text.Length>source.Length) {
                    int a=Math.Max(0,choice.Start-180);
                    int b=Math.Min(choice.Text.Length,choice.Start+choice.Length+180);
                    SelectedContext=choice.Text.Substring(a,b-a);
                }
                var point=selectionIcon.PointToScreen(new Point(14,14));
                ClearSelection();
                if(!selectionOptions.Ready) { (ConfigureSelection??settings)(); return; }
                if(TranslateSelection!=null)
                    TranslateSelection(source,new System.Drawing.Point((int)point.X,(int)point.Y));
            };
            Window.PreviewMouseDown+=delegate { if(!selectionIcon.IsMouseOver && !Btn("Marker").IsMouseOver && !Btn("LinkMark").IsMouseOver) ClearSelection(); };
            Window.Deactivated+=delegate { ClearSelection(); };
            Window.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape || e.Key==Key.Tab || e.Key==Key.Left || e.Key==Key.Right ||
                    e.Key==Key.Up || e.Key==Key.Down || e.Key==Key.Home || e.Key==Key.End) ClearSelection();
            };
            selectionLayer.SizeChanged+=delegate { ClearSelection(); };
            foreach(var pane in new[]{original,scroll}) pane.ScrollChanged+=(s,e)=>{
                if(e.OriginalSource==s && e.VerticalChange!=0) ClearSelection();
            };
            // Read only the focused, read-only paragraph in the document.
            // The global listener continues to ignore this process.
            scroll.AddHandler(Mouse.MouseUpEvent,new MouseButtonEventHandler((s,e)=>{
                var box=Keyboard.FocusedElement as TextBoxBase;
                if(e.ChangedButton==MouseButton.Left && box!=null && box.IsMouseOver) OfferText(box,e.GetPosition(selectionLayer));
            }),true);
            scroll.AddHandler(Keyboard.KeyUpEvent,new KeyEventHandler((s,e)=>{
                if((Keyboard.Modifiers&ModifierKeys.Shift)==0 && !(e.Key==Key.A && Keyboard.Modifiers==ModifierKeys.Control)) return;
                var box=Keyboard.FocusedElement as TextBoxBase;
                if(box==null || !scroll.IsAncestorOf(box)) return;
                var plain=box as TextBox;
                var rich=box as RichTextBox;
                var rect=plain!=null?plain.GetRectFromCharacterIndex(plain.CaretIndex):
                    rich!=null?rich.CaretPosition.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward):Rect.Empty;
                if(!rect.IsEmpty) OfferText(box,box.TranslatePoint(rect.BottomRight,selectionLayer));
            }),true);
        }
        internal void OfferText(TextBoxBase box,Point point) {
            if(box==null || !box.IsReadOnly || !(box.DataContext is Passage) || !scroll.IsAncestorOf(box)) return;
            var plain=box as TextBox;
            var rich=box as RichTextBox;
            var row=(Passage)box.DataContext;
            string value=plain!=null?plain.SelectedText:rich!=null?rich.Selection.Text:null;
            OfferSelection(value,point);
            if(selected==null) return;
            bool right=box.Name=="Output" || (box.Name=="ParagraphText" && row.Done) || (row.HasFigure && row.ShowingCaptionTranslation);
            int offset=plain!=null?plain.SelectionStart:new TextRange(rich.Document.ContentStart,rich.Selection.Start).Text.Replace("\r\n","\n").Length;
            OfferMark(row,right,offset,value.Replace("\r\n","\n"));
        }
        void OfferSelection(string value,Point point) {
            choice=null; selected=null;
            Btn("Marker").Visibility=Btn("LinkMark").Visibility=selectionIcon.Visibility=Visibility.Collapsed;
            if(paused || loading!=null || String.IsNullOrWhiteSpace(value)) return;
            try { selected=TextRules.Validate(value.Trim(),options); }
            catch(Problem ex) { ClearSelection(); Note(ex.Message); return; }
            double maxX=selectionLayer.ActualWidth-32,maxY=selectionLayer.ActualHeight-32;
            Canvas.SetLeft(selectionIcon,Math.Max(2,Math.Min(maxX,point.X+9>maxX?point.X-38:point.X+9)));
            Canvas.SetTop(selectionIcon,Math.Max(2,Math.Min(maxY,point.Y<43?point.Y+12:point.Y-42)));
            selectionIcon.Visibility=Visibility.Visible;
        }
        void ClearSelection() {
            selected=null; choice=null;
            Btn("Marker").Visibility=Btn("LinkMark").Visibility=Visibility.Collapsed;
            selectionIcon.Visibility=Visibility.Collapsed;
            if(selectedSheet!=null) selectedSheet.ClearRange();
            selectedSheet=null;
        }
        internal sealed partial class PdfSheet {
            internal List<PdfRun> Runs;
            readonly List<Border> range=new List<Border>();
            Point start;
            bool doubleClick,drag;
            Point Relative(Point point) {
                return new Point(point.X/Math.Max(1,Overlay.ActualWidth),point.Y/Math.Max(1,Overlay.ActualHeight));
            }
            internal void ClearRange() {
                foreach(var part in range) Overlay.Children.Remove(part);
                range.Clear();
            }
            string DrawRange(Point end) {
                var boxes=new List<Rect>();
                string value=PdfRun.Select(Runs,Relative(start),Relative(end),doubleClick,boxes);
                if(value.Length>TextRules.Limit) { ClearRange(); return value; }
                while(range.Count>boxes.Count) {
                    Overlay.Children.Remove(range[range.Count-1]);
                    range.RemoveAt(range.Count-1);
                }
                for(int i=0;i<boxes.Count;i++) {
                    if(i==range.Count) {
                        var mark=new Border {Background=Brushes.Orange,Opacity=.45,IsHitTestVisible=false};
                        range.Add(mark);
                        Overlay.Children.Add(mark);
                    }
                    if(Object.Equals(range[i].Tag,boxes[i])) continue;
                    range[i].Tag=boxes[i];
                    PositionMark(range[i]);
                }
                return value;
            }
            void EnableSelection() {
                Overlay.Background=Brushes.Transparent;
                Overlay.PreviewMouseLeftButtonDown+=(s,e)=>{
                    if(Runs==null || Runs.Count==0 || Paper.Source==null || reader.paused) return;
                    start=e.GetPosition(Overlay);
                    doubleClick=e.ClickCount==2;
                    drag=false;
                    Mouse.Capture(Overlay,CaptureMode.SubTree);
                };
                Overlay.PreviewMouseMove+=(s,e)=>{
                    if(!Overlay.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
                    var end=e.GetPosition(Overlay);
                    if(!drag && (end-start).Length<3) return;
                    drag=true;
                    doubleClick=false;
                    Highlight(null);
                    DrawRange(end);
                };
                Overlay.LostMouseCapture+=delegate { if(reader.selectedSheet!=this) ClearRange(); };
                Overlay.PreviewMouseLeftButtonUp+=(s,e)=>{
                    if(!Overlay.IsMouseCaptured) return;
                    var end=e.GetPosition(Overlay);
                    bool select=doubleClick || drag || (end-start).Length>=3;
                    Overlay.ReleaseMouseCapture();
                    if(!select) return; // A single click still locates the paired paragraph.
                    e.Handled=true;
                    reader.selectedSheet=this;
                    var value=DrawRange(end);
                    reader.OfferSelection(value,e.GetPosition(reader.selectionLayer));
                    OfferPdfMark(value);
                };
            }
        }
    }
}
