using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace QuickGloss {
    internal static partial class Tests {
        static async Task EnableRecognition(Window child,string name) {
            await ArrangeReader(child,1120,800);
            var toggle=ChildrenOfType<CheckBox>(child).Single(c=>c.Name=="EnableTableOcr");
            var read=ChildrenOfType<Button>(child).Single(b=>b.Name=="Recognize");
            var risk=ChildrenOfType<TextBlock>(child).Single(b=>b.Name=="OcrRisk");
            Check(toggle.IsChecked==false && !risk.IsVisible && !read.IsVisible &&
                !ChildrenOfType<TableCells>(child).Any() && ChildrenOfType<Image>(child).Any(im=>im.Source!=null && im.IsVisible),
                "preview only before OCR consent "+name);
            ReaderLayout(child,name+"-original",1120,800);
            read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!ChildrenOfType<TableCells>(child).Any() && toggle.IsEnabled,"inactive OCR blocked "+name);
            for(int n=0;n<2;n++) {
                toggle.IsChecked=true;
                await ArrangeReader(child,1120,800);
                Check(risk.IsVisible && risk.Text.Contains("误读数字") && read.IsEnabled &&
                    !ChildrenOfType<TableCells>(child).Any(),"risk before each explicit recognition "+n);
                if(n==0) toggle.IsChecked=false;
            }
            ReaderLayout(child,name+"-opt-in",1120,800);
            read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static int GridChecks(string dir,string[] files) {
            string root=Environment.GetEnvironmentVariable("QG_TEST_ROOT");
            Catalog.Root=Path.Combine(root,"Resources"); Catalog.Data=Path.Combine(root,"source","lib","130","test");
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);readerImages=dir;
            int rc=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate{
                var owner=new Window{ShowActivated=false,ShowInTaskbar=false,Width=500,Height=400};
                try {
                    QuietTests.Verify();owner.Show();
                    var api=new TranslationClient(new Fake());
                    var o=new Options{Direction=1};o.Local.Tier=Tier.Fast;
                    var token=CancellationToken.None;
                    var book=PdfSource.Open(files[0],token);
                    var second=await book.Page(1,token);
                    var mid=second.Single(r=>r.HasTable);
                    var first=(await book.Page(0,token)).Single(r=>r.HasTable);
                    var joined=await book.Combined(mid.Figure.Table,token);
                    Check(joined.Rows==24 && joined.JoinedCells==2 && joined.Text.Contains("precipitation during the winter period.") &&
                        joined.Text.Contains("measured after the first review."),"join both edges on reverse visit");
                    Check(first.Source.Contains("precipitation during the winter period.") && mid.Source.Contains("measured after the first review.") &&
                        !mid.Source.Contains("tion during the winter period."),"automatic cross-page cell repair without duplicates");
                    var newTable=(await book.Page(3,token)).Single(r=>r.HasTable);
                    Check(!newTable.Figure.Table.Previous && !newTable.Figure.Table.TailJoined &&
                        !(await book.Page(5,token)).Single(r=>r.HasTable).LinkedTable,"independent number, numeric rows and header mismatch");
                    book.Close();
                    var scan=PdfSource.Open(files[1],token);
                    for(int i=0;i<3;i++) {
                        var image=PdfSource.DecodeImage(scan.Pdf.Render(i,token));
                        var part=PdfSource.CropFigure(image,new Rect(.066,.067,.868,new[]{.242,.44,.34}[i]));
                        var t=await Task.Run(()=>TableOcr.Recognize(part,token));
                        var grid=t.Grid("");
                        Check(grid!=null && grid.Rows==new[]{6,26,15}[i] && grid.Widths.Length==new[]{4,4,2}[i],"OCR scanned page "+(i+1));
                        Console.WriteLine("SCAN "+i+" "+grid.Rows+"x"+grid.Widths.Length);
                        File.WriteAllText(Path.Combine(dir,"scan"+i+".tsv"),grid.Text);
                    }
                    scan.Close();
                    var bmp=PdfSource.DecodeImage(File.ReadAllBytes(files[2]));
                    var photo=await Task.Run(()=>TableOcr.Recognize(bmp,token));
                    var recognized=photo.Grid("");
                    Check(recognized!=null && recognized.Rows==15 && recognized.Widths.Length==2,"real bitmap columns");
                    foreach(bool linked in new[]{true,false}) {
                        var desk=new TableDesk(api,o,owner,linked);
                        Exception failure=null;bool done=false;
                        var inspect=app.Dispatcher.BeginInvoke(new Action(async delegate {
                            Window child=null;
                            try {
                                child=app.Windows.Cast<Window>().First(w=>w.Owner==owner);
                                if(!linked) await EnableRecognition(child,"table");
                                var action=ChildrenOfType<Button>(child).Single(b=>b.Name=="GridTranslate");
                                await WaitFor(()=>action.IsEnabled);
                                await ArrangeReader(child,1120,800);
                                ReaderLayout(child,linked?"combined":"ocr",1120,800);
                                if(linked) {
                                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                    await WaitFor(()=>action.IsEnabled);
                                    await ArrangeReader(child,1120,800);
                                    Check((string)action.Content=="查看原文" && ChildrenOfType<TextBox>(child).Count()==joined.Cells.Count &&
                                        ChildrenOfType<TextBox>(child).Any(c=>c.Text=="35"),"whole joined table translated in place");
                                    ReaderLayout(child,"combined-translation",1120,800);
                                } else {
                                    var edit=ChildrenOfType<TableCells>(child).Single();
                                    var cell=ChildrenOfType<TextBox>(edit).First(t=>t.Text=="Biome");
                                    cell.Text="Location";
                                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                    await WaitFor(()=>action.IsEnabled);
                                    Check((string)action.Content=="查看原文" && ChildrenOfType<TextBox>(child).Any(c=>c.Text=="地点"),"edited OCR feeds actual translation");
                                    await ArrangeReader(child,1120,800);
                                    ReaderLayout(child,"translated",1120,800);
                                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                    await ArrangeReader(child,1120,800);
                                    Check(ChildrenOfType<TextBox>(child).Any(c=>c.Text=="Location"),"original OCR correction retained");
                                    var toggle=ChildrenOfType<CheckBox>(child).Single(c=>c.Name=="EnableTableOcr");
                                    toggle.IsChecked=false;
                                    await ArrangeReader(child,1120,800);
                                    Check(!action.IsVisible && !edit.IsVisible && !ChildrenOfType<TableCells>(child).Any(t=>t.IsVisible),"unchecking returns to the original image");
                                    toggle.IsChecked=true;
                                    await ArrangeReader(child,1120,800);
                                    Check(ChildrenOfType<TextBox>(child).Any(c=>c.Text=="Location"),"switch preserves corrections");
                                }
                                done=true;
                            } catch(Exception e){failure=e;} finally {if(child!=null) child.Close();}
                        }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        desk.Show(ct=>{if(linked) desk.Display(joined);else desk.ImageReady(bmp);return Task.FromResult(0);});
                        if(failure!=null) throw failure;
                        Check(done && inspect.Status==System.Windows.Threading.DispatcherOperationStatus.Completed,"interactive grid "+linked);
                    }
                    if(files.Length>4) {
                        var complex=PdfSource.DecodeImage(File.ReadAllBytes(files[4]));
                        var desk=new TableDesk(api,o,owner,false);
                        Exception failure=null;bool done=false;
                        var panelTest=app.Dispatcher.BeginInvoke(new Action(async delegate {
                            var child=app.Windows.Cast<Window>().First(w=>w.Owner==owner);
                            try {
                                await EnableRecognition(child,"panel");
                                var choose=ChildrenOfType<ComboBox>(child).Single(c=>c.Name=="GridPanels");
                                await WaitFor(()=>choose.Items.Count==7 && choose.IsEnabled);
                                for(int k=0;k<7;k++) {
                                    choose.SelectedIndex=k;
                                    await ArrangeReader(child,1120,800);
                                    var row=(Passage)ChildrenOfType<TableCells>(child).Single().DataContext;
                                    Check(row.Figure.Table.Rows==(k==0?8:4) && row.Figure.Table.Widths.Length==new[]{7,3,8,8,3,8,8}[k],
                                        "independent subtable "+k);
                                    if(k!=1) continue;
                                    ReaderLayout(child,"panels",1120,800);
                                    var action=ChildrenOfType<Button>(child).Single(b=>b.Name=="GridTranslate");
                                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                    await WaitFor(()=>action.IsEnabled);
                                    await ArrangeReader(child,1120,800);
                                    var translated=(Passage)ChildrenOfType<TableCells>(child).Single().DataContext;
                                    Check(translated.Done && translated.Output.Contains("8972") &&
                                        translated.Output.Contains("女性\t男性") && translated.Output.Contains("偏斜程度最高"),"real subtable cell translation");
                                    ReaderLayout(child,"panels-translated",1120,800);
                                    File.WriteAllText(Path.Combine(dir,"panel.tsv"),translated.Output);
                                }
                                done=true;
                            } catch(Exception ex){failure=ex;} finally {child.Close();}
                        }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        desk.Show(ct=>{desk.ImageReady(complex);return Task.FromResult(0);});
                        if(failure!=null) throw failure;
                        Check(done && panelTest.Status==System.Windows.Threading.DispatcherOperationStatus.Completed,"all panel switches");
                    }
                    for(int i=2;i<Math.Min(4,files.Length);i++) {
                        var image=PdfSource.DecodeImage(File.ReadAllBytes(files[i]));
                        var t=await Task.Run(()=>TableOcr.Recognize(image,token));
                        var grid=t.Grid("");
                        Check(grid!=null && (i==2?grid.Rows==15 && grid.Widths.Length==2:grid.Rows==26 && grid.Widths.Length==4),"recognition grid "+i);
                        Console.WriteLine("REVIEW "+i+" "+String.Join(" | ",grid.Cells.Where(c=>c.Uncertain).Select(c=>c.Text)));
                        if(i==3) Check(grid.Cells.Single(c=>c.Row==22 && c.Column==1).Uncertain ||
                            grid.Cells.Single(c=>c.Row==22 && c.Column==1).Text=="Xuzhou-Suqian","uncertain place name flagged");
                        foreach(var tier in new[]{Tier.Fast,Tier.Balanced}) {
                            o.Local.Tier=tier;
                            Check(Catalog.Ready(o.Local.Active),"model "+o.Local.Active);
                            var row=new Passage(1,grid.Text){Figure=new ArticleFigure{Table=grid}};
                            await row.Translate(api,o,token,new PassageMemory());
                            var a=row.Source.Split('\t','\n');var b=row.Output.Split('\t','\n');
                            Check(a.Length==b.Length && row.Done && b.Any(x=>x.Any(ch=>ch>='一' && ch<='龥')),"real OCR cell translation "+i+" "+tier);
                            for(int k=0;k<a.Length;k++) if(System.Text.RegularExpressions.Regex.IsMatch(a[k],@"^[\d.%,() *+-]+$") && a[k]!=b[k]) throw new Exception("Changed value "+a[k]);
                            Check(a.Zip(b,(x,y)=>!x.EndsWith("%") || y.EndsWith("%")).All(v=>v),"percent retained "+tier);
                            File.WriteAllLines(Path.Combine(dir,"ocr-"+i+"-"+tier+".tsv"),a.Zip(b,(x,y)=>x+"\t"+y));
                            LocalEngine.Release();
                        }
                    }
                    rc=0;
                } catch(Exception ex){Console.WriteLine(ex);}
                finally {owner.Close();LocalEngine.Release();Lexicon.Close();app.Shutdown();}
            }));
            app.Run();return rc;
        }
    }
}
