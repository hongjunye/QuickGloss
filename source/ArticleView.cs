using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        bool reading;
        CancellationTokenSource pictures;
        CancellationTokenSource detail;
        bool IsWeb { get { return book!=null && book.Pdf==null; } }
        Border zoom;
        Image zoomed;
        ScrollViewer zoomScroll;
        void InitArticleView() {
            zoom=Find<Border>("Zoom");
            zoomed=Find<Image>("Zoomed");
            zoomScroll=Find<ScrollViewer>("ZoomScroll");
            Btn("WebView").Click+=delegate { SetReading(!reading,null); };
            Btn("Origin").Click+=delegate {
                if(!IsWeb || book.ArticleUrl==null) return;
                try {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(book.ArticleUrl.AbsoluteUri){ UseShellExecute=true });
                } catch { Note("无法启动默认浏览器，请复制上方网址打开。"); }
            };
            Btn("Chapters").Click+=delegate { ShowChapters(); };
            Btn("ZoomIn").Click+=delegate { Scale(1.3); };
            Btn("ZoomOut").Click+=delegate { Scale(1/1.3); };
            Btn("CloseZoom").Click+=delegate { CloseFigure(); };
            Window.PreviewKeyDown+=(s,e)=>{
                if(zoom.Visibility==Visibility.Visible && e.Key==Key.Escape) { e.Handled=true; CloseFigure(); }
            };
            zoomScroll.PreviewMouseWheel+=(s,e)=>{
                if((Keyboard.Modifiers & ModifierKeys.Control)==0) return;
                e.Handled=true; Scale(e.Delta>0?1.2:1/1.2);
            };
        }
        void ArticleControls() {
            bool web=IsWeb;
            bool single=web && reading;
            Btn("WebView").Visibility=Visible(web);
            Btn("WebView").Content=single?"双语对照":"原文阅读";
            Btn("Chapters").Visibility=Visible(web && rows.Any(r=>r.Heading || r.Figure!=null));
            Btn("Origin").Visibility=Visible(web && book.ArticleUrl!=null);
            Find<StackPanel>("Pager").Visibility=Visible(book!=null && (!web || book.Count>1));
            Find<DockPanel>("TranslationHeader").Visibility=Visible(book!=null && !single);
            Grid.SetColumnSpan(Find<DockPanel>("OriginalHeader"),single?2:1);
            divider.Visibility=Visible(book!=null && !single); Grid.SetRowSpan(divider,web?1:2);
            Label("SourceLabel").Text=single?"原文阅读":"原文";
            if(!web) return;
            int count=rows.Count(r=>r.Figure!=null);
            string info=rows.Count(r=>r.Done)+" / "+rows.Count(r=>r.Translatable)+" 段已译";
            if(count!=0) info+="   ·   "+count+" 张插图";
            Label("Info").Text=info;
            Label("Name").Text=book.ArticleUrl==null?book.Title:book.ArticleUrl.Host;
        }
        void StartArticle(bool fresh) {
            if(IsWeb && fresh) reading=true;
            ApplyColumns();
            if(!IsWeb) { pairs.MaxWidth=Double.PositiveInfinity; return; }
            pairs.Tag=reading?"reading":"bilingual";
            pairs.MaxWidth=reading?884:Double.PositiveInfinity;
            ArticleControls();
            pictures=new CancellationTokenSource();
            foreach(var fig in rows.Where(r=>r.Figure!=null).Select(r=>r.Figure).Take(20))
                LoadPicture(fig);
        }
        void EndArticle() {
            EndDrag();
            CloseFigure();
            if(pictures!=null) { pictures.Cancel(); pictures.Dispose(); pictures=null; }
        }
        async void LoadPicture(ArticleFigure fig) {
            if(fig.Loading || fig.Picture!=null || pictures==null) return;
            var token=pictures.Token;
            fig.Loading=true;
            fig.Set(null,"正在加载图片…");
            try {
                var picture=await Task.Run(()=>WebSource.LoadImage(fig.Url,token),token);
                if(!token.IsCancellationRequested) fig.Set(picture,null);
            } catch(Exception) {
                if(!token.IsCancellationRequested) fig.Set(null,"图片加载失败，点击重试\n也可在「浏览器导入」中等图片显示后导入正文");
            } finally { fig.Loading=false; }
        }
        FrameworkElement Container(Passage row) {
            return pairs.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
        }
        void KeepArticlePosition(Passage anchor) {
            if(anchor==null && scroll.VerticalOffset<=0) return;
            if(anchor==null) anchor=rows.FirstOrDefault(row=>{
                var element=Container(row);
                return element!=null && element.TranslatePoint(new Point(),scroll).Y+element.ActualHeight>5;
            });
            var target=anchor==null?null:Container(anchor);
            if(target==null) return;
            double offset=target.TranslatePoint(new Point(),scroll).Y;
            double ratio=offset<0?offset/Math.Max(1,target.ActualHeight):0;
            var current=rows;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                if(rows!=current || !pairs.IsAncestorOf(target)) return;
                double top=target.TranslatePoint(new Point(),pairs).Y;
                scroll.ScrollToVerticalOffset(Math.Max(0,top-(ratio<0?ratio*target.ActualHeight:offset)));
            }));
        }
        void SetReading(bool single,Passage anchor) {
            if(!IsWeb) return;
            KeepArticlePosition(anchor);
            wheel.Stop();
            EndDrag();
            reading=single;
            pairs.Tag=single?"reading":"bilingual";
            pairs.MaxWidth=single?884:Double.PositiveInfinity;
            ApplyColumns();
            ArticleControls();
        }
        void ShowChapters() {
            var menu=new ContextMenu { PlacementTarget=Btn("Chapters"),Placement=PlacementMode.Bottom,
                MaxHeight=Math.Min(560,Window.ActualHeight*.65), FontFamily=Window.FontFamily,FontSize=14 };
            foreach(var row in rows.Where(r=>r.Heading || r.Figure!=null)) {
                string title=row.Figure==null?row.Source:row.Figure.Label;
                if(row.Level==1) title="回到标题";
                var item=new MenuItem { ToolTip=title,Header=new TextBlock { Text=title,MaxWidth=445,
                    TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(row.Level==3 || row.Figure!=null?16:0,4,4,4),
                    Foreground=row.Figure!=null?Brushes.SaddleBrown:Brushes.Black,
                    FontWeight=row.Level==2?FontWeights.SemiBold:FontWeights.Normal }};
                item.Click+=delegate {
                    var target=Container(row);
                    if(target==null) return;
                    wheel.Stop();
                    scroll.ScrollToVerticalOffset(target.TranslatePoint(new Point(),pairs).Y);
                };
                menu.Items.Add(item);
            }
            menu.IsOpen=true;
        }
        async void InspectFigure(ArticleFigure figure) {
            if(figure.Picture==null) { LoadPicture(figure); return; }
            CloseFigure();
            wheel.Stop();
            zoomed.Source=figure.Picture;
            string hint=figure.Label+"     ·     Ctrl + 滚轮缩放";
            Label("FigureName").Text=hint;
            zoom.Visibility=Visibility.Visible;
            zoom.UpdateLayout();
            double ratio=(double)figure.Picture.PixelWidth/figure.Picture.PixelHeight;
            zoomed.Width=Math.Max(100,Math.Min(zoomScroll.ActualWidth-4,(zoomScroll.ActualHeight-4)*ratio));
            zoomScroll.ScrollToHome();
            Btn("CloseZoom").Focus();
            Uri large=figure.FullSize;
            if(large==null) return;
            using(var fetch=new CancellationTokenSource()) {
                detail=fetch;
                Label("FigureName").Text=hint+"     ·     正在加载高清图…";
                try {
                    var image=await Task.Run(()=>WebSource.LoadImage(large,fetch.Token),fetch.Token);
                    if(detail!=fetch) return;
                    zoomed.Source=image;
                    Label("FigureName").Text=hint+"     ·     "+image.PixelWidth+" × "+image.PixelHeight;
                } catch(Exception) {
                    if(detail==fetch) Label("FigureName").Text=hint+"     ·     当前为网页预览图";
                } finally { if(detail==fetch) detail=null; }
            }
        }
        void Scale(double factor) {
            double old=zoomed.Width;
            zoomed.Width=Math.Max(150,Math.Min(5000,old*factor));
            double k=zoomed.Width/old;
            zoomScroll.ScrollToHorizontalOffset((zoomScroll.HorizontalOffset+zoomScroll.ViewportWidth/2)*k-zoomScroll.ViewportWidth/2);
            zoomScroll.ScrollToVerticalOffset((zoomScroll.VerticalOffset+zoomScroll.ViewportHeight/2)*k-zoomScroll.ViewportHeight/2);
        }
        void CloseFigure() {
            if(detail!=null) { detail.Cancel(); detail=null; }
            zoom.Visibility=Visibility.Collapsed;
            zoomed.Source=null;
        }
    }
}
