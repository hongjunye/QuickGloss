// Isolated acceptance run on public CC BY articles. The local content and
// parsed paragraphs stay in the QA directory, outside every release bundle.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Tests {
        static object PaperParagraph(Passage row) {return PaperParagraph(row,null);}
        static object PaperParagraph(Passage row,PdfTable together) {
            var figure=row.Figure;
            return new {
                source=row.Source,math=row.MathRuns,display=row.DisplayMath,heading=row.Heading,level=row.Level,byline=row.Byline,
                previous=row.Preceding==null || row.Preceding.IsCaption?null:row.Preceding.First.Number,
                captionFrom=row.Preceding!=null && row.Preceding.IsCaption?row.Preceding.First.Number:null,
                captionJoin=row.Preceding!=null && row.Preceding.IsCaption && row.Preceding.Second==row?row.Preceding.Together():null,
                kind=row.HasTable?"table":figure==null?"text":figure.TableVisual?"table-image":"figure",
                caption=figure==null?null:figure.Label,
                joined=together==null?null:together.Cells.Select(c=>new {r=c.Row,c=c.Column,text=c.Text}).ToArray(),
                cells=!row.HasTable?null:figure.Table.Cells.Select(c=>new {r=c.Row,c=c.Column,text=c.Text}).ToArray()
            };
        }
        static bool SamePositions(List<PdfRun> a,List<PdfRun> b) {
            if(a.Count!=b.Count) return false;
            for(int n=0;n<a.Count;n++) {
                var x=a[n];var y=b[n];
                if(x.Text!=y.Text || x.Box!=y.Box || (x.Edges==null)!=(y.Edges==null) ||
                    (x.Edges!=null && !x.Edges.SequenceEqual(y.Edges))) return false;
            }
            return true;
        }
        // Alternate the order of a complete extraction and a coordinate-
        // only rebuild on the same warmed file. A cache hit is independent
        // of either timed branch and never touches a model or service.
        static void LayerTiming(string root) {
            var name=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
            if(name==null || !Regex.IsMatch(name,@"\A[A-Za-z0-9_-]{1,64}\z")) throw new InvalidDataException();
            var dir=Path.Combine(root,name);
            var json=new JavaScriptSerializer();
            int count=0,failed=0;
            using(var writer=new StreamWriter(new FileStream(Path.Combine(dir,"layers.jsonl"),FileMode.CreateNew),new UTF8Encoding(false)))
            foreach(var line in File.ReadAllLines(Path.Combine(dir,"cases.tsv"))) {
                var pair=line.Split('\t');
                if(pair.Length!=3 || pair[1]!="article.pdf" || !Regex.IsMatch(pair[0],@"\APMC[0-9]{5,10}\z")) throw new InvalidDataException();
                using(var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(5))) {
                    var token=cancel.Token;
                    var book=PdfSource.Open(Path.Combine(root,"reading-pairs",pair[0],"article.pdf"),token);
                    using(var pdf=book.Pdf) {
                        for(int i=0;i<book.Count;i++) {
                            var resident=new List<PdfRun>();
                            var rows=book.Page(i,token,resident).GetAwaiter().GetResult();
                            var full=new List<PdfRun>();var restore=new List<PdfRun>();var warm=new List<PdfRun>();
                            var clock=Stopwatch.StartNew();
                            var again=book.Page(i,token,warm).GetAwaiter().GetResult();
                            double cached=clock.Elapsed.TotalMilliseconds;
                            double all=0,coordinates=0;
                            for(int phase=0;phase<2;phase++) {
                                clock.Restart();
                                if((count+phase)%2==0) {
                                    pdf.Extract(i,token,full);
                                    all=clock.Elapsed.TotalMilliseconds;
                                } else {
                                    pdf.RebuildLayer(i,token,restore);
                                    coordinates=clock.Elapsed.TotalMilliseconds;
                                }
                            }
                            bool ok=rows==again && SamePositions(resident,warm) &&
                                SamePositions(resident,full) && SamePositions(full,restore);
                            writer.WriteLine(json.Serialize(new {key=pair[0],page=i+1,cached,all,coordinates,ok,runs=resident.Count,
                                chars=resident.Sum(x=>x.Text.Length),hit=resident.Count>0 && resident[0]==warm.FirstOrDefault()}));
                            if(!ok) failed++;
                            count++;
                        }
                        writer.Flush();
                    }
                }
                Console.WriteLine("layers {0} pages {1} differences {2}",pair[0],count,failed);
            }
            Check(failed==0 && count>0,"verified complete selection layers on "+count+" pages; differences "+failed);
        }
        static void ReadingPapers(string root) {
            string group=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
            if(group==null || !Regex.IsMatch(group,@"\A[A-Za-z0-9_-]{1,64}\z")) throw new InvalidDataException("Missing test folder");
            string input=Path.Combine(root,"reading-pairs"),folder=Path.Combine(root,group);
            var jobs=File.ReadAllLines(Path.Combine(folder,"cases.tsv"),Encoding.UTF8).Select(s=>s.Split('\t')).ToArray();
            var json=new JavaScriptSerializer {MaxJsonLength=12000000};
            var utf=new UTF8Encoding(false);
            int failures=0;
            foreach(var job in jobs) {
                if(job.Length!=3 || !Regex.IsMatch(job[0],@"\APMC[0-9]{5,10}\z") ||
                   !Regex.IsMatch(job[1],@"\A(?:article\.pdf|(?:original|archive|rendered|exposed)\.html)\z"))
                    throw new InvalidDataException("Unrecognized test case");
                var file=Path.Combine(input,job[0],job[1]);
                var path=Path.Combine(folder,job[0]+"-"+job[1]+".jsonl");
                using(var stop=new CancellationTokenSource(TimeSpan.FromMinutes(4)))
                using(var writer=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read),utf)) {
                    writer.AutoFlush=true;
                    var timer=Stopwatch.StartNew();
                    int total=0;
                    try {
                        if(job[1]=="article.pdf") {
                            var book=PdfSource.Open(file,stop.Token);
                            using(var pdf=book.Pdf) {
                                double load=timer.Elapsed.TotalMilliseconds;
                                List<Passage> prior=null;
                                for(int page=0;page<book.Count;page++) {
                                    var clock=Stopwatch.StartNew();
                                    var rows=pdf.Extract(page,stop.Token);
                                    PageJoin.Link(prior,rows,page);
                                    prior=rows;
                                    var data=rows.Select(r=>{
                                    var tab=r.HasTable?r.Figure.Table:null;
                                    if(tab==null || tab.Previous || !tab.Next ||
                                        Environment.GetEnvironmentVariable("QG_PAPER_JOINED")!="1") return PaperParagraph(r);
                                    int first,last;
                                    try {
                                        var joined=pdf.Joined(tab,stop.Token,out first,out last);
                                        return PaperParagraph(r,last>first || joined.Rows>tab.Rows?joined:null);
                                    } catch(Problem) {return PaperParagraph(r);}
                                }).ToArray();
                                    clock.Stop();
                                    total+=data.Length;
                                    writer.WriteLine(json.Serialize(new {page=page+1,load=page==0?load:0,ms=clock.Elapsed.TotalMilliseconds,rows=data}));
                                }
                            }
                        } else {
                            var html=File.ReadAllText(file,Encoding.UTF8);
                            var book=WebSource.Parse(html,new Uri(job[2]),stop.Token,null);
                            var data=book.AllRows.Select(PaperParagraph).ToArray();
                            total=data.Length;
                            writer.WriteLine(json.Serialize(new {page=1,title=book.Title,load=0,ms=timer.Elapsed.TotalMilliseconds,rows=data}));
                        }
                        if(total==0) throw new InvalidDataException("No reading passages");
                    } catch(Exception e) {
                        ++failures;
                        writer.WriteLine(json.Serialize(new {error=e.GetType().Name,ms=timer.Elapsed.TotalMilliseconds}));
                    }
                    Console.WriteLine("{0} {1} {2} passages {3:f1} ms",job[0],job[1],total,timer.Elapsed.TotalMilliseconds);
                }
            }
            Check(jobs.Length>0 && failures==0,"parsed all "+jobs.Length+" independent article inputs ("+failures+" errors)");
        }
    }
}
