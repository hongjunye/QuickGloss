using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickGloss {
    internal static partial class Tests {
        static int ExportTests(string directory) {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app); readerImages=directory;
            Directory.CreateDirectory(directory);
            Exception error=null;
            var frame=new DispatcherFrame();
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {await CheckExports(directory);}
                catch(Exception ex) {error=ex;}
                finally {frame.Continue=false;}
            }));
            Dispatcher.PushFrame(frame);
            if(error!=null) throw new Exception("Export checks",error);
            Console.WriteLine("Passed "+count+" export checks.");
            return 0;
        }
        static void CheckHistory(string directory) {
            var history=new ReadingHistory();
            for(int i=0;i<6;i++) history.Visit(new Uri("https://example.org/"+i));
            history.Visit(new Uri("https://example.org/2"));
            Check(history.Links.Count==5 && history.Links.First().EndsWith("/2") && history.Links.Last().EndsWith("/1"),
                "default history deduplicates and promotes links, discarding the oldest");
            history.Trim(110);
            for(int i=0;i<105;i++) history.Visit(new Uri("https://example.org/"+i));
            Check(history.Limit==100 && history.Links.Count==100,"history is capped at 100");
            history.Trim(2);
            string path=Path.Combine(directory,"sample-history.json");
            history.Save(path);
            var restored=ReadingHistory.Load(path);
            Check(restored.Limit==2 && restored.Links.SequenceEqual(history.Links) && !File.ReadAllText(path).Contains("Output"),
                "history stores only addresses and reader preferences");
            history.Trim(0); history.Visit(new Uri("https://example.org/"));
            Check(history.Links.Count==0,"zero disables history and clears its links");
        }
        static void CheckLegacy(string directory,Reading doc) {
            if(!Options.CanProtect()) return;
            string legacy=Path.Combine(directory,"legacy");
            var store=new FavoriteStore(legacy);
            var favorite=Favorite.Suggest(doc);
            store.Write(favorite,doc);
            string path=Directory.GetFiles(legacy,"*.qgf").Single();
            Func<object,byte[]> old=data=>ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data)),null,DataProtectionScope.CurrentUser);
            using(var output=new BinaryWriter(File.Create(path))) {
                var header=old(favorite);
                output.Write(header.Length); output.Write(header);
                output.Write(old(doc.AllRows.Select(SavedParagraph.Capture).ToList()));
            }
            var loaded=store.Read(doc.ArticleUrl);
            Check(loaded.AllRows.First().Done && loaded.AllRows.ElementAt(1).Marks.First().Complete,"version 1.19 encrypted favorites remain readable");
            store.Write(favorite,loaded);
            Check(Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("example.org"),"saving a legacy favorite converts it to local JSON blocks");
        }
        static async Task CheckExports(string directory) {
            CheckHistory(directory);
            foreach(bool share in new[]{true,false}) {
                var dialog=DocumentReader.ExportDialog("draft:test? .pdf",share,true);
                Check(DocumentReader.ValidExportPath(dialog) && dialog.FileName.EndsWith(share?".qgloss":".pdf"),"accept default export extension "+dialog.DefaultExt);
                dialog.FileName="test.txt";
                Check(!DocumentReader.ValidExportPath(dialog),"reject conflicting file extension");
            }
            var token=CancellationToken.None;
            var rows=new List<Passage> {
                new Passage(1,Heading,true){Level=1,Byline="Field notes  /  River trail"},
                new Passage(2,First),new Passage(3,Last),new Passage(4,"Figure 1. The valley at sunrise."),
                new Passage(5,"The way home",true){Level=2},
                new Passage(6,"Rain left a silver sheen on the road. After a short break, we turned back along the river.")
            };
            rows[0].Set("河畔漫步",true);
            rows[1].Set("日出时，我们沿着河岸向下游走，直到小径转向东方。",true);
            rows[1].Marks=new List<TextMark> {new TextMark {Left=3,LeftLength=7,Right=0,RightLength=2}};
            rows[2].Set("正午时分，我们已经走到了那座古老的石桥。",true);
            rows[2].Marks=new List<TextMark> {new TextMark {Left=Last.IndexOf("stone bridge"),LeftLength=12,Right=rows[2].Output.IndexOf("石桥"),RightLength=2}};
            var picture=new DrawingVisual();
            using(var dc=picture.RenderOpen()) {
                dc.DrawRectangle(Brushes.AliceBlue,null,new Rect(0,0,600,175));
                dc.DrawEllipse(Brushes.Orange,null,new Point(366,100),53,53);
                dc.DrawEllipse(Brushes.DarkSeaGreen,null,new Point(480,210),300,114);
                dc.DrawEllipse(Brushes.Teal,null,new Point(65,200),360,130);
            }
            var bmp=new RenderTargetBitmap(600,175,96,96,PixelFormats.Pbgra32);
            bmp.Render(picture); bmp.Freeze();
            rows[3].Figure=new ArticleFigure {Url=new Uri("https://example.org/figure.png?temporary=private"),Height=180,Label="图 1"};
            rows[3].Figure.Set(bmp,null); rows[3].Set("图 1　清晨的河谷。",true);
            rows[4].Set("归途",true);
            rows[5].Set("雨后的路面泛着银光。稍作休息后，我们沿河折返。",true);
            var doc=new Reading(Heading,rows){ArticleUrl=new Uri("https://example.org/trail?temporary=private")};
            CheckLegacy(directory,doc);
            var folded=WebSource.Parse("<article><div class='fig-section'><img src='/valley.jpg'><div class='fig-caption' hidden>"+
                "<span>Figure 3.</span> Winter view.<p>(A) Valley.</p><p>(B) Peaks.</p><div hidden>Exclude</div></div></div>"+
                "<figure><img src='/second.jpg'></figure><div class='figure-caption'>Figure 4. Summer.</div><p>Next paragraph.</p></article>","example.org",token);
            var figures=folded.AllRows.ToArray();
            Check(figures.Length==3 && figures[0].Source=="Winter view.\n(A) Valley.\n(B) Peaks." && figures[0].Figure.Label=="Figure 3" &&
                figures[1].Source=="Summer." && figures[2].Source=="Next paragraph.","nested and sibling captions stay with their figures, excluding hidden content");
            figures[0].Set("冬日。\n(A) 山谷。\n(B) 山峰。",true);
            figures[0].ToggleCaption();
            string foldedPath=Path.Combine(directory,"folded.qgloss");
            await DocumentReader.ExportTo(folded,foldedPath,true,true,token);
            var again=ReadingFile.Open(foldedPath,token).AllRows.First();
            Check(again.HasFigure && again.Source==figures[0].Source && again.Output==figures[0].Output && again.Figure.Picture==null,
                "share all caption lines and both languages even when image is unavailable or caption is toggled");
            var split=new Reading("Old snapshot",new List<Passage>{new Passage(1,""){Figure=rows[3].Figure},new Passage(2,"Figure 1. Morning.")});
            var joined=await ReadingFile.Capture(split,false,token);
            Check(joined.Pages[0].Count==1 && joined.Pages[0][0].Source=="Figure 1. Morning.","old detached captions rejoin matching figure exports");
            var handler=new SampleApi();
            var reader=new DocumentReader(new TranslationClient(handler),DemoOptions(),false,delegate {},new FavoriteStore(Path.Combine(directory,"sandbox")));
            var w=reader.Window;
            try {
                reader.Load(t=>Task.FromResult(doc),0);
                ClickReader(w,"WebView"); await ArrangeReader(w,1080,625);
                ClickReader(w,"Export"); await ArrangeReader(w,1080,625);
                ReaderLayout(w,"export",1080,625);
                ClickReader(w,"AsGloss"); ClickReader(w,"CloseExport");
                string shared=Path.Combine(directory,"walk.qgloss");
                doc.Identity="sample-export";
                Lexicon.Change(new[]{new[]{"river","河流"},new[]{"private phrase","隐私内容"},new[]{"iver","词中片段"},new[]{"石桥","translation only"}});
                string termsFile=Path.Combine(directory,"walk-terms.qgloss");
                await DocumentReader.ExportTo(doc,termsFile,true,true,token,null,true);
                Check(ReadingFile.Open(termsFile,token).ImportedTerms.Single().SequenceEqual(new[]{"river","河流"}),"share only whole terms occurring in source, never unmatched private entries or output");
                await DocumentReader.ExportTo(doc,termsFile,true,false,token,null,true);
                Check(ReadingFile.Open(termsFile,token).ImportedTerms==null,"source-only exports omit document terms even when requested");
                await DocumentReader.ExportTo(doc,shared,true,true,token);
                var file=ReadingFile.Open(shared,token);
                Check(file.ImportedTerms==null,"default export excludes document terms");
                var copy=file.AllRows.ToList();
                Check(file.Shared && file.ArticleUrl==null && copy[1].Output==rows[1].Output && copy[1].Marks.First().Complete &&
                    copy[3].Figure.Picture.PixelWidth==600 && copy[3].Figure.Url==null,"portable document restores both texts, marks and offline illustrations");
                using(var zip=new ZipArchive(File.OpenRead(shared),ZipArchiveMode.Read))
                using(var text=new StreamReader(zip.GetEntry("quickgloss.json").Open())) {
                    string manifest=text.ReadToEnd();
                    Check(!manifest.Contains("private") && !manifest.Contains("example.org") && !manifest.Contains("Key") && zip.Entries.Count==2,
                        "share package omits browsing history, figure addresses, credentials and settings");
                }
                reader.OpenFile(shared);
                await WaitFor(()=>((Button)w.FindName("Stop")).Visibility==Visibility.Collapsed);
                await ArrangeReader(w,1080,660);
                ReaderLayout(w,"shared",1080,660);
                var pairs=(ItemsControl)w.FindName("Pairs");
                Check(((Passage)pairs.Items[1]).Done && MarkedRun(ChildrenOfType<RichTextBox>(pairs.ItemContainerGenerator.ContainerFromIndex(1)).Last()).Text=="日出" && handler.Sent.Count==0,
                    "reopening a shared document loads highlights in paired view without the API");
                var legend=ChildrenOfType<Border>(pairs.ItemContainerGenerator.ContainerFromIndex(3)).Single(x=>x.Name=="Legend");
                Check(((SolidColorBrush)legend.Background).Color==Color.FromRgb(242,243,245),"shared figure uses a gray legend panel");
                string only=Path.Combine(directory,"original.qgloss");
                await DocumentReader.ExportTo(file,only,true,false,token);
                var left=ReadingFile.Open(only,token);
                Check(!left.AllRows.Any(p=>p.Done) && left.AllRows.ElementAt(1).Marks.First().Right<0 && rows[1].Marks.First().Right==0,
                    "original-only sharing strips target text and offsets without mutating the source");
                string path=CreatePdf();
                try {
                    var pdf=PdfSource.Open(path,token);
                    var first=(await pdf.Page(0,token))[1];
                    first.Set("日出时。",true); first.Marks=rows[1].Marks;
                    string pair=Path.Combine(directory,"paper.qgloss");
                    await DocumentReader.ExportTo(pdf,pair,true,true,token);
                    var back=ReadingFile.Open(pair,token);
                    var restored=(await back.Page(0,token))[1];
                    Check(back.Count==2 && back.Pdf.OriginalBytes.SequenceEqual(pdf.Pdf.OriginalBytes) && restored.Output==first.Output && restored.Marks.First().Complete,
                        "native PDF in a portable document retains pages, translation and marks");
                    back.Close(); pdf.Close();
                } finally {File.Delete(path);}
                var invalid=new SavedParagraph {Source="x",Marks=new List<TextMark>{new TextMark {Left=2,LeftLength=1}}};
                bool rejected=false;
                try {invalid.Validate();} catch(InvalidDataException) {rejected=true;}
                Check(rejected,"reject invalid highlight ranges");
                var longRow=new Passage(7,String.Concat(Enumerable.Repeat("We kept walking until the town came into view. ",75))+"Closing words.");
                longRow.Set(String.Concat(Enumerable.Repeat("我们沿着小径继续前行，直到远处的小镇映入眼帘。",70))+"旅途结束。",true);
                var print=new Reading(Heading,rows.Concat(new[]{longRow}).ToList());
                var numbered=new ReadingFile {Title="Reflow",OriginalPdf=true,Pages=new List<List<SavedParagraph>>{
                    new List<SavedParagraph>{new SavedParagraph{Source="Figure 1. Details."},new SavedParagraph{Source="(A) Morning."},
                        new SavedParagraph{Source="(B) Evening."},new SavedParagraph{Source="Each dot represents one observation."},
                        new SavedParagraph{Source="Figure 1 shows the results."}}}};
                string html=PdfExport.Html(numbered);
                Check(html.Contains("<section class='legend'>") && html.IndexOf("Each dot represents")<html.IndexOf("</section>") &&
                    html.IndexOf("</section>")<html.IndexOf("Figure 1 shows"),"shade numbered PDF panels without shading the following paragraph");
                foreach(bool both in new[]{true,false}) {
                    string outFile=Path.Combine(directory,both?"paired.pdf":"original.pdf");
                    string markup=PdfExport.Html(await ReadingFile.Capture(print,both,token));
                    Check(markup.Contains("background:#f2f3f5") && markup.Contains("</div><figcaption class='legend'><div class='label'>") &&
                        markup.IndexOf("Figure 1. The valley")<markup.IndexOf("</figcaption>") &&
                        markup.IndexOf("</figcaption>")<markup.IndexOf("The way home"),"one gray panel for figure number and entire caption, bilingual="+both);
                    await DocumentReader.ExportTo(print,outFile,false,both,token,Path.Combine(directory,"print-profile"));
                    using(var result=UglyToad.PdfPig.PdfDocument.Open(outFile)) {
                        string text=String.Concat(result.GetPages().Select(p=>p.Text));
                        var captionPage=result.GetPages().Single(p=>p.GetImages().Any());
                        Check(captionPage.Text.Contains("valley") && captionPage.Text.Contains("河谷")==both,
                            "figure and bilingual or source caption share a PDF page");
                        Check(result.NumberOfPages>1 && text.Contains("sunrise") && text.Contains("Closing") &&
                            text.Contains("日出")==both && text.Contains("旅途结束")==both,"selectable PDF and long paragraph pagination, bilingual="+both);
                    }
                }
                var legendRow=new Passage(1,"Opening caption. "+longRow.Source) {Figure=rows[3].Figure};
                legendRow.Set(longRow.Output,true);
                var expanded=new Reading(Heading,new List<Passage>{legendRow,rows[4]});
                string legendPath=Path.Combine(directory,"long-legend.pdf");
                await DocumentReader.ExportTo(expanded,legendPath,false,true,token,Path.Combine(directory,"print-profile"));
                using(var result=UglyToad.PdfPig.PdfDocument.Open(legendPath)) {
                    string content=String.Concat(result.GetPages().Select(p=>p.Text));
                    Check(result.NumberOfPages>1 && result.GetPage(1).Text.Contains("Opening") && content.Contains("Closing") &&
                        content.Contains("旅途结束") && content.Contains("home"),"long bilingual legend spans pages without dropping text");
                }
            } finally {w.Close();}
        }
    }
}
