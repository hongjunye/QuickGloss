using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        // All visuals and outstanding work belong to a single resident PDF page.
        internal sealed partial class PdfSheet {
            readonly DocumentReader reader;
            readonly CancellationTokenSource stop=new CancellationTokenSource();
            readonly Grid card=new Grid {Background=Brushes.White};
            readonly StackPanel text=new StackPanel();
            readonly TranslateTransform slide=new TranslateTransform();
            readonly TextBlock progress,empty;
            readonly Dictionary<Passage,List<Border>> marks=new Dictionary<Passage,List<Border>>();
            readonly List<Point> anchors=new List<Point>();
            internal readonly Image Paper=new Image {Stretch=Stretch.Fill};
            internal readonly Canvas Overlay=new Canvas();
            internal readonly ItemsControl Items=new ItemsControl();
            internal readonly int Number;
            internal List<Passage> Lines;
            readonly double separator;
            bool rendering,removed;
            Passage highlighted;

            static TextBlock Notice(string message) {
                return new TextBlock {Text=message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(24),
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                    Foreground=Brushes.DimGray,FontSize=13};
            }
            internal PdfSheet(DocumentReader host,int number) {
                reader=host; Number=number;
                separator=number==0?0:26;
                string waiting="正在读取第 "+(number+1)+" 页…";
                progress=Notice(waiting); empty=Notice(waiting);
                card.RenderTransform=slide;
                card.Children.Add(progress); card.Children.Add(Paper); card.Children.Add(Overlay);
                EnableSelection();
                Overlay.SizeChanged+=delegate { PositionMarks(); };
                if(number>0) {
                    var label=new TextBlock {Text="第 "+(number+1)+" 页",HorizontalAlignment=HorizontalAlignment.Center,
                        VerticalAlignment=VerticalAlignment.Center,FontSize=12,Foreground=new SolidColorBrush(Color.FromRgb(128,103,82))};
                    text.Children.Add(new Border {Height=separator,Background=new SolidColorBrush(Color.FromRgb(248,244,239)),Child=label});
                }
                text.Children.Add(empty); text.Children.Add(Items);
                Items.SizeChanged+=delegate { if(!removed) reader.QueuePdfLayout(); };
                Items.MouseMove+=(s,e)=>{
                    var element=e.OriginalSource as FrameworkElement;
                    var content=e.OriginalSource as FrameworkContentElement;
                    Highlight(element!=null?element.DataContext as Passage:content!=null?content.DataContext as Passage:null);
                };
                Items.MouseLeave+=delegate { Highlight(null); };
                reader.pages.Children.Add(card);
                reader.textPages.Children.Add(text);
                ChangeView();
            }
            internal void Load() {
                ReadText();
                if(reader.facsimile) ReadImage();
            }
            internal void ChangeView() {
                if(!reader.facsimile) {
                    for(int i=0;i<Items.Items.Count;i++) {
                        var item=Items.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
                        if(item!=null) item.ClearValue(FrameworkElement.MarginProperty);
                    }
                }
                Items.ItemTemplate=(DataTemplate)reader.Window.FindResource(reader.facsimile?"PdfPage":"PdfPair");
                Items.Tag=reader.facsimile?"facsimile":"paired";
                if(reader.facsimile && Lines!=null) ReadImage();
            }
            internal void Release() {
                Highlight(null);
                if(reader.selectedSheet==this) reader.ClearSelection();
                if(Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
                removed=true;
                stop.Cancel(); stop.Dispose();
                reader.pages.Children.Remove(card);
                reader.textPages.Children.Remove(text);
                Items.ItemsSource=null;
                if(Lines!=null) foreach(var row in Lines) if(row.HasFigure) row.Figure.Set(null,"正在载入原图…");
                Paper.Source=null;
                marks.Clear(); Overlay.Children.Clear();
            }
            async void ReadText() {
                try {
                    var positions=new List<PdfRun>();
                    var list=await reader.book.Page(Number,stop.Token,positions);
                    if(removed) return;
                    ReadingMemory.Restore(reader.book,list,Number,reader.options);
                    Runs=positions;
                    Lines=list;
                    PdfSheet other;
                    if(reader.sheets.TryGetValue(Number-1,out other))
                        PageJoin.Link(other.Lines,Lines,Number);
                    if(reader.sheets.TryGetValue(Number+1,out other))
                        PageJoin.Link(Lines,other.Lines,Number+1);
                    Items.ItemsSource=Lines;
                    foreach(var row in Lines) if(row.HasFigure) { ReadImage(); BindImages(); break; }
                    empty.Visibility=Visible(Lines.Count==0);
                    empty.Text=Scan;
                    foreach(var row in Lines) {
                        if(row.Bounds.IsEmpty) continue;
                        marks.Add(row,new List<Border>());
                        AddMark(row,row.Bounds);
                        if(!row.Continuation.IsEmpty) AddMark(row,row.Continuation);
                    }
                    PositionMarks();
                    PaintMarks();
                } catch(Exception) {
                    if(removed) return;
                    Lines=new List<Passage>();
                    empty.Text="无法提取本页文字，可继续向下阅读。";
                    empty.Visibility=Visibility.Visible;
                }
                if(reader.index==Number) reader.SelectSheet(this);
                reader.QueuePdfLayout();
            }
            void BindImages() {
                var page=Paper.Source as BitmapSource;
                if(page==null || Lines==null || removed) return;
                foreach(var row in Lines) if(row.HasFigure && row.Figure.Picture==null) {
                    var fig=row.Figure;
                    var image=PdfSource.CropFigure(page,fig);
                    fig.Set(image,image==null?"无法显示插图，请查看原版":null);
                }
            }
            internal void RetryImage() { ReadImage(); }
            async void ReadImage() {
                if(rendering || Paper.Source!=null || removed) return;
                rendering=true;
                var pdf=reader.book.Pdf;
                var token=stop.Token;
                try {
                    await reader.renderSlots.WaitAsync(token);
                    try {
                        var image=await Task.Run(()=>pdf.PageImage(Number,token,false),token);
                    if(removed) return;
                        reader.ratios[Number]=(double)image.PixelHeight/image.PixelWidth;
                        Paper.Source=image;
                        BindImages();
                        progress.Visibility=Visibility.Collapsed;
                        reader.QueuePdfLayout();
                    } finally { reader.renderSlots.Release(); }
                } catch(Exception) {
                    if(!removed && Lines!=null) foreach(var row in Lines) if(row.HasFigure)
                        row.Figure.Set(null,"原图加载失败，点击重试");
                    if(!removed) progress.Text="第 "+(Number+1)+" 页原图无法显示。可用「分段对照」阅读文字。";
                } finally { rendering=false; }
            }
            internal double Measure() {
                text.Width=reader.scroll.ViewportWidth;
                double width=Math.Max(1,reader.original.ViewportWidth-20);
                double ratio=reader.ratios[Number];
                card.Width=width;
                card.Height=Math.Max(1,Math.Round(width*(ratio>0?ratio:1.4)));
                if(reader.facsimile && Lines!=null) AlignParagraphs();
                double natural=reader.facsimile?card.Height+20:120;
                if(Lines==null || (Lines.Count!=0 && Items.ActualHeight==0))
                    return Math.Max(reader.heights[Number],natural+separator);
                double body=Lines.Count==0?100:Math.Ceiling(Items.ActualHeight)+12;
                return separator+Math.Max(natural,body);
            }
            internal void Place(double top) {
                Canvas.SetTop(text,top);
                Canvas.SetLeft(card,10);
                Canvas.SetTop(card,top+separator+10);
            }
            void AlignParagraphs() {
                anchors.Clear();
                double end=0,previous=0;
                bool ordered=true;
                for(int i=0;i<Lines.Count;i++) {
                    var item=Items.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
                    if(item==null) continue;
                    var box=Lines[i].Bounds;
                    double y=box.IsEmpty || box.Y<0 || box.Y>=1?0:10+box.Y*card.Height;
                    double gap=Math.Max(0,Math.Round(y-end-8));
                    if(item.Margin.Top!=gap) item.Margin=new Thickness(0,gap,0,0);
                    if(!box.IsEmpty) {
                        double center=y+box.Height*card.Height*.5;
                        if(center<previous-10) ordered=false;
                        previous=center;
                        anchors.Add(new Point(end+gap+item.ActualHeight*.5,center));
                    }
                    end+=gap+item.ActualHeight;
                }
                if(!ordered) anchors.Clear();
            }
            // A long translation gets more reading time. Move the original within
            // its slot, meeting the next page at exactly the same vertical offset.
            internal void Position(double local,double height,double viewport) {
                double natural=card.Height+20;
                double extra=height-separator-natural;
                if(extra<=0 || viewport<=0) { slide.Y=0; return; }
                double offset=local-separator;
                if(natural<=viewport) {
                    slide.Y=Math.Max(0,Math.Min(extra,offset+(viewport-natural)*.5));
                    return;
                }
                double end=height-separator-viewport;
                if(offset<=0 || offset>=end) { slide.Y=offset<=0?0:extra; return; }
                double x=0,y=0;
                foreach(var point in anchors) {
                    double at=point.X-viewport*.5,shift=point.X-point.Y;
                    if(at<=x+5 || at>=end-5 || shift<y || shift>extra ||
                       shift-y>at-x || extra-shift>end-at) continue;
                    if(offset<=at) { slide.Y=y+(shift-y)*(offset-x)/(at-x); return; }
                    x=at; y=shift;
                }
                slide.Y=y+(extra-y)*(offset-x)/(end-x);
            }
            void AddMark(Passage row,Rect box) {
                var mark=new Border {Tag=box,Background=Brushes.Orange,Opacity=0,Cursor=Cursors.IBeam,
                    ToolTip="拖选或双击划词，单击定位第 "+row.Number+" 段"};
                mark.MouseEnter+=delegate { Highlight(row); };
                mark.MouseLeave+=delegate { Highlight(null); };
                mark.MouseLeftButtonUp+=delegate {
                    var element=Items.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
                    if(element==null) return;
                    double start=element.TranslatePoint(new Point(),reader.textPages).Y;
                    var pane=reader.scroll;
                    if(start<pane.VerticalOffset || start+Math.Min(60,element.ActualHeight)>pane.VerticalOffset+pane.ViewportHeight)
                        pane.ScrollToVerticalOffset(Math.Max(0,start-20));
                    element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.4,1,TimeSpan.FromMilliseconds(450)));
                };
                marks[row].Add(mark); Overlay.Children.Add(mark);
            }
            void PositionMarks() {
                foreach(Border mark in Overlay.Children) PositionMark(mark);
            }
            void PositionMark(Border mark) {
                var box=(Rect)mark.Tag;
                Canvas.SetLeft(mark,box.X*Overlay.ActualWidth); Canvas.SetTop(mark,box.Y*Overlay.ActualHeight);
                mark.Width=box.Width*Overlay.ActualWidth;
                mark.Height=box.Height*Overlay.ActualHeight;
            }
            void Highlight(Passage row) {
                if(row==highlighted) return;
                SetHighlight(highlighted,false);
                highlighted=row;
                SetHighlight(row,true);
            }
            void SetHighlight(Passage row,bool active) {
                if(row==null) return;
                PaintHighlight(row,active);
                PdfSheet other;
                if(row.Preceding!=null) {
                    if(reader.sheets.TryGetValue(Number-1,out other)) other.PaintHighlight(row.Preceding.First,active);
                    if(row.Preceding.IsCaption) PaintContinuation(row.Preceding,active);
                }
                if(row.Following!=null && reader.sheets.TryGetValue(Number+1,out other))
                    other.PaintContinuation(row.Following,active);
            }
            void PaintContinuation(PageJoin link,bool active) {
                PaintHighlight(link.Second,active);
                if(link.Extra!=null) foreach(var panel in link.Extra) PaintHighlight(panel,active);
            }
            void PaintHighlight(Passage row,bool active) {
                List<Border> areas;
                if(row==null || !marks.TryGetValue(row,out areas)) return;
                foreach(var mark in areas) mark.Opacity=active ? .26 : 0;
                var target=Items.ItemContainerGenerator.ContainerFromItem(row) as ContentPresenter;
                if(target!=null) target.Tag=active?"linked":null;
            }
        }
    }
}
