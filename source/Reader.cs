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
        Options options,selectionOptions;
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

        internal DocumentReader(TranslationClient client,Options saved,bool isPaused,Action settings,FavoriteStore store=null,
                                BrowserSession session=null) {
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
            InitBrowser(session);
            InitPdfSync();
            InitSelection(settings); InitTerminology(); InitJoin();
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
            Btn("ReadTable").Click+=delegate {OpenTable(null);};
            Btn("ReadingTier").Click+=delegate {ChooseTier(Btn("ReadingTier"),null);};
            translate.Click+=delegate { Translate(false,null); };
            all.Click+=delegate { Translate(true,null); };
            stop.Click+=delegate { Cancel(); Update(); Note("已停止"); };
            scroll.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
                var button=e.OriginalSource as Button;
                if(button!=null && button.DataContext is ArticleFigure) { InspectFigure((ArticleFigure)button.DataContext); return; }
                var row=button==null?null:button.DataContext as Passage;
                if(row==null) return;
                if((string)button.Tag=="ReadEarlier" || (string)button.Tag=="ReadNext") {
                    ShowJoin(button,(string)button.Tag=="ReadEarlier"?row.Preceding:row.Following);
                    return;
                }
                if((string)button.Tag=="ImageGrid" || (string)button.Tag=="FullGrid") {OpenTable(row);return;}
                if(row.HasFigure && row.Done && (string)button.Tag=="Caption") {row.ToggleCaption();return;}
                if(row.Done) {ChooseTier(button,row);return;}
                Translate(false,row);
            }));
            scroll.AddHandler(UIElement.PreviewMouseRightButtonUpEvent,new MouseButtonEventHandler((s,e)=>{
                var node=e.OriginalSource as DependencyObject;
                while(node is System.Windows.Media.Visual && node!=scroll && !(node is Button)) node=System.Windows.Media.VisualTreeHelper.GetParent(node);
                var button=node as Button;
                var row=button==null?null:button.DataContext as Passage;
                if(row==null || ((string)button.Tag!="Translate" && (string)button.Tag!="Caption")) return;
                e.Handled=true;
                ChooseTier(button,row);
            }),true);
            view.Click+=delegate {
                SwitchPdfView(!facsimile);
                if(translation==null && loading==null) Note(Hint());
            };
            Window.PreviewKeyDown+=(s,e)=>{
                if(joined!=null) return;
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
                ReadingMemory.Remember(book,index,options);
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
        internal void SetOptions(Options saved,bool isPaused) {
            selectionOptions=saved;
            ApplyReaderProfile(saved.Resolve(Scene.Reading),isPaused);
        }
        void ApplyReaderProfile(Options next,bool isPaused) {
            ClearSelection();
            bool changed=options!=null && (options.Local.AllowFastDocuments!=next.Local.AllowFastDocuments || options.Local.Private!=next.Local.Private || options.CacheId!=next.CacheId || options.Service!=next.Service || options.Model!=next.Model ||
                options.BaseUrl!=next.BaseUrl || options.Direction!=next.Direction || options.DefaultMode!=next.DefaultMode);
            if(changed || isPaused || (options!=null && options.Key!=next.Key)) {
                CancelTranslation(); EndMatching();
                ClearTranslationCache();
            }
            // Local matching must not silently become a paid service on a tier change.
            if(options==null || options.Cloud!=next.Cloud || options.Service!=next.Service || options.BaseUrl!=next.BaseUrl || options.PlanId!=next.PlanId)
                Find<CheckBox>("AutoMatch").IsChecked=false;
            options=next; paused=isPaused;
            if(options.Local.Private) browserSession.End();
            if(accessAddress!=null) UpdateBrowserChoices();
            string profile=next.Engine+"  ·  "+(next.Direction==0?"自动识别":next.Direction==1?"英译中":"中译英")
                +"  ·  "+(next.DefaultMode==TranslationMode.Auto?"按文体自动":next.DefaultMode==TranslationMode.Extended?"自然意译":"直译");
            var switcher=Btn("ReadingTier");
            switcher.Content=Catalog.TierName(next.Local.Tier)+" ⌄";
            switcher.ToolTip="只更改当前文章的翻译模型，默认设置不变。\n"+profile+
                (next.Cloud?next.Subscription?"\n原文发送给 OpenAI，使用 ChatGPT 订阅额度或点数。":"\n将发送原文给云端服务，可能产生 API 费用。":next.Local.Tier==Tier.Fast?"\n"+PreferencesData.FastWarning:
                " ");
            all.ToolTip=next.Cloud?next.Subscription?"使用 ChatGPT 订阅翻译待译段落。":"用云端翻译所有待译段落，可能产生 API 费用。":
                next.Local.Tier==Tier.Fast?PreferencesData.FastWarning:"只在本机翻译所有待译段落。";
            activeProfile=paused?"已暂停":!next.Ready?next.Subscription?"请登录 ChatGPT":"尚未设置密钥":profile;
            Label("MatchPrivacy").Text=next.Cloud?next.Subscription?"优先在本机配对。无法确定时会发送本段原文和译文，使用订阅额度。":"优先在本机配对。无法确定时会发送本段原文和译文，可能产生额外费用。":
                "仅在本机匹配数字、术语和已配对词组。可手动连接其余标记。";
            Find<CheckBox>("AutoMatch").ToolTip=Label("MatchPrivacy").Text;
            Btn("RefreshTranslations").ToolTip=next.Cloud?next.Subscription?"使用 ChatGPT 订阅重译已有内容。收藏会自动保存。":"用当前服务重译已有标题和正文，可能产生 API 费用。收藏会自动保存。":"用当前模型重译已有标题和正文。收藏会自动保存。";
            Update();
            Note(changed && book!=null && !book.Shared && book.Bookmark==null?"已切换翻译设置，原译文保留。可按需重译。":Hint());
        }
        string Hint() {
            if(book==null) return null;
            if(paused) return "翻译已暂停，可在托盘菜单恢复。";
            if(options.Local.Tier==Tier.Fast) return PreferencesData.FastWarning;
            if(options.Local.Tier==Tier.Balanced && !Catalog.Ready("hy3")) return "均衡档首次使用需安装本地模型。点击翻译查看组件大小，确认后再安装。";
            if(book.OldCache) return "已有译文来自其他设置，可按需重译。";
            if(!options.Ready && IsWeb && reading) return options.Subscription?"请在云端设置中登录 ChatGPT。":"请在翻译设置中保存 API 密钥。";
            return null;
        }
        const string Scan="未检测到文字。可点击「识表」框选图片表格。";
        void Note(string text) {
            var status=Label("Status");
            status.Text=text;
            status.Visibility=Visible(!String.IsNullOrEmpty(text));
        }
        string activeProfile;
        void ShowProfile() {
            var label=Label("Provider");
            label.Text=activeProfile;
            label.ToolTip=activeProfile;
            if(paused || translation!=null || book==null || book.Bookmark==null || rows==null) return;
            var saved=rows.Where(r=>r.Done && r.InArticle).Select(r=>r.TranslatedBy).Distinct().Take(2).ToArray();
            if(saved.Length==0 || (saved.Length==1 && saved[0]==options.Engine)) return;
            var previous=saved.Length>1?"多种模型":saved[0]??"旧版未记录模型";
            label.Text="已保存 · "+previous;
            label.ToolTip=label.Text+"\n当前设置 · "+activeProfile+"\n点击 ↻ 可用当前设置重译。";
        }
        void Update() {
            ShowProfile();
            bool idle=translation==null && loading==null;
            Btn("Browser").IsEnabled=idle;
            bool has=book!=null;
            Find<DockPanel>("DocumentActions").Visibility=Visible((has || loading!=null) && access.Visibility!=Visibility.Visible);
            Find<DockPanel>("OriginalHeader").Visibility=Visible(has);
            Btn("Smaller").Visibility=Btn("Larger").Visibility=Visible(has);
            bool single=has && book.Count==1;
            bool pdf=has && book.Pdf!=null;
            bool pending=rows!=null && rows.Any(p=>p.InArticle && !p.Done);
            Label("TargetLabel").Text=pdf && facsimile && pending && !rows.Any(p=>p.Done) && translation==null?"待翻译":"译文";
            Btn("ReadingTier").Visibility=Visible(idle);
            Btn("ReadingTier").IsEnabled=idle && has && !paused;
            translate.Visibility=Visible(idle); all.Visibility=Visible(idle && !single);
            stop.Visibility=Visible(!idle);
            translate.Content=single?"翻译全文":"翻译本页";
            translate.IsEnabled=idle && pending && !paused;
            if(IsWeb) pairs.Resources["CanTranslateCaption"]=idle && !paused;
            if(pdf) textPages.Resources["CanTranslateCaption"]=idle && !paused;
            // A neighbouring page can still have untranslated rows when this page is complete.
            textPages.Tag=idle && !paused;
            all.IsEnabled=idle && has && !paused;
            Btn("ReadTable").Visibility=Visible(pdf);
            Btn("ReadTable").IsEnabled=idle && !paused;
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
            int readable=rows==null?0:rows.Count(p=>p.InArticle);
            Label("Info").Text=!has?"":PdfPending?"读取中…":readable==0 && rows!=null && rows.Any(p=>p.HasFigure)?
                rows.First(p=>p.HasFigure).Figure.Label:rows.Count(p=>p.Done && p.InArticle)+" / "+readable+" 段已译";
            translate.ToolTip=(pdf && !single?"翻译第 "+(index+1)+" 页":"翻译全文")+(options.Cloud?options.Subscription?"，使用 ChatGPT 订阅额度":"，可能产生 API 费用":"  ·  本地 CPU");
            all.ToolTip=options.Cloud?options.Subscription?"将全文交给 OpenAI，使用 ChatGPT 订阅额度或点数":"将全文交给当前翻译服务商，可能产生 API 费用":"在本地翻译全文";
            Btn("Terms").IsEnabled=has && idle;
            Btn("ClearBookCache").IsEnabled=has && idle;
            ArticleControls();
            if(IsWeb && translation!=null && refreshTotal>0)
                Label("Info").Text="已更新 "+refreshCount+" / "+refreshTotal+" 段";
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
                if(OpenFavorite(address)) return;
                // An anonymous HTTP 200 can be just the abstract. Open Science
                // in the browser that can complete the publisher's sign-in.
                if(WebSource.ScienceLink(address)) {
                    Cancel(); HideShelf(); HideChapters(); HideExport();
                    ShowAccess(address,null);
                    return;
                }
                Load(token=>WebSource.Load(input,token),0,address);
            } catch(Problem ex) { Note(ex.Message); url.Focus(); }
        }
        internal void OpenPdf(string path) { Load(token=>Task.Run(()=>PdfSource.Open(path,token),token),0); }
        void Go(int number) {
            if(book==null || number<0 || number>=book.Count || loading!=null) return;
            if(!IsWeb) JumpPdf(number);
            else if(number!=index) Load(null,number);
        }
        void CancelTranslation() {
            ReleaseJoin();
            HaltAhead();
            if(translation!=null) { translation.Cancel(); translation=null; }
            if(working!=null) { if(!working.Done) working.Set(); working=null; }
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
                    if(open!=null) {
                        if(ReadingMemory.Enabled) next.Identity=await Task.Run(()=>ReadingMemory.Identify(next),op.Token);
                        if(!next.Shared && next.Pdf!=null && !options.Local.Private && number==0)
                            number=Math.Min(next.Count-1,ReadingMemory.Position(next.Identity));
                    }
                    var items=await next.Page(number,op.Token);
                    op.Token.ThrowIfCancellationRequested();
                    if(open!=null) {
                        FlushFavorite();
                        if(dirty) throw new Problem("无法保存当前收藏，请检查存储空间后重试。");
                        RestoreMatchingRows(next);
                        ReadingMemory.Remember(book,index,options);
                        if(book!=null && !SceneChoice.From(options,options.Local.Tier).Same(selectionOptions.Choice(Scene.Reading)))
                            ApplyReaderProfile(selectionOptions.Resolve(Scene.Reading),paused);
                    }
                    ReadingMemory.Restore(next,items,number,options);
                    EndPdf();
                    if(open!=null && book!=null) book.Close();
                    EndArticle();
                    book=next; index=number; rows=items;
                    if(open!=null && next.ImportedTerms!=null && next.ImportedTerms.Count!=0 &&
                   Panels.Confirm(Window,"这份文件附带 "+next.ImportedTerms.Count+" 条词条。加入用户词典后，划词和所有文档都会使用它们。已有词条将跳过。","导入用户词典","导入"))
                        Lexicon.Change(next.ImportedTerms,false);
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
        int refreshCount,refreshTotal;
        internal Func<SceneChoice,bool> RememberModel;
        internal void UpdateDefaults(Options saved,bool replace,bool? pauseState=null) {
        if(replace || options==null || !saved.Local.AllowsDocument(options.Local.Tier)) {SetOptions(saved,pauseState??paused);return;}
            selectionOptions=saved;
            var c=SceneChoice.From(options,options.Local.Tier);
            ApplyReaderProfile(saved.Resolve(Scene.Reading,c),pauseState??paused);
        }
        void ChooseTier(Button button,Passage row) {
            if(book==null || translation!=null || loading!=null || paused) return;
            var source=book;
            var menu=new ContextMenu {PlacementTarget=button};
            Action<SceneChoice> use=pick=>{
                if(source!=book || paused || translation!=null || !options.Local.AllowsDocument(pick.Tier)) return;
                var target=selectionOptions.Resolve(Scene.Reading,pick);
                if(pick.Paid && !Panels.ConfirmPaid(Window,target,row==null?"当前阅读文档的后续翻译":"本段翻译")) return;
                if(source!=book || paused || translation!=null) return;
                if(row==null) {
                    ApplyReaderProfile(target,false);
                    Note(Hint()??"本篇使用 "+pick.Label+"，已有译文保留。");
                } else Translate(false,row,row.Done,pick.Tier,pick);
            };
            foreach(var tier in options.Local.DocumentTiers.Where(t=>t!=Tier.Cloud)) {
                var pick=SceneChoice.From(options,tier);
                var entry=new MenuItem{Header=pick.Label,IsChecked=row==null && tier==options.Local.Tier};
                if(tier==Tier.Fast) {entry.Header+="（全文不推荐）";entry.ToolTip=PreferencesData.FastWarning;}
                entry.Click+=delegate {use(pick);};
                menu.Items.Add(entry);
            }
            Panels.SceneMenu(menu,options,Scene.Reading,use,row!=null || RememberModel==null?null:new Action(()=>{
                if(RememberModel(SceneChoice.From(options,options.Local.Tier))) Note("已设为对照阅读默认模型。");
            }));
            var settings=new MenuItem {Header="配置阅读模型…"};
            settings.Click+=delegate {Btn("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
            menu.Items.Add(settings);
            Panels.OpenMenu(menu);
        }
        // Only the leading paragraph streams into a live row. Other requests
        // use detached copies so Stop, refresh and switching documents cannot
        // leave a partial answer on screen.
        sealed class ReadingRequest {
            internal Passage Row,Draft;
            internal Options Profile;
            internal string Vocabulary,Answer;
            internal Exception Failure;
            internal async Task Run(TranslationClient api,CancellationToken token,PassageMemory memory,Action<ReadingRequest> commit) {
                Failure=null;
                Vocabulary=Profile.Local.Fingerprint();
                try {Answer=await Draft.TranslateOutput(api,Profile,token,memory);}
                catch(Exception error) {Failure=error;return;}
                if(!token.IsCancellationRequested) commit(this);
            }
        }
        async void Translate(bool entire,Passage one,bool refreshDone=false,Tier? temporary=null,SceneChoice overrideModel=null) {
            if(book==null || translation!=null || loading!=null || paused || joined!=null) return;
            var tier=temporary??options.Local.Tier;
            if(!options.Local.AllowsDocument(tier)) {Note("文档已禁用极速翻译，请选择均衡或云端。");return;}
            var selectedProfile=overrideModel==null?options.ForDocument(tier):selectionOptions.Resolve(Scene.Reading,overrideModel);
            bool temporaryUsed=false;
            if(!selectedProfile.Cloud && !Catalog.Ready(selectedProfile.Local.Active)) {
                var origin=book;
                var current=options;
                if(!Panels.Ensure(Window,selectedProfile.Local.Active)) {Note("本地组件就绪后可继续翻译。");return;}
                if(origin!=book || current!=options || translation!=null || loading!=null || paused) return;
            }
            if(!selectedProfile.Ready) {Note("请在设置中配置云端翻译。");Btn("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;}
            if(IsWeb && reading && (one==null || !one.HasFigure)) SetReading(false,one);
            HaltAhead();
            var source=book;
            bool finished=false;
            if(refreshDone && one==null) source.Memory.Clear();
            int first=entire?0:index;
            if(one!=null && !IsWeb) {
                var sheet=sheets.Values.FirstOrDefault(s=>s.Lines!=null && s.Lines.Contains(one));
                if(sheet==null) return;
                first=sheet.Number;
            }
            int end=entire?source.Count:first+1;
            int done=0,empty=0,currentPage=first+1;
            using(var op=new CancellationTokenSource()) {
                refreshCount=0;
                refreshTotal=refreshDone && one==null && IsWeb?source.AllRows.Count(r=>r.InArticle && r.Done):0;
                translation=op; Note(null); Update();
                try {
                    for(int i=first;i<end;i++) {
                        currentPage=i+1;
                        op.Token.ThrowIfCancellationRequested();
                        var list=await source.Page(i,op.Token);
                        op.Token.ThrowIfCancellationRequested();
                        ReadingMemory.Restore(source,list,i,selectedProfile);
                        if(list.Count==0) empty++;
                        var refresh=System.Diagnostics.Stopwatch.StartNew();
                        var order=InReadingOrder(list);
                        if(refreshDone && IsWeb) order=order.OrderByDescending(n=>list[n].Level==1);
                        var indices=order.Where(j=>(one==null?list[j].InArticle:list[j]==one && list[j].Translatable) &&
                            list[j].Done==refreshDone).ToArray();
                        for(int pos=0;pos<indices.Length;) {
                            op.Token.ThrowIfCancellationRequested();
                            // Verify the first request before opening a small window.
                            // Keep long, multi-request paragraphs and tables serial.
                            int width=one==null && done>0 && indices.Length>=4?api.DocumentWidth(selectedProfile):1;
                            int head=indices[pos];
                            var pending=new List<ReadingRequest>(width);
                            while(pos<indices.Length && pending.Count<width) {
                                int j=indices[pos];
                                var row=list[j];
                                if(pending.Count>0 && (row.Source.Length>TextRules.Limit ||
                                    pending.Any(r=>r.Row.Source.Trim()==row.Source.Trim()))) break;
                                var profile=selectedProfile.Select(selectedProfile.Snapshot());
                                profile.ForceEngine=temporary.HasValue;
                                profile.Biomedical=TranslationStyle.BiomedicalNeighborhood(list,j);
                                profile.Document=source.Identity;
                                if(one!=null && row.HasFigure) profile.Direction=row.ChineseCaption?2:1;
                                var draft=refreshDone || pending.Count>0?row.TranslationCopy(j+1):row;
                                pending.Add(new ReadingRequest{Row=row,Draft=draft,Profile=profile});
                                pos++;
                                if(row.Source.Length>TextRules.Limit) break;
                            }
                            // Never let a later row slip past a rejected input.
                            if(pending.Count>1) foreach(var part in pending) {
                                working=refreshDone?part.Draft:part.Row;
                                TextRules.CheckSecrets(part.Row.Source,part.Profile);
                            }
                            working=pending[0].Draft;
                            if(!refreshDone) working.Set("正在翻译…");
                            progressText=refreshTotal>0?"重译中  ·  第 "+(done+1)+" / "+refreshTotal+" 段":(refreshDone?"重译中  ·  ":"翻译中  ·  ")+(source.Count==1?"":"第 "+(i+1)+" 页  ·  ")+(head+1)+" / "+list.Count+" 段";
                            Label("Name").Text=progressText;
                            bool waited=false;
                            while(pending.Count>0) {
                                var cache=new ReadingMemory.Writes();
                                // All continuations run on the reader dispatcher. A fast
                                // result becomes visible immediately in its original row.
                                Action<ReadingRequest> commit=result=>{
                                    var row=result.Row;
                                    var profile=result.Profile;
                                    row.TranslatedBy=profile.Engine;
                                    if(refreshDone) refreshCount++;
                                    if(!source.Shared) {
                                        // Store a caption under the direction the user saw.
                                        if(one!=null && row.HasFigure && selectedProfile.Direction==0) profile.Direction=0;
                                        cache.Add(source.Identity,profile,row,result.Answer,result.Vocabulary);
                                    }
                                    // Set raises PropertyChanged synchronously. Stop or Close
                                    // at that point must also flush this last visible answer.
                                    row.Set(result.Answer,true);
                                    done++;
                                    if(op.IsCancellationRequested) return;
                                    ScheduleSave();
                                    if(!temporaryUsed && profile.Service==options.Service && profile.PlanId==options.PlanId && profile.Cloud==options.Cloud)
                                        MatchAfterTranslation(row);
                                };
                                using(op.Token.Register(cache.Flush)) {
                                    var request=Task.WhenAll(pending.Select(p=>p.Run(api,op.Token,temporary.HasValue?null:source.Memory,commit)));
                                    waited|=!request.IsCompleted;
                                    try {await request;}
                                    finally {cache.Flush();}
                                }
                                op.Token.ThrowIfCancellationRequested();
                                pending.RemoveAll(p=>p.Failure==null);
                                if(pending.Count==0) break;
                                var failed=pending[0];
                                working=refreshDone?failed.Draft:failed.Row;
                                if(pending.Any(p=>!PlanAccess.Limited(p.Profile,p.Failure)))
                                    throw pending.First(p=>!PlanAccess.Limited(p.Profile,p.Failure)).Failure;
                                var switchTo=Panels.OnLimit(Window,failed.Profile,Scene.Reading,
                                    one!=null?"本段翻译":entire?"本篇剩余段落":"本页剩余段落");
                                op.Token.ThrowIfCancellationRequested();
                                if(switchTo==null || source!=book) throw failed.Failure;
                                selectedProfile=selectedProfile.Resolve(Scene.Reading,switchTo);
                                foreach(var retry in pending) retry.Profile=retry.Profile.Resolve(Scene.Reading,switchTo);
                                temporaryUsed=true;
                                working.Set("正在使用 "+switchTo.Label+" 重试…");
                            }
                            working=null;
                            if(refresh.ElapsedMilliseconds>=40) {
                                if(i==index) Update();
                                if(!waited) {
                                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                                    op.Token.ThrowIfCancellationRequested();
                                }
                                refresh.Restart();
                            }
                        }
                    }
                    finished=true;
                    if(refreshDone && entire) source.OldCache=false;
                    Note(empty>0?"已跳过 "+empty+" 页无文字内容。":done==0?"没有待翻译的段落。":null);
                } catch(Exception ex) {
                    if(op.IsCancellationRequested) return;
                    string error=ex is Problem?ex.Message:working==null?"无法解析本页。":TranslationClient.Describe(ex);
                    if(working!=null) working.Set(null,false,error);
                    Note("翻译在第 "+currentPage+" 页"+(working==null?"":"第 "+working.Number+" 段")+"中断，已保留完成的段落。"+error);
                } finally {
                    if(translation==op) {
                        working=null;translation=null;FlushFavorite();Update();
                        if(finished && refreshDone && done>0 && source.Bookmark!=null && !dirty)
                            Note("已重译 "+done+" 段并保存到收藏。");
                        if(finished && temporaryUsed) Note("本次已使用 "+SceneChoice.From(selectedProfile,selectedProfile.Local.Tier).Label+" 继续，默认模型未修改。");
                        else if(finished && one!=null && temporary.HasValue) Note("已用"+Catalog.TierName(temporary.Value)+"档重译本段，默认档位不变。");
                        if(finished && !temporaryUsed && !entire && !temporary.HasValue && !options.Cloud && source==book && (one!=null || source.Pdf!=null)) {
                            prefetchOn=true;Pretranslate(one,first);
                        }
                    }
                }
            }
        }
    }
}
