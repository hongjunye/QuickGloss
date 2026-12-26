using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickGloss {
    // Test-only WPF replay, on a separate desktop. The manifest contains
    // public article coordinates and captured translations. Never fetch art,
    // call the translation API or operate the interactive desktop here.
    internal static partial class Tests {
        sealed class ReplayInput {
            public string id {get;set;}
            public string kind {get;set;}
            public string source {get;set;}
            public string url {get;set;}
            public string[] outputs {get;set;}
            public int page {get;set;}
            public int line {get;set;}
            public bool excerpt {get;set;}
            public bool picture {get;set;}
            public string continuation {get;set;}
        }
        static bool SameProse(RichTextBox element,string value) {
            return ProseText(element).Replace("\r\n","\n")==value.Replace("\r\n","\n").TrimEnd('\n');
        }
        static void VerifyPair(ItemsControl pairs,Passage row,bool textMode,int width) {
            var item=pairs.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
            if(item==null || item.ActualHeight<=0) throw new Exception("Row not laid out");
            var visible=ChildrenOfType<RichTextBox>(item).Where(box=>box.Visibility==Visibility.Visible &&
                box.ActualWidth>0 && box.ActualHeight>0).ToArray();
            var target=visible.FirstOrDefault(b=>SameProse(b,row.Output));
            if(target==null) throw new Exception("No exact answer at "+width+" in "+visible.Length+" panels, figure="+row.HasFigure);
            if(row.NeedsReview && !row.HasFigure) {
                var action=ChildrenOfType<Button>(item).FirstOrDefault(b=>Object.Equals(b.Tag,"Translate"));
                if(action==null || action.Opacity!=1 || !action.IsHitTestVisible ||
                    System.Windows.Automation.AutomationProperties.GetName(action)!=row.ReviewActionName)
                    throw new Exception("Missing comparison indicator");
            }
            if(!textMode || row.HasFigure) return;
            var source=visible.FirstOrDefault(b=>b!=target && SameProse(b,row.Source));
            if(source==null && row.Source==row.Output && visible.Length>=2) {
                source=visible.First(); target=visible.Last();
            }
            if(source==null) throw new Exception("Missing source at "+width);
            var left=source.TranslatePoint(new Point(),item);
            var right=target.TranslatePoint(new Point(),item);
            if(Math.Abs(left.Y-right.Y)>1.01 || left.X+source.ActualWidth>right.X+1 ||
                right.X+target.ActualWidth>item.ActualWidth+1 || source.ActualWidth<70 || target.ActualWidth<70)
                throw new Exception(String.Format("Alignment at {0}: {1} {2} vs {3} {4} row {5}",width,
                    left,source.ActualWidth,right,target.ActualWidth,item.ActualWidth));
        }
        static async Task VerifyCaptionJoin(DocumentReader reader,Passage first,int page,string expectation) {
            var window=reader.Window;
            await WaitFor(()=>reader.sheets.ContainsKey(page+1) &&
                reader.sheets[page+1].Lines!=null && reader.sheets[page+1].Paper.Source!=null);
            var upper=reader.sheets[page];var lower=reader.sheets[page+1];
            var join=first.Following;
            if(join==null || !join.IsCaption || join.Second.Preceding!=join ||
                join.Together()!=expectation || join.Page!=page+1 || !lower.Lines.Contains(join.Second))
                throw new Exception("Missing numbered caption continuation or text changed");
            if(!reader.FacsimileForReplay) ClickReader(window,"View");
            var panel=(Border)window.FindName("JoinPanel");
            foreach(int side in new[]{0,1}) {
                if(side==1) ClickReader(window,"View");
                await ArrangeReader(window,side==0?860:1160,690);
                var row=side==0?first:join.Second;
                var lines=side==0?upper.Items:lower.Items;
                var item=lines.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
                var button=ChildrenOfType<Button>(item).Single(b=>(string)b.Tag==(side==0?"ReadNext":"ReadEarlier"));
                if(button.Visibility!=Visibility.Visible || !button.IsEnabled || button.ActualWidth<30 ||
                    !(button.Content??"").ToString().Contains("图注")) throw new Exception("Missing figure control");
                if(side==0 && !upper.CheckCaptionLink(first,lower)) throw new Exception("Cross-page highlight");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await ArrangeReader(window,side==0?860:1160,690);
                if(panel.Visibility!=Visibility.Visible || ((TextBox)window.FindName("JoinOriginal")).Text!=expectation ||
                    !((TextBlock)window.FindName("JoinTitle")).Text.Contains("图注"))
                    throw new Exception("Joined caption preview differs");
                ClickReader(window,"CloseJoin");
                if(panel.Visibility!=Visibility.Collapsed) throw new Exception("Joined caption did not close");
            }
            if(!reader.FacsimileForReplay) ClickReader(window,"View");
        }
        static async Task ReplayPages(string root,string dir) {
            var json=new JavaScriptSerializer();
            var jobs=File.ReadAllLines(Path.Combine(dir,"replay.jsonl"),Encoding.UTF8)
                .Select(t=>json.Deserialize<ReplayInput>(t)).ToArray();
            if(jobs.Length==0 || jobs.Length>3600 || jobs.Any(t=>!Regex.IsMatch(t.id,@"^PMC\d{5,10}-[a-z0-9-]{2,45}$") ||
                !new[]{"article","archive","original","rendered","exposed"}.Contains(t.kind) ||
                t.outputs==null || t.outputs.Length<1 || t.outputs.Length>4 || t.outputs.Any(String.IsNullOrWhiteSpace)))
                throw new Exception("Invalid replay manifest");
            var transport=new SampleApi();
            var options=DemoOptions();
            options.Local.Private=true;
            var reader=new DocumentReader(new TranslationClient(transport),options,false,delegate{},new FavoriteStore(Path.Combine(dir,"test.favorites")));
            var window=reader.Window;
            var pairs=(ItemsControl)window.FindName("Pairs");
            var idle=(Button)window.FindName("Stop");
            var watch=Stopwatch.StartNew();
            int linked=0,total=0,frames=0,failed=0,books=0;
            var token=CancellationToken.None;
            try {
                using(var writer=new StreamWriter(Path.Combine(dir,"layout.jsonl"),false,new UTF8Encoding(false))) {
                    writer.AutoFlush=true;
                    await ArrangeReader(window,1060,690);
                    foreach(var group in jobs.GroupBy(t=>t.id.Split('-')[0]+"-"+t.kind)) {
                        QuietTests.Verify();
                        var item=group.First();
                        var key=item.id.Split('-')[0];
                        string folder=Path.Combine(root,"reading-pairs",key);
                        bool pdf=item.kind=="article";
                        var clock=Stopwatch.StartNew();
                        Reading book=null;
                        string active=item.id;
                        try {
                            if(pdf) book=await Task.Run(()=>PdfSource.Open(Path.Combine(folder,"article.pdf"),token));
                            else {
                                string html=File.ReadAllText(Path.Combine(folder,item.kind+".html"),Encoding.UTF8);
                                book=await Task.Run(()=>WebSource.Parse(html,new Uri(item.url),token,null));
                                foreach(var row in book.AllRows.Where(r=>r.HasFigure)) {
                                    row.Figure.Url=null; row.Figure.Fallback=null;
                                }
                            }
                            book.Shared=true;
                            // Resolve each excerpt on the actual page. HTML extraction
                            // logs index all paragraphs continuously, the UI pages them.
                            var selected=new Dictionary<ReplayInput,Passage>();
                            var views=new Dictionary<ReplayInput,int>();
                            var webRows=pdf?null:book.AllRows.ToList();
                            foreach(var job in group) {
                                active=job.id;
                                int page=job.page-1;
                                var row=pdf?(await book.Page(page,token))[job.line]:webRows[job.line];
                                if(!pdf) {
                                    for(page=0;page<book.Count;page++) if((await book.Page(page,token)).Contains(row)) break;
                                }
                                if(page>=book.Count || !(job.excerpt?row.Source.Trim().StartsWith(job.source,StringComparison.Ordinal):
                                    row.Source.Trim()==job.source)) throw new Exception("Selected text differs from article");
                                views[job]=page;selected[job]=row;
                                row.RestoreOutput(job.outputs[0]);
                            }
                            bool first=true;
                            foreach(var page in group.GroupBy(x=>views[x])) {
                                active=page.First().id;
                                if(first) reader.Load(t=>Task.FromResult(book),page.Key);
                                else if(pdf) reader.JumpPdf(page.Key);
                                else reader.Load(null,page.Key);
                                first=false;
                                await WaitFor(()=>idle.Visibility==Visibility.Collapsed);
                                if(pdf) await WaitFor(()=>reader.sheets.ContainsKey(page.Key) &&
                                    reader.sheets[page.Key].Paper.Source!=null && reader.sheets[page.Key].Lines!=null);
                                else if((string)pairs.Tag!="bilingual") ClickReader(window,"WebView");
                                int screens=0,maps=0;
                                // Verify new content in the same live row after each
                                // model switch. No assignment of untrusted XAML.
                                for(int t=0;t<item.outputs.Length;t++) {
                                    foreach(var job in page) selected[job].RestoreOutput(job.outputs[t]);
                                    foreach(int width in new[]{860,1160}) {
                                        if(pdf && !reader.FacsimileForReplay) ClickReader(window,"View");
                                        await ArrangeReader(window,width,690);
                                        var lines=pdf?reader.sheets[page.Key].Items:pairs;
                                        foreach(var job in page) {
                                            active=job.id;
                                            var row=selected[job];
                                            VerifyPair(lines,row,!pdf,width);
                                            if(pdf) {
                                                if(!reader.sheets[page.Key].CheckLink(row)) throw new Exception("Lost facsimile highlight");
                                                maps++;
                                            }
                                            screens++;
                                        }
                                        if(pdf) {
                                            ClickReader(window,"View");
                                            await ArrangeReader(window,width,690);
                                            if(reader.FacsimileForReplay) throw new Exception("Pair mode was not selected");
                                            foreach(var job in page) {
                                                active=job.id;
                                                VerifyPair(reader.sheets[page.Key].Items,selected[job],true,width);
                                                screens++;
                                            }
                                        }
                                    }
                                    if(pdf && !reader.FacsimileForReplay) ClickReader(window,"View");
                                }
                                int captionChecks=0;
                                foreach(var job in page) {
                                    var row=selected[job];
                                    if(job.continuation!=null) {
                                        await VerifyCaptionJoin(reader,row,page.Key,job.continuation);
                                        captionChecks++;
                                    }
                                    if(row.HasFigure && !row.HasTable) {
                                        row.ToggleCaption();
                                        if(row.CaptionText!=row.Source) throw new Exception("Caption source switch");
                                        row.ToggleCaption();
                                        if(row.CaptionText!=row.Output) throw new Exception("Caption translation switch");
                                    }
                                }
                                if(transport.Sent.Count!=0) throw new Exception("Unexpected replay request");
                                total+=page.Count();frames+=screens;linked+=maps;
                                writer.WriteLine(json.Serialize(new {key,kind=item.kind,page=page.Key+1,
                                    captionChecks,cases=page.Select(j=>j.id).ToArray(),prefixes=page.Count(j=>j.excerpt),
                                    figures=page.Count(j=>selected[j].HasFigure),screens,maps,elapsed=clock.ElapsedMilliseconds}));
                            }
                            books++;
                        } catch(Exception e) {
                            failed++;
                            writer.WriteLine(json.Serialize(new {key,kind=item.kind,active,error=e.Message,trace=e.StackTrace}));
                            Console.WriteLine("FAIL {0} {1}",active,e.Message);
                            if(failed>=8) break;
                        }
                        if(books%20==0) Console.WriteLine("Replayed {0} views, {1} examples in {2}ms",books,total,watch.ElapsedMilliseconds);
                    }
                }
            } finally {
                window.Close();
            }
            QuietTests.Verify();
            Check(failed==0 && total==jobs.Length && transport.Sent.Count==0,
                "paired UI replay "+books+" article views / "+total+" excerpts / "+frames+" layouts / "+linked+" mapped overlays / "+failed+" failed / no API requests");
        }
        static int RunReplay() {
            QuietTests.Verify();
            string name=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
            if(!Regex.IsMatch(name??"",@"\A[a-zA-Z0-9_-]{1,64}\z")) throw new ArgumentException("Replay folder");
            string root=Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"source","lib","140"));
            var hidden=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(hidden);
            var frame=new DispatcherFrame();
            Exception error=null;
            hidden.Dispatcher.BeginInvoke(new Action(async delegate {
                try {await ReplayPages(root,Path.Combine(root,name));}
                catch(Exception ex) {error=ex;}
                finally {frame.Continue=false;}
            }));
            Dispatcher.PushFrame(frame);
            if(error!=null) throw new Exception("Paired replay",error);
            return 0;
        }
    }

    internal sealed partial class DocumentReader {
        internal bool FacsimileForReplay {get {return facsimile;}}
        internal sealed partial class PdfSheet {
        internal bool CheckCaptionLink(Passage row,PdfSheet other) {
            var parts=new[]{row.Following.Second}.Concat(row.Following.Extra).ToArray();
            if(parts.Any(r=>!other.marks.ContainsKey(r) || other.marks[r].Count==0)) return false;
            var all=parts.SelectMany(r=>other.marks[r]).ToArray();
            Highlight(row);
            bool painted=all.All(x=>x.Opacity>0);
            Highlight(null);
            return painted && all.All(x=>x.Opacity==0);
        }
        internal bool CheckLink(Passage row) {
            var target=Items.ItemContainerGenerator.ContainerFromItem(row) as ContentPresenter;
            List<Border> areas;
            if(target==null || !marks.TryGetValue(row,out areas) || areas.Count==0 || row.Bounds.IsEmpty) return false;
            Highlight(row);
            bool painted=(string)target.Tag=="linked" && areas.All(x=>x.Opacity>0 && x.Width>0 && x.Height>0);
            Highlight(null);
            return painted && target.Tag==null && areas.All(x=>x.Opacity==0);
        }
        }
    }
}
