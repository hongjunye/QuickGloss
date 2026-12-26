using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        internal void RefreshSnapshot() {Update();}
    }

    // Test-only UI snapshots. Synthetic credentials and local replay data only.
    internal static partial class Tests {
        static int Gallery(string directory) {
            readerImages=Directory.CreateDirectory(directory).FullName;
            Directory.SetCurrentDirectory(readerImages);
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int exit=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                var backend=new SampleApi();
                string storage=Path.Combine(Path.GetTempPath(),"QuickGloss-gallery-"+Guid.NewGuid().ToString("N"));
                var paper=Environment.GetEnvironmentVariable("QG_PAPER_GALLERY");
                PlanService sample=null;
                var options=DemoOptions();
                if(!String.IsNullOrEmpty(paper)) {
                    QuietTests.Verify();
                    Catalog.Data=Path.GetFullPath(paper);
                    Catalog.Root=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources");
                    bool plan=Environment.GetEnvironmentVariable("QG_GALLERY_VARIANT")=="astra";
                    string sampleId="";
                    if(plan) {
                        var test=new PlanService {Mode="gallery"};
                        sample=test;
                        PlanAccess.TestClient=new System.Net.Http.HttpClient(test);
                        PlanAccess.TestBrowser=test.Browse;
                        using(var limit=new CancellationTokenSource(18000)) {
                            var session=Task.Run(()=>PlanAccess.SignIn("",false,limit.Token)).GetAwaiter().GetResult();
                            test.Browser.GetAwaiter().GetResult();
                            sampleId=session.Id;
                        }
                    }
                    options=new Options {Local=new PreferencesData{Tier=Tier.Cloud},Direction=1,
                        Service=plan?Provider.ChatGPT:Provider.OpenAI,Model=plan?"gpt-6.3-astra":"gpt-6-luna",
                        FastTier=plan?"":"fast",PlanId=sampleId,Key=plan?"":DemoOptions().Key,Remember=false};
                }
                var api=new TranslationClient(backend);
                var reader=new DocumentReader(api,options,false,delegate {},new FavoriteStore(storage));
                try {
                    var popup=new ResultView();
                    popup.SetSource(TextRules.Sample);
                    foreach(var mode in new[]{TranslationMode.Literal,TranslationMode.Extended}) {
                        popup.SetMode(mode);
                        popup.SetText("Offline preview",TextRules.SampleTranslation(mode),true,false);
                        Render(popup.Window,mode==TranslationMode.Literal?"02-literal":"03-extended",366,2);
                    }
                    var normal=new Preferences(new Options());
                    Render(normal.Window,"08-settings",462,2);
                    var custom=new Preferences(new Options { Local=new PreferencesData{Tier=Tier.Cloud}, Service=Provider.Custom,BaseUrl="https://api.example.com/v1",
                        Model="example/chat",DefaultMode=TranslationMode.Extended,Direction=1});
                    Render(custom.Window,"09-custom",462,2);
                    if(String.IsNullOrEmpty(paper)) await ReaderGallery(reader);
                    else {
                        await PaperGallery(reader,options,Catalog.Data);
                        if(sample!=null) GallerySettings(options,sample);
                    }
                    Check(backend.Sent.Count==0,"no provider requests while capturing the gallery");
                    exit=0;
                } catch(Exception ex) { Console.Error.WriteLine(ex); }
                finally {reader.Window.Close(); LocalEngine.Release(); Lexicon.Close(); if(Directory.Exists(storage)) Directory.Delete(storage,true); app.Shutdown();}
            }));
            app.Run();
            return exit;
        }

        static async Task ArrangeReader(Window window,int width,int height) {
            var root=(FrameworkElement)window.Content;
            var size=new Size(width,height);
            for(int pass=0;pass<5;pass++) {
                root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
        }

        // Read only the two pinned, CC BY 4.0 inputs identified by ReadingPapers.json.
        // Replay the isolated translation samples through an in-process HTTP stub.
        static async Task PaperGallery(DocumentReader reader,Options settings,string folder) {
            var stop=CancellationToken.None;
            var w=reader.Window;
            var url=new Uri("https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841");
            string html=Path.Combine(folder,"original.html");
            string paper=Path.Combine(folder,"journal.pmed.1004841.pdf");
            Check(BabelRuntime.Digest(html)=="adf89a0d230dd64d93992a179a1932bf358fc06bbae6b98a566e1156858e4ff9" &&
                  BabelRuntime.Digest(paper)=="5f53ee079d18cbf5507c5e0ae5ac48e6f74b3a9f2b1742331ae2804892797138",
                  "PLOS Medicine HTML and PDF match the public source snapshot");
            var profile=settings.Resolve(Scene.Reading);
            Check(profile.Ready && !profile.Remember && (profile.Subscription ?
                PlanAccess.TestClient!=null && PlanAccess.TestRoot!=null : profile.Key==DemoOptions().Key),
                "only isolated sample accounts in reading gallery");
            profile.Document="journal.pmed.1004841";

            var documents=new DocumentWindow(new TranslationClient(new SampleApi()),()=>new Options(),delegate {});
            documents.Add(new[]{paper});
            ((TextBox)documents.Window.FindName("Destination")).Text=@"D:\阅读资料\译文";
            Render(documents.Window,"paper-queue",618,2);
            var address=(TextBox)w.FindName("Url");
            address.Text=url.AbsoluteUri;
            ClickReader(w,"Browser");
            ReaderLayout(w,"07-browser-import",1040,490,2);
            ClickReader(w,"DismissAccess");
            var article=WebSource.Parse(File.ReadAllText(html),url,stop,null);
            reader.Load(t=>Task.FromResult(article),0);
            await WaitFor(()=>reader.DoneLoading);
            await ArrangeReader(w,1240,780);
            ReaderLayout(w,"06-article",1240,780,2);
            var paragraphs=await article.Page(0,stop);
            SampleRows(paragraphs,profile,folder,"web",6);
            if(paragraphs[3].Done) {
                var row=paragraphs[3];
                const string a="systemic lupus erythematosus",b="系统性红斑狼疮";
                int left=row.Source.IndexOf(a,StringComparison.OrdinalIgnoreCase);
                int right=row.Output.IndexOf(b,StringComparison.Ordinal);
                if(left>=0 && right>=0) {
                    row.Marks=new System.Collections.Generic.List<TextMark>{new TextMark{
                        Left=left,LeftLength=a.Length,Right=right,RightLength=b.Length}};
                    row.NotifyMarks();
                }
            }
            reader.RefreshSnapshot();
            ClickReader(w,"WebView");
            await ArrangeReader(w,1260,790);
            DragSplit((Thumb)w.FindName("Divider"),100);
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"01-bilingual",1260,790,2);
            ClickReader(w,"Chapters");
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"chapters",1260,790,2);
            ClickReader(w,"FiguresTab");
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"figures-list",1260,790,2);
            ClickReader(w,"Chapters");
            ClickReader(w,"Export");
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"10-export",1260,790,2);
            ClickReader(w,"CloseExport");
            ClickReader(w,"Bookmark");
            await ArrangeReader(w,1260,790);
            ((TextBox)w.FindName("SavedTitle")).Text="系统性红斑狼疮中的干扰素检测";
            ((TextBox)w.FindName("SavedFolder")).Text="免疫学";
            ((TextBox)w.FindName("SavedTags")).Text="SLE，干扰素，PLOS Medicine";
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"edit-favorite",1260,790,2);
            ClickReader(w,"SaveFavorite");
            await ArrangeReader(w,1260,790);
            ClickReader(w,"Library");
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"favorites",1260,790,2);
            ClickReader(w,"SwitchShelf");
            await ArrangeReader(w,1260,790);
            ReaderLayout(w,"recent",1260,790,2);
            foreach(int n in new[]{10,2}) {
                var pdf=PdfSource.Open(paper,stop);
                reader.Load(t=>Task.FromResult(pdf),n);
                await WaitFor(()=>reader.DoneLoading && reader.sheets.ContainsKey(n) && reader.sheets[n].Paper.Source!=null && reader.sheets[n].Lines!=null);
                var sheet=reader.sheets[n];
                SampleRows(sheet.Lines,profile,folder,"pdf"+n,n==10?4:8);
                reader.RefreshSnapshot();
                await ArrangeReader(w,1260,850);
                if(n==2 && sheet.Lines[1].Done) {
                    sheet.SelectSample("inflammation");
                    var snippet=sheet.Lines[2];
                    var card=new ResultView();
                    card.SetSource(snippet.Source.TrimStart('•',' '));
                    card.DisplayTools(profile);
                    card.SetText("QuickGloss",snippet.Output.TrimStart('•',' '),true,false);
                    Render(card.Window,"paper-sentence",380,2);
                }
                ReaderLayout(w,"original-"+n,1260,850,2);
                ClickReader(w,"View");
                reader.ResetSplit();
                await ArrangeReader(w,1260,850);
                ReaderLayout(w,"paragraphs-"+n,1260,850,2);
                ClickReader(w,"View");
                if(n==2) {
                    // Same local image path as the reader's table inspector.
                    var page=await pdf.Page(6,stop);
                    var image=await Task.Run(()=>pdf.Pdf.PageImage(6,stop,true));
                    var part=page.FirstOrDefault(r=>r.HasTable && !r.Figure.Crop.IsEmpty);
                    if(part!=null) image=PdfSource.CropFigure(image,part.Figure)??image;
                    var prior=Application.Current.Windows.OfType<Window>().ToArray();
                    var table=new TableDesk(new TranslationClient(new SampleApi()),profile,null,false);
                    Window tableWindow=Application.Current.Windows.OfType<Window>().Except(prior).Single();
                    table.ImageReady(image);
                    await ArrangeReader(tableWindow,1050,785);
                    ReaderLayout(tableWindow,"table",1050,785,2);
                    tableWindow.Close();
                }
            }
        }

        static void GallerySettings(Options plan,PlanService service) {
            QuietTests.Verify();
            Environment.SetEnvironmentVariable("QG_SCENE_RENDER",readerImages);
            var api=new TranslationClient(service);
            var open=ApiProfile.New(Provider.OpenAI);
            open.Model="gpt-6-luna";open.FastTier="fast";open.Key="sk-test_local_00000000";
            plan.Others.Add(open);
            plan=plan.WithDefault(Scene.Printing,SceneChoice.From(open,Tier.Cloud));
            var pref=new Preferences(plan,api);
            var w=pref.Window;
            w.MaxHeight=850;w.Show();
            CycleScene(w,()=>((ComboBox)w.FindName("Model")).Items.Count==1);
            DrawScene(w,"paper-plan");
            pref.ShowAdvanced(p=>{
                p.MaxHeight=875;
                DrawScene(p,"paper-scenes");
                p.Close();
            });
            // Actual preflight counters for the pinned 16-page publisher PDF.
            var estimate=new PdfEstimate();
            estimate.Add(16,0,67628,0,306,1);
            var custom=plan.Select(new ApiProfile {Service=Provider.Custom,BaseUrl="https://example.invalid/v1",Model="example-model"});
            foreach(var o in new[]{plan,plan.Resolve(Scene.Printing),custom}) {
                bool approved=Panels.ConfirmPdf(w,o,estimate,p=>{
                    if(o.Service==Provider.Custom) {
                        ((TextBox)p.FindName("InputRate")).Text="0.8";
                        ((TextBox)p.FindName("OutputRate")).Text="2.4";
                    }
                    DrawScene(p,o.Subscription?"paper-allowance":o.Service==Provider.OpenAI?"paper-cost":"paper-custom");
                    p.Close();
                });
                Check(!approved,"gallery estimate only, no document submission");
            }
            Panels.OnLimit(w,plan,Scene.Reading,"本次对照阅读",p=>{DrawScene(p,"paper-limit");p.Close();});
            Check(service.Calls==0,"synthetic account did not run translations");
            w.Close();
        }

        // Replay only the original responses to the same passages. The renderer
        // cannot contact a provider, read the user's account or submit the paper.
        static void SampleRows(System.Collections.Generic.List<Passage> rows,Options options,string folder,string key,int limit) {
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            var batch=rows.Take(limit).Select((r,i)=>new {index=i,source=r.Source,heading=r.Heading,translate=r.InArticle}).ToArray();
            File.WriteAllText(Path.Combine(readerImages,key+"-passages.json"),json.Serialize(batch));
            if(Environment.GetEnvironmentVariable("QG_GALLERY_LAYOUT")=="1") return;
            foreach(var row in batch.Where(r=>r.translate)) {
                string path=Path.Combine(folder,options.Model,key+"-"+row.index+".json");
                var item=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(path));
                if((string)item["source"]!=row.source || (string)item["model"]!=options.Model ||
                    String.IsNullOrWhiteSpace(item["translation"] as string)) throw new InvalidDataException("Sample does not match the original");
                rows[row.index].Set((string)item["translation"],true);
                rows[row.index].TranslatedBy=options.Engine;
            }
        }

        static async Task ReaderGallery(DocumentReader reader) {
            var w=reader.Window;
            var address=(TextBox)w.FindName("Url");
            var divider=(Thumb)w.FindName("Divider");
            Func<bool> idle=()=>((Button)w.FindName("Stop")).Visibility==Visibility.Collapsed;
            address.Text="https://example.org/field-notes/along-the-river";
            ClickReader(w,"Browser");
            ReaderLayout(w,"07-browser-import",920,480,2);
            ClickReader(w,"DismissAccess");
            string html=@"<article><h1>A walk by the river</h1>
                <p>We left the village at sunrise and followed the river east. The path was still wet from the rain, and the only sound was the water moving over the stones.</p>
                <h2>The old bridge</h2>
                <p>By noon we had reached the old stone bridge. We sat in the shade of a willow and watched a small boat pass under the arch.</p>
                <p>On the other bank, a narrow flight of steps led up to a little café. From its terrace we could see the whole bend in the river.</p>
                <h2>The way home</h2>
                <p>We took the longer path back through the fields. By the time the first lights came on in the village, our shoes were dry.</p></article>";
            string[] translations={"河畔漫步","日出时，我们离开村庄，沿河向东走去。雨后的小路还湿着，四周只听得见流水掠过石头的声音。",
                "古桥","正午时分，我们走到了古老的石桥边。我们坐在柳荫下，看一叶小舟穿过桥洞。",
                "河对岸有一道窄窄的石阶，通往一家小咖啡馆。坐在露台上，整片河湾尽收眼底。",
                "归途","回去时，我们绕远走了穿过田野的那条路。村里刚亮起灯火，鞋子也已经干了。"};
            var article=WebSource.Parse(html,new Uri(address.Text),CancellationToken.None,null);
            reader.Load(t=>Task.FromResult(article),0);
            await WaitFor(idle);
            await ArrangeReader(w,1000,690);
            ReaderLayout(w,"06-article",1000,690,2);
            var paragraphs=await article.Page(0,CancellationToken.None);
            Check(paragraphs.Count==translations.Length,"article text extracted in order");
            for(int i=0;i<translations.Length;i++) paragraphs[i].Set(translations[i],true);
            var row=paragraphs[3];
            row.Marks=new System.Collections.Generic.List<TextMark>{new TextMark {
                Left=row.Source.IndexOf("stone bridge",StringComparison.Ordinal),LeftLength=12,
                Right=row.Output.IndexOf("石桥",StringComparison.Ordinal),RightLength=2}};
            row.NotifyMarks();
            ((CheckBox)w.FindName("AutoMatch")).IsChecked=true;
            ClickReader(w,"CloseMatch");
            ClickReader(w,"WebView");
            await ArrangeReader(w,1120,706);
            DragSplit(divider,145);
            await ArrangeReader(w,1120,706);
            ReaderLayout(w,"01-bilingual",1120,706,2);

            ClickReader(w,"Export");
            await ArrangeReader(w,1120,706);
            ReaderLayout(w,"10-export",1120,706,2);
            ClickReader(w,"CloseExport");

            string path=CreatePdf(DawnPage);
            Reading pdf;
            try { pdf=PdfSource.FromPrint("First light.pdf",File.ReadAllBytes(path)); }
            finally { File.Delete(path); }
            reader.Load(t=>Task.FromResult(pdf),0);
            await WaitFor(()=>idle() && reader.sheets.ContainsKey(0) && reader.sheets[0].Paper.Source!=null && reader.sheets[0].Lines!=null);
            var sheet=reader.sheets[0];
            string[] chinese={"湖畔晨光","日出前一小时，湖面平静如镜。远山还只是一道深蓝的轮廓，天空最下方已经泛起暖色。",
                "图 1　从西岸望去，晨光越过山脊，映在湖面上。","水上的声音",
                "天刚亮，芦苇丛中传来一声鸟鸣。对岸也有一只鸟应声而鸣。我们放下了手里的笔，静静地听着。",
                "等阳光照到栈桥上，微风已经吹散了倒影。我们收好望远镜，沿着松林间的小径往回走。"};
            Check(sheet.Lines.Count==chinese.Length,"PDF text extracted in order");
            for(int i=0;i<chinese.Length;i++) sheet.Lines[i].Set(chinese[i],true);
            await ArrangeReader(w,1120,785);
            DragSplit(divider,-70);
            await ArrangeReader(w,1120,785);
            reader.SetOptions(DemoOptions(),false);
            sheet.SelectSample("distant");
            ReaderLayout(w,"04-pdf-original",1120,785,2);
            sheet.SelectSample("ridge");
            await ArrangeReader(w,1000,682);
            ReaderLayout(w,"11-figure-legend",1000,682,2);
            ClickReader(w,"View");
            reader.ResetSplit();
            await ArrangeReader(w,1120,850);
            ReaderLayout(w,"05-pdf-paragraphs",1120,850,2);
        }

        // The page is built by the same small PDF writer as the reader tests.
        const string DawnPage=@"BT /F 26 Tf 43 716 Td (First light on the lake) Tj ET
