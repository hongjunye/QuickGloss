using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace QuickGloss {
    internal static partial class Tests {
        const string Heading="A walk by the river";
        const string First="At sunrise we followed the water downstream until the trail turned east.";
        const string Last="By noon we had reached the old stone bridge.";
        static string PrintedPanel(int left,int first,int rows) {
            var code=new StringBuilder();
            int[] x={left,left+68,left+106,left+144,left+182,left+220};
            code.AppendFormat("BT /F 9 Tf {0} 707 Td (Table 6. {1}) Tj ET\n",left+3,first==0?"Daily observations":"Continued");
            code.AppendFormat("0.85 g {0} 638 220 54 re f 0 g 0.4 w\n",left);
            for(int level=0;level<=3+rows;level++) {
                int y=level<=3?692-18*level:638-24*(level-3);
                for(int j=(level==1 || level==2?1:0);j<5;j++)
                    code.AppendFormat("{0} {1} m {2} {1} l S\n",x[j],y,x[j+1]);
            }
            code.AppendFormat("BT /F 9 Tf {0} 679 Td (Weather stations) Tj ET\n",x[1]+3);
            code.AppendFormat("BT /F 9 Tf {0} 661 Td (Morning) Tj 76 0 Td (Evening) Tj ET\n",x[1]+3);
            code.AppendFormat("BT /F 9 Tf {0} 643 Td (Station) Tj 68 0 Td (Mean) Tj 38 0 Td (SD) Tj 38 0 Td (Mean) Tj 38 0 Td (SD) Tj ET\n",x[0]+3);
            for(int row=0;row<rows;row++) {
                int ordinal=first+row;
                code.AppendFormat("BT /F 9 Tf {0} {1} Td (Site {2}) Tj 68 0 Td ({3}) Tj 38 0 Td (2.1) Tj 38 0 Td ({4}) Tj 38 0 Td (1.2) Tj ET\n",
                    left+3,622-row*24,ordinal,ordinal+20,ordinal+30);
            }
            return code.ToString();
        }
        static async Task ParallelTableChecks(CancellationToken token) {
            var path=CreatePdf(PrintedPanel(35,0,21)+PrintedPanel(295,21,9)+
                "BT /F 9 Tf 298 376 Td (End of the printed table.) Tj ET\n");
            try {
                var book=PdfSource.Open(path,token);
                try {
                    var page=await book.Page(0,token);
                    var grids=page.Where(r=>r.HasTable).Select(r=>r.Figure.Table).OrderBy(t=>t.PageBox.Left).ToArray();
                    Check(grids.Length==2 && grids[0].Next && grids[1].Previous && !grids[0].Previous &&
                        !grids[1].Next && grids.All(t=>t.HeaderRows==3 && t.Widths.Length==5) &&
                        page.Any(p=>!p.HasTable && p.Source.Contains("End of the printed table.")),
                        "a same-page continued column needs a complete header and leaves following prose alone");
                    var a=grids[0];var b=grids[1];
                    foreach(var panel in grids) {
                        int first,last;
                        var joined=book.Pdf.Joined(panel,token,out first,out last);
                        Check(first==0 && last==0 && joined.Rows==33 && joined.HeaderRows==3 &&
                            joined.Cells.Single(c=>c.Row==0 && c.Column==1).Across==4 &&
                            joined.Cells.Single(c=>c.Row==1 && c.Column==3).Across==2 &&
                            joined.Cells.Single(c=>c.Row==24 && c.Column==1).Text=="41" &&
                            joined.Cells.Last().Text=="1.2" && joined.Text.Split(new[]{"Weather stations"},StringSplitOptions.None).Length==2 &&
                            a.Rows==24 && b.Rows==12,"both columns show every observation once and keep the two physical tables");
                    }
                    foreach(string why in new[]{"label","width","overlap","bottom","depth","page","direction","unit","symbol"}) {
                        var z=b.Copy();
                        if(why=="label") z.Continued=false;
                        if(why=="width") z.Widths[1]+=.04;
                        if(why=="overlap") z.PageBox=a.PageBox;
                        if(why=="bottom") z.PageBox.Offset(0,.28);
                        if(why=="depth") z.HeaderDepth=2;
                        if(why=="page") z.PageNumber=1;
                        if(why=="direction") z.Title="Table 8. Continued";
                        if(why=="unit") z.Cells.First(c=>c.Row==2 && c.Column==3).Text="Mean mm";
                        if(why=="symbol") z.Cells.First(c=>c.Row==2 && c.Column==3).Text="Mean %";
                        Check(!PdfTable.ColumnPair(a,z),"reject a misleading continuation: "+why);
                    }
                } finally {book.Close();}
            } finally {File.Delete(path);}
        }

        static async Task BandTableChecks(CancellationToken token) {
            Func<string[],int,PdfTable> table=(items,n)=>{
                var grid=new PdfTable{Rows=items.Length/n,Widths=Enumerable.Repeat(1.0/n,n).ToArray()};
                for(int i=0;i<items.Length;i++) grid.Cells.Add(new PdfTable.Cell{Row=i/n,Column=i%n,Text=items[i]});
                return grid;
            };
            var estimate=table(new[]{"Visit","First","Next","Spring","4.2","1.9","","(3.3, 5.1)","[1.0–2.6]",
                "Summer","3.8","2.1","","(3.0, 4.6)","(1.5, 2.8)"},3);
            foreach(string why in new[]{"label","units","span","single","heading","border","parenthesis"}) {
                var temp=estimate.Copy();
                if(why=="label") temp.Cells[6].Text="Range";
                if(why=="units") temp.Cells[5].Text="1.9%";
                if(why=="span") temp.Cells[3].Down=2;
                if(why=="single") temp.Cells[8].Text="";
                if(why=="heading") temp.HeaderDepth=2;
                if(why=="parenthesis") temp.Cells[8].Text="(1.0–2.6]";
                temp.FoldIntervals(row=>why=="border" && row==2);
                Check(temp.Rows==4 && temp.Cells[4].Text=="4.2" && temp.Cells[10].Text=="3.8 (3.0, 4.6)",
                    "intervals stay separate when evidence differs: "+why);
            }
            estimate.FoldIntervals(row=>false);
            Check(estimate.Rows==3 && estimate.Cells[5].Text=="1.9 [1.0–2.6]" &&
                estimate.Cells[6].Row==2 && estimate.Cells[7].Text=="3.8 (3.0, 4.6)","two interval bands keep the following labels aligned");
            var hierarchy=table(new[]{"Route","First","","Last","","","OR","","OR","","","(95% CI)","p","(95% CI)","p",
                "A","1.0","0.1","2.1","0.4","B","1.1","0.2","2.2","0.5"},5);
            var separate=hierarchy.Copy();
            separate.Cells[13].Text="(kg)";separate.PairedHeadings();
            Check(separate.Rows==5 && separate.Cells[13].Text=="(kg)","different units are never inferred from another column");
            hierarchy.PairedHeadings();
            Check(hierarchy.Rows==4 && hierarchy.HeaderRows==2 && hierarchy.Cells[0].Down==2 &&
                hierarchy.Cells[1].Across==2 && hierarchy.Cells[3].Text=="OR (95% CI)" &&
                hierarchy.Cells[7].Row==2,"paired confidence headings carry the correct spans");
            var pdf=new StringBuilder("BT /F 9 Tf 44 709 Td (Table 6. Water levels by location) Tj ET\n0.5 w 44 695 m 500 695 l S\n160 672 m 500 672 l S\n");
            pdf.Append("BT /F 9 Tf 236 681 Td (West) Tj 163 0 Td (East) Tj ET\n");
            pdf.Append("BT /F 9 Tf 92 668 Td (Site) Tj ET\nBT /F 9 Tf 204 657 Td (cm) Tj 80 0 Td (se) Tj 80 0 Td (cm) Tj 80 0 Td (se) Tj ET\n");
            for(int i=0;i<=5;i++) {
                int top=648-i*34;
                pdf.AppendFormat("44 {0} m 500 {0} l S\n",top);
                if(i==5) break;
                pdf.AppendFormat("BT /F 9 Tf 97 {0} Td ({1}) Tj 186 0 Td (0.4) Tj 160 0 Td (0.2) Tj ET\n",top-20,i+1);
                pdf.AppendFormat("BT /F 9 Tf 206 {0} Td (28) Tj 160 0 Td (40) Tj ET\n",top-13);
                pdf.AppendFormat("BT /F 9 Tf 202 {0} Td ([25]) Tj 160 0 Td ([36]) Tj ET\n",top-27);
            }
            var path=CreatePdf(pdf.ToString());
            try {
                var book=PdfSource.Open(path,token);
                try {
                    var t=(await book.Page(0,token)).Single(p=>p.HasTable).Figure.Table;
                    Check(t.Rows==7 && t.Widths.Length==5 && t.HeaderRows==2 && t.Cells[0].Down==2 && t.Cells[1].Across==2 &&
                        t.Cells[8].Text=="28 [25]" && t.Cells[9].Text=="0.4" && t.Cells.Last().Text=="0.2",
                        "a centred statistic on an independent baseline is not merged with its neighbours");
                } finally {book.Close();}
            } finally {File.Delete(path);}
        }
        static async Task EquationViewChecks(CancellationToken token) {
            const string text="Both ⟦Eq5⟧ and ⟦Eq6⟧ are angles.",target="⟦Eq5⟧ 和 ⟦Eq6⟧ 都是角。";
            var rows=Enumerable.Range(1,239).Select(i=>new Passage(i,"Part "+i)).ToList();
            var row=new Passage(240,text);
            rows.Add(row);
            row.RestoreOutput(target);
            for(int i=0;i<2;i++) rows.Add(new Passage(rows.Count+1,""){Figure=new ArticleFigure{
                Label="⟦Eq"+(5+i)+"⟧",Url=new Uri("https://example.test/"+i+".png"),Height=32}});
            var article=new Reading("Geometry",rows);
            var next=await article.Page(1,token);
            Check(article.Count==2 && next.Count==3 && next[0]==row && row.EquationArt.Count==2 &&
                !article.Outline.Any(),"keep inline equations with the referring paragraph across page limits and out of the illustration list");
            row.Marks=new List<TextMark>{new TextMark{Left=text.IndexOf('⟦'),LeftLength=5,Right=0,RightLength=5}};
            foreach(var right in new[]{false,true}) {
                var para=new System.Windows.Documents.Paragraph();
                Ink.SetContent(para,right?row.TargetInk:row.SourceInk);
                var runs=para.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
                Check(String.Concat(runs.Select(r=>r.Text))==(right?target:text) &&
                    runs.Count(r=>r.ToolTip is ToolTip)==2 && runs.Single(r=>r.Text=="⟦Eq5⟧").Background!=null,
                    "formula tooltips retain selectable text and exact highlight offsets in both columns");
            }
            var crowded=Enumerable.Range(0,25).Select(i=>new Passage(i+1,""){Figure=new ArticleFigure{
                Label=i==24?"Fig. 2":"⟦Eq"+(i+1)+"⟧",Url=new Uri("https://example.test/image/"+i)}}).ToList();
            var fetch=DocumentReader.InitialPictures(crowded);
            Check(fetch.Length==20 && fetch.Contains(crowded.Last().Figure),"equation-heavy openings cannot displace all article pictures");
            var pixels=System.Windows.Media.Imaging.BitmapSource.Create(4,2,96,96,PixelFormats.Bgra32,null,new byte[32],16);
            pixels.Freeze();
            next[1].Figure.Set(pixels,null);
            var sheet=await ReadingFile.Capture(article,true,token);
            string view=PdfExport.Html(sheet);
            Check(sheet.Pictures.Count==1 && view.Split(new[]{"<img class='math'"},StringSplitOptions.None).Length==3 &&
                view.Contains("<mark><img class='math'") && !view.Contains("class='equation'>⟦Eq5⟧") &&
                view.Contains("class='equation'>⟦Eq6⟧") && !view.Contains("example.test"),
                "print both occurrences from a single cached image and retain the unresolved marker without external requests");
            var item=sheet.Pages[1][0];
            item.Output="⟦Eq6⟧ 和 ⟦Eq5⟧ 都是角。";
            Check(!PdfExport.Html(sheet).Contains("<img class='math'"),"do not guess a changed equation sequence in print");
            item.Output=target;
            item.Marks[0].LeftLength=3;
            Check(!PdfExport.Html(sheet).Contains("<img class='math'"),"a highlight across part of a marker preserves its text and image key");
        }
        static void JournalChecks(CancellationToken token) {
            var url=new Uri("https://example.test/read");
            const string grid="<table><tr><th>Region</th><th>Value</th></tr><tr><td>East</td><td>9</td></tr></table>";
            string body="<h1 class='ArticleDetailsV4__main__title'>A morning survey</h1><div class='ArticleContent'>"+
                "<h2>Summary</h2><p>The observation refers to Table 6. It does not restate the caption.</p>"+
                "<header><a class='article-section__header_link'>Request a detailed protocol</a></header>"+
                "<p>Request a detailed protocol</p><p>We saw the button marked View Supplemental data.</p>"+
                "<div id='supplemental-material'><p><a>View Supplemental data</a></p><p>The original records are available.</p></div>"+
                "<p class='postSiDOI'>(DOCX)</p><div class='ArticleFigure'><div class='ArticleFigure__header'>"+
                "<p class='ArticleFigure__title'>Figure 12</p></div><button><figure><img src='/scene.png'/>"+
                "<figcaption><p>Location map.</p></figcaption></figure></button></div>"+
                "<figure><figcaption>Table 6. <h6>Survey scales.</h6><p>Day and night.</p></figcaption><div>"+grid+"</div></figure>"+
                "<p>Table 7. Matching text.</p><figure>"+grid+"<figcaption>Table 7. Matching text.</figcaption></figure>"+
                "<div class='display-formula'><div class='equation'><math><msubsup><mi>X</mi><mn>1</mn><mn>2</mn></msubsup>"+
                "<mo>=</mo><mn>9</mn></math></div><div class='label'>(1)</div></div>"+
                "<div class='disp-formula'><h5 class='label'>(S2a)</h5><math><mi>z</mi><mo>=</mo><mn>3</mn></math></div>"+
                "<div class='math-block'><span class='math-block__label'>(3)</span><span class='math-block__math'>"+
                "<span class='MathJax'>4𝑥=8</span></span></div><p>The document ends here.</p></div>";
            var article=WebSource.Parse(body,url,token,null).AllRows.ToList();
            Check(article.Count(r=>r.Source=="Request a detailed protocol")==1 &&
                article.Count(r=>r.Source.Contains("View Supplemental data"))==1 &&
                article.Any(r=>r.Source.Contains("original records")) && !article.Any(r=>r.Source=="(DOCX)"),
                "trim publisher controls inside their own containers while keeping identical prose");
            Check(article.Single(r=>r.HasFigure && !r.HasTable).Figure.Label=="Figure 12" &&
                !article.Any(r=>r.Source=="Figure 12"),"zoom controls keep the original figure number without translating the toolbar");
            Check(article.Count(r=>r.Source.Contains("Survey scales."))==1 &&
                article.Single(r=>r.HasTable && r.Figure.Label=="Table 6").Source.Contains("Day and night.") &&
                article.Count(r=>r.Source.StartsWith("Table 7."))==2 && article.Any(r=>r.Source.Contains("refers to Table 6")),
                "a preceding multi-part legend is consumed once; a following legend cannot erase prior prose");
            var math=article.Where(r=>r.DisplayMath).Select(r=>r.Source).ToArray();
            Check(math.Length==3 && math[0].StartsWith("X₁²=9") && math[0].EndsWith("(1)") &&
                math[1].StartsWith("(S2a)") && math[1].EndsWith("z=3") && math[2].Contains("4𝑥=8") &&
                !article.Any(r=>r.Source=="(1)"),"group display math with its label on either side and preserve script positions");
        }
        static string CreatePdf(string customContent=null,string other=null) {
            string path=Path.Combine(Path.GetTempPath(),"QuickGloss-"+Guid.NewGuid().ToString("N")+".pdf");
            string content="BT /F 22 Tf 44 715 Td ("+Heading+") Tj /F 13 Tf 0 -48 Td "+
                "(At sunrise we followed the water downstream until the) Tj 0 -17 Td (trail turned east.) Tj 0 -35 Td ("+Last+") Tj ET\n";
            string second=other??"BT /F 14 Tf 44 715 Td (The river was quiet.) Tj ET\n";
            if(customContent!=null) content=customContent;
            const string page="<< /Type /Page /Parent 2 0 R /Resources << /Font << /F 5 0 R >> >> /MediaBox [0 0 550 770] /Contents ";
            var objects=new[]{
                "<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>",
                page+"6 0 R >>",page+"7 0 R >>","<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
                "<< /Length "+content.Length+" >>\nstream\n"+content+"endstream",
                "<< /Length "+second.Length+" >>\nstream\n"+second+"endstream"};
            var pdf=new StringBuilder("%PDF-1.4\n");
            var offsets=new StringBuilder("0000000000 65535 f \n");
            for(int i=0;i<objects.Length;i++) {
                offsets.Append(pdf.Length.ToString("D10")+" 00000 n \n");
                pdf.Append((i+1)+" 0 obj\n"+objects[i]+"\nendobj\n");
            }
            int start=pdf.Length;
            pdf.Append("xref\n0 8\n"+offsets+"trailer\n<< /Root 1 0 R /Size 8 >>\nstartxref\n"+start+"\n%%EOF\n");
            File.WriteAllText(path,pdf.ToString(),Encoding.ASCII);
            return path;
        }
        sealed class SampleApi : HttpMessageHandler {
            internal readonly List<string> Sent=new List<string>();
            internal string LastPrompt;
            internal bool Hold;
            internal bool Fail;
            internal int FailAt;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
                var body=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await req.Content.ReadAsStringAsync());
                string input=(string)body["input"];
                LastPrompt=(string)body["instructions"];
                Sent.Add(input);
                if(Hold) await Task.Delay(10000,token);
                if(Fail || Sent.Count==FailAt) return new HttpResponseMessage((HttpStatusCode)429){Content=new StringContent("")};
                string reply=input==Heading?"河畔漫步":input==First?"日出时，我们顺流而下，沿着河边一直走到小径向东转弯的地方。":
                    input==Last?"正午时分，我们已经走到了那座古老的石桥。":input=="The river was quiet."?"河面很平静。":
                    input=="At the river"?"河畔":input=="Figure 1. A summer morning."?"图 1　夏日清晨。":"模拟译文";
                if(input=="The expression ⟦Eq1⟧ is preserved.") reply="保留表达式 ⟦Eq1⟧。";
                if(LastPrompt.StartsWith("Align selected")) reply=input.Contains("石桥")?"stone bridge":"NONE";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(
                    "data: {\"type\":\"response.output_text.delta\",\"delta\":\""+reply+"\"}\n\n"+
                    "data: {\"type\":\"response.completed\"}\n\n",Encoding.UTF8) };
            }
        }
        sealed class SampleSite : HttpMessageHandler {
            internal int Calls;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
                if(request.Headers.Authorization!=null || request.Method!=HttpMethod.Get) throw new Exception("unexpected credentials or method");
                Calls++;
                if(Calls==1) {
                    var redirect=new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location=new Uri("/article",UriKind.Relative);
                    return Task.FromResult(redirect);
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(
                    "<html><head><title>Sample</title></head><body><nav>Ignore</nav><main><h1>Title</h1><p>One <em>&amp;</em> two.</p>"+
                    "<script>bad()</script><p hidden>no</p><div style='display: none'>hidden</div><ul><li>甲</li><li>乙</li></ul>"+
                    "</main><footer>Footer</footer></body></html>",Encoding.UTF8,"text/html")});
            }
        }
        static void ClickReader(Window window,string name) {
            ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static string readerImages;
        static void ReaderLayout(Window window,string file,int width,int height,int scale=1) {
            if(readerImages==null) return;
            var size=new Size(width,height);
            var root=(FrameworkElement)window.Content;
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(width*scale,height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
            var layer=new DrawingVisual();
            using(var dc=layer.RenderOpen()) {
                dc.DrawRectangle(window.Background,null,new Rect(size));
                var brush=new VisualBrush(root){AutoLayoutContent=false,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(size)};
                dc.DrawRectangle(brush,null,new Rect(size));
            }
            bitmap.Render(layer);
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var output=File.Create(Path.Combine(readerImages,file+".png"))) png.Save(output);
        }
        static async Task WaitFor(Func<bool> finished) {
            for(int i=0;i<500 && !finished();i++) await Task.Delay(20);
            if(!finished()) throw new Exception("Reader timed out.");
        }
        static Options DemoOptions() { return new Options { Local=new PreferencesData{Tier=Tier.Cloud}, DefaultMode=TranslationMode.Literal, Key="sk-reader_sample_0000000",Remember=false}; }
        static IEnumerable<T> ChildrenOfType<T>(DependencyObject root) where T:DependencyObject {
            if(root is T) { yield return (T)root; yield break; }
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in ChildrenOfType<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }
        static void DragSplit(Thumb handle,double dx,bool cancel=false) {
            handle.RaiseEvent(new DragStartedEventArgs(7,10));
            handle.RaiseEvent(new DragDeltaEventArgs(dx,0));
            handle.RaiseEvent(new DragCompletedEventArgs(dx,0,cancel));
        }
        static Button ParagraphAction(DependencyObject root) {
            var button=root as Button;
            if(button!=null && button.DataContext is Passage) return button;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
                var found=ParagraphAction(VisualTreeHelper.GetChild(root,i));
                if(found!=null) return found;
            }
            return null;
        }
        static void VerifyRows(Window w, ItemsControl items) {
            var root=(FrameworkElement)w.Content;
            foreach(int width in new[]{800,1120}) {
                var size=new Size(width,575);
                root.Measure(size);
                root.Arrange(new Rect(size)); root.UpdateLayout();
                double last=0;
                for(int i=0;i<items.Items.Count;i++) {
                    var row=(Passage)items.Items[i];
                    var element=items.ItemContainerGenerator.ContainerFromIndex(i);
                    var boxes=ChildrenOfType<RichTextBox>(element).ToArray();
                    var a=boxes[0].TranslatePoint(new Point(),root);
                    var b=boxes[1].TranslatePoint(new Point(),root);
                    if(a.Y<last || a.Y!=b.Y || a.X+boxes[0].ActualWidth>b.X || boxes[0].ActualWidth<=0 ||
                       ProseText(boxes[0])!=row.Source || ProseText(boxes[1])!=row.Output || boxes[1].Visibility!=Visibility.Visible)
                        throw new Exception("Unaligned row "+row.Number+" at "+width);
                    last=b.Y+Math.Max(boxes[0].ActualHeight,boxes[1].ActualHeight);
                }
                Check(last>0,"paired text aligns and does not overlap at width "+width);
            }
        }
        static async Task CheckWebSplit(DocumentReader reader,Func<Task> layout,SampleApi backend) {
            var w=reader.Window;
            var pairs=(ItemsControl)w.FindName("Pairs");
            var handle=(Thumb)w.FindName("Divider");
            var area=(Grid)w.FindName("ReadingArea");
            var scroll=(ScrollViewer)w.FindName("Scroll");
            var column=area.ColumnDefinitions[0];
            var passages=new List<Passage>{
                new Passage(1,"A walk by the river",true){Level=1},
                new Passage(2,"We left the village at sunrise and followed the river east. The path was still wet from the rain, and the only sound was the water moving over the stones."),
                new Passage(3,"The old bridge",true){Level=2},
                new Passage(4,"By noon we had reached the old stone bridge. We sat in the shade of a willow and watched a small boat pass under the arch."),
                new Passage(5,"On the other bank, a narrow flight of steps led up to a little café. From its terrace we could see the whole bend in the river."),
                new Passage(6,"The way home",true){Level=2}
            };
            passages[0].Set("河畔漫步",true);
            passages[1].Set("日出时，我们离开村庄，沿河向东走去。雨后的小路还湿着，四周只听得见流水掠过石头的声音。",true);
            passages[2].Set("古桥",true);
            passages[3].Set("正午时分，我们走到了古老的石桥边。我们坐在柳荫下，看一叶小舟穿过桥洞。",true);
            passages[4].Set("河对岸有一道窄窄的石阶，通往一家小咖啡馆。坐在露台上，整片河湾尽收眼底。",true);
            passages[5].Set("归途",true);
            for(int i=7;i<72;i++) {
                var p=new Passage(i,passages[i%2==0?1:3].Source);
                p.Set(passages[i%2==0?1:3].Output,true); passages.Add(p);
            }
            int requests=backend.Sent.Count;
            reader.Load(t=>Task.FromResult(new Reading("A walk by the river",passages)),0);
            await layout();
            Check(handle.Visibility==Visibility.Collapsed,"single-column reading hides the splitter");
            ClickReader(w,"WebView"); await layout();
            var paragraph=pairs.ItemContainerGenerator.ContainerFromIndex(1);
            var boxes=ChildrenOfType<RichTextBox>(paragraph).ToArray();
            var rowGrip=ChildrenOfType<Thumb>(paragraph).Single(t=>Object.Equals(t.Tag,"split"));
            var heading=ChildrenOfType<RichTextBox>(pairs.ItemContainerGenerator.ContainerFromIndex(0)).ToArray();
            DragSplit(rowGrip,area.ActualWidth*.15); await layout();
            double source=boxes[0].FontSize,target=boxes[1].FontSize;
            Check(Math.Abs(column.ActualWidth/area.ActualWidth-.65)<.002 && source>17 && target<17 &&
                heading[0].FontSize>25 && heading[1].FontSize<25,"web row drag scales title and text with their own columns");
            Check(Math.Abs(rowGrip.TranslatePoint(new Point(7,0),area).X-column.ActualWidth)<1 &&
                boxes[0].TranslatePoint(new Point(),area).Y==boxes[1].TranslatePoint(new Point(),area).Y &&
                Math.Abs(boxes[1].TranslatePoint(new Point(),area).X-column.ActualWidth-25)<2,
                "web section, paragraph, divider and header remain aligned with the scrollbar visible");
            ReaderLayout(w,"split-web",1120,550);
            ClickReader(w,"Larger"); await layout();
            Check(boxes[0].FontSize>source && boxes[1].FontSize>target,"manual zoom still affects both columns");
            ClickReader(w,"Smaller"); await layout();
            var anchor=(FrameworkElement)pairs.ItemContainerGenerator.ContainerFromIndex(41);
            scroll.ScrollToVerticalOffset(anchor.TranslatePoint(new Point(),pairs).Y+12); await layout();
            double part=-anchor.TranslatePoint(new Point(),scroll).Y/anchor.ActualHeight;
            DragSplit(handle,-area.ActualWidth*.29); await layout();
            Check(boxes[0].FontSize<boxes[1].FontSize && Math.Abs(-anchor.TranslatePoint(new Point(),scroll).Y/anchor.ActualHeight-part)<.02,
                "resizing a long article keeps the same paragraph and relative position");
            DragSplit(handle,5000,true); await layout();
            Check(Math.Abs(column.ActualWidth/area.ActualWidth-.36)<.003,"cancelled resize retains the column ratio");
            DragSplit(handle,5000); await layout();
            Check(Math.Abs(area.ActualWidth-column.ActualWidth-230)<1 && boxes[1].FontSize>=13,"extreme drag leaves room to read and operate the narrow pane");
            double narrow=boxes[1].FontSize;
            ClickReader(w,"Larger"); await layout();
            Check(boxes[1].FontSize>narrow,"manual zoom still enlarges text at the narrowest split");
            ClickReader(w,"Smaller"); await layout();
            ClickReader(w,"WebView"); await layout();
            Check(handle.Visibility==Visibility.Collapsed && boxes[0].FontSize==17 && boxes[0].ActualWidth>780,
                "single-column view recovers its normal size");
            ClickReader(w,"WebView"); await layout();
            Check(handle.Visibility==Visibility.Visible && Math.Abs(area.ActualWidth-column.ActualWidth-230)<1,
                "returning to bilingual view remembers the preferred split");
            var grip=handle.Template.FindName("Grip",handle);
            var twice=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left) {
                RoutedEvent=Control.PreviewMouseDoubleClickEvent,Source=grip
            };
            w.RaiseEvent(twice); await layout();
            Check(twice.Handled && Math.Abs(column.ActualWidth-area.ActualWidth*.5)<1 && boxes[0].FontSize==17 &&
                boxes[1].FontSize==17 && backend.Sent.Count==requests && passages.All(p=>p.Done),
                "double-clicking the grip resets widths without retranslating or losing text");
        }
        static async Task EfficiencyChecks() {
            var token=CancellationToken.None;
            var backend=new SampleApi();
            var api=new TranslationClient(backend);
            var o=DemoOptions();
            var doc=new Reading("one",new List<Passage>{new Passage(1,Heading),new Passage(2,Heading)});
            var list=await doc.Page(0,token);
            foreach(var row in list) await row.Translate(api,o,token,doc.Memory);
            Check(backend.Sent.Count==1 && list.All(r=>r.Done && r.Output=="河畔漫步") &&
                  list[0].Number!=list[1].Number,"one request for identical rows without merging their positions");
            Check(doc.Memory.Get(o,Heading.ToUpperInvariant())==null,"exact cache match preserves case");
            o.Direction=1;
            Check(doc.Memory.Get(o,Heading)==null,"caption direction cannot reuse a different target");
            o=DemoOptions(); o.DefaultMode=TranslationMode.Extended;
            Check(doc.Memory.Get(o,Heading)==null,"document cache isolates translation modes");
            o=DemoOptions(); o.Model="other";
            Check(doc.Memory.Get(o,Heading)==null,"document cache isolates models");
            o=DemoOptions(); o.Service=Provider.Custom; o.BaseUrl="https://a.example.com/v1";
            doc.Memory.Add(o,"phrase","A");
            o.BaseUrl="https://b.example.com/v1";
            Check(doc.Memory.Get(o,"phrase")==null,"document cache isolates endpoints");
            o=DemoOptions();
            doc.Reset();
            Check(doc.Memory.Get(o,Heading)==null && list.All(r=>!r.Done),"reset clears both the document index and displayed translations");
            foreach(string input in new[]{"-23.5%","1,350","https://example.org/figure?a=1","10.1234/test.01"}) {
                var row=new Passage(1,input);
                await row.Translate(api,o,token,doc.Memory);
                Check(row.Done && row.Output==input && backend.Sent.Count==1,"standalone numbers and identifiers stay local");
            }
            string[] prose={"10 mg/kg","https://example.org/figure。图示如下","The mean was 12% (95% CI)."};
            foreach(string input in prose) await new Passage(1,input).Translate(api,o,token,doc.Memory);
            Check(backend.Sent.Skip(1).SequenceEqual(prose),"quantities and links in prose go through intact");
            string secret="https://example.org/"+o.Key;
            bool blocked=false;
            try { await new Passage(1,secret).Translate(api,o,token,doc.Memory); } catch(Problem) { blocked=true; }
            Check(blocked,"secret checks precede local shortcuts");
            var cancelled=new Passage(1,prose[0]);
            try { await cancelled.Translate(api,o,new CancellationToken(true),doc.Memory); } catch(OperationCanceledException) {}
            Check(!cancelled.Done && cancelled.Output==null,"cancelled lookup cannot commit a cache hit");
            var grid=new PdfTable {Title=Heading,Rows=2,Widths=new[]{.5,.5}};
            grid.Cells.Add(new PdfTable.Cell{Row=0,Column=0,Text="The river was quiet."});
            grid.Cells.Add(new PdfTable.Cell{Row=0,Column=1,Text="At the river"});
            grid.Cells.Add(new PdfTable.Cell{Row=1,Column=0,Text=""});
            grid.Cells.Add(new PdfTable.Cell{Row=1,Column=1,Text="12.5%"});
            var tab=new Passage(1,grid.Text){Figure=new ArticleFigure{Table=grid}};
            backend.Sent.Clear();
            await tab.Translate(api,o,token,doc.Memory);
            Check(tab.Done && tab.TableExpanded && tab.TableTitle=="河畔漫步" &&
                tab.Output=="河畔漫步\n河面很平静。\t河畔\n\t12.5%" &&
                backend.Sent.SequenceEqual(new[]{Heading,"The river was quiet.","At the river"}),"table translation preserves empty and numeric cells");
            var fromCache=new Passage(1,grid.Text){Figure=new ArticleFigure{Table=grid,Crop=new Rect(.1,.1,.8,.3)}};
            fromCache.RestoreOutput(tab.Output);
            Check(!fromCache.TableExpanded && fromCache.CaptionText==grid.Text && !fromCache.InArticle,"saved grid opens on original, excluded from article translation");
            fromCache.ToggleCaption();
            Check(fromCache.TableExpanded && fromCache.CaptionText==tab.Output,"explicit action reveals the saved translated grid");
            var savedTab=SavedParagraph.Capture(tab);
            savedTab.Image="images/0.png";
            var exported=new ReadingFile {Title="Checks",OriginalPdf=true,Bilingual=true,
                Pages=new List<List<SavedParagraph>> {new List<SavedParagraph>{savedTab}}};
            exported.Tables.Add(savedTab,grid);
            var print=PdfExport.Html(exported);
            Check(print.Contains("<td>河面很平静。</td><td>河畔</td>") && print.Contains("<td></td><td>12.5%</td>") &&
                print.Contains("images/0.png"),"print table keeps the original, row order and empty cells");
            tab.ToggleCaption();
            Check(tab.CaptionText==grid.Text && tab.TableTitle==Heading,"original table stays available");
            backend.Sent.Clear();
            backend.FailAt=2;
            string text=new string('a',2200)+". "+new string('b',1200);
            var longRow=new Passage(1,text);
            var parts=Passage.Parts(text).ToArray();
            bool failed=false;
            try { await longRow.Translate(api,o,token,doc.Memory); } catch(Problem) { failed=true; }
            Check(failed && !longRow.Done && doc.Memory.Get(o,parts[0])!=null && doc.Memory.Get(o,parts[1])==null,
                  "save only completed chunks after interrupted long paragraph");
            await longRow.Translate(api,o,token,doc.Memory);
            Check(backend.Sent.SequenceEqual(new[]{parts[0],parts[1],parts[1]}) &&
                longRow.Output=="模拟译文模拟译文" && longRow.Done,"resume at failed chunk with one aligned output");
            doc.Close();
            Check(doc.Memory.Get(o,parts[0])==null,"closing a document clears its translation cache");
        }
        static async Task ReaderChecks() {
            await EfficiencyChecks();
            var token=CancellationToken.None;
            foreach(int code in new[]{401,403}) {
                var gate=new Fake{code=code};
                bool offered=false;
                try { await WebSource.Load("https://example.test/start",token,new HttpClient(gate)); }
                catch(WebAccess ex) { offered=ex.Message.Contains(code.ToString()); }
                Check(offered && gate.calls==1 && !gate.hasAuthorization,"offer browser on HTTP "+code+" without retry or credentials");
            }
            foreach(string page in new[]{"<title>Just a moment...</title><p>Please wait</p>",
                "<form><input type=password></form>", "<html><body><script>load()</script></body></html>"}) {
                bool offered=false;
                try { WebSource.Parse(page,"example.test",token); }
                catch(WebAccess) {offered=true;}
                Check(offered,"offer browser for gate or script-only HTML");
            }
            var copied=WebSource.FromClipboard("First paragraph.\r\n\r\n Another paragraph.\n",DemoOptions());
            Check((await copied.Page(0,token)).Select(p=>p.Source).SequenceEqual(new[]{"First paragraph.","Another paragraph."}),
                "pasted text keeps paragraphs without blank rows");
            foreach(string invalid in new[]{"https://example.test/article",DemoOptions().Key,"  "}) {
                bool rejected=false;
                try {WebSource.FromClipboard(invalid,DemoOptions());} catch(Problem) {rejected=true;}
                Check(rejected,"reject URL, secret or empty clipboard");
            }
            var site=new SampleSite();
            var article=await WebSource.Load("https://example.test/start",token,new HttpClient(site));
            var paragraphs=await article.Page(0,token);
            Check(article.Title=="Sample" && site.Calls==2 && paragraphs[0].Heading &&
                String.Join("|",paragraphs.Select(p=>p.Source))=="Title|One & two.|甲|乙","HTML structure, entities, visibility, redirects, no API credentials");
            string paperHtml="<head><meta name='citation_author' content='Writer A'><meta name='citation_author' content='Writer B'>"+
                "<meta name='citation_journal_title' content='The Journal'></head><body><main><a>Download PDF</a><article>"+
                "<header><ul><li>Article</li><li>Open access</li></ul><h1>Reading charts</h1><ul><li>Writer A</li></ul></header>"+
                "<div class='c-article-body'><section><h2>Abstract</h2><p>First <strong>sentence</strong> and a reference<sup><a href='#ref-1'>1</a></sup>.</p></section>"+
                "<section class='c-article-recommendations'><article>Unrelated text<img src='bad.png'></article></section>"+
                "<section><h2>Charts</h2><figure><figcaption><b>Fig. 1</b></figcaption><picture><source srcset='/x.webp'>"+
                "<img alt='Fig. 1' aria-describedby='legend' src='//media.springernature.com/lw685/springer-static/image/p%2Fq.png'></picture>"+
                "<a>Full size image</a><div id='legend'><p>Original <b>legend</b>.</p><p>Second line.</p></div></figure>"+
                "<p>After the chart.</p></section><div id='MagazineFulltextArticleBodySuffix'><section>Links</section></div></div></article></main></body>";
            var scientific=WebSource.Parse(paperHtml,"example.test",token);
            var body=await scientific.Page(0,token);
            Check(body.Count==6 && body[0].Level==1 && body[0].Source=="Reading charts" &&
                body[0].Byline.Contains("The Journal") && body[0].Byline.Contains("Writer B") && body[1].Source=="Abstract",
                "one title and byline, no navigation, metadata, recommendations or footer rows");
            Check(body[2].Source=="First sentence and a reference[1]." && body[4].Figure.Label=="Fig. 1" &&
                body[4].Source=="Original legend.\nSecond line." && body[5].Source=="After the chart.",
                "inline citations and complete figure caption at original position");
            Check(body[4].Figure.Url.AbsoluteUri=="https://media.springernature.com/lw685/springer-static/image/p%2Fq.png" &&
                body[4].Figure.FullSize.AbsoluteUri=="https://media.springernature.com/full/springer-static/image/p%2Fq.png",
                "preserve encoded path components in normal and enlarged figures");
            var other=WebSource.Parse("<article><h1>Header</h1><p>Start.</p><figure><img data-src='../chart.jpg'><figcaption>Trend</figcaption></figure>"+
                "<img src='file:///d:/x.jpg'><img src='http://127.0.0.1/icon'><img src='/pixel.gif' width='1' height='1'><p>End.</p></article>",
                new Uri("https://example.test/post/a/"),token,null);
            var otherRows=await other.Page(0,token);
            Check(otherRows.Count==4 && otherRows[2].Figure.Url.AbsoluteUri=="https://example.test/post/chart.jpg" &&
                otherRows[2].Source=="Trend","relative lazy images, standard captions, ignore pixels and local resources");
            var joinedWords=new System.Text.StringBuilder();
            foreach(string part in new[]{"transla-","tion of RNA-","binding proteins and dose-","dependent effects on T-","cell counts"})
                PdfSource.AppendLine(joinedWords,part);
            Check(joinedWords.ToString()=="translation of RNA-binding proteins and dose-dependent effects on T-cell counts",
                "line wrap removes split word hyphens and preserves compounds");
            Check(PdfSource.TitleContinues("Trends in U.K.","hospital admissions") &&
                PdfSource.TitleContinues("Predictors of","disease") &&
                !PdfSource.TitleContinues("An analysis.","new study") &&
                !PdfSource.TitleContinues("A trial in the U.S.","Abstract") &&
                !PdfSource.TitleContinues("How often?","a perspective"),
                "dotted abbreviations can wrap within a title, without swallowing a new heading");
            string sum="<mrow><mi>a</mi><mo>+</mo><mi>b</mi></mrow>";
            var texArticle=WebSource.Parse(@"<article><h1>Printed expressions</h1>
                <p>Length <span class='tex-math'><span class='generated'>[TeX:] </span>\documentclass[9pt]{article}
                \usepackage{amsmath}\setlength{\parindent}{-25pt}\begin{document}$$5\ \mu m$$\end{document}</span> here.</p>
                <div class='disp-formula panel'><a id='d1'><!-- anchor --></a><h5 class='label'>4</h5>
                <span class='tex-math'>$$\frac{x+1}{2}=y_2$$</span></div>
                <p>Ratio <span class='tex-math'>\(2\times{10}^{-6}\)</span> next.</p>
                <p>Polynomial <span class='tex-math'>$ {a+b}^2$</span> here.</p>
                <p>Unknown <span class='tex-math'>$$\custom{a+b}$$</span> unchanged.</p>
                <p>Siblings <span class='tex-math'><a href='#d1'>go to equation</a></span> stay.</p>
                <p>Raw \documentclass[12pt]{example} stays untouched.</p></article>",
                new Uri("https://example.test/tex"),token,null);
            var texRows=texArticle.AllRows.ToArray();
            Check(texRows.Length==8 && texRows[1].Source=="Length 5 μm here." &&
                texRows[1].MathRuns!=null && texRows[2].DisplayMath &&
                System.Text.RegularExpressions.Regex.Replace(texRows[2].Source,@"\s","")=="(4)((x+1)/2)=y₂" &&
                texRows[3].Source=="Ratio 2×10⁻⁶ next." && texRows[4].Source=="Polynomial (a+b)² here.",
                "TeX display text excludes file settings, keeps labels, scripts, units and grouping: "+
                String.Join(" / ",texRows.Take(5).Select(r=>r.Source)));
            Check(texRows[5].Source==@"Unknown \custom{a+b} unchanged." &&
                texRows[6].Source=="Siblings go to equation stay." &&
                texRows[7].Source==@"Raw \documentclass[12pt]{example} stays untouched.",
                "preserve unknown TeX, links and prose with literal command examples");
            await texRows[2].Translate(null,new Options(),token);
            Check(texRows[2].Done && texRows[2].Output==texRows[2].Source,
                "a labeled TeX block can be displayed offline without translation");
            var mathArticle=WebSource.Parse("<article><h1>Algebra notes</h1>"+
                "<p>The expression <span class='inline-formula'><img alt='eq1.gif' src='eq1.gif'><math><semantics><mrow>"+
                "<msubsup><mi>x</mi><mn>1</mn><mn>2</mn></msubsup><mo>&lt;</mo><mfrac><mn>1</mn>"+sum+"</mfrac></mrow>"+
                "<annotation>duplicate</annotation><annotation-xml>ignored</annotation-xml></semantics></math>"+
                "<span class='tex-math'>alternate copy</span></span> is preserved.</p>"+
                "<div class='disp-formula panel'><math display='block'><msup>"+sum+"<mn>2</mn></msup><mo>=</mo>"+
                "<mrow><mi>γ</mi><mphantom><mi>junk</mi></mphantom></mrow></math></div>"+
                "<p>Compare <mml:math><mml:msub><mml:mi>R</mml:mi><mml:mn>2</mml:mn></mml:msub></mml:math> now.</p>"+
                "<p>Matrix <math><mtable><mtr><mtd><mi>a</mi></mtd><mtd><mi>b</mi></mtd></mtr>"+
                "<mtr><mtd><mi>c</mi></mtd><mtd><mi>d</mi></mtd></mtr></mtable></math>.</p>"+
                "<p>Try <math><mfenced open='[' close=']' separators='|'><mi>z</mi><msqrt><mn>2</mn></msqrt></mfenced></math>.</p>"+
                "<p>Remainder <math><mi>n</mi><mtext> </mtext><mtext>mod </mtext><mn>2</mn><mo></mo></math>.</p>"+
                "<p>Since <span class='MathJax'><span class='MJX-TEX'>μ</span><span><math>"+
                "<msub><mi>μ</mi><mi>r</mi></msub></math></span></span> is nonzero.</p>"+
                "<p>Other <span class='MathJax'><span class='MJX-TEX'>β</span></span> remains.</p>"+
                "<p>Last paragraph.</p></article>",new Uri("https://example.test/algebra"),token,null);
            var expressions=mathArticle.AllRows.ToArray();
            Check(expressions.Select(p=>p.Source).SequenceEqual(new[]{"Algebra notes","The expression x₁²<(1/(a+b)) is preserved.",
                "(a+b)²=γ","Compare R₂ now.","Matrix [a, b ; c, d].","Try [z|√(2)].","Remainder n mod 2.","Since μ_r is nonzero.","Other β remains.","Last paragraph."}),
                "linear MathML preserves operators and grouping without alternative images, annotations or TeX");
            Check(expressions.Count(r=>r.DisplayMath)==1 && expressions[2].DisplayMath &&
                SavedParagraph.Capture(expressions[2]).Restore(3,null).DisplayMath,"standalone math survives saved readings");
            await expressions[2].Translate(null,new Options(),token);
            Check(expressions[2].Done && expressions[2].Output==expressions[2].Source,
                "display math stays verbatim without contacting any translation model");
            var testFormula=expressions[1].TranslationCopy(1);
            testFormula.TrialMaskMath=true;
            var echoMath=new SampleApi();
            var mathMemory=new PassageMemory();
            await testFormula.Translate(new TranslationClient(echoMath),DemoOptions(),token,mathMemory);
            Check(echoMath.Sent.Single()=="The expression ⟦Eq1⟧ is preserved." &&
                testFormula.Output=="保留表达式 x₁²<(1/(a+b))。" && expressions[2].TranslationCopy(1).DisplayMath,
                "a masked trial sends one placeholder and the reader restores the original fraction");
            var savedFormula=SavedParagraph.Capture(testFormula).Restore(1,null);
            savedFormula.Set();savedFormula.TrialMaskMath=true;
            await savedFormula.Translate(null,DemoOptions(),token,mathMemory);
            Check(savedFormula.Output==testFormula.Output && savedFormula.MathRuns.SequenceEqual(testFormula.MathRuns),
                "a saved mixed paragraph retains equation positions and its cached answer");
            savedFormula.Set("保留表达式。",true);
            Check(savedFormula.ReviewTip.Contains("公式"),"lost inline math triggers review");
            var twice=WebSource.Parse("<article><p>R₂, <math><msub><mi>R</mi><mn>2</mn></msub></math> and "+
                "<math><msub><mi>R</mi><mn>1</mn></msub></math> appear with ⟦Eq2⟧.</p></article>",
                new Uri("https://example.test/terms"),token,null).AllRows.Single();
            var mapping=new InlineMath(twice.Source,twice.MathRuns);
            Check(mapping.Masked=="R₂, ⟦Eq1⟧ and ⟦Eq3⟧ appear with ⟦Eq2⟧." && mapping.Expand(mapping.Masked)==twice.Source &&
                mapping.Expand("⟦Eq1⟧⟦Eq1⟧")=="R₂⟦Eq1⟧" &&
                !InlineMath.Intact(twice.Source,twice.MathRuns,"R₁、R₂") &&
                !InlineMath.Valid("x₂",new[]{Int32.MaxValue,2}) && !InlineMath.Valid("x₂",new[]{0,2,1,1}),
                "protect exact DOM offsets without swallowing existing references or expanding damaged markers twice");
            string groupEq="Use G_(n+1) at each step.";
            int[] groupMark={4,7};
            Check(InlineMath.Scripts(groupEq,groupMark,groupEq,"使用 G__(n+1)。")=="使用 G_(n+1)。" &&
                InlineMath.Scripts(groupEq,groupMark,groupEq,"G__(n+2)")=="G__(n+2)" &&
                InlineMath.Scripts(groupEq,groupMark,groupEq,"G__(n+1) G__(n+1)")=="G__(n+1) G__(n+1)" &&
                InlineMath.Scripts(groupEq,groupMark,"Other","G__(n+1)")=="G__(n+1)" &&
                InlineMath.Scripts(groupEq,groupMark,groupEq,"CG__(n+1)")=="CG__(n+1)" &&
                InlineMath.Scripts("G^(n+1)",new[]{0,7},"G^(n+1)","G^^(n+1)")=="G^(n+1)" &&
                InlineMath.Scripts("G_(n+1) G__(n+1)",new[]{0,7},groupEq,"G__(n+1)")=="G__(n+1)",
                "only one duplicated script in one matching formula is repaired; values and ambiguous expressions stay untouched");
            var inspectMath=expressions[1].TranslationCopy(1);
            await inspectMath.Translate(new TranslationClient(echoMath),DemoOptions(),token);
            Check(echoMath.Sent.Last()==inspectMath.Source && inspectMath.ReviewTip.Contains("公式"),
                "default cloud retains formula context and flags a reply missing an expression");
            var trailing=WebSource.Parse("<article><p>If <math><msub><mi>x</mi><mn>1</mn></msub><mo>,</mo></math> then "+
                "<math><mi>x</mi><mo>=</mo><mi>y</mi><mo>.</mo></math></p></article>",
                new Uri("https://example.test/terms"),token,null).AllRows.Single();
            Check(new InlineMath(trailing.Source,trailing.MathRuns).Masked=="If ⟦Eq1⟧, then ⟦Eq2⟧.",
                "prose punctuation belongs outside protected formulas");
            string inlineFormula="<article><h1>Illustrated notes</h1><p>Given ⟦Eq1⟧, both "+
                "<span class='inline-formula'><img src='/one.png'/></span> and "+
                "<span class='inline-formula'><img src='/two.png'/></span> are constants.</p>"+
                "<p>Final sentence.</p><figure><img src='/diagram.png'/><figcaption>Fig. 1. Sample</figcaption></figure></article>";
            var equations=WebSource.Parse(inlineFormula,new Uri("https://example.test/equations"),token,null);
            var sequence=equations.AllRows.ToList();
            int pos=sequence.FindIndex(r=>r.Source.StartsWith("Given "));
            Check(pos>=0 && sequence[pos].Source=="Given ⟦Eq1⟧, both ⟦Eq2⟧ and ⟦Eq3⟧ are constants." &&
                sequence[pos+1].Figure.InlineEquation && sequence[pos+1].Figure.Url.AbsolutePath=="/one.png" &&
                sequence[pos+2].Figure.Label=="⟦Eq3⟧" && sequence[pos+2].Figure.Url.AbsolutePath=="/two.png" &&
                sequence[pos+3].Source=="Final sentence." && !sequence.Last().Figure.InlineEquation,
                "inline picture references preserve sentence and picture order without reusing a literal marker");
            Check(ReadingLanguage.ReviewPassage(sequence[pos].Source,"已知 ⟦Eq1⟧，⟦Eq2⟧ 为常数。").Contains("公式") &&
                ReadingLanguage.ReviewPassage(sequence[pos].Source,"已知 ⟦Eq1⟧，⟦Eq3⟧ 和 ⟦Eq2⟧ 为常数。").Contains("公式"),
                "omitted or reordered equation references are flagged without guessing the missing value");
            var eqShared=await ReadingFile.Capture(equations,false,token);
            Check(PdfExport.Html(eqShared).Contains("class='equation'>⟦Eq2⟧") && eqShared.Pictures.Count==0,
                "an absent equation image keeps its label on export without fetching the image");
            JournalChecks(token);
            await EquationViewChecks(token);
            var oneFormula=WebSource.Parse("<article><h1>Text and figures</h1><p>There are other figures.</p>"+
                "<p><span class='inline-formula'><img src='/separate.png'/></span></p>"+
                "<p>Here is an inline <img src='/logo.png'/> photograph.</p></article>",new Uri("https://example.test/book"),token,null);
            Check(oneFormula.AllRows.Where(r=>r.HasFigure).All(r=>!r.Figure.InlineEquation),
                "standalone equations and ordinary photographs remain separate");
            var tablePage=WebSource.Parse("<article><h1>Temperatures</h1><table><caption>Table 1. Results</caption>"+
                "<tr><th rowspan='2'>City</th><th colspan='2'>Year</th></tr><tr><th>2022</th><th>2023</th></tr>"+
                "<tr><td>West</td><td>−3.4***</td><td></td></tr></table><p>Next paragraph.</p></article>",
                new Uri("https://example.test/tables"),token,null);
            var cellRow=tablePage.AllRows.Single(row=>row.HasTable);
            var restoredGrid=SavedParagraph.Capture(cellRow).Restore(1,tablePage.ArticleUrl);
            Check(restoredGrid.WebTable && restoredGrid.TableExpanded && restoredGrid.Figure.Table.Cells.Count==7 &&
                restoredGrid.Figure.Table.Cells[0].Down==2 && restoredGrid.Figure.Table.Cells[1].Across==2 &&
                restoredGrid.Source==cellRow.Source && tablePage.AllRows.Last().Source=="Next paragraph.","HTML grid spans and adjacent prose survive restore");
            var groupedGrids=WebSource.Parse("<article><h1>Multiple observations</h1><figure class='table'><figcaption>Table 2. Doors</figcaption>"+
                "<table><tr><th>Door</th><th>Colour</th></tr><tr><td>East</td><td>Blue</td></tr></table>"+
                "<table><tr><th>Window</th><th>Condition</th></tr><tr><td>West</td><td>Open</td></tr></table>"+
                "<p>Measurements made in May.</p></figure></article>",new Uri("https://example.test/tables"),token,null);
            var two=groupedGrids.AllRows.Where(r=>r.HasTable).ToArray();
            Check(two.Length==2 && two.All(t=>t.Figure.Label=="Table 2") &&
                groupedGrids.AllRows.Count(r=>r.Source.Contains("Doors"))==1 && two[1].Source.Contains("Condition") &&
                groupedGrids.AllRows.Last().Source=="Measurements made in May.","two separate HTML grids under a single shared caption");
            var longGrid=new StringBuilder("<article><h1>Long grid</h1><table><caption>Table 1. Comparison</caption>");
            for(int y=0;y<61;y++) {
                longGrid.Append("<tr><td colspan='14'>Group ").Append(y+1).Append("</td>");
                for(int x=0;x<5;x++) longGrid.Append("<td>").Append(y*5+x+1).Append("</td>");
                longGrid.Append("</tr>");
            }
            longGrid.Append("</table></article>");
            var sparse=WebSource.Parse(longGrid.ToString(),new Uri("https://example.test/tables"),token,null).AllRows.Single(r=>r.HasTable);
            var againGrid=SavedParagraph.Capture(sparse).Restore(1,tablePage.ArticleUrl);
            Check(againGrid.Figure.Table.Widths.Length==19 && againGrid.Figure.Table.Rows==61 &&
                againGrid.Figure.Table.Cells.Count==366 && againGrid.Source==sparse.Source,
                "large merged grids restore within the existing bound on visible cells");
            var gridPrint=await ReadingFile.Capture(tablePage,true,token,true);
            var gridMarkup=PdfExport.Html(gridPrint);
            Check(gridMarkup.Contains("rowspan='2'") && gridPrint.Pictures.Count==0,"native HTML table prints as cells");
            Check(restoredGrid.Figure.Table.HeaderRows==2 && gridMarkup.Contains("<thead><tr><th rowspan='2'>City") &&
                gridMarkup.Contains("</th></tr></thead><tbody><tr><td>West</td>"),
                "both levels of a table heading remain together across save and print");
            var splitHeader=restoredGrid.Figure.Table.Copy();
            splitHeader.HeaderDepth=1;
            Check(splitHeader.HeaderRows==0,"invalid partial row spans never become repeating print headers");
            var complex=WebSource.Parse("<article><h1>Layout tests</h1><figure class='ltx_table'>"+
                "<figcaption>Table 3: Sample</figcaption><table><tbody><tr><td rowspan='6'>Group</td><td>"+
                "<table><tr><td>Wrapped</td></tr><tr><td>heading</td></tr></table></td></tr>"+
                "<tr><td>20</td></tr></tbody></table></figure><div class='table-wrap'>"+
                "<div class='caption'><strong class='caption-number'>Table 4</strong>Comparison</div>"+
                "<a class='table-link' href='large.png'><img src='small.png'></a></div>"+
                "<div id='F1'><button aria-haspopup='dialog'><img src='chart.png'></button></div>"+
                "<div class='caption'>Figure 1. The chart</div><p>After.</p></article>",
                new Uri("https://example.test/tables"),token,null);
            var smartGrid=complex.AllRows.Single(row=>row.HasTable);
            Check(smartGrid.Figure.Table.Rows==2 && smartGrid.Figure.Table.Cells.First().Down==2 &&
                smartGrid.Source.Contains("Wrapped heading") && smartGrid.Figure.Table.Title=="Table 3: Sample" &&
                complex.AllRows.Count(row=>row.Source.Contains("Table 3: Sample"))==1,"nested wrapped cells and outer caption");
            Check(complex.AllRows.Any(row=>row.HasFigure && row.Figure.TableImage && row.Figure.Label=="Table 4" &&
                row.Figure.Url.AbsolutePath=="/large.png" && row.Source=="Comparison"),"image table keeps its label and source");
            Check(complex.AllRows.Any(row=>row.HasFigure && row.Figure.Label=="Figure 1" && row.Source=="The chart") &&
                complex.AllRows.Last().Source=="After.","dialog image uses adjacent caption only");
            var flexible=WebSource.Parse("<article><div class='publisher-logo'><img src='masthead.png'></div>"+
                "<img alt='Journal logo' src='stamp.jpg'><img src='branding/site-logo-2.png'>"+
                "<figure><img class='icon' src='share.png'><img src='publication-logo.png'>"+
                "<picture><source srcset='/plot.png 1440w, /huge.png 6000w'><img src='/thumbnail.jpg'></picture>"+
                "<img src='plot.png'><figcaption>Figure 1. Complete chart</figcaption></figure>"+
                "<img class='lazy' src='placeholder.gif' data-lazy-src='/study.png' width='1' height='1'>"+
                "<div class='caption'>Fig. 2. Trial design</div><p>Article text.</p>"+
                "<figure><img src='/sequence-logo.png' alt='DNA sequence logo'><figcaption>Fig. 3. Motif</figcaption></figure>"+
                "<figure><img src='preview.jpg' srcset='file:///private.png 2400w, http://localhost/f.jpg 600w'></figure>"+
                "<img src='loading.gif' data-srcset='small.jpg 400w, big.jpg 2x'></article>","example.test",token);
            var flexibleRows=await flexible.Page(0,token);
            var images=flexibleRows.Where(q=>q.HasFigure).ToList();
            Check(images.Count==5 && images[0].Figure.Url.AbsolutePath=="/plot.png" && images[0].Figure.Fallback.AbsolutePath=="/thumbnail.jpg" &&
                images[0].Source=="Complete chart","responsive plot, fallback and duplicate suppression without journal logos");
            Check(images[1].Figure.Label=="Fig. 2" && images[1].Source=="Trial design" &&
                images[1].Figure.Url.AbsolutePath=="/study.png" && flexibleRows.Count==6,"lazy placeholder with adjacent caption");
            Check(images[2].Source=="Motif" && images[2].Figure.Url.AbsolutePath=="/sequence-logo.png","scientific sequence logos preserved");
            Check(images[3].Figure.Url.AbsolutePath=="/preview.jpg" && images[4].Figure.Url.AbsolutePath=="/big.jpg","safe srcset selection");
            var panelArticle=WebSource.Parse("<main><article class='CardJournal'>Other article</article>"+
                "<div class='share-one-line'><img src='network.png'></div><div class='table-link'><img src='table.png'></div>"+
                "<div class='lightbox-figure'><img src='small.jpg'></div>"+
                "<div class='fig'><a class='figure-link' href='/map.png'><img src='/small.jpg'></a>"+
                "<div class='caption'><strong class='caption-number'>Figure 1</strong>Map.</div></div>"+
                "<button><figure><img alt='FIGURE 2' src='/chart.webp'><figcaption>Speed.</figcaption></figure></button>"+
                "<figure><figure><object type='image/svg+xml' data='plot.svg'><p>Fallback</p></object>"+
                "<figcaption>(a) Plot</figcaption></figure><figure><img width=16 height=16 src='grid.png'>"+
                "<figcaption>(b) Grid</figcaption></figure><figcaption>Figure A1: Axis <math><semantics>"+
                "<mi>x</mi><annotation>x</annotation></semantics></math>.</figcaption></figure></main>","example.test",token);
            var panelRows=panelArticle.AllRows.Where(p=>p.HasFigure).ToList();
            Check(panelRows.Count==4 && panelRows[0].Figure.Url.AbsolutePath=="/map.png" &&
                panelRows[0].Figure.Fallback.AbsolutePath=="/small.jpg" && panelRows[0].Source=="Map.",
                "article image survives share controls, thumbnail gallery and linked table");
            Check(panelRows[1].Figure.Label=="FIGURE 2" && panelRows[1].Source=="Speed.","button wraps real captioned chart");
            Check(panelRows[2].Figure.Label=="Figure A1 (a)" && panelRows[2].Source=="Plot\nAxis x." &&
                panelRows[2].Figure.Url.AbsolutePath=="/plot.svg" && panelRows[3].Figure.Label=="Figure A1 (b)" &&
                panelRows[3].Source=="Grid","appendix SVG and labelled pixel panel keep parent number without repeating MathML");
            var journal=WebSource.Parse("<body><img src='/cover.jpg'><h1 class='wi-article-title'>Journal article</h1>"+
                "<div class='article-body'><div class='widget-ArticleFulltext'><p>Intro</p><figure>"+
                "<img src='preloader.gif' data-src='/real.png'><figcaption>Timeline</figcaption></figure>"+
                "<h2 class='backreferences-title'>References</h2><p>Reference</p></div></div></body>","example.test",token);
            var journalRows=await journal.Page(0,token);
            Check(journalRows.Count==3 && journalRows[0].Source=="Journal article" && journalRows[2].Figure.Label=="图 1" &&
                journalRows[2].Figure.Url.AbsolutePath=="/real.png","journal full text omits the cover, animated placeholder and reference list");
            string folded="<article><h1>Night sky</h1><section id='graphical-abstract'><figure><img alt='Graphical abstract' src='/summary.jpg'></figure></section>"+
                "<h2>Observations</h2><figure><img src='/sky.png' aria-labelledby='f-title f-content'>"+
                "<figcaption><div id='f-title'><span>Figure 1</span> Moonrise</div>"+
                "<button>Show full caption</button><div class='accordion__content' id='f-content' style='display:none'>"+
                "<div role='paragraph'>(A) View from the hill.</div><div role='paragraph'>(B) H<sub>2</sub>O.</div>"+
                "<div hidden>Private</div><form>Excluded</form></div></figcaption></figure>"+
                "<figure><img src='/sun.png'><figcaption hidden>图 2　日出</figcaption></figure><p>End.</p></article>";
            var pictureBook=WebSource.Parse(folded,"example.test",token);
            var panels=await pictureBook.Page(0,token);
            Check(panels.Count==6 && panels[1].Figure.Label=="图形摘要" && !panels[1].Translatable &&
                panels[3].Figure.Label=="Figure 1" && panels[3].Source=="Moonrise\n(A) View from the hill.\n(B) H₂O.",
                "full collapsed caption, document labels, formatting and no hidden controls");
            Check(panels[4].Figure.Label=="图 2" && panels[4].Source=="日出" && panels[4].CaptionAction=="译成英文",
                "Chinese caption has an in-place English action");
            foreach(var item in panels.Where(p=>p.HasFigure)) {
                var demo=new System.Windows.Media.Imaging.WriteableBitmap(220,160,96,96,PixelFormats.Pbgra32,null);
                item.Figure.Set(demo,null);
            }
            var multiline=WebSource.Parse("<p>First line<br>Second line</p><p>Next paragraph</p>","example.test",token);
            var multilineRows=await multiline.Page(0,token);
            Check(multilineRows.Count==2 && multilineRows[0].Source=="First line\nSecond line","keep hard breaks inside HTML paragraphs");
            string html=String.Concat(Enumerable.Range(1,125).Select(n=>"<p>Part "+n+"</p>"));
            var longer=WebSource.Parse(html,"example.test",token);
            var tail=await longer.Page(0,token);
            Check(longer.Count==1 && tail.Count==125 && tail[124].Source=="Part 125","continuous article keeps all paragraphs");
            var extra=WebSource.Parse(html+html,"example.test",token);
            Check(extra.Count==2 && (await extra.Page(1,token)).Last().Source=="Part 125","very long article retains all text");
            foreach(string address in new[]{"file:///D:/file","javascript:alert(1)","https://user@example.test/"}) {
                bool blocked=false;
                try { WebSource.Address(address); } catch(Problem) { blocked=true; }
                Check(blocked,"reject non-web or credential-bearing URL");
            }
            string gb="<meta charset='gb2312'><p>河流</p>";
            Check(WebSource.Decode(Encoding.GetEncoding("gb18030").GetBytes(gb),null)==gb,"HTML encoding detection");
            string longInput=new string('a',2999)+"😀"+new string('b',1550);
            var parts=Passage.Parts(longInput).ToArray();
            Check(parts.Length==2 && String.Concat(parts)==longInput && parts.All(p=>p.Length<=3000 && !Char.IsHighSurrogate(p.Last())),"long row and Unicode boundaries");
            var backend=new SampleApi(); var api=new TranslationClient(backend);
            var saved=DemoOptions();
            var longRow=new Passage(1,longInput);
            await longRow.Translate(api,saved,token);
            Check(longRow.Done && longRow.Output=="模拟译文模拟译文" && backend.Sent.SequenceEqual(parts),"several requests update just one translated row");
            bool secret=false;
            try { await new Passage(1,new string('x',2995)+saved.Key).Translate(api,saved,token); }
            catch(Problem) {secret=true;}
            Check(secret && backend.Sent.Count==2,"check secrets before splitting");
            foreach(string content in new[]{"\n",
                "BT /F 12 Tf 44 715 Td (Left column one.) Tj 0 -35 Td (Left column two.) Tj ET\n"+
                "BT /F 12 Tf 290 715 Td (Right column one.) Tj 0 -35 Td (Right column two.) Tj ET\n"}) {
                string sample=CreatePdf(content);
                try {
                    var sampleBook=PdfSource.Open(sample,token);
                    try {
                        var layer=new List<PdfRun>();
                        var sampleRows=await sampleBook.Page(0,token,layer);
                        if(content=="\n") Check(sampleRows.Count==0 && layer.Count==0,"image-only page has no text to transmit");
                        else {
                            string result=String.Join("|",sampleRows.Select(p=>p.Source));
                            Console.WriteLine("Columns: "+result);
                            Check(result=="Left column one.|Left column two.|Right column one.|Right column two.","PDF columns in reading order");
                            Check(PdfRun.Select(layer,layer[0].Box.TopLeft,layer[1].Box.BottomRight,false,new List<Rect>())==
                                "Left column one. Left column two.","PDF selection stays within its column");
                        }
                    } finally { sampleBook.Close(); }
                } finally { File.Delete(sample); }
            }
            // Superscripts share a baseline with the opposite column,
            // while standalone row labels on the right stay independent.
            var raised=CreatePdf(
                "BT /F 10 Tf 44 715 Td (River) Tj /F 7 Tf 4 Ts (\\(12,13\\)) Tj /F 10 Tf 0 Ts (. We reached the 3) Tj /F 7 Tf 4 Ts (rd) Tj /F 10 Tf 0 Ts ( stop by noon.) Tj ET\n"+
                "BT /F 10 Tf 44 701 Td (The next line is here.) Tj ET\n"+
                "BT /F 8 Tf 302 719 Td (First column label) Tj 0 -16 Td (Second column label) Tj ET\n"+
                "BT /F 7 Tf 463 719 Td (\\(99\\)) Tj ET\n");
            try {
                var sample=PdfSource.Open(raised,token);
                try {
                    var original=new List<PdfRun>();
                    var rowsRaised=await sample.Page(0,token,original);
                    var firstRun=original.FirstOrDefault(r=>r.Text.StartsWith("River"));
                    Check(firstRun!=null && firstRun.Text.Contains("River(¹²,¹³). We reached the 3rd stop") &&
                        firstRun.Edges.Length==firstRun.Text.Length+1 &&
                        rowsRaised.Any(r=>r.Source.Contains("River(¹²,¹³). We reached the 3rd stop")),
                        "raised citations and ordinal suffixes stay inside the correct column on both layers");
                    Check(original.Any(r=>r.Text=="(99)") && !firstRun.Text.Contains("99"),
                        "unrelated small row labels are not raised references");
                } finally {sample.Close();}
            } finally {File.Delete(raised);}
            // No "(continued)" label. The segmented header repeats above
            // the data on page two, where the reader might start first.
            Func<int,int,string> panelGrid=(top,start)=>{
                var rawTable=new StringBuilder();
                if(start==0) rawTable.Append("BT /F 9 Tf 44 191 Td (Table 9. Walking distances) Tj ET\n");
                rawTable.AppendFormat("0.5 w 44 {0} m 506 {0} l S\n44 {1} m 230 {1} l S\n230 {1} m 506 {1} l S\n44 {2} m 506 {2} l S\n",
                    top,top-18,top-96);
                rawTable.AppendFormat("BT /F 9 Tf 47 {0} Td (Route name) Tj 186 0 Td (Length in km) Tj ET\n",top-13);
                for(int j=0;j<4;j++) rawTable.AppendFormat(
                    "BT /F 9 Tf 47 {0} Td (Section {1}) Tj 186 0 Td ({2}) Tj 132 0 Td ({3}) Tj ET\n",
                    top-32-j*18,start+j,40+start+j,52+start+j);
                return rawTable.ToString();
            };
            await BandTableChecks(token);
            await ParallelTableChecks(token);
            var bridges=CreatePdf(panelGrid(185,0),panelGrid(705,4));
            try {
                for(int reverse=0;reverse<2;reverse++) {
                    var sample=PdfSource.Open(bridges,token);
                    try {
                        var pageA=await sample.Page(reverse,token);
                        var pageB=await sample.Page(1-reverse,token);
                        var head=(reverse==0?pageA:pageB).Single(r=>r.HasTable).Figure.Table;
                        var lastGrid=(reverse==0?pageB:pageA).Single(r=>r.HasTable).Figure.Table;
                        int leftPage,rightPage;
                        var allRows=sample.Pdf.Joined(lastGrid,token,out leftPage,out rightPage);
                        Check(head.Next && lastGrid.Previous && head.HeaderRows==1 && lastGrid.Continued &&
                            head.Cells[1].Across==2 && allRows.Rows==9 && leftPage==0 && rightPage==1 &&
                            allRows.Cells[allRows.Cells.Count-1].Text=="59" && allRows.Title.StartsWith("Table 9."),
                            "segmented header preserves parallel values and connects a bare continuation in either visit order");
                        var adjustedGrid=lastGrid.Copy(); adjustedGrid.Widths[0]+=.025;
                        Check(PdfTable.SharedHeader(head,adjustedGrid)==0 && PdfTable.SharedHeader(lastGrid,head)==0,
                            "different column boundaries and reversed page numbers cannot join two tables");
                        adjustedGrid=lastGrid.Copy(); adjustedGrid.Cells[1].Text="Length in miles";
                        Check(PdfTable.SharedHeader(head,adjustedGrid)==0,"a changed unit invalidates a repeated table header");
                        adjustedGrid=head.Copy(); adjustedGrid.ReachesFoot=false;
                        Check(PdfTable.SharedHeader(adjustedGrid,lastGrid)==0,"a complete mid-page table cannot acquire a bare continuation");
                    } finally {sample.Close();}
                }
            } finally {File.Delete(bridges);}
            var mixed=CreatePdf("BT /F 19 Tf 44 715 Td (A day by the river) Tj ET\n"+
                "BT /F 9 Tf 44 685 Td (Correspondence: author@example.test) Tj ET\n"+
                "BT /F 10 Tf 44 628 Td (SUMMARY) Tj 0 -26 Td (This long paragraph about a day by the river has wrapped in the middle of a sen-) Tj 0 -13 Td (tence.) Tj ET\n"+
                "BT /F 10 Tf 44 511 Td (INTRODUCTION) Tj 0 -22 Td (The trail was quiet.) Tj 0 -30 Td (A walk through the) Tj ET\n"+
                "BT /F 10 Tf 290 511 Td (woods ended at noon.) Tj 0 -33 Td (At sunset, we went home.) Tj ET\n"+
                "BT /F 9 Tf 245 19 Td (Page 7) Tj ET\n");
            try {
                var sample=PdfSource.Open(mixed,token);
                try {
                    var blocks=await sample.Page(0,token);
                    Check(blocks.Count==7 && blocks[0].Level==1 && blocks[1].Heading && blocks[2].Source.EndsWith("a sentence.") &&
                        blocks[3].Source=="INTRODUCTION","PDF title, byline filtering, abstract and line-wrap repair");
                    Check(blocks[5].Source=="A walk through the woods ended at noon." && !blocks[5].Continuation.IsEmpty &&
                        blocks[6].Source=="At sunset, we went home.","join an unfinished sentence across columns and retain both highlight regions");
                } finally { sample.Pdf.Dispose(); }
            } finally {File.Delete(mixed);}
            var path=CreatePdf();
            var reader=new DocumentReader(api,saved,false,delegate {},new FavoriteStore(path+".favorites"));
            var w=reader.Window;
            var pairs=(ItemsControl)w.FindName("Pairs");
            var busy=(Button)w.FindName("Stop");
            Func<bool> idle=()=>busy.Visibility==Visibility.Collapsed;
            backend.Sent.Clear();
            try {
                var actions=(DockPanel)w.FindName("DocumentActions");
                var status=(TextBlock)w.FindName("Status");
                Check(actions.Visibility==Visibility.Collapsed && status.Visibility==Visibility.Collapsed &&
                    ((StackPanel)w.FindName("Welcome")).Visibility==Visibility.Visible && backend.Sent.Count==0,
                    "empty reader has no inactive document toolbar or persistent instructions");
                ReaderLayout(w,"welcome",920,565);
            await CheckComparisonHint(w);
                reader.OpenPdf(path);
                await WaitFor(idle);
                pairs=reader.sheets[0].Items;
                Console.WriteLine("PDF state: "+((TextBlock)w.FindName("Status")).Text);
                var rows=pairs.Items.Cast<Passage>().ToList();
                Console.WriteLine("Rows: "+String.Join("|",rows.Select(p=>p.Source)));
                Check(rows.Select(p=>p.Source).SequenceEqual(new[]{Heading,First,Last}) && backend.Sent.Count==0,"real PDF line reflow, paragraph boundaries and no auto-send");
                await WaitFor(()=>reader.sheets[0].Paper.Source!=null);
                Check(reader.sheets[0].Overlay.Children.Count==3,"native PDF rendering and paragraph mapping");
                Check(actions.Visibility==Visibility.Visible && status.Visibility==Visibility.Collapsed,
                    "PDF shows controls without an idle footer");
                var runs=reader.sheets[0].Runs;
                var firstRun=runs.Single(r=>r.Text.StartsWith("At sunrise"));
                var continuation=runs.Single(r=>r.Text.StartsWith("trail turned"));
                var boxes=new List<Rect>();
                var wordPoint=new Point(firstRun.Edges[5],firstRun.Box.Top+firstRun.Box.Height*.5);
                Check(PdfRun.Select(runs,wordPoint,wordPoint,true,boxes)=="sunrise" && boxes.Count==1 &&
                    boxes[0].Width<firstRun.Box.Width*.25,"PDF double-click maps to a word, not the entire paragraph");
                boxes.Clear();
                Check(PdfRun.Select(runs,continuation.Box.BottomRight,firstRun.Box.TopLeft,false,boxes)==First &&
                    boxes.Count==2 && backend.Sent.Count==0,"reverse PDF drag across wrapped lines preserves reading order locally");
                Check(PdfRun.Select(runs,new Point(.9,.9),wordPoint,false,boxes)=="" &&
                    PdfRun.Select(runs,wordPoint,wordPoint,false,boxes)=="","ignore PDF blank margins and single click");
                var left=(ScrollViewer)w.FindName("Original");
                var right=(ScrollViewer)w.FindName("Scroll");
                var handle=(Thumb)w.FindName("Divider");
                var area=(Grid)w.FindName("ReadingArea");
                var column=area.ColumnDefinitions[0];
                var sync=(CheckBox)w.FindName("Sync");
                Check(left.Visibility==Visibility.Visible && sync.IsChecked==true && (string)pairs.Tag=="facsimile","PDF opens in synchronized original view");
                var root=(FrameworkElement)w.Content;
                var pageSize=new Size(1120,520);
                Func<Task> layout=async ()=>{
                    for(int pass=0;pass<4;pass++) {
                        root.Measure(pageSize); root.Arrange(new Rect(pageSize)); root.UpdateLayout();
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    }
                };
                await layout();
                var wordBox=ChildrenOfType<RichTextBox>(pairs).ElementAt(1);
                SelectPhrase(wordBox,3,7);
                reader.OfferText(wordBox,new Point(50,50)); ClickReader(w,"Marker"); await layout();
                Check(rows[1].Marks.Single().Left==3 && reader.sheets[0].Overlay.Children.Count==4,
                    "PDF source mark paints the corresponding glyphs over the original page");
                var yellow=MarkedRun(wordBox);
                wordBox.Selection.Select(yellow.ContentStart,yellow.ContentEnd);
                reader.OfferText(wordBox,new Point(50,50)); ClickReader(w,"Marker"); await layout();
                Check(rows[1].Marks.Count==0 && reader.sheets[0].Overlay.Children.Count==3,"removing PDF ink also clears the page overlay");
                rows[1].Set(String.Concat(Enumerable.Repeat("Translated text of a long paragraph.\n",40)),true);
                await layout();
                await WaitFor(()=>reader.sheets.ContainsKey(1) && reader.sheets[1].Paper.Source!=null && reader.sheets[1].Lines!=null);
                await layout();
                var field=(TextBox)w.FindName("Page");
                Check(backend.Sent.Count==0 && left.ExtentHeight==right.ExtentHeight && reader.PageTop(1)>left.ViewportHeight,
                    "prefetch the next PDF page locally with shared page boundaries and no translation");
                Check(left.ScrollableHeight>10 && right.ScrollableHeight>10,"full PDF page and long translation can both scroll");
                foreach(var pane in new[]{left,right}) {
                    var bar=(System.Windows.Controls.Primitives.ScrollBar)pane.Template.FindName("PART_VerticalScrollBar",pane);
                    Check(bar.ActualWidth>=20,"reader scrollbar has a wider hit area");
                }
                Check(reader.WheelPane(left)==right && reader.WheelPane(right)==right,"wheel over either column advances the longer pane by a fixed distance");
                reader.MoveFrame(right,51); await layout();
                Check(Math.Abs(right.VerticalOffset-51)<1 && Math.Abs(left.VerticalOffset-51)<1,
                    "single wheel step cannot skip a long section on the right");
                left.ScrollToVerticalOffset(left.ScrollableHeight*.56); await layout();
                Check(Math.Abs(right.VerticalOffset/right.ScrollableHeight-.56)<.01,"PDF scroll moves long translation");
                right.ScrollToVerticalOffset(right.ScrollableHeight*.28); await layout();
                Check(Math.Abs(left.VerticalOffset/left.ScrollableHeight-.28)<.01,"translated scrolling moves PDF without a loop");
                double focus=Math.Min(195,right.ViewportHeight*.4);
                double before=(right.VerticalOffset+focus)/reader.PageTop(1);
                var originalWidth=reader.sheets[0].Paper.ActualWidth;
                var bodyBox=ChildrenOfType<RichTextBox>(pairs).ElementAt(1);
                var handlePoint=handle.TranslatePoint(new Point(7,75),area);
                Check(handle.ActualWidth>=14 && Math.Abs(handlePoint.X-column.ActualWidth)<1 &&
                    handle.IsAncestorOf(VisualTreeHelper.HitTest(area,handlePoint).VisualHit),"the visible PDF divider is draggable along the page");
                DragSplit(handle,155); await layout();
                Check(Math.Abs(column.ActualWidth-area.ActualWidth/2-155)<1 && reader.sheets[0].Paper.ActualWidth>originalWidth+150 &&
                    bodyBox.FontSize<17 && bodyBox.FontSize>=13,"widening a PDF grows the paper and reduces the translation font");
                Check(Math.Abs((right.VerticalOffset+focus)/reader.PageTop(1)-before)<.01 &&
                    Math.Abs(left.VerticalOffset-right.VerticalOffset)<1 && field.Text=="1","PDF reflow holds the reading point in both columns");
                reader.ResetSplit(); await layout();
                Check(Math.Abs(column.ActualWidth-area.ActualWidth/2)<1 && bodyBox.FontSize==17 &&
                    Math.Abs(left.VerticalOffset/left.ScrollableHeight-.28)<.01,"reset restores equal columns, scale and PDF reading position");
                sync.IsChecked=false;
                Check(reader.WheelPane(left)==left && reader.WheelPane(right)==right,"wheel targets the local pane when unlocked");
                right.ScrollToVerticalOffset(right.ScrollableHeight); await layout();
                Check(Math.Abs(left.VerticalOffset/left.ScrollableHeight-.28)<.01,"unlocking allows independent PDF scrolling");
                sync.IsChecked=true; await layout();
                Check(Math.Abs(right.VerticalOffset/right.ScrollableHeight-.28)<.01,"relocking aligns to the original page");
                double boundary=reader.PageTop(1);
                left.ScrollToVerticalOffset(boundary-190); await layout();
                Check(field.Text=="1" && Math.Abs(right.VerticalOffset-left.VerticalOffset)<1 && reader.sheets[1].Paper.TranslatePoint(new Point(),root).Y<pageSize.Height-30,
                    "end of page one and top of page two coexist before the active page changes");
                ReaderLayout(w,"continuous",1120,520);
                var nextAction=ParagraphAction(reader.sheets[1].Items);
                nextAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitFor(idle); await layout();
                Check(backend.Sent.SequenceEqual(new[]{"The river was quiet."}) && reader.sheets[1].Lines[0].Done &&
                    field.Text=="1","a paragraph button on the next visible page translates only that paragraph");
                reader.sheets[1].Lines[0].Set();
                backend.Sent.Clear(); await layout();
                right.ScrollToVerticalOffset(boundary+20); await layout();
                Check(field.Text=="2" && Math.Abs(left.VerticalOffset-right.VerticalOffset)<1 && backend.Sent.Count==0,
                    "scrolling from the translation enters page two with no API call");
                left.ScrollToVerticalOffset(boundary-240); await layout();
                Check(field.Text=="1" && Math.Abs(left.VerticalOffset-right.VerticalOffset)<1,
                    "reverse scrolling crosses the previous boundary in both panes");
                right.ScrollToVerticalOffset(boundary+20); await layout();
                rows[1].Set(); await layout();
                Check(field.Text=="2" && Math.Abs(left.VerticalOffset-reader.PageTop(1)-20)<2 &&
                    Math.Abs(left.VerticalOffset-right.VerticalOffset)<1,
                    "a shorter translation on a previous page does not move the reading position");
                left.ScrollToHome(); await layout();
                ReaderLayout(w,"original",1120,520);
                ClickReader(w,"View");
                backend.Hold=true;
                ClickReader(w,"TranslatePage");
                await WaitFor(()=>backend.Sent.Count>0);
                ClickReader(w,"Stop");
                backend.Hold=false;
                await Task.Delay(30);
                Check(!rows[0].Done && rows[0].Output==null && backend.Sent.Count==1,"stop ignores incomplete translation");
                backend.Fail=true;
                ClickReader(w,"TranslatePage"); await WaitFor(idle);
                Check(rows[0].Error!=null && !rows[1].Done && backend.Sent.Count==2,"failed row stays in place and stops batch");
                backend.Fail=false; backend.Sent.Clear();
                ClickReader(w,"TranslatePage"); await WaitFor(idle);
                Check(rows.All(p=>p.Done) && backend.Sent.SequenceEqual(new[]{Heading,First,Last}) && rows[0].Output=="河畔漫步" &&
                    rows[2].Output.Contains("石桥"),"retry and one-to-one translated rows");
                await layout();
                Check(!((Button)w.FindName("TranslatePage")).IsEnabled && ParagraphAction(reader.sheets[1].Items).IsEnabled,
                    "finishing the current page leaves translation available on adjacent pages");
                DragSplit(handle,180); await layout();
                var columns=ChildrenOfType<RichTextBox>(pairs.ItemContainerGenerator.ContainerFromIndex(1)).ToArray();
                Check(columns[0].ActualWidth>columns[1].ActualWidth && columns[0].FontSize>17 && columns[1].FontSize<17 &&
                    Math.Abs(columns[1].TranslatePoint(new Point(),area).X-column.ActualWidth-43)<2,
                    "paired PDF text uses the same split as its header and scales both sides");
                ReaderLayout(w,"split-paired",1120,520);
                VerifyRows(w,pairs);
                DragSplit(handle,-300); await layout();
                Check(columns[0].FontSize<17 && columns[1].FontSize>17,"reversing the split enlarges the translation");
                reader.ResetSplit(); await layout();
                var paired=ChildrenOfType<RichTextBox>(pairs).First(t=>ProseText(t)==rows[0].Output);
                SelectPhrase(paired,0,2);
                reader.OfferText(paired,new Point(32,40));
                var selectionIcon=(Button)w.FindName("TranslateSelection");
                Check(selectionIcon.Visibility==Visibility.Visible && backend.Sent.Count==3,
                    "selecting translated text offers the icon without an API request");
                reader.SetOptions(saved,true);
                reader.OfferText(paired,new Point(32,40));
                Check(selectionIcon.Visibility==Visibility.Collapsed,"pause clears and suppresses the reader selection");
                reader.SetOptions(saved,false);
                var addressBox=(TextBox)w.FindName("Url");
                addressBox.SelectAll();
                reader.OfferText(addressBox,new Point(32,40));
                Check(selectionIcon.Visibility==Visibility.Collapsed,"address bar never offers the document selection icon");
                if(readerImages!=null) {
                    ClickReader(w,"View"); await WaitFor(()=>reader.sheets[0].Paper.Source!=null);
                    pageSize=new Size(800,505); await layout();
                    ReaderLayout(w,"translated",800,505);
                    ClickReader(w,"View");
                }
                VerifyRows(w,pairs);
                ClickReader(w,"TranslateAll"); await WaitFor(idle);
                ClickReader(w,"Next"); await WaitFor(idle); await layout();
                Check(backend.Sent.Count==4 && ((Passage)reader.sheets[1].Items.Items[0]).Output=="河面很平静。" && field.Text=="2","translate all skips completed rows, page navigation retains results");
                ClickReader(w,"Previous"); await WaitFor(idle); await layout();
                Check(pairs.Items[0]==rows[0] && rows[0].Done,"prior page keeps corresponding translation");
                CheckRefreshHint(pairs,rows[0],"PDF");
                var changed=DemoOptions(); changed.Direction=2;
                reader.SetOptions(changed,false);
                Check(rows[0].Done && backend.Sent.Count==4,"new settings preserve existing translations without retransmitting");
                string chart=CreatePdf("BT /F 18 Tf 44 716 Td (At the river) Tj ET\n"+
                    "0.18 0.45 0.60 rg 44 290 462 345 re f 0.46 0.8 0.92 rg 44 290 462 132 re f\n"+
                    "1 0.72 0.32 rg 92 444 46 46 re f 0 0 0 rg BT /F 13 Tf 44 262 Td (Figure 1. A summer morning.) Tj ET\n");
                try {
                    reader.OpenPdf(chart); await WaitFor(idle);
                    pairs=reader.sheets[0].Items;
                    await WaitFor(()=>reader.sheets[0].Paper.Source!=null);
                    reader.SetOptions(saved,false);
                    ClickReader(w,"TranslatePage"); await WaitFor(idle);
                    pageSize=new Size(1120,750); await layout();
                    var caption=(Passage)pairs.Items[1];
                    var captionItem=(FrameworkElement)pairs.ItemContainerGenerator.ContainerFromIndex(1);
                    var pic=reader.sheets[0].Paper;
                    double expected=pic.TranslatePoint(new Point(0,pic.ActualHeight*caption.Bounds.Top),root).Y;
                    double actual=captionItem.TranslatePoint(new Point(0,8),root).Y;
                    ReaderLayout(w,"figure",1120,750);
                    Check(caption.Output=="图 1　夏日清晨。" && expected>450 && Math.Abs(expected-actual)<3,"translated caption keeps its vertical position below a large PDF figure");
                    DragSplit(handle,130); await layout();
                    expected=pic.TranslatePoint(new Point(0,pic.ActualHeight*caption.Bounds.Top),root).Y;
                    actual=captionItem.TranslatePoint(new Point(0,8),root).Y;
                    Check(Math.Abs(expected-actual)<3 && pic.ActualWidth>600,"caption moves with the resized original image");
                    ReaderLayout(w,"split-original",1120,810);
                    reader.ResetSplit(); await layout();
                    right.ScrollToVerticalOffset(reader.PageTop(1)-right.ViewportHeight); await layout();
                    Check(left.VerticalOffset>100 && Math.Abs(left.VerticalOffset-right.VerticalOffset)<1 && field.Text=="1",
                        "PDF and caption reach the first page bottom together");
                    ClickReader(w,"Next"); await WaitFor(idle);
                    await WaitFor(()=>reader.sheets[1].Paper.Source!=null); await layout();
                    Check(left.Visibility==Visibility.Visible && (string)pairs.Tag=="facsimile" &&
                        Math.Abs(left.VerticalOffset-reader.PageTop(1))<1 && left.VerticalOffset==right.VerticalOffset && field.Text=="2",
                        "jumping to a page retains original view and scrolls both panes to the correct boundary");
                    ClickReader(w,"TranslatePage"); await WaitFor(idle);
                    Check(reader.sheets[1].Lines[0].Output=="河面很平静。" && reader.sheets[0].Lines[1].Done,
                        "translate current page targets the page reached and keeps previous translations");
                } finally { File.Delete(chart); }
                reader.Load(t=>Task.FromResult(article),0);
                await WaitFor(idle);
                pairs=(ItemsControl)w.FindName("Pairs");
                Check(reader.sheets.Count==0 && left.Visibility==Visibility.Collapsed,"changing to an article releases PDF visuals");
                Check(pairs.Items.Count==4 && pairs.Items[1]==paragraphs[1],"web and PDF use the same paired reader");
                Check((string)pairs.Tag=="reading","new web document opens in source reading mode");
                Check(status.Visibility==Visibility.Collapsed && ((DockPanel)w.FindName("TranslationHeader")).Visibility==Visibility.Collapsed,
                    "reading mode hides the empty translation header and idle footer");
                ReaderLayout(w,"web",920,565);
                backend.Hold=true;
                ClickReader(w,"TranslatePage");
                await WaitFor(()=>paragraphs[0].Running);
                Check((string)pairs.Tag=="bilingual","translation opens bilingual mode");
                reader.Load(t=>Task.FromResult(multiline),0);
                await WaitFor(idle);
                await Task.Delay(35);
                Check(!paragraphs[0].Running && pairs.Items[0]==multilineRows[0] && multilineRows[0].Output==null,
                    "discard pending results on document change");
                backend.Hold=false;
                backend.Sent.Clear();
                ClickReader(w,"TranslatePage");
                await WaitFor(idle);
                Check(backend.Sent.Count==2 && multilineRows.All(p=>p.Done) && (string)pairs.Tag=="bilingual",
                    "web translation preserves exact paragraph count");
                await ArrangeReader(w,920,565);
                CheckRefreshHint(pairs,multilineRows[0],"Web");
                ClickReader(w,"WebView");
                Check((string)pairs.Tag=="reading" && multilineRows.All(p=>p.Done),"return to source with translations intact");
                reader.Load(t=>Task.FromResult(pictureBook),0);
                await WaitFor(idle);
                await ArrangeReader(w,1060,700);
                var figureRow=pairs.ItemContainerGenerator.ContainerFromIndex(3);
                var toggle=ChildrenOfType<Button>(figureRow).Single(b=>Object.Equals(b.Tag,"Caption"));
                var legendImage=ChildrenOfType<Button>(figureRow).Single(b=>Object.Equals(b.Tag,"Picture"));
                Check(toggle.IsEnabled && toggle.TranslatePoint(new Point(),pairs).X>legendImage.TranslatePoint(new Point(),pairs).X+legendImage.ActualWidth-1,
                    "legend action on the right in original reading mode");
                backend.Sent.Clear();
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await WaitFor(idle);
                Check(panels[3].Done && panels[3].CaptionText=="模拟译文" && (string)pairs.Tag=="reading" &&
                    backend.Sent.SequenceEqual(new[]{panels[3].Source}),"translate a whole caption in place without switching modes");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panels[3].CaptionText==panels[3].Source && backend.Sent.Count==1,"restore original without an API call");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panels[3].CaptionText=="模拟译文" && backend.Sent.Count==1,"reuse caption translation");
                var chineseAction=ChildrenOfType<Button>(pairs.ItemContainerGenerator.ContainerFromIndex(4)).Single(b=>Object.Equals(b.Tag,"Caption"));
                chineseAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await WaitFor(idle);
                Check(panels[4].Done && backend.LastPrompt.Contains("Translate into English.") && saved.Direction==0,
                    "one-click English caption leaves the saved direction intact");
                ClickReader(w,"WebView"); await ArrangeReader(w,900,570);
                ClickReader(w,"Chapters"); await ArrangeReader(w,900,570);
                var nav=(StackPanel)w.FindName("ContentsList");
                Check(nav.Children.Count==2,"chapter navigation lists only headings");
                ClickReader(w,"FiguresTab"); await ArrangeReader(w,900,570);
                Check(nav.Children.Count==3,"switch navigation to the three figures");
                ((Button)nav.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(((Border)w.FindName("ContentsCard")).Visibility==Visibility.Collapsed,"navigation closes on jump");
                var across=WebSource.Parse("<h1>Start</h1>"+html+html+"<h2>Last chapter</h2><p>End</p>","example.test",token);
                reader.Load(t=>Task.FromResult(across),0); await WaitFor(idle);
                await ArrangeReader(w,940,600);
                ClickReader(w,"Chapters"); await ArrangeReader(w,940,600);
                Check(nav.Children.Count==2,"contents includes headings on subsequent pages");
                ((Button)nav.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitFor(idle); await ArrangeReader(w,940,600);
                Check(pairs.Items.Count==13 && ((Passage)pairs.Items[11]).Source=="Last chapter","jump across article pages");
                reader.Load(t=>Task.FromResult(multiline),0); await WaitFor(idle);
                var requested=new Uri("https://example.test/reader");
                ((TextBox)w.FindName("Url")).Text=requested.AbsoluteUri;
                reader.Load(t=>WebSource.Load(requested.AbsoluteUri,t,new HttpClient(new Fake{code=403})),0,requested);
                await WaitFor(idle);
                var panel=(Border)w.FindName("Access");
                Check(panel.Visibility==Visibility.Visible && ((TextBlock)w.FindName("AccessSite")).Text.Contains(requested.Host),
                    "403 opens the browser choices for the requested site");
                ReaderLayout(w,"access",920,565);
                ClickReader(w,"DismissAccess");
                Check(panel.Visibility==Visibility.Collapsed && pairs.Items[0]==multilineRows[0] && multilineRows.All(p=>p.Done),
                    "cancelled login keeps the previous translated document");
                ((TextBox)w.FindName("Url")).Clear();
                ClickReader(w,"Browser");
                Check(panel.Visibility==Visibility.Visible && ((Button)w.FindName("PasteArticle")).IsEnabled &&
                    !((Button)w.FindName("OpenGate")).IsEnabled,"offer manual paste without requiring a URL");
                ((TextBox)w.FindName("Url")).Text=requested.AbsoluteUri;
                ClickReader(w,"Browser");
                Check(panel.Visibility==Visibility.Visible && ((Button)w.FindName("OpenGate")).IsEnabled &&
                    ((Button)w.FindName("External")).IsEnabled,"allow browser import even when the site returns a partial article with HTTP 200");
                var session=(Button)w.FindName("OpenSession");
                var input=(TextBox)w.FindName("Url");
                input.Text="https://www.science.org/doi/10.1126/science.fixture";
                ClickReader(w,"Online");
                Check(panel.Visibility==Visibility.Visible && session.IsEnabled &&
                    ((TextBlock)w.FindName("AccessSite")).Text.Contains("CSTCloud") && idle(),
                    "open Science via browser choices before an anonymous request can return an abstract");
                ReaderLayout(w,"science-access",920,565);
                var privacy=DemoOptions();
                privacy.Local.Private=true;
                reader.SetOptions(privacy,false);
                Check(!session.IsEnabled && session.Visibility==Visibility.Collapsed && ((Button)w.FindName("OpenGate")).IsEnabled,
                    "privacy mode overrides retained sign-in even when choices are already open");
                reader.SetOptions(saved,false);
                input.Text="http://example.test/article";
                ClickReader(w,"Browser");
                Check(!session.IsEnabled,"plain HTTP cannot start a retained session");
                var science=new Uri("https://www.science.org/doi/10.1126/science.fixture");
                reader.Load(t=>Task.FromResult(WebSource.Parse("<article><p>Fixture.</p></article>",science,t,science)),0);
                await WaitFor(idle);
                ClickReader(w,"Origin");
                Check(panel.Visibility==Visibility.Visible && session.IsEnabled && ((TextBlock)w.FindName("AccessSite")).Text.Contains("CSTCloud"),
                    "Science original page offers the same sign-in profile instead of switching browsers");
                input.Text=requested.AbsoluteUri;
                ClickReader(w,"Browser");
                pageSize=new Size(1120,550);
                await CheckWebSplit(reader,layout,backend);
            } finally { w.Close(); File.Delete(path); if(Directory.Exists(path+".favorites")) Directory.Delete(path+".favorites",true); }
        }
        static async Task CheckComparisonHint(Window reader) {
            var row=new Passage(1,"The rates were 11.30% and 19·2 %, versus 5.5% and 7% in the reference group.");
            Check(ReadingLanguage.UnexpectedMarkup("Workshop schedule","讲习班日程:VCALENDAR")!=null &&
                  ReadingLanguage.UnexpectedMarkup("Headlines","报刊标题<|endoftext|>")!=null &&
                  ReadingLanguage.UnexpectedMarkup("The view","风景</assistant> ")!=null &&
                  ReadingLanguage.UnexpectedMarkup("Refer to BEGIN:VEVENT","请查看 BEGIN：VEVENT")==null &&
                  ReadingLanguage.UnexpectedMarkup("The text ends in </answer>","以</answer>")==null &&
                  ReadingLanguage.UnexpectedMarkup("Review the calendar format",".ics 文件")==null &&
                  ReadingLanguage.UnexpectedMarkup("Name of a gene","基因名称：EGFR")==null,
                  "Unrequested protocol delimiters trigger review without rejecting technical prose");
            string partial="发生率分别为11.3%和19.2%，高于参照组。";
            string full="参照组为5.50%和7.0%，本组为11.3%和19.2%。";
            Check(ReadingLanguage.MissingRates("Samples 24% and 75%.","分别为24和75%。")==null &&
                ReadingLanguage.MissingRates("Both rose by 6%.","有所增加。")==null &&
                ReadingLanguage.MissingRates("The rates were 9% and 9%.","均为9%。")==null &&
                ReadingLanguage.MissingRates("50% and 71%.","百分之五十和百分之七十一。")==null &&
                ReadingLanguage.MissingRates("12% and 15%.","12%和115%。").Contains("15%"),
                "separate absent numeric magnitudes from shared units, word forms, repeated values and substrings");
            foreach(string key in new[]{"WebText","Pair","PdfPage"}) {
                row.Set(partial,true);
                var host=new ContentPresenter{ContentTemplate=(DataTemplate)reader.FindResource(key),Content=row};
                host.ApplyTemplate();host.Measure(new Size(880,430));host.Arrange(new Rect(0,0,880,430));
                await Task.Delay(12);
                var action=ChildrenOfType<Button>(host).Single(x=>Object.Equals(x.Tag,"Translate"));
                Check(row.NeedsReview && row.RefreshHint.Contains("5.5%、7%") && row.Output==partial &&
                    action.Opacity==1 && action.IsHitTestVisible && Object.Equals(action.Content,"↻") &&
                    System.Windows.Automation.AutomationProperties.GetName(action).Contains("百分比"),
                    key+" incomplete comparison keeps the existing refresh action visible with both missing values");
                row.Set(full,true);
                await Task.Delay(12);
                Check(!row.NeedsReview && !row.RefreshHint.Contains("未匹配到") && action.Opacity==0 &&
                    !System.Windows.Automation.AutomationProperties.GetName(action).Contains("百分比"),
                    key+" receiving a replacement translation clears the comparison highlight");
                string stray=full+":VTODO";
                row.Set(stray,true);
                await Task.Delay(12);
                Check(row.NeedsReview && row.Output==stray && row.RefreshHint.Contains(":VTODO") &&
                    action.Opacity==1 && action.IsHitTestVisible &&
                    System.Windows.Automation.AutomationProperties.GetName(action).Contains("译文格式"),
                    key+" format issue highlights the same action without overwriting the reply");
                row.Set(partial);
                await Task.Delay(12);
                Check(!row.NeedsReview && !row.Done && row.Running,key+" streaming output never flashes the indicator");
                row.Set();
            }
        }
        static void CheckRefreshHint(ItemsControl panel,Passage row,string label) {
            var target=ChildrenOfType<Button>(panel).FirstOrDefault(btn=>btn.DataContext==row && Equals(btn.Tag,"Translate"));
            var tip=target==null?null:target.ToolTip as ToolTip;
            Check(tip!=null && row.Done,label+" has an on-demand review hint");
            try {
                tip.PlacementTarget=target;
                tip.GetBindingExpression(ContentControl.ContentProperty).UpdateTarget();
                Check(Equals(tip.Content,row.RefreshHint) && row.RefreshHint.Contains("仅本段切档重译") &&
                    !String.IsNullOrEmpty(row.TranslatedBy) && row.RefreshHint.Contains(row.TranslatedBy),label+" hint follows the actual translated model");
            } finally {tip.ClearValue(ToolTip.PlacementTargetProperty);}
        }
        static async Task PageJoinChecks() {
            Check(PdfSource.SymbolText("¼","ABCXYZ+AdvP4C4E74")=="=" &&
                PdfSource.SymbolText("0","AdvP4C4E74")=="′" && PdfSource.SymbolText("6","AdvP4C4E74")=="≠" &&
                PdfSource.SymbolText("\u0001","ABCXYZ+AdvP4C4E74")=="±" &&
                PdfSource.SymbolText("\u0002","ABCXYZ+AdvP4C4E74")=="−" &&
                PdfSource.SymbolText("\u008a","AdvP4C4E74")=="]" &&
                PdfSource.SymbolText("þ","TeX_CM_Maths_Symbols")=="+" &&
                PdfSource.SymbolText("j","ABCDEF+TeX_CM_Maths_Symbols")=="|","embedded math symbols mapped by face");
            Check(PdfSource.SymbolText("0","TeX_CM_Maths_Symbols")=="0" &&
                PdfSource.SymbolText("6","ABCDEF+SomeAdvP4C4E74")=="6" &&
                PdfSource.SymbolText("¼","Times-Roman")=="¼" &&
                PdfSource.SymbolText("\u0001","Times-Roman")=="\u0001" &&
                PdfSource.SymbolText("j",null)=="j" && PdfSource.SymbolText("06","AdvP4C4E74")=="06",
                "keep ordinary digits, letters and fractions unmodified");
            const string before="We followed the trail along the river for nearly two hours before the path disap-";
            const string after="peared behind the old mill at the edge of the village.";
            const string together="We followed the trail along the river for nearly two hours before the path disappeared behind the old mill at the edge of the village.";
            var l=new Passage(1,before);var r=new Passage(1,after);
            var a=new List<Passage>{l};var b=new List<Passage>{r};
            var link=PageJoin.Link(a,b,7);
            Check(link!=null && link==PageJoin.Link(a,b,7) && l.Following==r.Preceding && link.Together()==together &&
                l.Source==before && r.Source==after && l.NextPart.Contains("8") && r.EarlierPart.Contains("7"),
                "join a broken word across adjacent pages without changing either source");
            Check(PageJoin.Link(a,null,8)==null && !PageJoin.Fits(l,new Passage(2,after,true)) &&
                !PageJoin.Fits(new Passage(1,before.TrimEnd('-')+".²³"),r) &&
                !PageJoin.Fits(new Passage(1,"© Author 2025. Distribution of this work is permitted only under the applicable terms"),r) &&
                !PageJoin.Fits(l,new Passage(1,"https://doi.org/10.1111/continuation")) &&
                !PageJoin.Fits(l,new Passage(1,"aDescription of the table follows.")) &&
                !PageJoin.Fits(l,new Passage(1,"this tabular  ·  material belongs to a data grid.")),
                "do not cross a heading, citation, copyright statement, DOI, footnote or grid");
            const string imageA="Figure 9. Distribution in the two groups. (A) The orange group showed a significantly (continued on next page. . . )";
            var plot=new Passage(1,imageA){Figure=new ArticleFigure{Label="Figure 9"}};
            var imagePage=new List<Passage>{plot,new Passage(2,"Full-size DOI: 10.1000/abc/fig-9")};
            var resumed=new Passage(2,"higher value than the blue group at every assessment.");
            var panelB=new Passage(3,"(B) Points show the individual observations.");
            var anotherTopic=new Passage(4,"Conclusions are summarized in the next section.");
            var restPage=new List<Passage>{new Passage(1,"Figure 9 (...continued)",true),resumed,panelB,anotherTopic};
            Check(PageJoin.Link(imagePage,new List<Passage>{new Passage(1,"Figure 8 (...continued)",true),resumed},6)==null &&
                PageJoin.Link(imagePage,new List<Passage>{new Passage(1,"Table 9 (continued)",true),resumed},6)==null &&
                PageJoin.Link(imagePage,new List<Passage>{restPage[0],new Passage(2,"References from the article.",true)},6)==null &&
                plot.Following==null && resumed.Preceding==null,"reject unmatched captions, other object types and headings");
            var continuedFigure=PageJoin.Link(imagePage,restPage,6);
            Check(continuedFigure!=null && continuedFigure.IsCaption && continuedFigure==plot.Following &&
                continuedFigure==resumed.Preceding && panelB.Preceding==continuedFigure && anotherTopic.Preceding==null &&
                continuedFigure.Together()=="Figure 9. Distribution in the two groups. (A) The orange group showed a significantly higher value than the blue group at every assessment. (B) Points show the individual observations." &&
                plot.Source==imageA && plot.NextPart.Contains("图注") && resumed.EarlierPart.Contains("6") &&
                !plot.Done && !resumed.Done && PageJoin.Link(imagePage,restPage,6)==continuedFigure,
                "read a caption across an explicit page boundary without changing or translating its original rows");
            var leftImage=new Passage(1,"Fig. S3. The grey region and the surrounding band denote the median and"){
                Figure=new ArticleFigure{Label="Fig. S3"}};
            var rightImage=new Passage(1,"Figure S3 (continued) interquartile range across the three trials."){
                Figure=new ArticleFigure{Label="Figure S3"}};
            var loose=new Passage(1,"Figure S3 (continued)",true);
            Check(PageJoin.Link(new List<Passage>{leftImage},new List<Passage>{loose,new Passage(2,after)},1)==null &&
                PageJoin.Link(new List<Passage>{leftImage},new List<Passage>{new Passage(1,rightImage.Source)},1)==null,
                "loose continuation and prose do not imply a caption");
            var pairImage=PageJoin.Link(new List<Passage>{leftImage},new List<Passage>{rightImage},1);
            Check(pairImage!=null && pairImage.IsCaption && pairImage.Together().Contains("median and interquartile range") &&
                !pairImage.Together().Contains("continued") && rightImage.Source.Contains("(continued)"),
                "join two numbered figure panels when the continuation is embedded in a caption");
            var summary=new Passage(1,"Between the two groups, four people left the follow-up program (travel, 2; illness, 1;");
            var carry=new Passage(1,"1 other reason) and the rest completed the second assessment.");
            var pub=new Passage(2,"Submitted 14 February 2025; accepted 21 April 2025. https://doi.org/10.1234/example.");
            var lead=new Passage(1,"Outcomes in the initial analysis were adjusted for the effects of age and");
            var picture=new Passage(1,"Illustration"){Figure=new ArticleFigure{Label="Table 1"}};
            var note=new Passage(2,"Values in parentheses are 95% confidence intervals.");
            var prose=new Passage(3,"the number of completed study visits.");
            var points=PageJoin.Link(new List<Passage>{lead},new List<Passage>{picture,note,prose},2);
            Check(points!=null && points.Second==prose && !note.Done && !prose.Done &&
                note.Preceding==null && note.Source.StartsWith("Values in parentheses"),"continue through publication notes without translating or hiding them");
            var main=new Passage(1,"Paper title",true){Level=1};
            var abstractLink=PageJoin.Link(new List<Passage>{main,summary,pub},new List<Passage>{carry},1);
            Check(abstractLink!=null && abstractLink.First==summary && abstractLink.Second==carry &&
                !PageJoin.Fits(new Passage(1,"This chapter is intentionally finished with a short list;"),carry),
                "carry an unfinished count through a two-column publication notice only with matching parentheses");
            var final=new Passage(1,"The complete regression models included all participants in the primary comparison of");
            Check(PageJoin.Link(new List<Passage>{final},new List<Passage>{picture,
                new Passage(2,"All values are expressed as the percentage of respondents.")},6)==null &&
                PageJoin.Link(new List<Passage>{final},new List<Passage>{new Passage(1,"Diagnosed with disease before the initial assessment"),
                    new Passage(2,"(N=4 582)")},6)==null &&
                PageJoin.Link(new List<Passage>{picture,new Passage(2,"(continued on next page)")},new List<Passage>{r},6)==null &&
                !PageJoin.Fits(final,new Passage(1,"Moreno, S., A. Yu, B. Doe and S. Li. Data analysis and validation.")),
                "reject table footnotes, boxes, continuation instructions and author lists");
            Check(PageJoin.Fits(final,new Passage(1,"RNA levels in the two populations were compared.")) &&
                PageJoin.Fits(new Passage(1,"The second set of observations included participants aged between 40 and"),
                    new Passage(1,"79 years who had completed the questionnaire.")),
                "a number or abbreviation can begin an unfinished clause");
            var hits=new PdfHitCache();
            var seed=new List<PdfRun>{new PdfRun{Text="first",Box=new Rect(0,0,.1,.1)}};
            for(int i=0;i<6;i++) hits.Add(i,seed);
            seed.Clear();
            var check=new List<PdfRun>();
            Check(hits.Visit(0,check) && check.Single().Text=="first","the glyph cache owns its list");
            hits.Add(6,seed);
            hits.Add(7,new List<PdfRun>{new PdfRun{Text=new string('x',40001)}});
            Check(!hits.Visit(1,seed) && !hits.Visit(7,seed) && hits.Visit(0,seed) && seed.Count==1,
                "evict least recently read layers and reject very large ones");
            hits.Clear();
            Check(!hits.Visit(0,seed),"release cached coordinates");
            string path=CreatePdf("BT /F 11 Tf 44 715 Td ("+before+") Tj ET\n",
                "BT /F 11 Tf 44 715 Td ("+after+") Tj ET\n");
            var backend=new SampleApi();
            var reader=new DocumentReader(new TranslationClient(backend),DemoOptions(),false,delegate {},new FavoriteStore(path+".favorites"));
            var window=reader.Window;
            var stop=(Button)window.FindName("Stop");
            Func<bool> idle=()=>stop.Visibility==Visibility.Collapsed;
            var root=(FrameworkElement)window.Content;
            var size=new Size(800,505);
            Func<Task> layout=async delegate {
                for(int i=0;i<5;i++) {
                    root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
            };
            try {
                reader.OpenPdf(path);
                await WaitFor(idle);
                await layout();
                await WaitFor(()=>reader.sheets.ContainsKey(1) && reader.sheets[1].Lines!=null);
                await layout();
                var upper=reader.sheets[0];var lower=reader.sheets[1];
                var top=upper.Lines.Single();var bottom=lower.Lines.Single();
                Check(top.Following!=null && top.Following.Together()==together && bottom.Preceding==top.Following &&
                    backend.Sent.Count==0,"adjacent PDF sheets enable continuous reading without a request");
                var button=ChildrenOfType<Button>(upper.Items).Single(v=>(string)v.Tag=="ReadNext");
                var panel=(Border)window.FindName("JoinPanel");
                Check(button.Visibility==Visibility.Visible && button.IsEnabled && button.ActualWidth>24,"join control is available in facsimile view");
                await WaitFor(()=>upper.Paper.Source!=null);await layout();
            ClickReader(window,"Larger");await layout();
            ReaderLayout(window,"spanning",800,505);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await layout();
                Check(panel.Visibility==Visibility.Visible && ((TextBox)window.FindName("JoinOriginal")).Text==together &&
                    ((TextBlock)window.FindName("JoinTip")).Text.Contains("费用") && backend.Sent.Count==0,
                    "preview both original fragments before sending");
                var leftText=(TextBox)window.FindName("JoinOriginal");
            var rightText=(TextBox)window.FindName("JoinResult");
            Check(leftText.FontSize==18 && rightText.FontSize==18,"joined view inherits the selected reading size");
            ReaderLayout(window,"joined",800,505);
            var saved=panel.DataContext;
            var many=new Passage(1,String.Concat(Enumerable.Repeat(together+" ",26)));
            many.RestoreOutput(String.Concat(Enumerable.Repeat("我们沿河走了近两个小时，小径在村边的老磨坊后消失了。",38)));
            panel.DataContext=many;await layout();
            leftText.ScrollToEnd();await layout();
            Check(leftText.VerticalOffset>150 && rightText.VerticalOffset<1,"a long joined original scrolls independently");
            rightText.ScrollToEnd();await layout();
            Check(rightText.VerticalOffset>150 && leftText.VerticalOffset>150,"long results scroll without hiding the translation controls");
            ReaderLayout(window,"joined-long",800,505);
            panel.DataContext=saved;await layout();
                backend.Hold=true;
                ClickReader(window,"TranslateJoin");
                await WaitFor(()=>backend.Sent.Count==1);
                ClickReader(window,"CloseJoin");
                backend.Hold=false;
                await WaitFor(idle);
                Check(panel.Visibility==Visibility.Collapsed && panel.DataContext==null && !top.Done && !bottom.Done,
                    "closing a joint translation cancels it and does not change either fragment");
                ClickReader(window,"View");await layout();
                button=ChildrenOfType<Button>(lower.Items).Single(v=>(string)v.Tag=="ReadEarlier");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await layout();
                ClickReader(window,"TranslateJoin");await WaitFor(idle);await layout();
                Check(backend.Sent.SequenceEqual(new[]{together,together}) &&
                    ((TextBox)window.FindName("JoinResult")).Text=="模拟译文" && !top.Done && !bottom.Done,
                    "one joined request from paired view with no hidden third paragraph");
                ClickReader(window,"CloseJoin");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await layout();
                ClickReader(window,"TranslateJoin");await WaitFor(idle);
                Check(backend.Sent.Count==2 && ((Passage)panel.DataContext).Done,"joint requests reuse the document cache");
                ClickReader(window,"CloseJoin");
                ClickReader(window,"TranslatePage");await WaitFor(idle);
                Check(backend.Sent.Count==3 && backend.Sent.Last()==before && top.Done && !bottom.Done,
                    "single-page translation sends just its own page after a joint preview");
            } finally {window.Close();File.Delete(path);}
        }
        static void ReaderTests() {
            var frame=new DispatcherFrame();
            Exception error=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async delegate {
                try {await ReaderChecks(); await PageJoinChecks(); await FavoriteChecks();}
                catch(Exception ex) {error=ex;}
                finally {frame.Continue=false;}
            }));
            Dispatcher.PushFrame(frame);
            if(error!=null) throw new Exception("Reader checks",error);
        }
        static int PdfCheck(string path) {
            var token=CancellationToken.None;
            var document=PdfSource.Open(path,token);
            try {
                for(int page=0;page<document.Count;page++) {
                    var passages=document.Pdf.Extract(page,token);
                    Console.WriteLine("Page {0}: {1} paragraphs, {2} characters, {3} headings, {4} continuations",page+1,passages.Count,
                        passages.Sum(p=>p.Source.Length),passages.Count(p=>p.Heading),passages.Count(p=>!p.Continuation.IsEmpty));
                }
            } finally {document.Pdf.Dispose();}
            return 0;
        }
        static int PaperChecks() {
            QuietTests.Verify();
            string dir=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"source","lib","130","names5");
            var expected=new Dictionary<string,int[]> {
                {"frontiers",new[]{4,5,6,7,9}},{"plosone",new[]{2,3,4,5,6,7,8}},
                {"plosbio",new[]{4,5,8}},{"attention",new[]{3,4,13,14,15}},{"compbiol",new int[0]}
            };
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int exit=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                var backend=new SampleApi();
                var reader=new DocumentReader(new TranslationClient(backend),DemoOptions(),false,delegate {});
                var w=reader.Window;
                readerImages=dir;
                try {
                    int found=0,unexpected=0,pages=0;
                    foreach(var item in expected) {
                        string path=Path.Combine(dir,item.Key+".pdf");
                        var book=PdfSource.Open(path,CancellationToken.None);
                        try {
                            for(int i=0;i<book.Count;i++) {
                                pages++;
                                var list=await book.Page(i,CancellationToken.None);
                                int label=Array.IndexOf(item.Value,i+1)+1;
                                var figures=list.Where(p=>p.HasFigure && !p.HasTable).ToArray();
                                string name=item.Key+"-"+(i+1);
                                File.WriteAllLines(Path.Combine(dir,name+".txt"),list.Select(r=>String.Format("{0} {1} {2:0.000} {3:0.000} {4}",r.Number,r.Level,r.Bounds.Left,r.Bounds.Top,r.Source)));
                                if(figures.Length!=(label>0?1:0)) Console.WriteLine("MISMATCH "+name+" wanted "+label+" count "+figures.Length);
                                foreach(var row in figures) {
                                    var f=row.Figure;
                                    Console.WriteLine("{0} {1} caption={2} crop={3:0.00},{4:0.00} {5:0.00}x{6:0.00}",name,f.Label,row.Source.Length,f.Crop.X,f.Crop.Y,f.Crop.Width,f.Crop.Height);
                                    if(name=="plosone-3") Check(row.Source.Contains("5 μm"),"subset font preserves micrometre scale bar");
                                    if(name=="plosone-2") Check(row.Source.Length>600 && row.Source.Contains("³⁵"),"superscript and right-column caption stay together");
                                    if(label>0 && f.Label.EndsWith(label.ToString()) && row.Source.Length>=15 && (item.Key!="attention" || i<13 || (f.Crop.Height>.56 && row.Source.Length>150))) found++;
                                    else unexpected++;
                                    var image=await Task.Run(()=>book.Pdf.Render(i,CancellationToken.None));
                                    if(name=="plosone-2") {
                                        var detailImage=await Task.Run(()=>book.Pdf.Render(i,CancellationToken.None,true));
                                        Check(detailImage!=image && book.Pdf.Render(i,CancellationToken.None)==image &&
                                            detailImage==book.Pdf.Render(i,CancellationToken.None,true),
                                            "independent small layout and single-page detail caches");
                                        bool cancelled=false;
                                        try {book.Pdf.Render(i,new CancellationToken(true),true);}
                                        catch(OperationCanceledException) {cancelled=true;}
                                        Check(cancelled,"even a cached detail request observes cancellation");
                                    }
                                    using(var stream=new MemoryStream(image)) {
                                        var bmp=System.Windows.Media.Imaging.BitmapFrame.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                                        var crop=PdfSource.CropFigure(bmp,f.Crop);
                                        if(crop==null || crop.PixelHeight<80 || crop.PixelWidth<100) throw new Exception("Invalid crop "+name);
                                        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                                        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
                                        using(var output=File.Create(Path.Combine(dir,name+"-crop.png"))) png.Save(output);
                                    }
                                }
                            }
                            if(item.Key=="plosbio") {
                                var captured=await ReadingFile.Capture(book,false,CancellationToken.None,true);
                                var shared=await ReadingFile.Capture(book,false,CancellationToken.None);
                                var visuals=captured.Pages.SelectMany(g=>g).Where(p=>p.Image!=null).ToList();
                                Check(captured.Pictures.Count==0 && captured.PrintImages.Count==4 &&
                                    captured.PrintImages.All(p=>p.Value.Length>100 && p.Value[0]==137 &&
                                        p.Value[1]==80 && visuals.Any(v=>v.Image==p.Key)) && shared.PrintImages.Count==0 &&
                                    visuals.Count(p=>p.Label.StartsWith("Fig"))==3 &&
                                    visuals.Count(p=>p.Label=="Table 1")==1 && shared.Pictures.Count==0 && shared.Original!=null,
                                    "reflowed export includes three figures and one table, original PDF has no duplicate images");
                            }
                        } finally {book.Pdf.Dispose();}
                    }
                    Console.WriteLine("All pages {0}, matched figures {1}, unexpected {2}",pages,found,unexpected);
                    reader.OpenPdf(Path.Combine(dir,"plosone.pdf"));
                    await WaitFor(()=>reader.sheets.ContainsKey(0));
                    await ArrangeReader(w,1120,690);
                    reader.JumpPdf(2);
                    await WaitFor(()=>reader.sheets.ContainsKey(2) && reader.sheets[2].Lines!=null && reader.sheets[2].Paper.Source!=null);
                    var sheet=reader.sheets[2];
                    var fig=sheet.Lines.First(p=>p.HasFigure && !p.HasTable);
                    Check(fig.Figure.Picture!=null && fig.Figure.Embedded,"PDF has local image in original view");
                    ClickReader(w,"View");
                    foreach(int width in new[]{840,1160}) {
                        await ArrangeReader(w,width,760);
                        reader.JumpPdf(2);
                        await ArrangeReader(w,width,760);
                        var photo=ChildrenOfType<Button>(sheet.Items).First(b=>b.DataContext==fig.Figure);
                        var button=ChildrenOfType<Button>(sheet.Items).First(b=>b.DataContext==fig && (string)b.Tag=="Caption");
                        Check(photo.ActualWidth>100 && photo.ActualHeight>60 && button.IsEnabled,"PDF paired figure and caption at "+width);
                        ReaderLayout(w,"reader-"+width,width,760);
                        photo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(((Button)w.FindName("CloseZoom")).Visibility==Visibility.Visible,"PDF figure detail action");
                        var pageButton=(Button)w.FindName("ZoomPage");
                        await ArrangeReader(w,width,760);
                        Check(pageButton.Visibility==Visibility.Visible && pageButton.ActualWidth>35 &&
                            ((Border)w.FindName("Zoom")).Visibility==Visibility.Visible,"PDF zoom offers the complete original page");
                        ClickReader(w,"ZoomPage");
                        ReaderLayout(w,"zoom-page-"+width,width,760);
                        Check(((Image)w.FindName("Zoomed")).Source==sheet.Paper.Source,"zoom reuses the full rendered PDF page");
                        ClickReader(w,"ZoomPage");
                        Check(((Image)w.FindName("Zoomed")).Source==fig.Figure.Picture,"return from full page to exact figure");
                        var detail=(Image)w.FindName("Zoomed");
                        ClickReader(w,"ZoomIn");
                        if(width==1160) {
                            var page=(System.Windows.Media.Imaging.BitmapSource)sheet.Paper.Source;
                            ClickReader(w,"ZoomPage");
                            await WaitFor(()=>detail.Source!=page && detail.Source!=null);
                            var full=(System.Windows.Media.Imaging.BitmapSource)detail.Source;
                            Check(full.PixelWidth>page.PixelWidth*1.45 &&
                                Math.Abs((double)full.PixelHeight/full.PixelWidth-(double)page.PixelHeight/page.PixelWidth)<.005 &&
                                page==sheet.Paper.Source,"zoom loads extra pixels and retains the original layout raster");
                            ClickReader(w,"ZoomPage");
                            var crop=(System.Windows.Media.Imaging.BitmapSource)detail.Source;
                            Check(crop.PixelWidth>fig.Figure.Picture.PixelWidth*1.35 &&
                                crop.PixelWidth<full.PixelWidth && crop.IsFrozen,"detail crop uses the full resolution");
                        }
                        ClickReader(w,"CloseZoom");
                        await ArrangeReader(w,width,760);
                        Check(detail.Source==null && pageButton.Visibility!=Visibility.Visible,
                            "closing a pending or completed zoom releases images");
                        if(width==1160) {
                            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            await WaitFor(()=>fig.Done || fig.Error!=null);
                            Check(fig.Done && backend.Sent.Count>0 && backend.Sent.All(x=>fig.Source.Contains(x.Trim())),"only selected caption sent to mock translator");
                            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Check(fig.CaptionText==fig.Source,"restore original legend");
                        }
                    }
                    reader.JumpPdf(9);
                    await ArrangeReader(w,1160,760);
                    await WaitFor(()=>!reader.sheets.ContainsKey(2));
                    Check(fig.Figure.Picture==null,"evicted PDF figure releases bitmap");
                    reader.JumpPdf(2);
                    await WaitFor(()=>fig.Figure.Picture!=null);
                    Check(fig.Done && fig.Figure.Picture!=null,"return in paired view restores image and retains caption");
                    Check(found==expected.Sum(x=>x.Value.Length) && unexpected==0,"published paper figure labels and negative control pages");
                    exit=0;
                } catch(Exception ex) {Console.WriteLine(ex);}
                finally {readerImages=null;w.Close();app.Shutdown();}
            }));
            app.Run();
            return exit;
        }
        static int LongPdfCheck() {
            const int count=128;
            var pages=Enumerable.Range(0,count).Select(i=>4+2*i+" 0 R");
            var objects=new List<string>{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Count "+count+" /Kids ["+String.Join(" ",pages)+"] >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"};
            for(int i=0;i<count;i++) {
                string body="BT /F 19 Tf 48 712 Td (Clinical data "+(i+1)+") Tj /F 12 Tf\n";
                for(int j=0;j<11;j++) body+="0 -48 Td (The primary endpoint was assessed after "+(j+i+1)+" months.) Tj\n";
                body+="ET\n";
                objects.Add("<< /Type /Page /Parent 2 0 R /Resources << /Font << /F 3 0 R >> >> /MediaBox [0 0 550 770] /Contents "+(5+2*i)+" 0 R >>");
                objects.Add("<< /Length "+body.Length+" >>\nstream\n"+body+"endstream");
            }
            var pdf=new StringBuilder("%PDF-1.4\n");
            var offsets=new StringBuilder("0000000000 65535 f \n");
            for(int i=0;i<objects.Count;i++) {
                offsets.Append(pdf.Length.ToString("D10")+" 00000 n \n");
                pdf.Append((i+1)+" 0 obj\n"+objects[i]+"\nendobj\n");
            }
            int start=pdf.Length;int size=objects.Count+1;
            pdf.Append("xref\n0 "+size+"\n"+offsets+"trailer\n<< /Root 1 0 R /Size "+size+" >>\nstartxref\n"+start+"\n%%EOF\n");
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"synthetic-long.pdf");
            File.WriteAllText(path,pdf.ToString(),Encoding.ASCII);
            return PdfScrollCheck(path);
        }
        static int PdfScrollCheck(string path) {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int exit=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                var backend=new SampleApi();
                var reader=new DocumentReader(new TranslationClient(backend),DemoOptions(),false,delegate {});
                var w=reader.Window;
                var root=(FrameworkElement)w.Content;
                var left=(ScrollViewer)w.FindName("Original");
                var right=(ScrollViewer)w.FindName("Scroll");
                var page=(TextBox)w.FindName("Page");
                var size=new Size(1120,690);
                Func<Task> layout=async ()=>{
                    for(int i=0;i<6;i++) {
                        root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    }
                };
                Func<int,Task> check=async n=>{
                    await layout();
                    await WaitFor(()=>reader.sheets.ContainsKey(n) && reader.sheets[n].Lines!=null && reader.sheets[n].Paper.Source!=null);
                    await layout();
                    Console.WriteLine("Page {0}, selected {1}, resident {2}, top {3}, offsets {4}/{5}",n+1,page.Text,reader.sheets.Count,
                        reader.PageTop(n),left.VerticalOffset,right.VerticalOffset);
                    Check(page.Text==(n+1).ToString() && Math.Abs(left.VerticalOffset-right.VerticalOffset)<1 &&
                        reader.sheets.Count<=6 && backend.Sent.Count==0,"continuous page selection, matching offsets and local-only rendering");
                };
                try {
                    reader.OpenPdf(path);
                    await WaitFor(()=>reader.sheets.ContainsKey(0));
                    int total=Int32.Parse(((TextBlock)w.FindName("Count")).Text.Substring(2));
                    await check(0);
                    var bar=(System.Windows.Controls.Primitives.ScrollBar)left.Template.FindName("PART_VerticalScrollBar",left);
                    var track=(System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track",bar);
                    if(left.ScrollableHeight>0)
                        Check(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(track.Thumb).Height>=37,"long documents retain a draggable scrollbar thumb");
                    for(int i=1;i<Math.Min(5,total);i++) {
                        int n=i;
                        await WaitFor(()=>reader.sheets.ContainsKey(n) && reader.sheets[n].Paper.Source!=null);
                        await layout();
                        var pane=i%2==0?left:right;
                        pane.ScrollToVerticalOffset(reader.PageTop(i)-235);
                        await layout();
                        pane.ScrollToVerticalOffset(reader.PageTop(i)+12);
                        await check(n);
                        if(i==1 && total>5) {
                            var handle=(Thumb)w.FindName("Divider");
                            var area=(Grid)w.FindName("ReadingArea");
                            double view=Math.Min(195,right.ViewportHeight*.4);
                            Func<double> extent=()=>reader.PageTop(n+1)-reader.PageTop(n);
                            Func<double> position=()=>(right.VerticalOffset+view-reader.PageTop(n))/extent();
                            right.ScrollToVerticalOffset(reader.PageTop(n)+extent()*.46-view); await layout();
                            var paper=reader.sheets[n].Paper;
                            var bitmap=paper.Source;
                            handle.RaiseEvent(new DragStartedEventArgs(6,11));
                            foreach(int dx in new[]{90,85,-40}) {
                                handle.RaiseEvent(new DragDeltaEventArgs(dx,0));
                                await Task.Delay(90); await layout();
                                Check(Math.Abs(position()-.46)<.01 && Math.Abs(left.VerticalOffset-right.VerticalOffset)<1 &&
                                    page.Text=="2" && paper.Source==bitmap,"live resizing keeps a shared page anchor and reuses its local bitmap");
                            }
                            handle.RaiseEvent(new DragCompletedEventArgs(135,0,false)); await layout();
                            Check(Math.Abs(area.ColumnDefinitions[0].ActualWidth-area.ActualWidth*.5-135)<2,"repeated moves follow the pointer without accumulated drift");
                        }
                    }
                    if(total>5) {
                        reader.JumpPdf(total-1); await check(total-1);
                        reader.JumpPdf(total/2); await check(total/2);
                        size=new Size(890,570); await check(total/2);
                        var area=(Grid)w.FindName("ReadingArea");
                        Check(Math.Abs(area.ColumnDefinitions[0].ActualWidth/area.ActualWidth-.625)<.005,
                            "the column ratio survives long distance PDF jumps and window resizing");
                        reader.JumpPdf(1); await check(1);
                        left.ScrollToHome(); await check(0);
                    }
                    exit=0;
                } catch(Exception ex) {Console.WriteLine(ex);}
                finally {w.Close(); app.Shutdown();}
            }));
            app.Run();
            return exit;
        }
        static int BrowserChecks() {
            // Never exercise password settings or data deletion on a user's profile.
            ImportBrowser.BrowserFolder=Path.Combine(Catalog.Data,"browser-fixture");
            PlanAccess.TestRoot=Path.Combine(Catalog.Data,"browser-settings");
            var app=new QuickGlossApp(new TranslationClient(new Fake()));
            app.DemoSettings(DemoOptions());
            int exit=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    await SessionCheck(app);
                    await ImportCheck(false);
                    await ImportCheck(true);
                    await PublicArticleCheck();
                    await PublicArticleCheck(true);
                    await PublicArticleCheck(false,true);
                    exit=0;
                } catch(Exception ex) { Console.WriteLine(ex); }
                finally {app.Shutdown();}
            }));
            app.Run();
            return exit;
        }
        static async Task SessionCheck(QuickGlossApp app) {
            Check(WebSource.IsAccessPage("中国科技云通行证 - 登录") && WebSource.IsAccessPage("CSTCloud ID | Sign in"),
                "identity provider pages are not imported as articles");
            Check(WebSource.ScienceLink(new Uri("https://doi.org/10.1126/science.fixture")) &&
                WebSource.ScienceLink(new Uri("https://science.org/doi/full/10.1126/science.fixture")) &&
                !WebSource.ScienceLink(new Uri("https://science.org.example.test/doi/10.1126/test")) &&
                !WebSource.ScienceLink(new Uri("https://doi.org/10.11260/test")),
                "match Science and its DOI prefix without matching look-alikes");
            var initial=new Uri("https://publisher.test/article?source=reader#section");
            int requests=0;
            bool post=false,fresh=false;
            Action<CoreWebView2> fixture=core=>{
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(s,e)=>{
                    string html="";
                    var target=new Uri(e.Request.Uri);
                    if(target.AbsolutePath=="/article") {
                        requests++;
                        var cache=e.Request.Headers.Contains("Cache-Control")?e.Request.Headers.GetHeader("Cache-Control"):"";
                        fresh=e.Request.Method=="GET" && target.Query==initial.Query && cache.Contains("no-cache");
                        html=@"<title>Abstract</title><main><p>Preview</p></main><script>
                            if(document.cookie.includes('fixture=ok') && localStorage.access==='ok'){
                                document.title='Full';document.querySelector('p').textContent='Full text after login.';
                            }
                            onmessage=e=>{if(e.origin===location.origin && e.data==='done') document.title='Returned';};
                            </script>";
                    } else if(target.Host=="identity.test") {
                        html=@"<form method='post' action='https://publisher.test/return'><input type=hidden name=relay value=mock></form>
                            <script>document.forms[0].submit()</script>";
                    } else if(target.AbsolutePath=="/return") {
                        post=e.Request.Method=="POST";
                        html=@"<title>Welcome</title><script>
                            document.cookie='fixture=ok; Max-Age=3600; Secure; Path=/';localStorage.access='ok';
                            document.cookie='sessionOnly=yes; Secure; Path=/';
                            if(opener){opener.postMessage('done',location.origin);window.close();}
                            </script>";
                    }
                    e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),
                        200,"OK","Content-Type: text/html; charset=utf-8");
                };
            };
            // Use the real tray application's reader factory. Replace the entire
            // reader on every step, including an intervening private visit.
            Window previous=null;
            for(int step=0;step<5;step++) {
                var article=step==0?initial:new Uri(initial.GetLeftPart(UriPartial.Query));
                var reader=app.OpenFixtureReader();
                if(previous==reader.Window) throw new InvalidOperationException("Reader not recreated");
                previous=reader.Window;
                ((TextBox)reader.Window.FindName("Url")).Text=article.AbsoluteUri;
                ClickReader(reader.Window,"Browser");
                var test=reader.CreateBrowser(step!=1);
                var w=test.Window;
                w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;
                var go=(Button)w.FindName("Import");
                test.View.CoreWebView2InitializationCompleted+=(s,e)=>{if(e.IsSuccess) fixture(test.View.CoreWebView2);};
                try {
                    w.Show();await WaitFor(()=>go.IsEnabled);
                    var core=test.View.CoreWebView2;
                    if(step==0) {
                        w.Width=w.MinWidth;w.UpdateLayout();
                        Check(((TextBlock)w.FindName("Location")).ActualWidth>=180 &&
                            ((Button)w.FindName("ReturnArticle")).IsEnabled && ((Button)w.FindName("ClearSession")).IsEnabled,
                            "browser keeps space for the sign-in origin and controls at minimum width");
                        Check(!core.Profile.IsInPrivateModeEnabled && core.Profile.IsPasswordAutosaveEnabled &&
                            core.DocumentTitle=="Abstract","retained browser offers native password saving and starts without access");
                        await core.ExecuteScriptAsync("window.open('about:blank','institution');void 0");
                        await WaitFor(()=>w.OwnedWindows.Count==1);
                        var child=w.OwnedWindows[0];
                        var view=(Microsoft.Web.WebView2.Wpf.WebView2)((Grid)child.FindName("BrowserHost")).Children[0];
                        await WaitFor(()=>view.CoreWebView2!=null);
                        var login=view.CoreWebView2;
                        Check(login.Profile.ProfileName==core.Profile.ProfileName && login.Profile.IsPasswordAutosaveEnabled &&
                            await login.ExecuteScriptAsync("!!window.opener")=="true","sign-in popup keeps browser profile and opener");
                        fixture(login);
                        login.Navigate("https://identity.test/login");
                        await WaitFor(()=>w.OwnedWindows.Count==0 && core.DocumentTitle=="Returned");
                        Check(post && requests==1,"cross-site sign-in POST and popup messaging finish before returning to the article");
                        ClickReader(w,"ReturnArticle");
                        await WaitFor(()=>requests==2 && core.DocumentTitle=="Full" && go.IsEnabled && core.Source==initial.AbsoluteUri);
                        Check(fresh,"return revalidates the original URL and restores its fragment in the authorized browser");
                        ClickReader(w,"Import");
                        await WaitFor(()=>test.Result!=null || go.IsEnabled);
                        Check(test.Result!=null && test.Result.ArticleUrl==initial && test.Result.AllRows.Single().Source=="Full text after login.",
                            "import reads the visible full article and keeps the original article link");
                    } else if(step==1) {
                        Check(core.Profile.IsInPrivateModeEnabled && core.DocumentTitle=="Abstract" &&
                            ((Button)w.FindName("ClearSession")).Visibility==Visibility.Collapsed,
                            "private browsing does not reuse the retained login");
                    } else if(step==2) {
                        Check(core.DocumentTitle=="Full" && await core.ExecuteScriptAsync("document.cookie.includes('sessionOnly=yes')")=="true",
                            "session-only access survives closing and reopening the reader in the tray app");
                        int seen=requests;
                        ClickReader(w,"ReturnArticle");
                        await WaitFor(()=>requests>seen && go.IsEnabled);
                        Check(fresh && core.DocumentTitle=="Full" && core.Source==article.AbsoluteUri,
                            "return revalidates even when the article URL is unchanged");
                        post=false;
                        core.Navigate("https://identity.test/login");
                        await WaitFor(()=>post && core.DocumentTitle=="Welcome" && go.IsEnabled);
                        ClickReader(w,"ReturnArticle");
                        await WaitFor(()=>core.DocumentTitle=="Full" && go.IsEnabled);
                        Check(fresh && core.Source==article.AbsoluteUri,"same-window sign-in returns from a POST to a fresh article GET");
                        bool ended=false;
                        core.Environment.BrowserProcessExited+=delegate {ended=true;};
                        w.Close();
                        reader.Window.Close();
                        app.SetFixturePrivacy(true);
                        await WaitFor(()=>ended);
                        Check(ended,"privacy mode releases the browser session even with no reader open");
                        app.SetFixturePrivacy(false);
                    } else if(step==3) {
                        Check(core.DocumentTitle=="Full" && await core.ExecuteScriptAsync("document.cookie.includes('sessionOnly=yes')")=="false",
                            "only publisher-persisted access survives a browser process restart");
                        Panels.DialogTest=dialog=>ClickReader(dialog,"Cancel");
                        ClickReader(w,"ClearSession");
                        Check(w.IsVisible && go.IsEnabled,"cancelling data removal leaves the page available");
                        Panels.DialogTest=dialog=>ClickReader(dialog,"Accept");
                        ClickReader(w,"ClearSession");
                        await WaitFor(()=>!w.IsVisible);
                    } else Check(core.DocumentTitle=="Abstract","confirmed clearing removes retained site data");
                } catch {
                    Console.WriteLine("Session step "+step+" requests "+requests+" "+((TextBlock)w.FindName("Notice")).Text);
                    throw;
                } finally {
                    Panels.DialogTest=null;
                    if(w.IsVisible) w.Close();
                    if(test.Result!=null) test.Result.Close();
                    if(reader.Window.IsVisible) reader.Window.Close();
                }
            }
        }
        // Intercept every resource before navigation. The real hostname is
        // only used to exercise the caption control's origin restriction.
        static async Task PublicArticleCheck(bool supplement=false,bool table=false) {
            var test=new ImportBrowser(null,new Uri("https://quickgloss.test/articles/7311"));
            var w=test.Window;
            w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;
            var go=(Button)w.FindName("Import");
            var expand=(Button)w.FindName("ExpandCaptions");
            string mock="<!doctype html><title>Article</title><h1 class='content-header__title'>Shared research</h1>"+
                "<main><div class='main-content-grid'><section class='article-section'><h2>Abstract</h2>"+
                "<p>The first paragraph is intentionally long enough to make this a full research article.</p>"+
                "<div class='asset-viewer-inline'><div class='asset-viewer-inline__header_panel'>"+
                "<span class='asset-viewer-inline__header_text__prominent'>Figure 2</span></div>"+
                "<figure class='captioned-asset'><img src='/plot.png'><figcaption>"+
                "<p id='caption'>Short caption</p><button class='caption-text__toggle caption-text__toggle--see-more' "+
                "onclick=\"document.getElementById('caption').textContent='Full caption';this.remove()\">see more</button>"+
                "<form><button type='button' class='caption-text__toggle caption-text__toggle--see-more' onclick=\"document.title='Wrong'\">see more</button></form>"+
                "<button hidden class='caption-text__toggle caption-text__toggle--see-more' onclick=\"document.title='Wrong'\">see more</button>"+
                "<button class='caption-text__toggle caption-text__toggle--see-more' onclick=\"document.title='Wrong'\">Go back</button>"+
                "</figcaption></figure></div><section><h2>References</h2><p>Skip references.</p></section></section></div></main>";
            if(supplement) {
                const string action=" class='js-supplemental-figure-toggle supplemental-figure-toggle' ";
                mock="<!doctype html><title>Article</title><div role='main'><h1 class='wi-article-title'>"+
                    "Shared research <i class='icon-availability_open'><span class='screenreader-text'>Open Access</span></i></h1>"+
                    "<div class='article-body'><div class='widget-ArticleFulltext'><h2>Abstract</h2>"+
                    "<p>The first paragraph is intentionally long enough to make this a full research article.</p>"+
                    "<div class='supplemental-figure supplemental-figure-section'>"+
                    "<a href='javascript:;'"+action+
                    "onclick=\"this.textContent='− Collapse view';document.getElementById('detail').hidden=false;"+
                    "document.getElementById('caption').textContent='Full caption'\">+ Expand view</a>"+
                    "<a href='/go-elsewhere'"+action+"onclick=\"document.title='Wrong'\">+ Expand view</a>"+
                    "<a href='javascript:;'"+action+"hidden onclick=\"document.title='Wrong'\">+ Expand view</a>"+
                    "<div class='fig-label supplemental-figure-label'>Figure S2.</div>"+
                    "<figure id='detail' hidden><img src='/plot.png'><figcaption id='caption'>Short caption</figcaption></figure>"+
                    "</div><h2 class='backreferences-title'>References</h2><p>Skip references.</p></div></div></div>";
            }
            if(table) {
                mock=@"<!doctype html><title>Article</title><main><article><h1>Shared research</h1><div class='core-container'>
                  <h2>Results</h2><p>At the centre of the village we counted all the painted doors that were visible from the square.</p>
                  <div class='figure-wrap'><figure class='table' id='observations'><figcaption>Table 2. Colours</figcaption>
                    <div class='collapsible-wrapper collapsed'><div class='table-wrap'><table>
                      <thead><tr><th>Colour</th><th>Doors</th></tr></thead>
                      <tbody><tr><td>Blue</td><td>4</td></tr><tr id='detail' hidden><td>Green</td><td>11</td></tr></tbody>
                    </table></div></div>
                    <div class='collapsible-figure-btn__wrapper collapsed'>
                      <button class='btn collapsible-figure-btn' aria-controls='observations' aria-expanded='false'
                        onclick=""document.getElementById('detail').hidden=false;this.setAttribute('aria-expanded','true');this.innerText='Collapse'"">EXPAND TABLE</button>
                      <button class='collapsible-figure-btn' aria-controls='wrong' aria-expanded='false' onclick=""document.title='Wrong'"">Expand Table</button>
                      <button class='collapsible-figure-btn' aria-controls='observations' aria-expanded='true' onclick=""document.title='Wrong'"">Expand Table</button>
                      <button class='collapsible-figure-btn' aria-controls='observations' aria-expanded='false' hidden onclick=""document.title='Wrong'"">Expand Table</button>
                      <button class='collapsible-figure-btn' aria-controls='observations' aria-expanded='false' onclick=""document.title='Wrong'"">Download</button>
                    </div>
                  </figure></div></div></article></main>";
            }
            test.View.CoreWebView2InitializationCompleted+=(s,e)=>{
                if(!e.IsSuccess) return;
                var engine=test.View.CoreWebView2;
                engine.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                engine.WebResourceRequested+=(sender,eventArgs)=>{
                    var url=new Uri(eventArgs.Request.Uri);
                    bool picture=url.AbsolutePath=="/plot.png";
                    var stream=new MemoryStream();
                    if(picture) {
                        using(var b=new System.Drawing.Bitmap(180,80)) b.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                    } else {
                        var bytes=Encoding.UTF8.GetBytes(mock);
                        stream.Write(bytes,0,bytes.Length);
                    }
                    stream.Position=0;
                    eventArgs.Response=engine.Environment.CreateWebResourceResponse(stream,200,"OK",
                        picture?"Content-Type: image/png":"Content-Type: text/html; charset=utf-8");
                };
            };
            try {
                w.Show();await WaitFor(()=>go.IsEnabled);
                Check(expand.Visibility==Visibility.Collapsed,"look-alike pages never offer publisher-specific control");
                var core=test.View.CoreWebView2;
                if(table) {
                    core.Navigate("https://www.ahajournals.org/doi/10.1161/JAHA.125.123456");
                    await WaitFor(()=>go.IsEnabled && expand.Visibility==Visibility.Visible);
                    Check(expand.Content.ToString()=="展开表格 (1)" &&
                        await core.ExecuteScriptAsync("document.getElementById('detail').hidden")=="true",
                        "expand table button appears only on supported folded tables");
                    ClickReader(w,"ExpandCaptions");
                    await WaitFor(()=>go.IsEnabled && expand.Visibility==Visibility.Collapsed);
                    Check(core.DocumentTitle=="Article" && await core.ExecuteScriptAsync("document.getElementById('detail').hidden")=="false",
                        "visible controlled table expands without activating unrelated, hidden or mismatched controls");
                    ClickReader(w,"Import");
                    await WaitFor(()=>test.Result!=null || go.IsEnabled);
                    Check(test.Result!=null && test.Result.AllRows.Count(r=>r.HasTable && r.Source.Contains("Green\t11") && !r.Source.Contains("Expand Table"))==1,
                        "web import preserves the revealed data row at its actual column");
                    test.Result.Close();
                    return;
                }
                core.Navigate(supplement?"https://rupress.org/jem/article/222/2/e20260001/281234/Sample":"https://elifesciences.org/articles/7311");
                await WaitFor(()=>go.IsEnabled && expand.Visibility==Visibility.Visible);
                Check(expand.Content.ToString().Contains("(1)") && await core.ExecuteScriptAsync("document.getElementById('caption').textContent")=="\"Short caption\"",
                    "caption action is opt-in and ignores unrelated controls");
                ClickReader(w,"ExpandCaptions");
                await WaitFor(()=>go.IsEnabled && expand.Visibility==Visibility.Collapsed);
                Check(core.DocumentTitle=="Article" && await core.ExecuteScriptAsync("document.getElementById('caption').innerText")=="\"Full caption\"",
                    "only the visible caption expands");
                ClickReader(w,"Import");
                await WaitFor(()=>test.Result!=null || go.IsEnabled);
                var rows=test.Result.AllRows.ToArray();
                Console.WriteLine("Mock article after expansion: "+String.Join(" / ",rows.Select(r=>r.Source+(r.Figure==null?"":" ["+r.Figure.Label+"]"))));
                Check(rows[0].Source=="Shared research" && rows.Length==4 && rows.Last().Source=="Full caption" &&
                    rows.Last().Figure.Label==(supplement?"Figure S2":"Figure 2"),
                    "import keeps title and expanded legend number, excluding controls, badges and references");
                test.Result.Close();
            } finally {if(w.IsVisible)w.Close();}
        }
        static async Task ImportCheck(bool pdf) {
            var test=new ImportBrowser(null,new Uri("https://quickgloss.test/form"));
            var window=test.Window;
            window.ShowActivated=false; window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.Manual; window.Left=-5000;
            var notice=(TextBlock)window.FindName("Notice");
            var button=(Button)window.FindName(pdf?"Print":"Import");
            CoreWebView2Deferral slow=null;
            bool completed=false,requestedLazy=false;
            test.View.CoreWebView2InitializationCompleted+=(s,e)=>{
                if(!e.IsSuccess) { Console.WriteLine(e.InitializationException); return; }
                var core=test.View.CoreWebView2;
                core.NavigationCompleted+=delegate { if(core.Source.EndsWith("/article")) completed=true; };
                core.AddWebResourceRequestedFilter("https://quickgloss.test/*",CoreWebView2WebResourceContext.All);
                core.AddWebResourceRequestedFilter("https://figures.test/*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(sender,request)=>{
                    if(new Uri(request.Request.Uri).Host=="figures.test") {
                        var data=new MemoryStream();
                        if(request.Request.Uri.EndsWith("missing.jpg")) {
                            request.Response=core.Environment.CreateWebResourceResponse(data,404,"Not Found","Content-Type: text/plain");
                            return;
                        }
                        if(new Uri(request.Request.Uri).AbsolutePath=="/1.jpg") requestedLazy=true;
                        bool placeholder=request.Request.Uri.EndsWith("preloader.gif");
                        using(var pic=new System.Drawing.Bitmap(placeholder?120:150,placeholder?40:100)) pic.Save(data,System.Drawing.Imaging.ImageFormat.Png);
                        data.Position=0;
                        if(request.Request.Uri.EndsWith("slow.png")) slow=request.GetDeferral();
                        request.Response=core.Environment.CreateWebResourceResponse(data,200,"OK","Content-Type: image/png");
                        return;
                    }
                    const string html="<!doctype html><title>Test</title><main><article><img src='https://figures.test/cover'>"+
                        "<h1 class='wi-article-title'>Demo</h1><div class='article-body'><div class='widget-ArticleFulltext'><p>River walk. <math><semantics><mfrac><mn>1</mn><msup><mi>x</mi><mn>2</mn></msup></mfrac><annotation>ignore</annotation></semantics></math></p>"+
                        "<form><input value='ignore'></form><p hidden>Invisible</p><p id='dynamic'></p>"+
                        "<img src='https://figures.test/brand.jpg' alt='Publisher logo'><figure style='margin-top:5000px'>"+
                        "<img src='https://figures.test/brand.png' class='journal-logo'><img class='content-image lazy lazyLoadInit' src='https://figures.test/preloader.gif' "+
                        "data-src='https://figures.test/1.jpg?a=1&amp;b=2'><figcaption>Timeline</figcaption></figure>"+
                        "<div class='figure-wrap'><figure><a class='icon-full-screen' href='https://figures.test/large.jpg'>"+
                        "<img src='https://figures.test/moon.jpg' aria-labelledby='m1 m2'></a><figcaption><div id='m1'>Figure 5 Moonrise</div>"+
                        "<button>Show full caption</button><div id='m2' class='accordion__content' style='display:none'>"+
                        "<div role='paragraph'>Folded legend.</div><span hidden>Unrelated</span></div></figcaption></figure></div>"+
                        "<div class='fig-section'><img src='https://figures.test/river.jpg'></div>"+
                        "<div class='fig-caption' hidden>Figure 6. River<p>Bank.</p><span hidden>Ignore</span></div>"+
                        "<figure><img src='https://figures.test/preloader.gif' data-srcset='https://figures.test/responsive.jpg 1x'>"+
                        "<figcaption>Fig. 7. Responsive</figcaption></figure>"+
                        "<table><caption>Table 1 Cities</caption><tr><th>Location</th><th>Year</th></tr><tr><td>North</td><td>2024</td></tr></table>"+
                        "<h2 class='backreferences-title'>References</h2><p>Extra citation.</p></div></div>"+
                        "<script>document.getElementById('dynamic').textContent='Dynamic paragraph.';</script></article></main><footer><img src='https://figures.test/slow.png'></footer>";
                    var page=new Uri(request.Request.Uri).AbsolutePath=="/form"?
                        "<!doctype html><title>Test</title><form><input type=password></form>":html;
                    request.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)),200,"OK","Content-Type: text/html; charset=utf-8");
                };
            };
            try {
                window.Show();
                await WaitFor(()=>button.IsEnabled);
                Check(test.View.CoreWebView2.Profile.IsInPrivateModeEnabled,"isolated browser session");
                ClickReader(window,button.Name);
                await WaitFor(()=>test.Result!=null || button.IsEnabled);
                Check(test.Result==null && notice.Text.Contains("验证"),"refuse to import a visible sign-in form as "+(pdf?"PDF":"text"));
                test.View.CoreWebView2.Navigate("https://quickgloss.test/article");
                await WaitFor(()=>test.View.CoreWebView2.Source.EndsWith("/article") && button.IsEnabled && slow!=null);
                Check(!completed && notice.Text.Contains("就绪"),"import available before slow unrelated resources finish");
                slow.Complete(); slow=null;
                if(pdf) {
                    await test.View.CoreWebView2.ExecuteScriptAsync(@"document.querySelector('figure').insertAdjacentHTML('beforeend',
                        '<img src=""https://figures.test/missing.jpg"">')");
                    ClickReader(window,button.Name);
                    await WaitFor(()=>test.Result!=null || button.IsEnabled);
                    Check(test.Result==null && notice.Text.Contains("部分插图") && requestedLazy,
                        "print resolves lazy figures and warns before printing an incomplete image");
                    Check(await test.View.CoreWebView2.ExecuteScriptAsync("!document.querySelector('[data-quickgloss-pending],style[data-quickgloss-print]')")=="true",
                        "aborted print removes temporary print rules");
                }
                ClickReader(window,button.Name);
                await WaitFor(()=>test.Result!=null || button.IsEnabled);
                if(test.Result==null) throw new Exception("Import failed: "+notice.Text);
                var rows=await test.Result.Page(0,CancellationToken.None);
                if(!pdf) {
                    Check(rows.Count(r=>r.WebTable && r.Figure.Url==null && r.Source.Contains("North"))==1,
                        "native tables coexist with browser images without a download URL");
                    Check(rows.Where(r=>!r.HasTable).Select(r=>r.Source).SequenceEqual(new[]{"Demo","River walk. (1/(x²))","Dynamic paragraph.","Timeline","Moonrise\nFolded legend.","River\nBank.","Responsive"}),
                        "browser imports rendered paragraphs, excluding hidden data and forms");
                    Check(rows[4].Figure.Label=="Figure 5" && rows[4].Figure.BrowserPreview &&
                        rows[4].Figure.Picture!=null && rows[4].Figure.FullSize.AbsolutePath=="/large.jpg",
                        "zoom wrapper preserves one labelled caption, browser preview and high resolution link");
                    Check(rows[5].Figure.Label=="Figure 6","browser keeps folded sibling caption with the image");
                    Check(rows[6].Figure.Picture!=null && rows[6].Figure.Url.AbsolutePath=="/responsive.jpg" &&
                        rows.Count(r=>r.HasFigure && !r.HasTable)==4,"WebView imports responsive image and leaves out publisher marks");
                    var figure=rows[3].Figure;
                    Check(figure!=null && figure.Url.Query=="?a=1&b=2" && figure.Picture!=null &&
                        figure.Picture.PixelWidth==150 && figure.Picture.PixelHeight==100,
                        "browser retains a lazy cross-site figure after closing the private window without a second download");
                }
                else Check(test.Result.Pdf!=null && rows.Any(r=>r.Source.Contains("River")) &&
                    test.Result.Pdf.Render(0,CancellationToken.None).Length>100,"print imports a renderable PDF with text");
            } catch { Console.WriteLine(notice.Text); throw; }
            finally { if(slow!=null) slow.Complete(); if(window.IsVisible) window.Close(); if(test.Result!=null) test.Result.Close(); }
        }
        internal static int ArticleCheck(string address,bool show) {
            TranslationClient.ConfigureTransport();
            var app=new Application();
            UI.LoadStyles(app);
            Reading book;
            try {book=WebSource.Load(address,CancellationToken.None).GetAwaiter().GetResult();}
            catch(WebAccess ex) {
                Console.WriteLine("Browser import offered for "+WebSource.Address(address).Host+"  "+ex.Message);
                if(!show) return 2;
                var gate=new DocumentReader(new TranslationClient(new SampleApi()),DemoOptions(),false,delegate {});
                ((TextBox)gate.Window.FindName("Url")).Text=address;
                gate.Window.Loaded+=delegate {gate.Load(t=>{throw ex;},0,WebSource.Address(address));};
                return app.Run(gate.Window);
            }
            var rows=book.Page(0,CancellationToken.None).Result;
            var figures=rows.Where(p=>p.Figure!=null).Select(p=>p.Figure).ToList();
            Console.WriteLine("Pages {0}, blocks {1}, figures {2}",book.Count,rows.Count,figures.Count);
            foreach(var row in rows) {
                Console.WriteLine("{0} {1} {2} {3}",row.Number,row.Figure==null?"h"+row.Level:row.Figure.Label,row.Source.Length,
                    row.Source.Length<55?row.Source:row.Source.Substring(0,20)+"...");
            }
            if(!show) {
                Task.WhenAll(figures.Select(async f=>{
                    Console.WriteLine("{0} {1}",f.Label,f.Url.AbsoluteUri);
                    var bitmap=await WebSource.LoadImage(f.Url,CancellationToken.None).ConfigureAwait(false);
                    Console.WriteLine("{0} loaded {1} x {2}",f.Label,bitmap.PixelWidth,bitmap.PixelHeight);
                })).GetAwaiter().GetResult();
                var full=figures.FirstOrDefault(f=>f.FullSize!=null);
                if(full!=null) {
                    var bitmap=WebSource.LoadImage(full.FullSize,CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine("Detailed image {0} x {1}",bitmap.PixelWidth,bitmap.PixelHeight);
                }
                return 0;
            }
            var reader=new DocumentReader(new TranslationClient(new SampleApi()),DemoOptions(),false,delegate {});
            reader.Window.Title="QuickGloss • Web reader test";
            ((TextBox)reader.Window.FindName("Url")).Text=address;
            reader.Window.Loaded+=delegate {reader.Load(t=>Task.FromResult(book),0);};
            return app.Run(reader.Window);
        }
        internal static int ReaderDemo() {
            var client=new TranslationClient(new SampleApi());
            var app=new QuickGlossApp(client);
            app.InitViews();
            app.DemoSettings(DemoOptions());
            var settings=new Preferences(new Options());
            settings.Preview=app.ShowPreview;
            var path=CreatePdf();
            DocumentReader reader=null;
            ((Button)settings.Window.FindName("OpenReader")).Click+=delegate {
                if(reader==null) {
                    reader=new DocumentReader(client,DemoOptions(),false,settings.Show);
                    reader.Window.Title+=" (offline test)";
                    app.ConnectReader(reader);
                    reader.Window.Closed+=delegate {reader=null;if(!settings.Window.IsVisible) app.Shutdown();};
                    reader.OpenPdf(path);
                }
                reader.Show();
            };
            settings.Commit=delegate {return false;};
            settings.Window.Closed+=delegate { if(reader==null) app.Shutdown(); };
            settings.Window.Title="QuickGloss  •  Settings (offline test)";
            settings.Show();
            try { app.Run(); } finally { File.Delete(path); }
            return 0;
        }
    }
    internal sealed partial class QuickGlossApp {
        internal void DemoSettings(Options options) { prefs=options; }
        internal DocumentReader OpenFixtureReader() {
            if(!selfTest || String.IsNullOrEmpty(PlanAccess.TestRoot) || Path.GetDirectoryName(Options.Location)!=PlanAccess.TestRoot)
                throw new InvalidOperationException("Expected isolated reader settings");
            OpenReader();
            return reader;
        }
        internal void SetFixturePrivacy(bool enabled) {
            if(!selfTest || reader!=null || String.IsNullOrEmpty(PlanAccess.TestRoot) ||
               Path.GetDirectoryName(Options.Location)!=PlanAccess.TestRoot || prefs.Local.AutoStart || prefs.Local.PdfMenu)
                throw new InvalidOperationException("Expected isolated settings and a closed reader");
            var changed=prefs.Select(prefs.Snapshot());
            changed.Local.Private=enabled;
            SavePreferences(changed,null,true);
        }
    }
}

