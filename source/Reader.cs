using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        internal readonly Window Window=UI.Load("Reader.xaml");
        readonly TranslationClient api;
        readonly ItemsControl pairs;
        readonly TextBox url,page;
        readonly ScrollViewer scroll,original;
        readonly SmoothWheel wheel;
        readonly Button translate,all,stop,view;
        Options options;
        bool paused,facsimile;
        Reading book;
        List<Passage> rows;
        int index;
        CancellationTokenSource loading,translation;
        Passage working;
        T Find<T>(string name) { return (T)Window.FindName(name); }
        Button Btn(string name) { return Find<Button>(name); }
        TextBlock Label(string name) { return Find<TextBlock>(name); }
        static Visibility Visible(bool show) { return show?Visibility.Visible:Visibility.Collapsed; }

        internal DocumentReader(TranslationClient client,Options saved,bool isPaused,Action settings,FavoriteStore store=null) {
            favorites=store??new FavoriteStore();
            history=ReadingHistory.Load(favorites.PreferencesPath);
            api=client;
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width-30);
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height-36);
            pairs=Find<ItemsControl>("Pairs"); url=Find<TextBox>("Url"); page=Find<TextBox>("Page");
            scroll=Find<ScrollViewer>("Scroll"); original=Find<ScrollViewer>("Original");
            wheel=new SmoothWheel(scroll,()=>WheelPane(scroll),MoveFrame);
            view=Btn("View"); translate=Btn("TranslatePage"); all=Btn("TranslateAll"); stop=Btn("Stop");
            InitArticleView();
            InitBrowser();
            InitPdfSync();
            InitSelection(settings);
            InitSplit();
            InitFavorites(); InitHistory(); InitExport();
            Btn("Settings").Click+=delegate { settings(); };
            Btn("Local").Click+=delegate { Pick(); };
            Btn("Pick").Click+=delegate { Pick(); };
            Btn("Online").Click+=delegate { Web(); };
            url.TextChanged+=delegate {
                Label("Placeholder").Visibility=Visible(url.Text.Length==0);
                Btn("Bookmark").Visibility=Visible(CanBookmark);
                if(access.Visibility==Visibility.Visible) { HideAccess(); Note(Hint()); }
            };
            url.KeyDown+=(s,e)=>{ if(e.Key==Key.Enter) { e.Handled=true; Web(); } };
            Btn("Next").Click+=delegate { Go(index+1); };
            Btn("Previous").Click+=delegate { Go(index-1); };
            page.LostKeyboardFocus+=delegate { if(book!=null) page.Text=(index+1).ToString(); };
            page.KeyDown+=(s,e)=>{
                if(e.Key!=Key.Enter || book==null) return;
                e.Handled=true;
                int number;
                if(Int32.TryParse(page.Text,out number) && number>0 && number<=book.Count) {
                    Keyboard.ClearFocus();
                    Go(number-1);
                }
                else { page.Text=(index+1).ToString(); Note("请填写 1 到 "+book.Count+" 之间的页码。"); }
            };
            translate.Click+=delegate { Translate(false,null); };
            all.Click+=delegate { Translate(true,null); };
            stop.Click+=delegate { Cancel(); Update(); Note("已停止"); };
            scroll.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
                var button=e.OriginalSource as Button;
                if(button!=null && button.DataContext is ArticleFigure) { InspectFigure((ArticleFigure)button.DataContext); return; }
                var row=button==null?null:button.DataContext as Passage;
                if(row==null) return;
                if(row.HasFigure && row.Done) { row.ToggleCaption(); return; }
                Translate(false,row);
            }));
            view.Click+=delegate {
                SwitchPdfView(!facsimile);
                if(translation==null && loading==null) Note(Hint());
            };
            Window.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.O && Keyboard.Modifiers==ModifierKeys.Control) { e.Handled=true; Pick(); }
                if(e.Key==Key.L && Keyboard.Modifiers==ModifierKeys.Control) { e.Handled=true; url.Focus(); url.SelectAll(); }
            };
            Window.AllowDrop=true;
            Window.PreviewDragOver+=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effects=DragPath(e)==null?DragDropEffects.None:DragDropEffects.Copy; e.Handled=true;
            };
            Window.PreviewDrop+=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled=true;
                string path=DragPath(e);
                if(path!=null) OpenFile(path);
            };
            Window.Closed+=delegate {
                StopExport(); Cancel(); EndMatching(); FlushFavorite(); EndPdf(); EndArticle(); wheel.Stop(); pdfWheel.Stop();
                if(book!=null) book.Close();
            };
            SetOptions(saved,isPaused);
        }
        internal void Show() {
            if(Window.WindowState==WindowState.Minimized) Window.WindowState=WindowState.Normal;
            Window.Show(); Window.Activate();
        }
        internal void ClearTranslationCache() {
            if(book!=null) book.Memory.Clear();
        }
        internal void SetOptions(Options next,bool isPaused) {
            ClearSelection();
            bool changed=options!=null && (options.Service!=next.Service || options.Model!=next.Model ||
                options.BaseUrl!=next.BaseUrl || options.Direction!=next.Direction || options.DefaultMode!=next.DefaultMode);
            if(changed || isPaused || (options!=null && options.Key!=next.Key)) {
                CancelTranslation(); EndMatching();
                if(changed && book!=null && !book.Shared && book.Bookmark==null) book.Reset();
                else ClearTranslationCache();
            }
            options=next; paused=isPaused;
            string profile=(next.Service==Provider.Custom && next.Key.Length>0?new Uri(next.Root).Host:next.Name)
                +"  ·  "+next.Model+"  ·  "+(next.Direction==0?"中英互译":next.Direction==1?"译成中文":"译成英文")
                +"  ·  "+(next.DefaultMode==TranslationMode.Extended?"意译":"直译");
            var provider=Label("Provider");
            provider.Text=paused?"已暂停":next.Key.Length==0?"尚未设置密钥":profile;
            provider.ToolTip=provider.Text;
            Update();
            Note(changed && book!=null && !book.Shared && book.Bookmark==null?"已切换翻译设置，请重新翻译。":Hint());
        }
        string Hint() {
            if(book==null) return null;
            if(paused) return "翻译已暂停，可在托盘菜单恢复。";
            if(options.Key.Length==0 && IsWeb && reading) return "请在翻译设置中保存 API 密钥。";
            return null;
        }
        const string Scan="未检测到文字，扫描件需先进行 OCR。";
        void Note(string text) {
            var status=Label("Status");
            status.Text=text;
            status.Visibility=Visible(!String.IsNullOrEmpty(text));
        }
        void Update() {
            bool idle=translation==null && loading==null;
            Btn("Browser").IsEnabled=idle;
            bool has=book!=null;
            Find<DockPanel>("DocumentActions").Visibility=Visible((has || loading!=null) && access.Visibility!=Visibility.Visible);
            Find<DockPanel>("OriginalHeader").Visibility=Visible(has);
            Btn("Smaller").Visibility=Btn("Larger").Visibility=Visible(has);
            bool single=has && book.Count==1;
            bool pdf=has && book.Pdf!=null;
            bool pending=rows!=null && rows.Any(p=>p.Translatable && !p.Done);
            Label("TargetLabel").Text=pdf && facsimile && pending && !rows.Any(p=>p.Done) && translation==null?"待翻译":"译文";
            translate.Visibility=Visible(idle); all.Visibility=Visible(idle && !single);
            stop.Visibility=Visible(!idle);
            translate.Content=single?"翻译全文":"翻译本页";
            translate.IsEnabled=idle && pending && !paused;
            if(IsWeb) pairs.Resources["CanTranslateCaption"]=idle && !paused;
            // A neighbouring page can still have untranslated rows when this page is complete.
            textPages.Tag=idle && !paused;
            all.IsEnabled=idle && has && !paused;
            view.Visibility=Visible(pdf);
            sync.Visibility=Visible(pdf && facsimile);
            Btn("Next").IsEnabled=has && loading==null && index+1<book.Count;
            Btn("Previous").IsEnabled=has && loading==null && index>0;
            page.IsEnabled=has && loading==null;
            if(!page.IsKeyboardFocused) page.Text=has?(index+1).ToString():"–";
            Label("Count").Text=has?"/ "+book.Count:"/ –";
            Label("Name").Text=has?book.Title:"";
            Label("Name").ToolTip=has?book.Title:null;
            Find<StackPanel>("Welcome").Visibility=Visible(!has && loading==null && access.Visibility!=Visibility.Visible);
            Label("Empty").Visibility=Visible(has && !pdf && rows.Count==0);
            Label("Empty").Text=Scan;
            Label("Info").Text=!has?"":PdfPending?"读取中…":rows.Count(p=>p.Done)+" / "+rows.Count+" 段已译";
            translate.ToolTip=(pdf && !single?"翻译第 "+(index+1)+" 页":"翻译全文")+"，可能产生 API 费用";
            ArticleControls();
            FavoriteControls();
            Find<CheckBox>("AutoMatch").Visibility=Visible(has);
            Btn("Export").Visibility=Visible(has);
            Btn("Export").IsEnabled=idle && exportJob==null;
            if(translation!=null && working!=null) Label("Name").Text=progressText;
        }
        static string DragPath(DragEventArgs e) {
            var files=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(files==null || files.Length!=1) return null;
            string ext=Path.GetExtension(files[0]);
            return String.Equals(ext,".pdf",StringComparison.OrdinalIgnoreCase) || String.Equals(ext,".qgloss",StringComparison.OrdinalIgnoreCase)?files[0]:null;
        }
        void Pick() {
            var dialog=new Microsoft.Win32.OpenFileDialog {Title="打开文档",Filter="支持的文档 (*.pdf, *.qgloss)|*.pdf;*.qgloss|PDF (*.pdf)|*.pdf|QuickGloss (*.qgloss)|*.qgloss",CheckFileExists=true};
            if(dialog.ShowDialog(Window)==true) OpenFile(dialog.FileName);
        }
        internal void OpenFile(string path) {
            if(String.Equals(Path.GetExtension(path),".qgloss",StringComparison.OrdinalIgnoreCase))
                Load(token=>Task.Run(()=>ReadingFile.Open(path,token),token),0);
            else OpenPdf(path);
        }
        void Web() {
            string input=url.Text.Trim();
            try {
                Uri address=WebSource.Address(input);
                TextRules.CheckSecrets(input,options);
                if(!OpenFavorite(address)) Load(token=>WebSource.Load(input,token),0,address);
            } catch(Problem ex) { Note(ex.Message); url.Focus(); }
        }
        internal void OpenPdf(string path) { Load(token=>Task.Run(()=>PdfSource.Open(path,token),token),0); }
        void Go(int number) {
            if(book==null || number<0 || number>=book.Count || loading!=null) return;
            if(!IsWeb) JumpPdf(number);
            else if(number!=index) Load(null,number);
        }
        void CancelTranslation() {
            if(translation!=null) { translation.Cancel(); translation=null; }
            if(working!=null) { working.Set(); working=null; }
        }
        void Cancel() {
            if(loading!=null) { loading.Cancel(); loading=null; }
            CancelTranslation();
        }
        // Leave the last good document visible if opening a new one fails.
        internal async void Load(Func<CancellationToken,Task<Reading>> open,int number,Uri requested=null) {
            ClearSelection();
            if(open!=null) { StopExport(); HideExport(); Cancel(); HideAccess(); HideChapters(); HideShelf(); EndMatching(); }
            Reading next=null;
            using(var op=new CancellationTokenSource()) {
                loading=op;
                Update();
                Note(open==null?"正在读取第 "+(number+1)+" 页…":"正在读取原文…");
                try {
                    next=open==null?book:await open(op.Token);
                    op.Token.ThrowIfCancellationRequested();
                    var items=await next.Page(number,op.Token);
                    op.Token.ThrowIfCancellationRequested();
                    if(open!=null) {
                        FlushFavorite();
                        if(dirty) throw new Problem("无法保存当前收藏，请检查存储空间后重试。");
                        RestoreMatchingRows(next);
                    }
                    EndPdf();
                    if(open!=null && book!=null) book.Close();
                    EndArticle();
                    book=next; index=number; rows=items;
                    if(open!=null) RepairMarks();
                    pairs.Visibility=Visible(IsWeb);
                    pairs.ItemsSource=IsWeb?rows:null;
                    wheel.Stop(); pdfWheel.Stop(); scroll.ScrollToHome(); original.ScrollToHome();
                    if(!IsWeb) StartPdf();
                    StartArticle(open!=null);
                    if(open!=null && (book.Shared || book.Pdf!=null)) url.Clear();
                    if(open!=null && book.ArticleUrl!=null) url.Text=book.ArticleUrl.AbsoluteUri;
                    Note(Hint());
                    if(open!=null) RememberPage();
                } catch(Exception ex) {
                    if(!op.IsCancellationRequested && requested!=null && ex is WebAccess)
                        ShowAccess(requested,ex.Message);
                    else if(!op.IsCancellationRequested) Note(ex is Problem?ex.Message:
                        next!=null && next.Pdf!=null?"无法解析 PDF 的第 "+(number+1)+" 页，请检查文件。":
                        "无法读取网页，请检查网址、网络或页面编码。");
                } finally {
                    if(open!=null && next!=null && next!=book) next.Close();
                    if(loading==op) { loading=null; Update(); }
                }
            }
        }
        string progressText;
        async void Translate(bool entire,Passage one,bool refreshDone=false) {
            if(book==null || translation!=null || loading!=null || paused) return;
            if(options.Key.Length==0) { Note(Hint()); Btn("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); return; }
            if(IsWeb && reading && (one==null || !one.HasFigure)) SetReading(false,one);
            var source=book;
            if(refreshDone) source.Memory.Clear();
            int first=entire?0:index;
            if(one!=null && !IsWeb) {
                var sheet=sheets.Values.FirstOrDefault(s=>s.Lines!=null && s.Lines.Contains(one));
                if(sheet==null) return;
                first=sheet.Number;
            }
            int end=entire?source.Count:first+1;
            int done=0,empty=0,currentPage=first+1;
            using(var op=new CancellationTokenSource()) {
                translation=op; Note(null); Update();
                try {
                    for(int i=first;i<end;i++) {
                        currentPage=i+1;
                        op.Token.ThrowIfCancellationRequested();
                        var list=await source.Page(i,op.Token);
                        op.Token.ThrowIfCancellationRequested();
                        if(list.Count==0) empty++;
                        var refresh=System.Diagnostics.Stopwatch.StartNew();
                        for(int j=0;j<list.Count;j++) {
                            var row=list[j];
                            if(!row.Translatable || row.Done!=refreshDone || (one!=null && one!=row)) continue;
                            // Refresh in isolation so cancellation, partial streams and errors
                            // never overwrite a completed translation.
                            working=refreshDone?new Passage(j+1,row.Source):row;
                            if(!refreshDone) row.Set("正在翻译…");
                            progressText="翻译中  ·  "+(source.Count==1?"":"第 "+(i+1)+" 页  ·  ")+(j+1)+" / "+list.Count+" 段";
                            Label("Name").Text=progressText;
                            var profile=options;
                            if(one!=null && row.HasFigure) {
                                profile=options.Select(options.Snapshot());
                                profile.Direction=row.ChineseCaption?2:1;
                            }
                            var request=working.Translate(api,profile,op.Token,source.Memory);
                            bool waited=!request.IsCompleted;
                            await request;
                            op.Token.ThrowIfCancellationRequested();
                            if(refreshDone) row.Set(working.Output,true);
                            working=null; done++;
                            ScheduleSave();
                            MatchAfterTranslation(row);
                            // A run of local matches can finish synchronously. Keep Stop
                            // and scrolling responsive without redrawing for every hit.
                            if(waited || refresh.ElapsedMilliseconds>=40) {
                                if(i==index) Update();
                                if(!waited) {
                                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                                    op.Token.ThrowIfCancellationRequested();
                                }
                                refresh.Restart();
                            }
                        }
                    }
                    Note(empty>0?"已跳过 "+empty+" 页无文字内容。":done==0?"没有待翻译的段落。":null);
                } catch(Exception ex) {
                    if(op.IsCancellationRequested) return;
                    string error=ex is Problem?ex.Message:working==null?"无法解析本页。":TranslationClient.Describe(ex);
                    if(working!=null) working.Set(null,false,error);
                    Note("翻译在第 "+currentPage+" 页"+(working==null?"":"第 "+working.Number+" 段")+"中断，已保留完成的段落。"+error);
                } finally {
                    if(translation==op) { working=null; translation=null; FlushFavorite(); Update(); }
                }
            }
        }
    }
}
