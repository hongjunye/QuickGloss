using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace QuickGloss {
    internal static partial class Tests {
        static string ProseText(RichTextBox box) {
            return new TextRange(box.Document.ContentStart,box.Document.ContentEnd).Text.TrimEnd('\r','\n');
        }
        static void SelectPhrase(RichTextBox box,int start,int count) {
            // Existing highlights split a paragraph into multiple WPF runs.
            // UI offsets include run boundaries, while saved offsets do not.
            foreach(var run in ((Paragraph)box.Document.Blocks.FirstBlock).Inlines.Cast<Run>()) {
                if(start+count<=run.Text.Length) {
                    box.Selection.Select(run.ContentStart.GetPositionAtOffset(start),run.ContentStart.GetPositionAtOffset(start+count));
                    return;
                }
                start-=run.Text.Length;
            }
            throw new Exception("Test phrase not in one run");
        }
        static Run MarkedRun(RichTextBox box) {
            return ((Paragraph)box.Document.Blocks.FirstBlock).Inlines.Cast<Run>().First(r=>r.ReadLocalValue(Run.BackgroundProperty)!=DependencyProperty.UnsetValue);
        }
        const string CountSource="We counted 10 TCEs. Over 150 TCEs are being investigated in clinical trials. We discuss the 12 approved TCEs.";
        const string CountTarget="共统计了 10 种 TCE。目前有 150 多种 TCE 正在临床试验中进行研究。这里讨论 12 种已获批 TCE。";
        static bool Pairs(string a,string b,string from,string to) {
            var mark=new TextMark {Left=a.IndexOf(from,StringComparison.Ordinal),LeftLength=from.Length};
            mark.Match(a,b);
            return mark.Complete && mark.Right==b.IndexOf(to,StringComparison.Ordinal) && mark.RightLength==to.Length;
        }
        static void PhraseChecks() {
            const string source="Terms (TCEs) and T lymphocytes. We counted 10 TCEs, then another 2 TCEs.";
            const string target="术语（TCE）和 T 淋巴细胞。先统计了 10 种 TCE，随后又统计了 2 种 TCE。";
            foreach(var words in new[]{new[]{"TCEs","TCE"},new[]{"T lymphocytes","T 淋巴细胞"},new[]{"10 TCEs","10 种 TCE"}}) {
                foreach(bool reverse in new[]{false,true}) {
                    var mark=new TextMark();
                    string a=reverse?target:source,b=reverse?source:target;
                    string selection=words[reverse?1:0],expected=words[reverse?0:1];
                    mark.Put(reverse,a.IndexOf(selection,StringComparison.Ordinal),selection.Length);
                    mark.Match(source,target);
                    Check(mark.Complete && mark.Start(!reverse)==b.IndexOf(expected,StringComparison.Ordinal) &&
                        mark.Length(!reverse)==expected.Length,"contextual matching: "+selection+" -> "+expected);
                }
            }
            foreach(var pair in new[]{new[]{"10 TCEs","10 种 TCE"},new[]{"150 TCEs","150 多种 TCE"},new[]{"12 approved TCEs","12 种已获批 TCE"}}) {
                Check(Pairs(CountSource,CountTarget,pair[0],pair[1]),"bound the exact counted phrase: "+pair[0]);
                Check(Pairs(CountTarget,CountSource,pair[1],pair[0]),"reverse counted phrase: "+pair[1]);
            }
            Check(Pairs("View 24 newly added PDFs.","查看 24 份新增的 PDF。","24 newly added PDFs","24 份新增的 PDF"),
                "other acronyms with multiple modifier words");
            Check(Pairs("Read 45 PDFs.","共 45余份PDF 可供下载。","45 PDFs","45余份PDF"),"approximations without spaces");
            Check(Pairs("Read 12 approved PDFs.","12 份 PDF 中有 12 份已批准的 PDF。","12 approved PDFs","12 份已批准的 PDF"),
                "a classifier alone is not a modifier");
            var bounded=new TextMark {Left=CountSource.IndexOf("150"),LeftLength="150 TCEs".Length};
            bounded.AlignAnswer(CountSource,CountTarget,false,"150 多种 TCE 正在临床试验中进行研究");
            Check(bounded.Complete && CountTarget.Substring(bounded.Right,bounded.RightLength)=="150 多种 TCE",
                "limit an overlong provider answer to the number and acronym");
            var none=new TextMark {Left=0,LeftLength="150 TCEs".Length};
            none.Match("150 TCEs were studied.","1150 种 TCE、1,150 种 TCE、150 种 TCER、150 种药物，随后研究 TCE。");
            Check(!none.Complete,"do not match a partial number, longer acronym or intervening clause");
            none.Match("150 TCEs were studied.","两次都包括 150 多种 TCE 和 150 多种 TCE。");
            Check(!none.Complete,"do not arbitrarily pick a repeated counted phrase");
            var deliberate=new TextMark {Left=bounded.Left,LeftLength=bounded.LeftLength,Right=bounded.Right,
                RightLength="150 多种 TCE 正在临床试验中进行研究".Length,Manual=true};
            Check(!deliberate.Repair(CountSource,CountTarget) && deliberate.RightLength>bounded.RightLength,
                "preserve deliberately broad manual links");
            var single=new TextMark {Left=bounded.Left,LeftLength=bounded.LeftLength,LocalOnly=true};
            Check(!single.Repair(CountSource,CountTarget) && !single.Complete,"never pair a deliberately one-sided mark");
            var ai=new TextMark {Left=0,LeftLength=4};
            ai.AlignAnswer("test","测量 T 细胞数量。",false,"“T细胞”");
            Check(ai.Right==3 && ai.RightLength==4,"provider quote and spacing variants preserve destination offsets");
            const string repeated="The PDF opened. The PDF closed.";
            var second=new TextMark {Left=repeated.LastIndexOf("PDF",StringComparison.Ordinal),LeftLength=3};
            second.Match(repeated,"打开 PDF。关闭 PDF。");
            Check(second.Right==10 && second.RightLength==3,"resolve repeated terms in aligned sentences");
            var phrase=new TextMark {Left=14,LeftLength=4};
            phrase.AlignAnswer("Find home. Go home.","找到家。回家。",false,"家");
            Check(phrase.Right==5,"locate repeated provider answer in the corresponding sentence");
            var ambiguous=new TextMark {Left=0,LeftLength=4};
            ambiguous.Match("TCEs recur.","TCE 和 TCE");
            Check(!ambiguous.Complete,"do not guess when a repeated acronym has no distinguishing context");
        }
        static int ReopenChecks(string dir,string html) {
            Catalog.Root=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources");
            Catalog.Data=Path.Combine(dir,"data");Directory.CreateDirectory(Catalog.Data);
            ReadingMemory.Enabled=true;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);readerImages=dir;
            int result=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate{
                DocumentReader reader=null;
                try {
                    QuietTests.Verify();
                    var uri=new Uri("https://example.org/sample-paper");
                    var store=new FavoriteStore(Path.Combine(dir,"shelf"));
                    var article=WebSource.Parse(File.ReadAllText(html),uri,CancellationToken.None,uri);
                    var rows=article.AllRows.ToList();
                    Check(rows.Count==5,"fixture headings and body");
                    foreach(var r in rows)r.Set("旧译文 "+r.Number,true);
                    store.Write(Favorite.Suggest(article),article);
                    var backend=new SampleApi();var client=new TranslationClient(backend);
                    var local=new Options{Direction=1};
                    var cloud=DemoOptions();cloud.Model="next-reader-model";
                    Func<Task> open=async ()=>{
                        reader=new DocumentReader(client,local,false,delegate{},new FavoriteStore(Path.Combine(dir,"shelf")));
                        var w=reader.Window;
                        w.ShowActivated=false;w.ShowInTaskbar=false;w.Width=1120;w.Height=740;
                        QuietTests.Verify();w.Show();
                        ((TextBox)w.FindName("Url")).Text=uri.AbsoluteUri;ClickReader(w,"Online");
                        await WaitFor(()=>((Button)w.FindName("Stop")).Visibility==Visibility.Collapsed);
                        await ArrangeReader(w,1120,708);
                    };
                    await open();
                    var win=reader.Window;
                    var shown=((ItemsControl)win.FindName("Pairs")).Items.Cast<Passage>().ToList();
                    Check(shown.Count==5 && shown.All(r=>r.Output.StartsWith("旧译文")),"cold read saved translations");
                    var toggle=(CheckBox)win.FindName("AutoMatch");
                    toggle.IsChecked=true;await ArrangeReader(win,1120,708);
                    Check(toggle.IsChecked==true && ((Border)win.FindName("MatchTip")).IsVisible &&
                        ((TextBlock)win.FindName("MatchPrivacy")).Text.Contains("仅在本机") &&
                        backend.Sent.Count==0,"local pairing shows notice and sends nothing");
                    ReaderLayout(win,"local-match",1120,708);
                    reader.SetOptions(cloud,false);
                    Check(toggle.IsChecked==false,"local opt-in never grants cloud consent");
                    toggle.IsChecked=true;
                    Check(toggle.IsChecked==true && ((TextBlock)win.FindName("MatchPrivacy")).Text.Contains("额外费用"),"cloud matching opt-in");
                    reader.SetOptions(local,false);
                    Check(toggle.IsChecked==false,"moving to a local tier turns off matching");
                    reader.SetOptions(cloud,false);
                    ClickReader(win,"RefreshTranslations");
                    await WaitFor(()=>((Button)win.FindName("Stop")).Visibility==Visibility.Collapsed);
                    await ArrangeReader(win,1120,708);
                    ReaderLayout(win,"refreshed",1120,708);
                    foreach(var r in shown) Console.WriteLine("REFRESH "+r.Number+" "+r.Output);
                    Check(((TextBlock)win.FindName("Status")).Text.Contains("保存到收藏"),"saved confirmation after successful write");
                    Check(shown.Any(p=>p.ReviewTip!=null) && !ChildrenOfType<TextBlock>(win).Any(t=>t.IsVisible && t.Text.StartsWith("请核对")),"internal review retained without reader warning labels");
                    var translated=shown.Select(r=>r.Output).ToList();
                    Check(shown.All(r=>r.Done && !r.Output.StartsWith("旧译文")),"explicit refresh changes main title, headings and body");
                    Check(store.Read(uri).AllRows.Select(r=>r.Output).SequenceEqual(translated),"new translation saved before window closes");
                    win.Close();await open();
                    var again=((ItemsControl)reader.Window.FindName("Pairs")).Items.Cast<Passage>().ToList();
                    Check(again.Select(r=>r.Output).SequenceEqual(translated),"saved content survives new reader and previous model");
                    ReaderLayout(reader.Window,"reopened",1120,708);
                    Check(backend.Sent.Count==3 && backend.Sent.Contains(shown.First().Source),"title and body went through newly selected service, no calls on reopen");
                    Check(again[1].Output=="研究亮点" && again[3].Output=="摘要","reader headings never contain dictionary lists");
                    var fresh=reader.Window;
                    Check(again.All(r=>r.TranslatedBy==cloud.Engine) && ((TextBlock)fresh.FindName("Provider")).Text.Contains(cloud.Model),
                        "saved engine label restored even when active model differs");
                    Check(!File.ReadAllText(Directory.GetFiles(Path.Combine(dir,"shelf"),"*.qgf").Single()).Contains(cloud.Key),"no credential in saved labels");
                    ClickReader(fresh,"RefreshTranslations");
                    await WaitFor(()=>((Button)fresh.FindName("Stop")).Visibility==Visibility.Collapsed);
                    await ArrangeReader(fresh,1120,708);
                    var retranslated=store.Read(uri).AllRows.ToArray();
                    Check(retranslated.All(r=>r.TranslatedBy==local.Engine) && retranslated.First().Output!=translated.First() &&
                        retranslated.First().Output.Any(c=>c>='一' && c<='龥'),"real offline model refresh updates title and profile");
                    ReaderLayout(fresh,"offline",1120,708);
                    fresh.Close();await open();
                    var reopened=((ItemsControl)reader.Window.FindName("Pairs")).Items.Cast<Passage>().ToList();
                    Check(reopened.Select(p=>p.Output).SequenceEqual(retranslated.Select(p=>p.Output)) &&
                        reopened.All(p=>p.TranslatedBy==local.Engine) && backend.Sent.Count==3,"offline translations survive close and reopen without sending content");
                    ReaderLayout(reader.Window,"offline-reopened",1120,708);
                    reader.Window.Close();
                    var many=Enumerable.Range(1,241).Select(i=>new Passage(i,i==1?"A different article heading":i==241?"Another section on the next page.":"One paragraph.",i==1){Level=i==1?1:0}).ToList();
                    foreach(var r in many) r.Set("原有译文",true);
                    var tab=new PdfTable{Rows=2,Widths=new[]{.5,.5},Title="Table 1"};
                    tab.Cells.Add(new PdfTable.Cell{Text="City"});tab.Cells.Add(new PdfTable.Cell{Column=1,Text="Count"});
                    tab.Cells.Add(new PdfTable.Cell{Row=1,Text="Example"});tab.Cells.Add(new PdfTable.Cell{Row=1,Column=1,Text="23"});
                    many[6]=new Passage(7,tab.Text){Figure=new ArticleFigure{Table=tab,Label="Table 1"}};
                    many[6].Set("旧表格译文\n城市\t数量\n示例\t23",true);
                    var longer=new Reading("Long",many){ArticleUrl=uri};
                    var custom=Favorite.Suggest(longer);custom.Title="我的自定义收藏标题";store.Write(custom,longer);
                    await open();fresh=reader.Window;
                    reader.SetOptions(cloud,false);
                    ClickReader(fresh,"RefreshTranslations");
                    await WaitFor(()=>((Button)fresh.FindName("Stop")).Visibility==Visibility.Collapsed);
                    var multi=store.Read(uri);
                    var grid=multi.AllRows.Single(p=>p.HasTable);
                    Check(multi.Count==2 && multi.Bookmark.Title==custom.Title && multi.AllRows.Where(p=>!p.HasTable).All(p=>p.TranslatedBy==cloud.Engine) &&
                        multi.AllRows.Last().Output=="模拟译文","multi-page refresh saves both pages and preserves the custom bookmark name");
                    Check(grid.Output.StartsWith("旧表格译文") && grid.CaptionText==grid.Source && grid.TableExpanded &&
                        !backend.Sent.Contains("Example"),"original structured HTML table is not retranslated with the article");
                    result=0;
                } catch(Exception ex){Console.WriteLine(ex);}
                finally {if(reader!=null) reader.Window.Close();LocalEngine.Release();Lexicon.Close();app.Shutdown();}
            }));
            app.Run();return result;
        }
        static void CheckSharingLocks() {
            int attempts=0;
            LocalWrite.Retry(()=>{
                if(++attempts==1) throw new IOException("busy",unchecked((int)0x80070020));
                if(attempts==2) throw new IOException("locked",unchecked((int)0x80070021));
            });
            Check(attempts==3,"sharing violations retire before replacing a saved snapshot");
            bool conflict=false;
            attempts=0;
            try {LocalWrite.Retry(()=>{attempts++;throw new IOException("exists",unchecked((int)0x80070050));});}
            catch(IOException){conflict=true;}
            Check(conflict && attempts==1,"no automatic overwrite when a destination appears");
            bool stopped=false;
            attempts=0;
            try {LocalWrite.Retry(()=>{attempts++;throw new IOException("busy",unchecked((int)0x80070020));});}
            catch(IOException) {stopped=true;}
            Check(stopped && attempts==6,"persistent sharing violation stops within the retry budget");
        }
        static async Task FavoriteChecks() {
            PhraseChecks();
            CheckSharingLocks();
            var folder=Path.Combine(Path.GetTempPath(),"QuickGloss-favorites-"+Guid.NewGuid().ToString("N"));
            var store=new FavoriteStore(folder);
            var uri=new Uri("https://example.org/trail");
            var doc=WebSource.Parse("<html><head><title>Travel</title><meta name='keywords' content='river; hiking; river'></head>"+
                "<body><article><h1>"+Heading+"</h1><p>"+First+"</p><p>"+Last+"</p>"+
                "<p>The PDF includes a detailed map of the river valley.</p></article></body></html>",uri,CancellationToken.None,uri);
            var rows=doc.AllRows.ToList();
            Check(rows.Count==4 && Favorite.Suggest(doc).Keywords=="river，hiking","keyword suggestions use article metadata and remove duplicates");
            doc.MetaKeywords=null;
            Check(Favorite.Suggest(doc).Keywords.Contains("river"),"suggest keywords offline when metadata is missing");
            rows[0].Set("河畔漫步",true);
            rows[1].Set("日出时，我们沿着河岸向下游走，直到小径转向东方。",true);
            rows[2].Set("正午时分，我们已经走到了那座古老的石桥。",true);
            rows[3].Set("这份 PDF 包含一幅详细的河谷地图。",true);
            var api=new SampleApi();
            var client=new TranslationClient(api);
            var reader=new DocumentReader(client,DemoOptions(),false,delegate {},store);
            var w=reader.Window;
            Func<Task> layout=()=>ArrangeReader(w,1080,625);
            Func<string,TextBox> field=name=>(TextBox)w.FindName(name);
            Func<string,Button> button=name=>(Button)w.FindName(name);
            Func<bool> idle=()=>button("Stop").Visibility==Visibility.Collapsed;
            Func<int,RichTextBox[]> boxes=i=>ChildrenOfType<RichTextBox>(((ItemsControl)w.FindName("Pairs")).ItemContainerGenerator.ContainerFromIndex(i)).ToArray();
            Action<RichTextBox,string> select=(box,phrase)=>{
                SelectPhrase(box,ProseText(box).IndexOf(phrase,StringComparison.Ordinal),phrase.Length);
                reader.OfferText(box,new Point(250,90));
            };
            try {
                reader.Load(t=>Task.FromResult(doc),0); await layout();
                ClickReader(w,"WebView"); await layout();
                Check(!store.Exists(uri) && button("Bookmark").Visibility==Visibility.Visible,"a visit alone never writes a favorite");
                ClickReader(w,"Bookmark"); await layout();
                Check(field("SavedTitle").Text==Heading && field("SavedTags").Text.Length>0,"star prefills title and editable keywords");
                field("SavedTitle").Text="河畔漫步 · 阅读笔记"; field("SavedTags").Text="徒步，河谷，旅行"; field("SavedFolder").Text="英文精读";
                ReaderLayout(w,"edit-favorite",1080,625);
                ClickReader(w,"SaveFavorite");
                var saved=store.Read(uri);
                var write=store.Snapshot(saved.Bookmark,saved);
                var overlap=Task.Run(()=>{for(int n=0;n<16;n++) write();});
                for(int n=0;n<30;n++) if(store.Read(uri).AllRows.Count()!=rows.Count) throw new InvalidDataException();
                await overlap;
                Check(true,"concurrent reads observe a complete snapshot during background replacement");
                Check(saved.Bookmark.Folder=="英文精读" && saved.AllRows.Count(p=>p.Done)==4 && saved.Title=="河畔漫步 · 阅读笔记","favorite stores the edited fields and completed translations");
                Check(Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(folder,"*.qgf").Single())).Contains("example.org"),"favorites are stored without account encryption");
                var toggle=(CheckBox)w.FindName("AutoMatch");
                Check(toggle.IsChecked==false && ((Border)w.FindName("MatchTip")).Visibility==Visibility.Collapsed,"matching is initially off");
                select(boxes(3)[0],"PDF"); ClickReader(w,"Marker"); await layout();
                Check(!rows[3].Marks.Single().Complete && api.Sent.Count==0,"off means single-side marking even for identical text");
                var ink=MarkedRun(boxes(3)[0]);
                boxes(3)[0].Selection.Select(ink.ContentStart,ink.ContentEnd);
                reader.OfferText(boxes(3)[0],new Point(120,90)); ClickReader(w,"Marker"); await layout();
                toggle.IsChecked=true; await layout();
                Check(((Border)w.FindName("MatchTip")).Visibility==Visibility.Visible,"enabling matching shows cost notice");
                ReaderLayout(w,"smart",1080,625); ClickReader(w,"CloseMatch");
                select(boxes(3)[0],"PDF"); ClickReader(w,"Marker"); await layout();
                Check(MarkedRun(boxes(3)[0]).Text=="PDF" && MarkedRun(boxes(3)[1]).Text=="PDF" && api.Sent.Count==0,
                    "unique shared terms highlight both sides without a network request");
                select(boxes(1)[0],"sunrise"); ClickReader(w,"Marker"); await layout();
                // Dictionary alignment finishes off-thread after a frame has
                // been arranged. Wait for the actual operation, even under load.
                await WaitFor(()=>api.Sent.Count>0 || rows[1].Marks.Single().Complete);
                Check(rows[1].Marks.Single().Right<0 && api.Sent.Count==1 && ((Border)w.FindName("MatchTip")).Visibility==Visibility.Collapsed,"uncertain match does not guess or flash a reminder");
                select(boxes(1)[1],"日出");
                Check(button("LinkMark").Visibility==Visibility.Visible,"opposite side offers manual pairing");
                ReaderLayout(w,"matching",1080,625);
                ClickReader(w,"LinkMark"); await layout();
                Check(MarkedRun(boxes(1)[1]).Text=="日出" && ProseText(boxes(1)[0])==First,"manual alignment preserves copyable full text");
                select(boxes(2)[1],"石桥"); ClickReader(w,"Marker"); await layout();
                await WaitFor(()=>rows[2].Marks.Single().Complete); await layout();

                Check(api.Sent.Count==2 && MarkedRun(boxes(2)[0]).Text=="stone bridge","automatic matching maps a Chinese phrase back to English");
                // A snapshot saved during alignment can legitimately contain
                // only the first side. Wait for the persisted pair, then read
                // it again independently before closing the live reader.
                await WaitFor(()=>{
                    var marks=store.Read(uri).AllRows.ElementAt(2).Marks;
                    return marks!=null && marks.Count==1 && marks.Single().Complete;
                });
                Check(store.Read(uri).AllRows.ElementAt(2).Marks.Single().Complete,"background save persists paired offsets without closing the reader");
                ReaderLayout(w,"paired-marks",1080,625);
                var extraRows=Enumerable.Range(1,241).Select(i=>new Passage(i,"The morning walk.")).ToList();
                extraRows[0]=new Passage(1,"The evening walk."){Level=1};
                extraRows[1].Set("未完成");
                extraRows[240].Set("清晨漫步。",true);
                var extra=new Reading("Another walk",extraRows){ArticleUrl=new Uri("https://example.org/other")};
                var another=Favorite.Suggest(extra); another.Folder="旅行"; store.Write(another,extra);
                var more=store.Read(extra.ArticleUrl);
                Check(more.Count==2 && more.AllRows.Last().Done && more.AllRows.ElementAt(1).Output==null,
                    "save every article page and exclude partial streams");
                ClickReader(w,"Library"); await layout();
                var results=(StackPanel)w.FindName("ShelfResults");
                Check(results.Children.Count==2 && ((WrapPanel)w.FindName("ShelfFolders")).Children.Count==3,"library lists saved articles grouped by category");
                ReaderLayout(w,"favorites",1080,625);
                ClickReader(w,"SwitchShelf"); await layout();
                Check(((StackPanel)w.FindName("RecentLinks")).Children.Count==1 && field("HistoryLimit").Text=="5","recent links default to five and only visited articles appear");
                ReaderLayout(w,"recent",1080,625);
                field("HistoryLimit").Text="300"; ClickReader(w,"SwitchShelf");
                Check(ReadingHistory.Load(store.PreferencesPath).Limit==100,"history limit applied when leaving the recent list");
                field("ShelfQuery").Text="河谷";
                Check(results.Children.Count==1 && store.Read(uri).AllRows.Last().Marks.Single().Complete,"keyword search filters results and paired marks persist");
                var entry=(DockPanel)results.Children[0];
                ((Button)entry.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                field("SavedFolder").Text="户外读物"; ClickReader(w,"SaveFavorite");
                Check(store.Read(uri).Bookmark.Folder=="户外读物","edit an existing category without discarding notes");
                ClickReader(w,"CloseShelf");
                reader.SetOptions(new Options { Local=new PreferencesData{Tier=Tier.Cloud}, Model="another-model",Key=DemoOptions().Key},false);
                Check(rows.All(r=>r.Done),"switching models preserves the saved translation");
                w.Close();
                reader=new DocumentReader(client,DemoOptions(),false,delegate {},store); w=reader.Window;
                field("Url").Text=uri.AbsoluteUri; ClickReader(w,"Online"); await WaitFor(idle); await layout();
                Check(((CheckBox)w.FindName("AutoMatch")).IsChecked==false && ((Border)w.FindName("MatchTip")).Visibility==Visibility.Collapsed,
                    "new reader starts with matching off");
                var restored=((ItemsControl)w.FindName("Pairs")).Items.Cast<Passage>().ToArray();
                ReaderLayout(w,"compact",800,480);
                Check(restored.Length==4 && restored.All(r=>r.Done) && MarkedRun(boxes(1)[1]).Text=="日出" && api.Sent.Count==2,
                    "reopen by address in another reader restores offline text, translations and highlights");
                ClickReader(w,"TranslatePage"); await WaitFor(idle);
                Check(api.Sent.Count==2,"normal translation skips all saved paragraphs");
                api.Fail=true;
                ClickReader(w,"RefreshTranslations"); await WaitFor(idle);
                Check(api.Sent.Count==3 && restored[0].Output=="河畔漫步" && restored[0].Done,"failed refresh keeps previous output");
                api.Fail=false; api.Hold=true;
                ClickReader(w,"RefreshTranslations"); await WaitFor(()=>api.Sent.Count==4); ClickReader(w,"Stop");
                Check(restored[0].Done && restored[0].Output=="河畔漫步","cancelled refresh keeps previous output");
                ((CheckBox)w.FindName("AutoMatch")).IsChecked=false;
                api.Hold=false;
                ClickReader(w,"RefreshTranslations"); await WaitFor(idle); await layout();
                Check(api.Sent.Count==8 && store.Read(uri).AllRows.Last().Output=="模拟译文" && restored[3].Marks.Single().Right<0,
                    "icon refresh replaces and persists completed output without retaining obsolete offsets");
                ClickReader(w,"Bookmark"); ClickReader(w,"DeleteFavorite");
                Check(store.Exists(uri),"deleting saved notes requires confirmation");
                ClickReader(w,"DeleteFavorite");
                Check(!store.Exists(uri) && store.Exists(extra.ArticleUrl),"remove deletes just one saved snapshot");
                ClickReader(w,"Library"); await layout();
                var first=(DockPanel)((StackPanel)w.FindName("ShelfResults")).Children[0];
                ((Button)first.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitFor(idle); await layout();
                Check(field("Url").Text==extra.ArticleUrl.AbsoluteUri && api.Sent.Count==8,"open a multi-page favorite from its listing without translation");
                ReaderLayout(w,"long-compact",800,480);
                field("Url").Text="https://example.org/a-new-page";
                Check(button("Bookmark").Visibility==Visibility.Collapsed,"an unvisited address cannot accidentally edit the last favorite");
                var twice=new Passage(1,"A river, another river.");
                var anotherRow=new Passage(2,"We walked beside the river.");
                var sample=new Reading("Water",new System.Collections.Generic.List<Passage>{twice,anotherRow}) {ArticleUrl=uri};
                twice.Set("一条河，又一条河。",true); anotherRow.Set("我们在河边散步。",true);
                reader.Load(t=>Task.FromResult(sample),0); await layout();
                ClickReader(w,"WebView"); await layout();
                ((CheckBox)w.FindName("AutoMatch")).IsChecked=true;
                SelectPhrase(boxes(0)[1],7,1); reader.OfferText(boxes(0)[1],new Point(200,100)); ClickReader(w,"Marker"); await layout();
                // Let the ambiguous first match reach the fake service before
                // pairing by hand. A slow local lookup may otherwise be
                // superseded by the click and correctly skip that request.
                await WaitFor(()=>api.Sent.Count==9);
                SelectPhrase(boxes(0)[0],17,5); reader.OfferText(boxes(0)[0],new Point(100,100)); ClickReader(w,"LinkMark"); await layout();
                Check(twice.Marks.Single().Manual && twice.Marks.Single().Left==17 && twice.Marks.Single().Right==7 && MarkedRun(boxes(0)[0]).Text=="river",
                    "manual pairing attaches only to the selected occurrences");
                select(boxes(1)[0],"river"); ClickReader(w,"Marker"); await layout();
                Check(MarkedRun(boxes(1)[1]).Text=="河" && api.Sent.Count==9,"reuse an unambiguous paired phrase locally in this article");
                ClickReader(w,"Bookmark"); ClickReader(w,"SaveFavorite");
                var changed=new Passage(2,"A different paragraph entirely.");
                var imported=new Reading("Water",new System.Collections.Generic.List<Passage>{new Passage(1,twice.Source),changed}){ArticleUrl=uri};
                reader.Load(t=>Task.FromResult(imported),0); await layout();
                Check(imported.AllRows.First().Done && imported.AllRows.First().Marks.Single().Complete && !changed.Done && changed.Marks==null,
                    "browser re-import restores only identical paragraphs");
                ClickReader(w,"TranslatePage"); await WaitFor(idle);
                Check(api.Sent.Count==10 && api.Sent.Last()==changed.Source && store.Read(uri).AllRows.All(r=>r.Done),
                    "normal translation requests only missing text and saves the result");
                var unresolved=new Passage(1,"Terms (TCEs) and T lymphocytes. We counted 10 TCEs.");
                unresolved.Set("术语（TCE）和 T 淋巴细胞。统计了 10 种 TCE。",true);
                unresolved.Marks=new System.Collections.Generic.List<TextMark>();
                foreach(string term in new[]{"TCEs","T lymphocytes","10 TCEs"})
                    unresolved.Marks.Add(new TextMark {Left=unresolved.Source.IndexOf(term),LeftLength=term.Length});
                var reopened=new Reading("Terms",new System.Collections.Generic.List<Passage>{unresolved}) {Shared=true};
                int before=api.Sent.Count;
                reader.Load(t=>Task.FromResult(reopened),0); await layout();
                Check(unresolved.Marks.All(m=>m.Complete) && MarkedRun(boxes(0)[1]).Text=="TCE" && api.Sent.Count==before,
                    "repair old unresolved selections on open without a translation request");
                ReaderLayout(w,"terms",1050,480);
                var counts=new Passage(1,CountSource);
                counts.Set(CountTarget,true);
                var countsUri=new Uri("https://example.org/counts");
                var example=new Reading("Counted phrases",new System.Collections.Generic.List<Passage>{counts}){ArticleUrl=countsUri};
                reader.Load(t=>Task.FromResult(example),0); await layout();
                ClickReader(w,"WebView"); await layout();
                foreach(string phrase in new[]{"10 TCEs","150 TCEs","12 approved TCEs"}) {
                    select(boxes(0)[0],phrase); ClickReader(w,"Marker"); await layout();
                }
                Func<string[]> highlighted=()=>((Paragraph)boxes(0)[1].Document.Blocks.FirstBlock).Inlines.Cast<Run>()
                    .Where(r=>r.ReadLocalValue(Run.BackgroundProperty)!=DependencyProperty.UnsetValue).Select(r=>r.Text).ToArray();
                var expected=new[]{"10 种 TCE","150 多种 TCE","12 种已获批 TCE"};
                Check(highlighted().SequenceEqual(expected) && api.Sent.Count==before,
                    "three successive selections render exactly three matched terms without provider requests");
                ReaderLayout(w,"counts",1080,475);
                counts.Marks[1].RightLength="150 多种 TCE 正在临床试验中进行研究".Length;
                counts.Marks[2].Put(true,-1,0);
                store.Write(Favorite.Suggest(example),example);
                var old=store.Read(countsUri);
                var smart=(CheckBox)w.FindName("AutoMatch");
                smart.IsChecked=false;
                reader.Load(t=>Task.FromResult(old),0); await layout();
                Check(highlighted().Length==2 && highlighted()[1].EndsWith("研究"),"leave old marks as saved while smart matching is disabled");
                smart.IsChecked=true; await layout();
                Check(highlighted().SequenceEqual(expected) && api.Sent.Count==before,
                    "enabling smart matching narrows oversized and repairs missing highlights locally");
                await WaitFor(()=>store.Read(countsUri).AllRows.Single().Marks[2].Complete);
                var repaired=store.Read(countsUri);
                reader.Load(t=>Task.FromResult(repaired),0); await layout();
                Check(highlighted().SequenceEqual(expected) && api.Sent.Count==before,
                    "a repaired favorite reopens with precise saved offsets and no extra requests");
                Check(TextMark.Locate("cat cat","cat")==-1 && TextMark.Locate("cats","cat")==-1,"ambiguous words and partial matches are not guessed");
            } finally {
                w.Close();
                if(Directory.Exists(folder)) LocalWrite.Retry(()=>Directory.Delete(folder,true));
            }
        }
    }
}
