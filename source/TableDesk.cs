using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        void OpenTable(Passage selected) {
            if(book==null || loading!=null || translation!=null || paused) return;
            HaltAhead();
            var source=book;
            int pageNumber=index;
            var desk=new TableDesk(api,options,Window,selected!=null && selected.LinkedTable);
            desk.Show(async token=>{
                if(selected!=null && selected.LinkedTable)
                    desk.Display(await source.Combined(selected.Figure.Table,token));
                else if(selected==null) {
                    var pageImage=await Task.Run(()=>source.Pdf.PageImage(pageNumber,token,true),token);
                    desk.ImageReady(pageImage);
                } else {
                    var f=selected.Figure;
                    var image=f.Picture;
                    if(source.Pdf!=null && !f.Crop.IsEmpty) {
                        // A selected figure can belong to a neighbouring
                        // sheet even when the current page number differs.
                        var sheet=sheets.Values.FirstOrDefault(s=>s.Lines!=null && s.Lines.Contains(selected));
                        if(sheet!=null) {
                            int number=sheet.Number;
                            image=await Task.Run(()=>PdfSource.CropFigure(source.Pdf.PageImage(number,token,true),f),token)??image;
                        }
                    }
                    if(image==null && f.Url!=null) image=await WebSource.LoadFigure(f,token);
                    if(image==null) throw new Problem("图片尚未加载，请稍后重试。");
                    desk.ImageReady(image);
                }
            });
        }
    }

    // A transient worksheet: recognition and corrections never replace the
    // source image, document marks, or a saved caption translation.
    internal sealed class TableDesk {
        readonly Window window;
        readonly TranslationClient api;
        readonly Options options;
        readonly TextBlock note=new TextBlock{Margin=new Thickness(8,6,4,8),TextWrapping=TextWrapping.Wrap};
        readonly ScrollViewer sheet=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        readonly Button translate=new Button{Content="逐格翻译",Name="GridTranslate",IsEnabled=false};
        readonly CheckBox enableOcr=new CheckBox{Name="EnableTableOcr",Content="启用本地 OCR",IsChecked=false,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,4,14,4)};
        readonly TextBlock risk=new TextBlock{Name="OcrRisk",Text="OCR 可能误读数字、单位或错配行列。表格数据以原图为准。",
            Foreground=new SolidColorBrush(Color.FromRgb(137,65,16)),Background=new SolidColorBrush(Color.FromRgb(255,239,210)),
            TextWrapping=TextWrapping.Wrap,Padding=new Thickness(9,6,9,6),Visibility=Visibility.Collapsed};
        readonly GridSplitter splitter=new GridSplitter{Height=7,Background=new SolidColorBrush(Color.FromRgb(238,225,212)),
            HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows};
        readonly Button read=new Button{Content="确认识别选区",Name="Recognize",IsEnabled=false};
        readonly Button stop=new Button{Content="停止",Visibility=Visibility.Collapsed};
        readonly ComboBox panels=new ComboBox{Name="GridPanels",Width=138,Margin=new Thickness(4),Visibility=Visibility.Collapsed};
        System.Collections.Generic.List<PdfTable> grids;
        readonly ComboBox language=new ComboBox{Width=126,ItemsSource=new[]{"英文 OCR","中文 OCR"},SelectedIndex=0,Margin=new Thickness(4)};
        readonly Image preview=new Image{Stretch=Stretch.Fill};
        readonly Canvas surface=new Canvas{Background=Brushes.White,Cursor=Cursors.Cross};
        readonly Border box=new Border{BorderThickness=new Thickness(2),BorderBrush=Brushes.DarkOrange,
            Background=new SolidColorBrush(Color.FromArgb(35,255,150,52)),IsHitTestVisible=false};
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly Grid layout=new Grid{Margin=new Thickness(14)};
        CancellationTokenSource operation;
        Rect selection;
        Point? start;
        PdfTable table;
        Passage last;
        string lastSource;
        bool target;
        readonly bool linked;
        internal TableDesk(TranslationClient client,Options prefs,Window owner,bool joined) {
            linked=joined;api=client;options=prefs.Select(prefs.Snapshot());
            window=new Window{Owner=owner,Title=joined?"QuickGloss  ·  跨页整表":"QuickGloss  ·  表格原图",
                Content=layout,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=new SolidColorBrush(Color.FromRgb(252,249,245)),MinWidth=570,MinHeight=410,
                Width=Math.Min(1170,SystemParameters.WorkArea.Width-30),Height=Math.Min(860,SystemParameters.WorkArea.Height-35)};
            Panels.StyleChoice(language);Panels.StyleChoice(panels);
            var bar=new WrapPanel();
            foreach(var b in new[]{read,translate,stop}) {
                b.Margin=new Thickness(4);b.Padding=new Thickness(14,6,14,6);
                b.Background=new SolidColorBrush(Color.FromRgb(255,232,208));
                b.Foreground=new SolidColorBrush(Color.FromRgb(134,62,11));
            }
            if(!joined) {bar.Children.Add(enableOcr);bar.Children.Add(language);bar.Children.Add(read);bar.Children.Add(panels);}
            panels.SelectionChanged+=delegate {
                if(grids==null || panels.SelectedIndex<0) return;
                ShowGrid(grids[panels.SelectedIndex]);
            };
            bar.Children.Add(translate);bar.Children.Add(stop);
            note.Text="正在读取…";
            Add(bar,GridLength.Auto);if(!joined) Add(risk,GridLength.Auto);Add(note,GridLength.Auto);
            if(!joined) {
                surface.Children.Add(preview);surface.Children.Add(box);
                Add(new ScrollViewer{Content=surface,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Auto},new GridLength(1,GridUnitType.Star));
                Add(splitter,GridLength.Auto);
            }
            Add(sheet,new GridLength(joined?1:0,GridUnitType.Star));
            if(!joined) {
                enableOcr.Checked+=delegate{OcrMode();};
                enableOcr.Unchecked+=delegate{OcrMode();};
                OcrMode();
            }
            surface.MouseLeftButtonDown+=(s,e)=>{if(operation!=null || !OcrEnabled) return;start=e.GetPosition(surface);surface.CaptureMouse();};
            surface.MouseMove+=(s,e)=>{if(start.HasValue) Select(new Rect(start.Value,e.GetPosition(surface)));};
            surface.MouseLeftButtonUp+=(s,e)=>{
                if(!start.HasValue) return;
                Select(new Rect(start.Value,e.GetPosition(surface)));start=null;surface.ReleaseMouseCapture();
                if(selection.Width<28 || selection.Height<18) Select(new Rect(0,0,surface.Width,surface.Height));
                note.Text="选区已更新。点击「确认识别选区」读取表格。";
                grids=null;panels.ItemsSource=null;panels.Visibility=Visibility.Collapsed;
                table=null;sheet.Content=null;translate.IsEnabled=false;translate.Content="逐格翻译";SetGridVisibility(false);
            };
            surface.LostMouseCapture+=delegate{start=null;};
            read.Click+=delegate{if(OcrEnabled && preview.Source!=null) Run(Recognize);};
            stop.Click+=delegate{if(operation!=null) operation.Cancel();};
            translate.Click+=delegate{
                if(table==null || (!linked && !OcrEnabled)) return;
                if(target) {Display(table);return;}
                if(!options.Ready) {note.Text="请先在翻译设置中配置当前档位。";return;}
                if(!options.Local.AllowsDocument(options.Local.Tier)) {note.Text="文档已禁用极速翻译。";return;}
                if(!options.Cloud && !Panels.Ensure(window,options.Local.Active)) {note.Text="本地组件就绪后可继续翻译。";return;}
            if(options.Cloud && !Panels.Confirm(window,"将把表格文字发送给 "+options.Name+" 翻译，是否继续？",
                "云端翻译","确认翻译")) return;
                Run(Translate);
            };
        }
        void Add(FrameworkElement item,GridLength size) {
            Grid.SetRow(item,layout.RowDefinitions.Count);layout.RowDefinitions.Add(new RowDefinition{Height=size});
            layout.Children.Add(item);
        }
        void Select(Rect area) {
            area.Intersect(new Rect(0,0,surface.Width,surface.Height));
            if(area.IsEmpty) return;
            box.Visibility=OcrEnabled && (area.Width<surface.Width || area.Height<surface.Height)?Visibility.Visible:Visibility.Collapsed;
            selection=area;Canvas.SetLeft(box,area.Left);Canvas.SetTop(box,area.Top);box.Width=area.Width;box.Height=area.Height;
        }
        bool OcrEnabled { get {return !linked && enableOcr.IsChecked==true;} }
        void SetGridVisibility(bool show) {
            if(linked) return;
            sheet.Visibility=splitter.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            layout.RowDefinitions.Last().Height=new GridLength(show?1:0,GridUnitType.Star);
            if(!show) layout.RowDefinitions[Grid.GetRow(splitter)-1].Height=new GridLength(1,GridUnitType.Star);
        }
        void OcrMode() {
            bool on=OcrEnabled;
            risk.Visibility=language.Visibility=read.Visibility=on?Visibility.Visible:Visibility.Collapsed;
            panels.Visibility=on && grids!=null?Visibility.Visible:Visibility.Collapsed;
            translate.Visibility=on && table!=null?Visibility.Visible:Visibility.Collapsed;
            read.IsEnabled=on && operation==null && preview.Source!=null;
            surface.Cursor=on?Cursors.Cross:Cursors.Arrow;
            box.Visibility=on && (selection.Width<surface.Width || selection.Height<surface.Height)?Visibility.Visible:Visibility.Collapsed;
            SetGridVisibility(on && table!=null);
            if(preview.Source!=null) note.Text=!on?"原图预览":table==null?
                "可拖动框选一张表，单击恢复全图。确认后仅在本机识别。":"原图与识别结果可上下对照。";
        }
        internal void ImageReady(BitmapSource bmp) {
            if(lifetime.IsCancellationRequested) return;
            preview.Source=bmp;
            preview.Width=surface.Width=Math.Max(380,window.ActualWidth-66);
            preview.Height=surface.Height=surface.Width*bmp.PixelHeight/bmp.PixelWidth;
            Select(new Rect(0,0,surface.Width,surface.Height));
            OcrMode();
        }
        async Task Recognize(CancellationToken token) {
            if(!OcrEnabled) return;
            var area=new Rect(selection.X/surface.Width,selection.Y/surface.Height,selection.Width/surface.Width,selection.Height/surface.Height);
            var bmp=PdfSource.CropFigure((BitmapSource)preview.Source,area);
            bool chinese=language.SelectedIndex==1;
            note.Text="正在本机识别文字与行列…";
            var result=await Task.Run(async ()=>{
                var t=await TableOcr.Recognize(bmp,token,chinese);
                return t.Grids("");
            },token);
            token.ThrowIfCancellationRequested();
            grids=null;panels.ItemsSource=null;panels.Visibility=Visibility.Collapsed;
            if(result.Count==1) ShowGrid(result[0]);
            else {
                grids=result;
                panels.ItemsSource=grids.Select((g,i)=>"子表 ("+(char)('a'+i)+")  "+(g==null?"待核对":g.Rows+" × "+g.Widths.Length)).ToList();
                panels.Visibility=Visibility.Visible;panels.SelectedIndex=0;
            }
        }
        void ShowGrid(PdfTable grid) {
            last=null;lastSource=null;target=false;
            if(grid!=null) {Display(grid);return;}
            sheet.Content=null;table=null;translate.IsEnabled=false;translate.Content="逐格翻译";SetGridVisibility(false);
            note.Text="没有找到稳定的行列。请只框选一张表，或切换识别语言。";
        }
        internal void Display(PdfTable grid) {
            if(lifetime.IsCancellationRequested) return;
            target=false;table=grid;
            var row=new Passage(1,grid.Text){Figure=new ArticleFigure{Table=grid}};
            sheet.Content=new TableCells{Editable=!linked,DataContext=row,Value=row.Source};
            SetGridVisibility(true);
            translate.Visibility=Visibility.Visible;
            translate.Content="逐格翻译";translate.IsEnabled=operation==null;
            note.Text=grid.Rows+" 行  ×  "+grid.Widths.Length+" 列    "+(linked?grid.Title+
                "    已补全 "+grid.JoinedCells+" 个跨页单元格":(grid.Cells.Any(c=>c.Uncertain)?"浅黄色为 OCR 存疑项。":"")+"点击可修改，关闭后不保存。");
        }
        async Task Translate(CancellationToken token) {
            string source=table.Text;
            if(last==null || lastSource!=source) {
                var row=new Passage(1,source){Figure=new ArticleFigure{Table=table}};
                row.PropertyChanged+=delegate {if(!token.IsCancellationRequested && row.Running) note.Text=row.Output;};
                var profile=options.Select(options.Snapshot());
                if(profile.Direction==0) profile.Direction=row.ChineseCaption?2:1;
                var memory=new PassageMemory();
                for(;;) {
                    try {
                        await row.Translate(api,profile,token,memory);
                        break;
                    } catch(Exception failure) {
                        if(token.IsCancellationRequested || !PlanAccess.Limited(profile,failure)) throw;
                        var picked=Panels.OnLimit(window,profile,Scene.Reading,"本次表格翻译");
                        token.ThrowIfCancellationRequested();
                        if(picked==null || lifetime.IsCancellationRequested) throw;
                        profile=profile.Resolve(Scene.Reading,picked);
                    }
                }
                token.ThrowIfCancellationRequested();
                last=row;lastSource=source;
            }
            target=true;sheet.Content=new TableCells{DataContext=last,Value=last.Output};
            note.Text="译文已按原行列显示。";
            translate.Content="查看原文";
        }
        async void Run(Func<CancellationToken,Task> work) {
            if(operation!=null || lifetime.IsCancellationRequested) return;
            using(var op=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) {
                operation=op;enableOcr.IsEnabled=panels.IsEnabled=translate.IsEnabled=read.IsEnabled=language.IsEnabled=sheet.IsEnabled=false;
                stop.Visibility=Visibility.Visible;
                try {await work(op.Token);}
                catch(OperationCanceledException) {note.Text="已停止";}
                catch(Exception ex) {note.Text=ex is Problem?ex.Message:"处理失败。请检查本机识别语言、选区和翻译设置。";}
                finally {
                    operation=null;stop.Visibility=Visibility.Collapsed;sheet.IsEnabled=panels.IsEnabled=language.IsEnabled=true;
                    enableOcr.IsEnabled=preview.Source!=null;read.IsEnabled=OcrEnabled && preview.Source!=null;
                    translate.IsEnabled=table!=null;
                    if(!linked) translate.Visibility=OcrEnabled && table!=null?Visibility.Visible:Visibility.Collapsed;
                }
            }
        }
        internal void Show(Func<CancellationToken,Task> init) {
            window.Loaded+=delegate{Run(init);};
            window.Closed+=delegate{lifetime.Cancel();};
            window.ShowDialog();
        }
    }
}
