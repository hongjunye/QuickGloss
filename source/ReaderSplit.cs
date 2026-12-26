using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        Grid readingArea;
        Thumb divider;
        Border splitGuide;
        readonly TranslateTransform guideOffset=new TranslateTransform();
        readonly DispatcherTimer splitTimer=new DispatcherTimer(DispatcherPriority.Background);
        double split=.5, pendingSplit=.5, initialSplit=.5, font=17;

        void InitSplit() {
            readingArea=Find<Grid>("ReadingArea");
            SetMetric("FigurePreviewHeight",660.0);
            SetMetric("TablePreviewHeight",520.0);
            scroll.SizeChanged+=(s,e)=>{
                if(e.HeightChanged && e.NewSize.Height>0) {
                    SetMetric("FigurePreviewHeight",Math.Min(660.0,Math.Max(152.0,Math.Floor(e.NewSize.Height)-82)));
                    SetMetric("TablePreviewHeight",Math.Min(700.0,Math.Max(150.0,Math.Floor(e.NewSize.Height)-161)));
                }
            };
            divider=Find<Thumb>("Divider");
            splitGuide=Find<Border>("SplitGuide");
            splitGuide.RenderTransform=guideOffset;
            readingArea.SizeChanged+=(s,e)=>{ if(e.WidthChanged) ApplyColumns(); };
            // Article rows have their own hit areas so figures remain clickable
            // across their full width. Ignore scrollbar thumbs in both panes.
            readingArea.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler((s,e)=>{
                if(!IsDivider(e.OriginalSource)) return;
                initialSplit=pendingSplit=split;
                wheel.Stop(); pdfWheel.Stop();
            }));
            readingArea.AddHandler(Thumb.DragDeltaEvent,new DragDeltaEventHandler(DragDivider));
            readingArea.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((s,e)=>{
                if(!IsDivider(e.OriginalSource)) return;
                double final=e.Canceled?initialSplit:pendingSplit;
                EndDrag();
                ResizeReading(final,font);
            }));
            Window.PreviewMouseDoubleClick+=(s,e)=>{
                var hit=e.OriginalSource as FrameworkElement;
                if(e.ChangedButton!=MouseButton.Left || hit==null || (!IsDivider(hit) && !IsDivider(hit.TemplatedParent))) return;
                e.Handled=true;
                ResetSplit();
            };
            divider.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Enter || e.Key==Key.Home) ResetSplit();
                else if(e.Key==Key.Left || e.Key==Key.Right)
                    ResizeReading(SplitAt(readingArea.ColumnDefinitions[0].ActualWidth+(e.Key==Key.Left?-16:16)),font);
                else return;
                e.Handled=true;
            };
            splitTimer.Tick+=delegate {
                splitTimer.Stop();
                ResizeReading(pendingSplit,font);
            };
            Window.Closed+=delegate { EndDrag(); };
            Btn("Smaller").Click+=delegate { ResizeReading(split,Math.Max(13,font-1)); };
            Btn("Larger").Click+=delegate { ResizeReading(split,Math.Min(30,font+1)); };
            ApplyColumns();
        }
        static bool IsDivider(object source) {
            var thumb=source as Thumb;
            return thumb!=null && Object.Equals(thumb.Tag,"split");
        }
        internal void ResetSplit() {
            EndDrag();
            ResizeReading(.5,font);
        }
        void EndDrag() {
            splitTimer.Stop();
            splitGuide.Visibility=Visibility.Collapsed;
        }
        double LimitColumn(double x) {
            double width=readingArea.ActualWidth;
            double min=Math.Min(230,width/2);
            return Math.Max(min,Math.Min(width-min,x));
        }
        double SplitAt(double x) {
            return readingArea.ActualWidth>0?LimitColumn(x)/readingArea.ActualWidth:.5;
        }
        void DragDivider(object sender,DragDeltaEventArgs e) {
            if(!IsDivider(e.OriginalSource) || readingArea.ActualWidth<=0) return;
            var thumb=(Thumb)e.OriginalSource;
            // Thumb reports displacement relative to its current layout, not
            // the previous event. This also works while a reflow is pending.
            double x=thumb.TranslatePoint(new Point(thumb.ActualWidth/2,0),readingArea).X+e.HorizontalChange;
            pendingSplit=SplitAt(x);
            guideOffset.X=Math.Round(pendingSplit*readingArea.ActualWidth);
            splitGuide.Visibility=Visibility.Visible;
            // Keep the guide responsive even on articles with hundreds of text boxes.
            if(IsWeb && rows.Count>60) splitTimer.Stop();
            if(!splitTimer.IsEnabled) {
                splitTimer.Interval=TimeSpan.FromMilliseconds(IsWeb && rows.Count>60?110:42);
                splitTimer.Start();
            }
        }
        void ResizeReading(double fraction,double size) {
            if(book==null || (fraction==split && size==font)) return;
            wheel.Stop(); pdfWheel.Stop(); ClearSelection();
            if(IsWeb) KeepArticlePosition(null);
            else RememberPdfPosition();
            split=fraction; font=size;
            ApplyColumns();
            QueuePdfLayout();
        }
        void SetMetric(string key,object value) {
            if(!Object.Equals(readingArea.Resources[key],value)) readingArea.Resources[key]=value;
        }
        void ApplyColumns() {
            double width=readingArea.ActualWidth;
            bool dual=book!=null && !(IsWeb && reading);
            double left=dual?Math.Round(LimitColumn(width*split)):width/2;
            SetMetric("SourceColumn",dual && width>0?new GridLength(left):new GridLength(1,GridUnitType.Star));
            double change=dual && width>0?(left-width/2)/Math.Max(1,width/2-60):0;
            SetType("Source",1+change);
            SetType("Target",1-change);
            double captionSize=Math.Max(12,(double)readingArea.Resources["TargetFont"]-2);
            SetMetric("CaptionFont",captionSize);
            SetMetric("CaptionLeading",Math.Round(captionSize*1.55));
        }
        void SetType(string side,double relativeWidth) {
            // Wrapped paragraph height is roughly proportional to font size
            // squared divided by usable line width. Scale leading with it.
            double scale=Math.Max(.76,Math.Min(1.32,Math.Sqrt(Math.Max(0,relativeWidth))));
            double size=Math.Max(12,Math.Round(font*scale*2)/2);
            SetMetric(side+"Font",size);
            SetMetric(side+"Leading",Math.Round(size*1.52));
            SetMetric(side+"Title",Math.Round(size*25/17,1));
            SetMetric(side+"Heading",Math.Round(size*21/17,1));
        }
    }
}
