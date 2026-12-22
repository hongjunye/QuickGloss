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
        static string CreatePdf(string customContent=null) {
            string path=Path.Combine(Path.GetTempPath(),"QuickGloss-"+Guid.NewGuid().ToString("N")+".pdf");
            string content="BT /F 22 Tf 44 715 Td ("+Heading+") Tj /F 13 Tf 0 -48 Td "+
                "(At sunrise we followed the water downstream until the) Tj 0 -17 Td (trail turned east.) Tj 0 -35 Td ("+Last+") Tj ET\n";
            string second="BT /F 14 Tf 44 715 Td (The river was quiet.) Tj ET\n";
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
        static Options DemoOptions() { return new Options{Key="sk-reader_sample_0000000",Remember=false}; }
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
                var changed=DemoOptions(); changed.Direction=2;
                reader.SetOptions(changed,false);
                Check(rows.All(row=>row.Output==null),"provider settings change invalidates translations");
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
                pageSize=new Size(1120,550);
                await CheckWebSplit(reader,layout,backend);
            } finally { w.Close(); File.Delete(path); if(Directory.Exists(path+".favorites")) Directory.Delete(path+".favorites",true); }
        }
        static void ReaderTests() {
            var frame=new DispatcherFrame();
            Exception error=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async delegate {
                try {await ReaderChecks(); await FavoriteChecks();}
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
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int exit=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    await ImportCheck(false);
                    await ImportCheck(true);
                    exit=0;
                } catch(Exception ex) { Console.WriteLine(ex); }
                finally {app.Shutdown();}
            }));
            app.Run();
            return exit;
        }
        static async Task ImportCheck(bool pdf) {
            var test=new ImportBrowser(null,new Uri("https://quickgloss.test/form"));
            var window=test.Window;
            window.ShowActivated=false; window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.Manual; window.Left=-5000;
            var notice=(TextBlock)window.FindName("Notice");
            var button=(Button)window.FindName(pdf?"Print":"Import");
            test.View.CoreWebView2InitializationCompleted+=(s,e)=>{
                if(!e.IsSuccess) { Console.WriteLine(e.InitializationException); return; }
                var core=test.View.CoreWebView2;
                core.AddWebResourceRequestedFilter("https://quickgloss.test/*",CoreWebView2WebResourceContext.All);
                core.AddWebResourceRequestedFilter("https://figures.test/*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(sender,request)=>{
                    if(new Uri(request.Request.Uri).Host=="figures.test") {
                        var data=new MemoryStream();
                        bool placeholder=request.Request.Uri.EndsWith("preloader.gif");
                        using(var pic=new System.Drawing.Bitmap(placeholder?120:150,placeholder?40:100)) pic.Save(data,System.Drawing.Imaging.ImageFormat.Png);
                        data.Position=0;
                        request.Response=core.Environment.CreateWebResourceResponse(data,200,"OK","Content-Type: image/png");
                        return;
                    }
                    const string html="<!doctype html><title>Test</title><main><article><img src='https://figures.test/cover'>"+
                        "<h1 class='wi-article-title'>Demo</h1><div class='article-body'><div class='widget-ArticleFulltext'><p>River walk.</p>"+
                        "<form><input value='ignore'></form><p hidden>Invisible</p><p id='dynamic'></p>"+
                        "<figure style='margin-top:5000px'><img class='content-image lazy lazyLoadInit' src='https://figures.test/preloader.gif' "+
                        "data-src='https://figures.test/1.jpg?a=1&amp;b=2'><figcaption>Timeline</figcaption></figure>"+
                        "<figure><img src='https://figures.test/moon.jpg' aria-labelledby='m1 m2'><figcaption><div id='m1'>Figure 5 Moonrise</div>"+
                        "<button>Show full caption</button><div id='m2' class='accordion__content' style='display:none'>"+
                        "<div role='paragraph'>Folded legend.</div><span hidden>Unrelated</span></div></figcaption></figure>"+
                        "<div class='fig-section'><img src='https://figures.test/river.jpg'></div>"+
                        "<div class='fig-caption' hidden>Figure 6. River<p>Bank.</p><span hidden>Ignore</span></div>"+
                        "<h2 class='backreferences-title'>References</h2><p>Extra citation.</p></div></div>"+
                        "<script>document.getElementById('dynamic').textContent='Dynamic paragraph.';</script></article></main>";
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
                await WaitFor(()=>test.View.CoreWebView2.Source.EndsWith("/article") && button.IsEnabled);
                ClickReader(window,button.Name);
                await WaitFor(()=>test.Result!=null || button.IsEnabled);
                if(test.Result==null) throw new Exception("Import failed");
                var rows=await test.Result.Page(0,CancellationToken.None);
                if(!pdf) {
                    Check(rows.Select(r=>r.Source).SequenceEqual(new[]{"Demo","River walk.","Dynamic paragraph.","Timeline","Moonrise\nFolded legend.","River\nBank."}),
                        "browser imports rendered paragraphs, excluding hidden data and forms");
                    Check(rows[4].Figure.Label=="Figure 5","browser preserves labelled accordion legend only");
                    Check(rows[5].Figure.Label=="Figure 6","browser keeps folded sibling caption with the image");
                    var figure=rows[3].Figure;
                    Check(figure!=null && figure.Url.Query=="?a=1&b=2" && figure.Picture!=null &&
                        figure.Picture.PixelWidth==150 && figure.Picture.PixelHeight==100,
                        "browser retains a lazy cross-site figure after closing the private window without a second download");
                }
                else Check(test.Result.Pdf!=null && rows.Any(r=>r.Source.Contains("River")) &&
                    test.Result.Pdf.Render(0,CancellationToken.None).Length>100,"print imports a renderable PDF with text");
            } catch { Console.WriteLine(notice.Text); throw; }
            finally { if(window.IsVisible) window.Close(); if(test.Result!=null) test.Result.Close(); }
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
    }
}

