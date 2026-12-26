using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Globalization;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        internal void DumpPage(int i,TextWriter log) {
            var p=pdf.GetPage(i+1);
            log.WriteLine("PAGE {0} {1} {2} {3} {4}",i+1,p.Paths.Count,p.Letters.Count,p.NumberOfImages,p.Width);
            foreach(var img in p.GetImages().Take(300)) {
                var r=img.BoundingBox;
                if(r.Width>p.Width*.08 || r.Height>p.Height*.07)
                    log.WriteLine("IMG {0:F3} {1:F3} {2:F3} {3:F3}",r.Left/p.Width,1-r.Top/p.Height,r.Right/p.Width,1-r.Bottom/p.Height);
            }
            var hist=new int[100];
            foreach(var path in p.Paths.Where(a=>!a.IsClipping)) {
                var b=path.GetBoundingRectangle();
                if(!b.HasValue) continue;
                var rect=b.Value;
                int y=(int)(100-50*(rect.Top+rect.Bottom)/p.Height);
                if(y>=0 && y<100) hist[y]++;
            }
            log.WriteLine("PATH "+String.Join("",hist.Select(j=>j==0?" ":j>100?"#":j>12?"+":j>3?"o":".")));
        }
    }
    internal static partial class Tests {
        static int FigureViews(string[] files,string dir,string targets) {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int rc=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                var backend=new SampleApi();
                bool mockTables=Environment.GetEnvironmentVariable("QG_TEST_TABLE_MOCK")=="1";
                readerImages=dir;
                try {
                    foreach(var group in targets.Split(',').Select(t=>t.Split('-')).GroupBy(t=>int.Parse(t[0]))) {
                        var reader=new DocumentReader(new TranslationClient(backend),mockTables?DemoOptions():new Options(),false,delegate{},new FavoriteStore(Path.Combine(Catalog.Data,"test-favorites")));
                        var window=reader.Window;
                        try {
                            QuietTests.Verify();
                            window.ShowActivated=false;
                            window.ShowInTaskbar=false;
                            window.Width=1150;window.Height=800;
                            window.Show();
                            reader.OpenPdf(files[group.Key-1]);
                            await WaitFor(()=>reader.sheets.ContainsKey(0));
                            await ArrangeReader(window,1150,800);
                            ClickReader(window,"View");
                            foreach(var target in group) {
                                int page=int.Parse(target[1])-1;
                                string name="reader-"+String.Join("-",target);
                                reader.JumpPdf(page);
                                await ArrangeReader(window,1150,800);
                                var scroll=(ScrollViewer)window.FindName("Scroll");
                                Action state=()=>Console.WriteLine("Target {0}, top {1}, offset {2}, resident {3}",page+1,reader.PageTop(page),scroll.VerticalOffset,String.Join(",",reader.sheets.Keys.Select(i=>i+1)));
                                state();
                                try {await WaitFor(()=>reader.sheets.ContainsKey(page) && reader.sheets[page].Lines!=null &&
                                    reader.sheets[page].Lines.Any(candidate=>candidate.HasFigure && candidate.Figure.Picture!=null));} catch {state();throw;}
                                await ArrangeReader(window,1150,800);
                                state();
                                Check(Math.Abs(reader.PageTop(page)-scroll.VerticalOffset)<2,"remains at requested PDF page "+name);
                                var sheet=reader.sheets[page];
                                var row=sheet.Lines.First(r=>r.HasFigure);
                                if(row.HasTable) {
                                    var expander=ChildrenOfType<Expander>(sheet.Items).First(e=>e.DataContext==row && e.IsVisible);
                                    Check(!expander.IsExpanded && !row.Done && row.Figure.Picture!=null &&
                                        ChildrenOfType<Button>(sheet.Items).Any(b=>b.Name=="TablePhoto" && b.DataContext==row.Figure && b.IsVisible),
                                        "PDF table defaults to its original picture "+name);
                                    ReaderLayout(window,name+"-original",1150,800);
                                    expander.IsExpanded=true;
                                    await ArrangeReader(window,1150,800);
                                    var cells=ChildrenOfType<TableCells>(sheet.Items).First(e=>e.IsVisible && e.DataContext==row);
                                    Check(cells.Children.Count==row.Figure.Table.Cells.Count &&
                                        ChildrenOfType<TextBox>(cells).Select(t=>t.Text).SequenceEqual(row.Figure.Table.Cells.Select(c=>c.Text)),
                                        "selectable original table cells "+name);
                                    var offset=cells.TranslatePoint(new Point(),scroll).Y;
                                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset+offset-80);
                                    await ArrangeReader(window,1150,800);
                                    ReaderLayout(window,name+"-cells",1150,800);
                                    expander.IsExpanded=false;
                                    if(mockTables) {
                                        var action=ChildrenOfType<Button>(sheet.Items).First(b=>b.Name=="TableTranslate" && b.DataContext==row);
                                        action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                        await WaitFor(()=>row.Done || row.Error!=null);
                                        await ArrangeReader(window,1150,800);
                                        var translated=row.Output.Split('\t','\n').Skip(1);
                                        Check(row.Done && expander.IsExpanded &&
                                            ChildrenOfType<TextBox>(cells).Select(c=>c.Text).SequenceEqual(translated) &&
                                            row.Output.Contains("2022\t550"),"translated grid and numeric cells "+name);
                                        ReaderLayout(window,name+"-translated",1150,800);
                                        action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                        await ArrangeReader(window,1150,800);
                                        Check(row.CaptionText==row.Source && ChildrenOfType<TextBox>(cells).Select(c=>c.Text)
                                            .SequenceEqual(row.Figure.Table.Cells.Select(c=>c.Text)),"restore original grid "+name);
                                        expander.IsExpanded=false;
                                    }
                                    reader.JumpPdf(page);
                                    await ArrangeReader(window,1150,800);
                                }
                                var photo=ChildrenOfType<Button>(sheet.Items).First(b=>b.DataContext==row.Figure);
                                Check(photo.ActualWidth>80 && photo.ActualHeight>60 && photo.ActualHeight<scroll.ViewportHeight-28,
                                    "complete preview fits viewport "+name);
                                if(row.Source.StartsWith("图 ") && row.Source.Length>100)
                                    Check(row.CaptionAction=="译成中文","caption direction ignores translated label");
                                ReaderLayout(window,name,1150,800);
                                photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                await ArrangeReader(window,1150,800);
                                var picture=(Image)window.FindName("Zoomed");
                                Check(picture.Source==row.Figure.Picture && picture.ActualWidth>120,"enlarged figure "+name);
                                ReaderLayout(window,name+"-zoom",1150,800);
                                ClickReader(window,"ZoomPage");
                                Check(picture.Source==sheet.Paper.Source && picture.Source!=null,"uncropped page "+name);
                                ClickReader(window,"ZoomPage");ClickReader(window,"CloseZoom");
                                Check(picture.Source==null,"release detail image "+name);
                                await ArrangeReader(window,1150,800);
                            }
                        } finally {window.Close();}
                    }
                    if(mockTables) Check(backend.Sent.Count>0 && !backend.Sent.Any(s=>s.Contains("\t") || s=="550"),
                        "mock requests keep columns separate and exclude numbers");
                    else Check(backend.Sent.Count==0,"reading test did not translate the source documents");
                    rc=0;
                } catch(Exception e) {Console.WriteLine(e);}
                finally {readerImages=null;app.Shutdown();}
            }));
            app.Run();
            return rc;
        }
        static string LogSnippet(string text,int limit) {
            int n=Math.Min(text.Length,limit);
            if(n>0 && Char.IsHighSurrogate(text[n-1])) n--;
            return text.Substring(0,n);
        }
        static int TranslateGrids(string dir,string[] files,string urls) {
            string root=Environment.GetEnvironmentVariable("QG_TEST_ROOT");
            Catalog.Root=Path.Combine(root,"Resources");
            Catalog.Data=Path.Combine(root,"source","lib","130","test");
            var handler=new Fake();var api=new TranslationClient(handler);
            using(var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(12))) try {
                var token=cancel.Token;
                var source=new List<Passage>();
                foreach(string file in files.Take(2)) {
                    var book=PdfSource.Open(file,token);
                    using(var pdf=book.Pdf) {
                        int page=source.Count==0?4:10;
                        source.Add(pdf.Extract(page,token).First(r=>r.HasTable));
                    }
                }
                var article=WebSource.Parse(File.ReadAllText(Path.ChangeExtension(files[0],".html")),
                    new Uri(urls.Split('|')[0]),token,null);
                source.Add(article.AllRows.First(r=>r.HasTable));
                if(files.Length>2) {
                    var book=PdfSource.Open(files[2],token);
                    using(var pdf=book.Pdf) source.Add(pdf.Extract(17,token).First(r=>r.HasTable));
                }
                foreach(var tier in new[]{Tier.Fast,Tier.Balanced}) {
                    var o=new Options{Direction=1};o.Local.Tier=tier;
                    Check(Catalog.Ready(o.Local.Active),"actual offline model "+o.Local.Active);
                    for(int n=0;n<source.Count;n++) {
                        var input=source[n];var row=new Passage(1,input.Source){Figure=input.Figure};
                        var watch=System.Diagnostics.Stopwatch.StartNew();
                        row.Translate(api,o,token,new PassageMemory()).GetAwaiter().GetResult();
                        string[] left=row.Source.Split('\t','\n'),right=row.Output.Split('\t','\n');
                        Check(row.Done && left.Length==right.Length && row.TableExpanded &&
                            row.Source.Where(c=>c=='\n'||c=='\t').SequenceEqual(row.Output.Where(c=>c=='\n'||c=='\t')),
                            "translated shape "+o.Local.Active+" "+n);
                        File.WriteAllLines(Path.Combine(dir,o.Local.Active+"-"+n+".tsv"),left.Zip(right,(a,b)=>a+"\t"+b));
                        Check(right.Any(s=>System.Text.RegularExpressions.Regex.IsMatch(s,"[一-龥]")),"translated text "+o.Local.Active+" "+n+" in "+watch.ElapsedMilliseconds+" ms");
                        for(int j=1;j<left.Length;j++)
                            if(System.Text.RegularExpressions.Regex.IsMatch(left[j],@"^[\d.,() %*+−-]+$|^[A-Z]{1,6}$"))
                                if(left[j].Trim()!=right[j].Trim()) throw new InvalidDataException("Changed table marker "+left[j]);
                        row.ToggleCaption();
                        Check(row.CaptionText==row.Source,"original cells after toggle");
                    }
                    LocalEngine.Release();
                }
            } finally {LocalEngine.Release();Lexicon.Close();}
            return 0;
        }
        static int FigureChecks() {
            QuietTests.Verify();
            Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
            string dir=Environment.GetEnvironmentVariable("QG_FIGURE_TEST_OUTPUT");
            var files=(Environment.GetEnvironmentVariable("QG_FIGURE_TEST_INPUTS")??"").Split('|');
            if(String.IsNullOrWhiteSpace(dir) || files.Any(f=>!File.Exists(f))) throw new ArgumentException("Provide sample PDF paths and an output directory.");
            Directory.CreateDirectory(dir);
            if(Environment.GetEnvironmentVariable("QG_REOPEN_TEST")=="1") return ReopenChecks(dir,files[0]);
            if(Environment.GetEnvironmentVariable("QG_GRIDTEST")=="1") return GridChecks(dir,files);
            if(Environment.GetEnvironmentVariable("QG_OCR")=="1") {
                Catalog.Root=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources");
                foreach(var file in files) {
                    var img=PdfSource.DecodeImage(File.ReadAllBytes(file));
                    var t=System.Threading.Tasks.Task.Run(()=>TableOcr.Recognize(img,CancellationToken.None,Environment.GetEnvironmentVariable("QG_CHINESE_OCR")=="1")).GetAwaiter().GetResult();
                    string key=Path.GetFileNameWithoutExtension(file);
                    Console.WriteLine("OCR {0} {1} {2}x{3} words={4} h={5} v={6}",key,t.Language,t.Width,t.Height,t.Words.Count,String.Join(",",t.Horizontal),String.Join(",",t.Vertical));
                    var grids=t.Grids(key);
                    for(int j=0;j<grids.Count;j++) {
                        var grid=grids[j];
                        var name=key+(grids.Count>1?"-"+(j+1):"");
                        if(grid==null) {Console.WriteLine("NO GRID "+name);continue;}
                        Console.WriteLine("OCRGRID "+name+" "+grid.Rows+"x"+grid.Widths.Length);
                        File.WriteAllText(Path.Combine(dir,name+".tsv"),grid.Text);
                    }
                    File.WriteAllLines(Path.Combine(dir,key+".words"),t.Words.Select(w=>String.Join("\t",w.L,w.T,w.R,w.B,w.Text)));
                }
                return 0;
            }
            string pairs=Environment.GetEnvironmentVariable("QG_FIGURE_HTML");
            if(Environment.GetEnvironmentVariable("QG_REAL_TABLES")=="1") return TranslateGrids(dir,files,pairs);
            if(!String.IsNullOrEmpty(pairs)) {
                string[] pages=pairs.Split('|');
                if(pages.Length!=files.Length) throw new InvalidDataException("Unpaired HTML inputs");
                for(int p=0;p<files.Length;p++) {
                    var source=Path.ChangeExtension(files[p],".html");
                    var article=WebSource.Parse(File.ReadAllText(source),new Uri(pages[p]),CancellationToken.None,null);
                    if(Environment.GetEnvironmentVariable("QG_LAYOUT_DIAGNOSTICS")=="1")
                        File.WriteAllLines(Path.Combine(dir,(p+1)+".article.tsv"),article.AllRows.Select(r=>
                            (r.HasTable?"TABLE":r.HasFigure?"FIG":"TEXT")+"\t"+r.Source.Replace('\n','|')));
                    using(var output=new StreamWriter(Path.Combine(dir,(p+1)+".web.tsv"))) {
                        foreach(var row in article.AllRows.Where(r=>r.HasFigure && !r.HasTable)) {
                            var f=row.Figure;
                            output.WriteLine("{0}\t{1}\t{2}\t{3}",f.Label,f.Url,f.Fallback,
                                row.Source.Replace('\n',' ').Replace('\r',' ').Replace('\t',' '));
                        }
                    }
                }
                var cache=Environment.GetEnvironmentVariable("QG_FIGURE_ASSETS");
                if(!String.IsNullOrEmpty(cache)) return CheckPairedWeb(dir,files,pages,cache);
                if(Environment.GetEnvironmentVariable("QG_WEB_ONLY")=="1") return 0;
            }
            string view=Environment.GetEnvironmentVariable("QG_FIGURE_UI");
            if(!String.IsNullOrWhiteSpace(view)) return FigureViews(files,dir,view);
            int n=0,total=0;
            string expected=Environment.GetEnvironmentVariable("QG_FIGURE_TEST_BOUNDS");
            var bounds=new Dictionary<string,double[]>();
            var kind=new Dictionary<string,string>();
            if(!String.IsNullOrWhiteSpace(expected)) {
                foreach(string line in File.ReadAllLines(expected)) {
                    if(line.Length==0 || line.StartsWith("#")) continue;
                    var columns=line.Split('\t');
                    kind.Add(columns[0],columns[5]);
                    bounds.Add(columns[0],columns.Skip(1).Take(4).Select(v=>Double.Parse(v,CultureInfo.InvariantCulture)).ToArray());
                }
            }
            var token=CancellationToken.None;
            foreach(string file in files) {
                var book=PdfSource.Open(file,token);
                string id=(++n).ToString();
                using(var log=new StreamWriter(Path.Combine(dir,id+".txt"))) using(var pdf=book.Pdf) {
                    for(int i=0;i<book.Count;i++) {
                        var layer=new List<PdfRun>();
                        var passages=pdf.Extract(i,token,layer);
                        if(Environment.GetEnvironmentVariable("QG_LAYOUT_DIAGNOSTICS")=="1") {
                            if(Environment.GetEnvironmentVariable("QG_LAYOUT_PAGES")!=null &&
                                Environment.GetEnvironmentVariable("QG_LAYOUT_PAGES").Split(',').Contains(id+"-"+(i+1)))
                                File.WriteAllBytes(Path.Combine(dir,"page-"+id+"-"+(i+1)+".png"),pdf.Render(i,token));
                            using(var dump=new StreamWriter(Path.Combine(dir,id+"-"+(i+1)+".tsv"))) {
                                foreach(var l in layer) {
                                    if(l.Edges!=null && l.Edges.Length!=l.Text.Length+1) throw new InvalidDataException("Character mapping mismatch");
                                    dump.WriteLine("RUN\t"+l.Text);
                                }
                                foreach(var row in passages) dump.WriteLine("ROW\t"+row.Source.Replace("\n"," | "));
                            }
                        }
                        pdf.DumpPage(i,log);
                        foreach(var l in layer) log.WriteLine("RUN {0:F3} {1:F3} {2:F3} {3:F3} {4}",l.Box.Left,l.Box.Top,l.Box.Right,l.Box.Bottom,LogSnippet(l.Text,28));
                        log.WriteLine("ROWS "+passages.Count);
                        foreach(var row in passages) log.WriteLine("ROW {0:F3} {1:F3} {2:F3} {3:F3} {4} {5}",row.Bounds.Left,row.Bounds.Top,row.Bounds.Right,row.Bounds.Bottom,row.Source.Length,LogSnippet(row.Source,22));
                        BitmapSource page=null;
                        int k=0,tableIndex=0;
                        foreach(var row in passages.Where(x=>x.HasFigure)) {
                            var fig=row.Figure; var box=fig.Crop;
                            string name=id+"-"+(i+1)+"-"+(row.HasTable?"table"+(++tableIndex):(++k).ToString());
                            if(row.HasTable) {
                                var table=fig.Table;
                                if(row.LinkedTable) {
                                    Console.WriteLine("LINK "+name+" "+table.Previous+" "+table.Next+" "+table.HeadJoined+" "+table.TailJoined+" "+table.JoinedCells);
                                    if(!table.Previous && table.Next && Environment.GetEnvironmentVariable("QG_JOIN")=="1") {
                                        int from,to;var merged=pdf.Joined(table,token,out from,out to);
                                        File.WriteAllText(Path.Combine(dir,name+".joined"),merged.Text);
                                        Console.WriteLine("JOIN "+name+" "+(from+1)+"-"+(to+1)+" "+merged.Rows+"x"+merged.Widths.Length+" cells="+merged.JoinedCells);
                                    }
                                }
                                Console.WriteLine("TABLE {0} {1}x{2} cells={3} {4}",name,table.Rows,table.Widths.Length,table.Cells.Count,fig.Label);
                                using(var output=new StreamWriter(Path.Combine(dir,name+".cells"))) {
                                    foreach(var cell in table.Cells) output.WriteLine("{0}\t{1}\t{2}\t{3}\t{4}",cell.Row,cell.Column,cell.Down,cell.Across,cell.Text);
                                }
                            }
                            if(!row.HasTable && !String.IsNullOrEmpty(pairs)) File.WriteAllText(Path.Combine(dir,name+".caption"),row.Source);
                            Console.WriteLine("CROP {0} {1:F4} {2:F4} {3:F4} {4:F4} {5} {6}",name,box.Left,box.Top,box.Right,box.Bottom,row.Source.Length,fig.Label);
                            if(!row.HasTable) total++;
                            if(Environment.GetEnvironmentVariable("QG_SKIP_RENDER")=="1") continue;
                            if(page==null) using(var stream=new MemoryStream(pdf.Render(i,token))) page=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                            var bmp=PdfSource.CropFigure(page,fig);
                            if(bmp==null || bmp.PixelWidth<50 || bmp.PixelHeight<40) throw new InvalidDataException("Empty crop "+name);
                            if(!row.HasTable && (!String.IsNullOrWhiteSpace(expected) || !String.IsNullOrEmpty(pairs))) {
                                int x=0,y=0;
                                var part=bmp as CroppedBitmap;
                                while(part!=null) {
                                    x+=part.SourceRect.X;y+=part.SourceRect.Y;
                                    part=part.Source as CroppedBitmap;
                                }
                                var actual=new[]{1.0*x/page.PixelWidth,1.0*y/page.PixelHeight,
                                    (double)(x+bmp.PixelWidth)/page.PixelWidth,(double)(y+bmp.PixelHeight)/page.PixelHeight};
                                double[] target;
                                Console.WriteLine("PIXELS "+name+" "+String.Join(" ",actual.Select(v=>v.ToString("F4"))));
                                if(!String.IsNullOrWhiteSpace(expected)) {
                                    if(!bounds.TryGetValue(name,out target)) throw new InvalidDataException("Unexpected figure "+name);
                                    for(int edge=0;edge<4;edge++) {
                                        double extra=(actual[edge]-target[edge])*(edge<2?-1:1);
                                        if(extra<-.004 || extra>.024) throw new InvalidDataException("Unexpected figure edge "+name+" edge "+edge);
                                    }
                                    Check(kind[name]==(row.Source.Length!=0?"caption":fig.Label.Contains("图注见下一页")?"next":"inline"),"original bounds and legend location "+name);
                                    bounds.Remove(name);
                                }
                            }
                            var png=new PngBitmapEncoder();
                            png.Frames.Add(BitmapFrame.Create(bmp));
                            using(var output=File.Create(Path.Combine(dir,name+".png"))) png.Save(output);
                        }
                    }
                    Console.WriteLine("Document {0}: {1} pages.",id,book.Count);
                }
            }
            if(bounds.Count!=0) throw new InvalidDataException("Missing figures "+String.Join(" ",bounds.Keys));
            Console.WriteLine("Extracted {0} pictures",total);
            return 0;
        }
    }
}