BT /F 13 Tf 44 681 Td (An hour before sunrise, the lake was perfectly still. The distant hills were) Tj
0 -17 Td (a single dark blue line, but the sky was already warm along its lower edge.) Tj ET
q 44 427 462 208 re W n
1 .89 .72 rg 44 427 462 208 re f
.98 .75 .52 rg 44 537 462 52 re f
1 .97 .83 rg 349 573 m 349 590 336 603 319 603 c 302 603 289 590 289 573 c 289 556 302 543 319 543 c 336 543 349 556 349 573 c f
.79 .55 .42 rg 44 565 m 102 588 l 162 559 l 206 568 l 248 547 l 327 566 l 403 549 l 480 579 l 506 571 l 506 518 l 44 518 l f
.30 .46 .52 rg 44 576 m 125 543 l 179 550 l 213 538 l 275 524 l 358 542 l 433 529 l 506 565 l 506 493 l 44 493 l f
.10 .28 .34 rg 44 554 m 127 534 l 234 512 l 260 501 l 44 501 l f
.35 .63 .66 rg 44 427 462 82 re f
.52 .74 .72 rg 44 507 m 300 488 l 506 500 l 506 472 l 44 473 l f
.98 .83 .58 rg 305 507 31 2 re f 293 499 58 2 re f 302 493 39 2 re f 286 481 65 2 re f 303 472 44 2 re f 278 461 84 2 re f 302 450 43 2 re f
.10 .26 .31 rg 506 546 m 435 518 l 378 504 l 506 504 l f
.08 .22 .25 rg 44 485 m 98 467 l 140 461 l 175 445 l 266 427 l 44 427 l f
.08 .22 .25 RG 1.5 w 163 592 m 169 591 175 588 178 583 c 182 589 187 591 193 591 c S
202 604 m 206 603 210 602 212 598 c 215 602 218 603 222 603 c S
Q
BT /F 12 Tf 44 403 Td (Figure 1. Morning light over the ridge, seen from the western shore.) Tj ET
BT /F 17 Tf 44 357 Td (Sounds on the water) Tj ET
BT /F 13 Tf 44 326 Td (At first light a bird called from the reeds. Another answered from across) Tj
0 -17 Td (the water. We put our pencils down and listened.) Tj ET
BT /F 13 Tf 44 272 Td (By the time sunlight reached the pier, a breeze had broken the reflection.) Tj
0 -17 Td (We packed our binoculars and took the path back through the pines.) Tj ET
";
    }

    internal sealed partial class DocumentReader {
        internal sealed partial class PdfSheet {
            internal void SelectSample(string word) {
                var line=Runs.First(r=>r.Edges!=null && r.Text.Contains(word));
                int i=line.Text.IndexOf(word,StringComparison.Ordinal);
                start=new Point((line.Edges[i]+line.Edges[i+1])*Overlay.ActualWidth/2,
                    (line.Box.Top+line.Box.Height/2)*Overlay.ActualHeight);
                doubleClick=true;
                string value=DrawRange(start);
                if(value!=word) throw new InvalidDataException("Word selection failed.");
                reader.selectedSheet=this;
                reader.OfferSelection(value,Overlay.TranslatePoint(start,reader.selectionLayer));
            }
        }
    }
}
