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
        System.Windows.Media.Imaging.BitmapSource zoomPage,zoomCrop;
        void FitFigure(System.Windows.Media.Imaging.BitmapSource picture) {
            zoomed.Source=picture;
            double ratio=(double)picture.PixelWidth/picture.PixelHeight;
            zoomed.Width=Math.Max(100,Math.Min(zoomScroll.ActualWidth-4,(zoomScroll.ActualHeight-4)*ratio));
            zoomScroll.ScrollToHome();
        }
        ScrollViewer zoomScroll;
        void InitArticleView() {
            zoom=Find<Border>("Zoom");
            zoomed=Find<Image>("Zoomed");
            zoomScroll=Find<ScrollViewer>("ZoomScroll");
            Btn("WebView").Click+=delegate { SetReading(!reading,null); };
            Btn("Origin").Click+=delegate {
                if(!IsWeb || book.ArticleUrl==null) return;
                if(WebSource.ScienceLink(book.ArticleUrl)) {
                    ShowAccess(book.ArticleUrl,null);
                    return;
                }
                try {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(book.ArticleUrl.AbsoluteUri){ UseShellExecute=true });
                } catch { Note("无法启动默认浏览器，请复制上方网址打开。"); }
            };
            contents=Find<Border>("ContentsCard");
            Btn("Chapters").Click+=delegate {
                if(contents.Visibility==Visibility.Visible) HideChapters();
                else ShowChapters(!book.Outline.Any(r=>r.Heading));
            };
            Btn("HeadingsTab").Click+=delegate { ShowChapters(false); };
            Btn("FiguresTab").Click+=delegate { ShowChapters(true); };
            Window.PreviewMouseDown+=delegate {
                if(!contents.IsMouseOver && !Btn("Chapters").IsMouseOver) HideChapters();
            };
            Window.Deactivated+=delegate { HideChapters(); };
            Window.SizeChanged+=delegate { AlignChapters(); };
            Window.PreviewKeyDown+=(s,e)=>{
                if(contents.Visibility!=Visibility.Visible) return;
                if(e.Key==Key.Escape) { HideChapters(); Btn("Chapters").Focus(); e.Handled=true; }
                else if(e.Key==Key.Down || e.Key==Key.Up) {
                    var list=Find<StackPanel>("ContentsList");
                    if(list.Children.Count==0) return;
                    int i=list.Children.IndexOf(Keyboard.FocusedElement as UIElement);
                    int next=(i<0?0:i+(e.Key==Key.Down?1:-1)+list.Children.Count)%list.Children.Count;
                    list.Children[next].Focus();
                    e.Handled=true;
                }
            };
            Btn("ZoomIn").Click+=delegate { Scale(1.3); };
            Btn("ZoomOut").Click+=delegate { Scale(1/1.3); };
            Btn("ZoomPage").Click+=delegate {
                if(zoomPage==null || zoomCrop==null) return;
                bool original=zoomed.Source!=zoomPage;
                FitFigure(original?zoomPage:zoomCrop);
                Btn("ZoomPage").Content=original?(string)Btn("ZoomPage").Tag:"查看整页";
            };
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
            Btn("Chapters").Visibility=Visible(web && book.Outline.Any());
            Btn("Chapters").IsEnabled=loading==null;
            var origin=Btn("Origin");
            origin.Visibility=Visible(web && book.ArticleUrl!=null);
            bool science=web && book.ArticleUrl!=null && WebSource.ScienceLink(book.ArticleUrl);
            origin.IsEnabled=!science || (loading==null && translation==null);
            origin.ToolTip=science?"打开 Science 原文，选择是否使用内置浏览器的登录信息":"在默认浏览器中打开原文，包括参考文献和补充资料";
            Find<StackPanel>("Pager").Visibility=Visible(book!=null && (!web || book.Count>1));
            Find<DockPanel>("TranslationHeader").Visibility=Visible(book!=null && !single);
            Grid.SetColumnSpan(Find<DockPanel>("OriginalHeader"),single?2:1);
            divider.Visibility=Visible(book!=null && !single); Grid.SetRowSpan(divider,web || !facsimile?1:2);
            Label("SourceLabel").Text=single?"原文阅读":"原文";
            if(!web) return;
            int count=rows.Count(r=>r.HasFigure && !r.FormulaImage && !r.Figure.TableVisual && !(r.Figure.Label??"").StartsWith("公式 "));
            int tables=rows.Count(r=>r.HasFigure && r.Figure.TableVisual);
            string info=rows.Count(r=>r.Done && r.InArticle)+" / "+rows.Count(r=>r.InArticle)+" 段已译";
            if(count!=0) info+="   ·   "+count+" 张插图";
            if(tables!=0) info+="   ·   "+tables+" 张表";
            Label("Info").Text=info;
            Label("Name").Text=book.Bookmark!=null?book.Bookmark.Title:book.ArticleUrl==null?book.Title:book.ArticleUrl.Host;
        }
        // A long equation-heavy introduction must not consume the
        // entire first batch of illustration slots. Keep the original
        // total budget and fill any spare positions in document order.
        internal static ArticleFigure[] InitialPictures(System.Collections.Generic.IEnumerable<Passage> rows) {
            var art=rows.Where(r=>r.HasFigure && !r.HasTable && r.Figure.Url!=null && r.Figure.Picture==null)
                .Select(r=>r.Figure).ToArray();
            var chosen=art.Where(f=>!f.InlineEquation).Take(12)
                .Concat(art.Where(f=>f.InlineEquation).Take(8)).Concat(art).Distinct().Take(20).ToArray();
            foreach(var f in art) if(!f.Loading && !chosen.Contains(f) && (f.Message??"").StartsWith("正在加载"))
                f.Set(null,f.InlineEquation?"点击加载公式":"点击加载图片");
            return chosen;
        }
        void StartArticle(bool fresh) {
            if(IsWeb && fresh) reading=(!book.Shared && book.Bookmark==null) || !book.AllRows.Any(r=>r.Done && !r.HasFigure);
            ApplyColumns();
            if(!IsWeb) { pairs.MaxWidth=Double.PositiveInfinity; return; }
            pairs.Tag=reading?"reading":"bilingual";
            pairs.MaxWidth=reading?884:Double.PositiveInfinity;
            ArticleControls();
            pictures=new CancellationTokenSource();
            foreach(var fig in InitialPictures(rows))
                LoadPicture(fig);
        }
        void EndArticle() {
            HideChapters();
            EndDrag();
            CloseFigure();
            if(pictures!=null) { pictures.Cancel(); pictures.Dispose(); pictures=null; }
        }
        async void LoadPicture(ArticleFigure fig) {
            if(fig.Url==null || fig.Loading || fig.Picture!=null || pictures==null) return;
            var token=pictures.Token;
            fig.Loading=true;
            fig.Set(null,fig.InlineEquation?"正在加载公式…":"正在加载图片…");
            try {
                var picture=await Task.Run(()=>WebSource.LoadFigure(fig,token),token);
                if(!token.IsCancellationRequested) fig.Set(picture,null);
            } catch(Exception) {
                if(!token.IsCancellationRequested) fig.Set(null,fig.InlineEquation?"公式图片加载失败，点击重试":"图片加载失败，点击重试\n也可在「浏览器导入」中等图片显示后导入正文");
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
        Border contents;
        void AlignChapters() {
            if(contents.Visibility!=Visibility.Visible) return;
            double x=Btn("Chapters").TranslatePoint(new Point(),(UIElement)contents.Parent).X;
            contents.Margin=new Thickness(Math.Max(0,x),0,0,0);
        }
        void HideChapters() {
            if(contents.Visibility!=Visibility.Visible) return;
            contents.Visibility=Visibility.Collapsed;
            Find<StackPanel>("ContentsList").Children.Clear();
        }
        void ContentsTab(string name,string label,int count,bool current) {
            var button=Btn(name);
            button.Content=label+"  "+count;
            button.IsEnabled=count>0;
            button.Foreground=current?Brushes.SaddleBrown:Brushes.DimGray;
            button.Background=current?Brushes.White:Brushes.Transparent;
        }
        void ShowChapters(bool figures) {
            wheel.Stop();
            var list=Find<StackPanel>("ContentsList");
            list.Children.Clear();
            var outline=book.Outline.ToList();
            ContentsTab("HeadingsTab","目录",outline.Count(r=>r.Heading),!figures);
            ContentsTab("FiguresTab",outline.Any(r=>r.HasFigure && r.Figure.TableVisual)?"图表":"插图",outline.Count(r=>r.HasFigure),figures);
            var items=outline.Where(r=>figures?r.HasFigure:r.Heading).ToArray();
            var active=items.LastOrDefault(r=>Container(r)!=null && Container(r).TranslatePoint(new Point(),scroll).Y<=12);
            Button selected=null;
            foreach(var row in items) {
                string title=figures?row.Figure.Label:row.Level==1?"回到标题":row.Source;
                string detail=figures?row.Source.Split('\n')[0]:"";
                var line=new DockPanel();
                if(figures && detail.Length>0) line.Children.Add(new TextBlock {Text=title,Foreground=Brushes.SaddleBrown,
                    Margin=new Thickness(0,0,12,0),FontWeight=FontWeights.SemiBold});
                bool nested=row.Level>2;
                line.Children.Add(new TextBlock {Text=detail.Length>0?detail:title,TextTrimming=TextTrimming.CharacterEllipsis,
                    Margin=new Thickness(nested?16:0,0,0,0),FontSize=nested || figures?13:14,
                    FontWeight=nested || figures?FontWeights.Normal:FontWeights.SemiBold});
                var item=new Button {Content=line, ToolTip=new TextBlock { Text=detail.Length>0?title+"  "+detail:title,
                    MaxWidth=380,TextWrapping=TextWrapping.Wrap }};
                System.Windows.Automation.AutomationProperties.SetName(item,title+" "+detail);
                if(row==active) { item.Tag="active"; selected=item; }
                item.Click+=delegate {
                    HideChapters(); Btn("Chapters").Focus();
                    int number=book.PageOf(row);
                    if(number<0 || loading!=null) return;
                    if(number!=index) {
                        // Article pages are already in memory. Wait until WPF
                        // creates the destination containers before positioning.
                        var source=book;
                        Go(number);
                        Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                            if(source==book && number==index) ScrollToArticleRow(row);
                        }));
                    } else ScrollToArticleRow(row);
                };
                list.Children.Add(item);
            }
            contents.Visibility=Visibility.Visible;
            AlignChapters();
            var viewer=Find<ScrollViewer>("ContentsScroll");
            viewer.UpdateLayout();
            viewer.ScrollToVerticalOffset(selected==null?0:Math.Max(0,selected.TranslatePoint(new Point(),list).Y-viewer.ViewportHeight*.35));
        }
        void ScrollToArticleRow(Passage row) {
            pairs.UpdateLayout();
            var target=Container(row);
            if(target==null) return;
            wheel.Stop();
            scroll.ScrollToVerticalOffset(target.TranslatePoint(new Point(),pairs).Y);
        }
        async void InspectFigure(ArticleFigure figure) {
            if(figure.Picture==null) {
                if(!figure.Crop.IsEmpty) {
                    foreach(var sheet in sheets.Values)
                        if(sheet.Lines!=null && sheet.Lines.Any(r=>r.Figure==figure)) sheet.RetryImage();
                } else LoadPicture(figure);
                return;
            }
            CloseFigure();
            wheel.Stop();
            zoomed.Source=figure.Picture;
            string hint=figure.Label+"     ·     Ctrl + 滚轮缩放";
            Label("FigureName").Text=hint;
            zoom.Visibility=Visibility.Visible;
            zoom.UpdateLayout();
            if(!figure.Crop.IsEmpty) {
                var sheet=sheets.Values.FirstOrDefault(s=>s.Lines!=null && s.Lines.Any(r=>r.Figure==figure));
                if(sheet!=null) zoomPage=sheet.Paper.Source as System.Windows.Media.Imaging.BitmapSource;
                if(zoomPage!=null) {
                    detailSource=book.Pdf;
                    detailIndex=sheet.Number;
                    detailFigure=figure;
                    zoomCrop=figure.Picture;
                    Btn("ZoomPage").Tag=figure.IsTable?"返回表格":"返回插图";
                    Btn("ZoomPage").Content="查看整页";
                    Btn("ZoomPage").Visibility=Visibility.Visible;
                }
            }
            FitFigure(figure.Picture);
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
        PdfSource detailSource;
        ArticleFigure detailFigure;
        int detailIndex;
        async void SharpenPdf() {
            var source=detailSource;
            var figure=detailFigure;
            if(source==null || figure==null || detail!=null || zoomPage==null || zoomCrop==null) return;
            int index=detailIndex;
            detailSource=null; detailFigure=null;
            string hint=Label("FigureName").Text;
            using(var fetch=new CancellationTokenSource()) {
                detail=fetch;
                var stop=fetch.Token;
                Label("FigureName").Text=hint+"     ·     正在加载高清图…";
                try {
                    var view=await Task.Run(()=>{
                        var page=source.PageImage(index,stop,true);
                        stop.ThrowIfCancellationRequested();
                        return new {page,crop=PdfSource.CropFigure(page,figure)};
                    },stop);
                    // The user may have switched between page and crop
                    // during decoding. Keep their current view and zoom.
                    if(detail!=fetch) return;
                    if(view.crop!=null && view.page.PixelWidth>zoomPage.PixelWidth) {
                        bool pageView=zoomed.Source==zoomPage;
                        zoomPage=view.page; zoomCrop=view.crop;
                        zoomed.Source=pageView?zoomPage:zoomCrop;
                        Label("FigureName").Text=hint;
                    } else Label("FigureName").Text=hint+"     ·     当前为预览图";
                } catch(Exception) {
                    if(detail==fetch) Label("FigureName").Text=hint+"     ·     当前为预览图";
                } finally { if(detail==fetch) detail=null; }
            }
        }
        void Scale(double factor) {
            double old=zoomed.Width;
            if(factor>1 && detailSource!=null) SharpenPdf();
            zoomed.Width=Math.Max(150,Math.Min(5000,old*factor));
            double k=zoomed.Width/old;
            zoomScroll.ScrollToHorizontalOffset((zoomScroll.HorizontalOffset+zoomScroll.ViewportWidth/2)*k-zoomScroll.ViewportWidth/2);
            zoomScroll.ScrollToVerticalOffset((zoomScroll.VerticalOffset+zoomScroll.ViewportHeight/2)*k-zoomScroll.ViewportHeight/2);
        }
        void CloseFigure() {
            if(detail!=null) { detail.Cancel(); detail=null; }
            zoom.Visibility=Visibility.Collapsed;
            zoomed.Source=null;
            zoomCrop=zoomPage=null;
            detailFigure=null; detailSource=null;
            Btn("ZoomPage").Visibility=Visibility.Collapsed;
        }
    }
}
