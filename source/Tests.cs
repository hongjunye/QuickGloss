using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickGloss {
    internal static partial class Tests {
        static int count;
        static void Check(bool ok, string name) {
            if (!ok) throw new Exception("FAILED: "+name);
            Console.WriteLine("PASS "+name); count++;
        }
        internal class Fake : HttpMessageHandler {
            internal int code=200;
            internal string body="event: response.output_text.delta\n" +
                "data: {\"type\":\"response.output_text.delta\",\"delta\":\"你好\"}\r\n\r\n"+
                "data: {\"type\":\"response.output_text.delta\",\"delta\":\"！\"}\n\n"+
                "data: {\"type\":\"response.completed\"}\n\n";
            internal int calls; internal bool hasAuthorization;
            internal Dictionary<string,object> request;
            internal string url;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg, CancellationToken stop) {
                calls++; hasAuthorization=msg.Headers.Authorization!=null; url=msg.RequestUri.AbsoluteUri;
                request=msg.Content==null?null:new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await msg.Content.ReadAsStringAsync());
                return new HttpResponseMessage((HttpStatusCode)code){Content=new StringContent(body,Encoding.UTF8)};
            }
        }
        static async Task ApiTest() {
            TranslationClient.ConfigureTransport();
            Check(ServicePointManager.SecurityProtocol==SecurityProtocolType.Tls12,"TLS 1.2 desktop compatibility");
            var f=new Fake();
            var api=new TranslationClient(f);
            var route=new Fake{code=401};
            await new TranslationClient(route).Check(ApiProfile.New(Provider.OpenAI),CancellationToken.None);
            Check(!route.hasAuthorization && route.request.Count==0 && route.url=="https://api.openai.com/v1/responses","keyless network check has no user data");
            Check(TranslationClient.Describe(new HttpRequestException("test",new WebException("x",WebExceptionStatus.TrustFailure))).Contains("证书"),"TLS certificate diagnostic");
            var o=new Options { Key="sk-test_local_000000000", Model="gpt-5.4-mini" };
            var list=new Fake {body="{\"data\":[{\"id\":\"gpt-5.4-mini\"},{\"id\":\"gpt-5.4-mini-2026-03-17\"},{\"id\":\"gpt-6-luna\"},{\"id\":\"gpt-image-1\"},{\"id\":\"gpt-4o-realtime-preview\"},{\"id\":\"text-embedding-3-small\"}]}"};
            var rows=await new TranslationClient(list).ListModels(o,CancellationToken.None);
            Check(list.request==null && list.hasAuthorization && list.url=="https://api.openai.com/v1/models", "model listing uses only official endpoint and no text");
            Check(rows.Count==2 && rows[0].Name=="gpt-6-luna" && rows[0].Label=="Fast" && rows[1].Name=="gpt-5.4-mini","model ranking, modality filter and snapshot deduplication");
            Check(ModelItem.Effort("gpt-5.4-mini")=="none" && ModelItem.Effort("gpt-5-nano")=="minimal" && ModelItem.Effort("gpt-4.1-mini")==null, "per-model latency settings");
            Check(ModelItem.Effort("gpt-6.3-astra")=="low" && ModelItem.Effort("gpt-6.2-astra")=="low" && ModelItem.Effort("gpt-6.1-sol")=="low" && ModelItem.Effort("gpt-6-luna")=="none","minimum supported effort for Astra, Sol and Luna");
            Check(Selection.MatchesOwner(12,11,12,13) && Selection.MatchesOwner(13,11,12,13) && Selection.MatchesOwner(11,11,12,13) && !Selection.MatchesOwner(77,11,12,13) && !Selection.MatchesOwner(0,11,0,0),"web view clipboard owners and unrelated owner rejection");
            Check(Candidate.IsChromium("Chrome_WidgetWin_1","Chrome_RenderWidgetHostHWND") &&
                  Candidate.IsChromium("WindowsForms10.Window","Chrome_WidgetWin_1") &&
                  !Candidate.IsChromium("WindowsForms10.Window","Edit"), "Chromium browser and embedded webview detection");
            var full=new Candidate {Start=new System.Drawing.Point(475,91),End=new System.Drawing.Point(45,91)};
            var row=new Rect(92,80,310,22);
            Check(full.Reverse && Selection.Touches(full,row),"right-to-left entire sentence with both endpoints outside text");
            Check(full.Interior.X>full.End.X && full.Interior.X<full.Start.X,"interior probe follows reverse drag");
            Check(!Selection.Touches(full,new Rect(92,148,310,22)),"unrelated line excluded");
            full.BrowserDrag=true;
            Check(!full.TextGesture,"drag over bare browser whitespace alone cannot request copy");
            full.CrossedWebText=true;
            Check(full.TextGesture && row.Contains(full.Interior.X,full.Interior.Y),"browser text between two blank margins qualifies for fallback");
            var forward=new Candidate{Start=full.End,End=full.Start};
            Check(Selection.Touches(forward,row),"forward selection across gutters");
            full.Start=new System.Drawing.Point(481,156);
            Check(Selection.Touches(full,new Rect(110,95,240,28)),"right-to-left wrapped lines");
            full.OverText=new System.Drawing.Point(140,99);
            Check(full.Interior==full.OverText.Value,"text-cursor position survives release in margin");
            var pieces=new List<string>();
            var result=await api.Translate(o,"Hello!",pieces.Add,CancellationToken.None);
            Check(result=="你好！" && pieces.Count==2 && pieces[0]=="你好","progressive Unicode streaming");
            Check(f.url=="https://api.openai.com/v1/responses" && (bool)f.request["stream"] && !(bool)f.request["store"] && (string)f.request["input"]=="Hello!","request destination, selection and store=false");
            Check(((string)f.request["instructions"]).Contains("Chinese to English") &&
                ((string)f.request["instructions"]).Contains("to Simplified Chinese"),"two-way prompt");
            bool blocked=false;
            try { await api.Translate(o,o.Key,pieces.Add,CancellationToken.None); } catch(Problem) { blocked=true; }
            Check(blocked && f.calls==1,"no selected API key transmission");
            blocked=false;
            try { await api.Translate(o,new string('x',3001),pieces.Add,CancellationToken.None); } catch(Problem) { blocked=true; }
            Check(blocked && f.calls==1,"size limit");
            f.body="data: {\"type\":\"response.output_text.delta\",\"delta\":\"part\"}\n";
            blocked=false;
            try { await api.Translate(o,"hello",pieces.Add,CancellationToken.None); } catch(Problem) { blocked=true; }
            Check(blocked,"reject incomplete stream");
            foreach(int code in new[]{400,401,403,404,429,500}) {
                f.code=code; f.body=o.Key+" insufficient_quota"; blocked=false;
                try { await api.Translate(o,"hello",pieces.Add,CancellationToken.None); } catch(Problem ex) { blocked=!ex.Message.Contains(o.Key); }
                Check(blocked,"safe API error "+code);
            }
            var stop=new CancellationTokenSource(); stop.Cancel(); blocked=false;
            try { await TranslationClient.ReadStream(new StringReader(f.body),pieces.Add,stop.Token); } catch(OperationCanceledException) { blocked=true; }
            Check(blocked,"honor cancellation");
            var cache=new Recent(); cache.Add("A","B"); Check(cache.Get("A")=="B","repeat selection cache");
            for(int i=0;i<64;i++) cache.Add(i.ToString(),"C");
            Check(cache.Get("A")==null,"bounded cache");
            cache.Clear(); Check(cache.Get("1")==null,"clear cache");
            string path=Path.Combine(Path.GetTempPath(),"quickgloss-"+Guid.NewGuid().ToString("N")+".dat");
            if (!Options.CanProtect()) {
                Console.WriteLine("DPAPI unavailable for this account. Testing session-only setup.");
                return;
            }
            try {
                o.Save(path);
                Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(o.Key) && Options.Read(path).Key==o.Key,"DPAPI encrypted save and recovery");
                o.Direction=2; o.CopyFallback=false; o.Save(path);
                var saved=Options.Read(path); Check(saved.Direction==2 && !saved.CopyFallback,"overwrite saved preferences");
            } finally { if(File.Exists(path)) File.Delete(path); }
        }
        static Size ArrangeWindow(Window w, int width) {
            var root=(FrameworkElement)w.Content;
            root.Measure(new Size(width,Double.PositiveInfinity));
            var size=new Size(width,root.DesiredSize.Height);
            root.Arrange(new Rect(size)); root.UpdateLayout();
            // The ScrollViewer may need a second layout as the provider panel changes.
            var margin=root.Margin;
            return new Size(root.ActualWidth+margin.Left+margin.Right,root.ActualHeight+margin.Top+margin.Bottom);
        }
        static void PopupTest(ResultView result,bool render) {
            var area=new System.Drawing.Rectangle(-1600,20,1600,880);
            var pos=new System.Drawing.Point(-1110,140);
            var size=new System.Drawing.Size(366,116);
            Check(UI.Fit(pos,size,area)==pos,"moved popup stays at chosen coordinates on a left-hand display");
            size.Height=350;
            Check(UI.Fit(pos,size,area)==pos,"streaming height increase preserves a moved popup");
            var low=new System.Drawing.Point(-270,800);
            Check(UI.Fit(low,size,area)==new System.Drawing.Point(-366,550),"clamp only overflowing edges into screen work area");
            Check(UI.Fit(new System.Drawing.Point(-1601,-10),size,area)==area.Location,"keep drag area reachable at screen corner");
            var bar=(System.Windows.Controls.Border)result.Window.FindName("DragBar");
            Check(bar.Cursor==System.Windows.Input.Cursors.SizeAll && !bar.IsAncestorOf(result.Translation)
                  && !bar.IsAncestorOf((System.Windows.Controls.Button)result.Window.FindName("Copy")),"drag surface excludes selection, scroll and actions");
            result.SetSource("The same sentence can be selected in either direction.");
            result.SetText("QuickGloss","同一句话可以从任意方向选取。",true,false);
            ArrangeWindow(result.Window,366);
            var viewer=SmoothWheel.Host(result.Translation);
            Check(viewer.Style==Application.Current.Resources["SlimViewer"] &&
                  viewer.ComputedVerticalScrollBarVisibility!=Visibility.Visible,"short translations hide the custom scrollbar");
            string many="拖动窗口顶部即可移动译文。";
            for(int i=1;i<24;i++) many+="\n"+i+"  继续阅读下一行译文。";
            result.SetText("QuickGloss  ·  0.34 s",many,true,false);
            ArrangeWindow(result.Window,366);
            var scroll=(System.Windows.Controls.Primitives.ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar",viewer);
            Check(viewer.ScrollableHeight>0 && viewer.ComputedVerticalScrollBarVisibility==Visibility.Visible &&
                  scroll.Width==13 && scroll.Style==Application.Current.Resources["SlimBar"],"long translations use the rounded scrollbar");
            if (render) Render(result.Window,"long",366);
            result.Translation.Select(0,4);
            Check(result.Translation.SelectedText=="拖动窗口","translation body stays selectable");
            result.SetText("QuickGloss",many+"\n结束。",true,false);
            Check(result.Translation.SelectedText=="拖动窗口" && result.Translation.Text.EndsWith("结束。"),"streaming appends preserve selected text");
            Check(SmoothWheel.Destination(4.5,4.5,442,33,-30)==12.75 &&
                  SmoothWheel.Destination(4.5,4.5,442,33,-120)==37.5,"sub-row steering without line snapping");
            Check(SmoothWheel.Destination(15,33,442,33,-120)==66 &&
                  SmoothWheel.Destination(60,88,442,33,120)==27,"accumulate fast wheels and reverse immediately");
            Check(SmoothWheel.Destination(438,438,442,33,-120)==442 &&
                  SmoothWheel.Destination(6,6,442,33,120)==0,"both scroll boundaries");
            double early=SmoothWheel.Sample(0,33,0.15),later=SmoothWheel.Sample(0,33,0.5);
            Check(early>0 && later>early && later<33 && SmoothWheel.Sample(0,33,1.1)==33,"wheel animation advances over multiple frames and settles");
            double velocity=0,position=0;
            for(int i=1;i<=30;i++) {
                double target=i<3?51:i<6?102:153;
                double next=SmoothWheel.Glide(position,target,ref velocity,35,1.0/60);
                if(next<position || next>target) throw new Exception("wheel overshoot or reversal");
                position=next;
            }
            Check(position==153 && velocity==0,"burst wheel motion settles at the accumulated target");
            double v1=0,v2=0;
            double once=SmoothWheel.Glide(0,80,ref v1,35,1.0/60);
            double twice=SmoothWheel.Glide(0,80,ref v2,35,1.0/120);
            twice=SmoothWheel.Glide(twice,80,ref v2,35,1.0/120);
            Check(Math.Abs(once-twice)<.001 && Math.Abs(v1-v2)<.001,"same wheel displacement at 60 Hz and 120 Hz");
            result.SetText("QuickGloss","完成。",true,false);
            ArrangeWindow(result.Window,366);
            Check(viewer.ComputedVerticalScrollBarVisibility!=Visibility.Visible,"scrollbar hides again on a shorter translation");
        }
        static void Render(Window w, string name, int width) {
            Render(w,name,width,1);
            if(name=="settings" || name=="popup" || name=="custom") Render(w,name+"-200",width,2);
        }
        static void Render(Window w, string name, int width,int scale) {
            var root=(FrameworkElement)w.Content;
            var size=ArrangeWindow(w,width);
            var b=new RenderTargetBitmap((int)(scale*size.Width),(int)Math.Ceiling(scale*size.Height),96*scale,96*scale,PixelFormats.Pbgra32);
            b.Render(root);
            int wpx=b.PixelWidth,hpx=b.PixelHeight;
            var pixels=new byte[wpx*hpx*4]; b.CopyPixels(pixels,wpx*4,0);
            bool clean=true;
            for(int y=0;y<hpx;y++) for(int x=0;x<wpx;x++) {
                int dx=Math.Min(x,wpx-1-x),dy=Math.Min(y,hpx-1-y);
                if ((name=="badge" ? (dx<5 || dy<5) : (dx<4 && dy<4)) && pixels[4*(y*wpx+x)+3]!=0)
                    clean=false;
            }
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(b));
            using (var s=File.Create(name+".png")) png.Save(s);
            if (!clean) Console.WriteLine("RENDER {0} area={1}, bounds={2}, clip={3}, offset={4}",name,size,root.RenderSize,root.Clip,VisualTreeHelper.GetOffset(root));
            Check(clean,name+" transparent outer pixels");
        }
        [STAThread]
        public static int Main(string[] args) {
            try {
                if(args.Length==1 && args[0]=="--render-pdf") return PdfPreview.Run();
                ReaderLibraries.Register();
                if(args.Length==2 && args[0]=="exports") return ExportTests(args[1]);
                if(args.Length>0 && args[0]=="library") {
                    UpdateTests().GetAwaiter().GetResult();
                    ApiTest().GetAwaiter().GetResult();
                    ProviderTests().GetAwaiter().GetResult();
                    var hidden=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    UI.LoadStyles(hidden);
                    if(args.Length>1) readerImages=args[1];
                    ReaderTests();
                    Console.WriteLine("Passed "+count+" offline checks.");
                    return 0;
                }
                if(args.Length==2 && args[0]=="gallery") return Gallery(args[1]);
                if(args.Length>0 && args[0]=="browser") return BrowserChecks();
                if(args.Length==2 && args[0]=="pdf") return PdfCheck(args[1]);
                if(args.Length==2 && args[0]=="pdfscroll") return PdfScrollCheck(args[1]);
                if(args.Length==2 && args[0]=="layouts") readerImages=args[1];
                if(args.Length==2 && args[0]=="render") Directory.SetCurrentDirectory(args[1]);
                if(args.Length==2 && (args[0]=="web" || args[0]=="readweb")) return ArticleCheck(args[1],args[0]=="readweb");
                if(args.Length>0 && args[0]=="reader") return ReaderDemo();
                if (args.Length>0 && args[0]=="fixture") return Fixture.Run();
                if (args.Length>0 && args[0]=="desktop") return Fixture.CheckDesktop();
                if(args.Length==1 && args[0]=="release") return ReleaseCheck().GetAwaiter().GetResult();
                UpdateTests().GetAwaiter().GetResult();
                ApiTest().GetAwaiter().GetResult();
                ProviderTests().GetAwaiter().GetResult();
                EdgeTests();
                AcrobatTests();
                var backend=new ModeBackend();
                var app=new QuickGlossApp(new TranslationClient(backend));
                ModeTests(app,backend,args.Length>0 && args[0]=="render");
                ReaderTests();
                InsetTests();
                ProviderUiTests(args.Length>0 && args[0]=="render");
                var p=new Preferences(new Options());
                UpdateUiTests(p);
                Check(((System.Windows.Controls.CheckBox)p.Window.FindName("Remember")).IsChecked==Options.CanProtect(),"key storage matches profile support");
                var chooser=(System.Windows.Controls.ComboBox)p.Window.FindName("Model");
                chooser.ItemsSource=ModelItem.Filter("{\"data\":[{\"id\":\"gpt-5.4-mini\"},{\"id\":\"gpt-6-luna\"}]}");
                chooser.ApplyTemplate(); chooser.SelectedIndex=0;
                Check(chooser.Text=="gpt-6-luna","model chooser writes plain model ID");
                chooser.SelectedIndex=1;
                var badge=new Badge();
                var result=new ResultView();
                if(args.Length>0 && args[0]=="render") {
                    Render(p.Window,"settings",462);
                    result.SetSource("The effect was dose-dependent.");
                    result.SetText("QuickGloss","该效应呈剂量依赖性。",true,false);
                    Render(result.Window,"popup",366);
                    Render(badge.Window,"badge",34);
                }
                PopupTest(result,args.Length>0 && args[0]=="render");
                result.Manual();
                Check(((System.Windows.Controls.StackPanel)result.Window.FindName("ManualBox")).Visibility==Visibility.Visible,"manual paste recovery");
                result.Hide();
                Check(((System.Windows.Controls.StackPanel)result.Window.FindName("ManualBox")).Visibility==Visibility.Collapsed,"manual input cleared on close");
                Check(p.Window.Title.Contains("QuickGloss") && result.Window.ShowActivated==false && !badge.Window.ShowActivated,"settings, badge and popup load");
                using (var listener=new Listener(delegate {},delegate {})) { Check(true,"mouse listener installs"); }
                if(args.Length>0 && args[0]=="surfaces") {
                    CheckHost(new Preferences(new Options()).Window);
                    var sample=UI.Load("Popup.xaml");
                    UI.Prepare(sample,false); Glass.Attach(sample);
                    ((System.Windows.Controls.TextBox)sample.FindName("Translation")).Text="河水缓缓流过这座城市。";
                    CheckHost(sample);
                }
                app.Shutdown();
                Console.WriteLine(count+" checks passed.");
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
    internal static class Fixture {
        internal static int Run() {
            var app=new Application();
            var t=new System.Windows.Controls.TextBox { Text="Hello! Translation sample.", FontSize=24, Padding=new Thickness(20) };
            var window=new Window { Title="QuickGloss test document", Width=500, Height=170, Content=t, WindowStartupLocation=WindowStartupLocation.CenterScreen };
            window.ContentRendered+=delegate {
                window.Activate(); t.Focus(); t.Select(0,6);
                var start=t.PointToScreen(new Point(24,34));
                var end=t.PointToScreen(new Point(76,34));
                Console.WriteLine("{0} {1} {2} {3} {4}",new System.Windows.Interop.WindowInteropHelper(window).Handle,(int)start.X,(int)start.Y,(int)end.X,(int)end.Y);
                Console.Out.Flush();
            };
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
            timer.Tick+=delegate { window.Close(); };
            timer.Start();
            app.Run(window);
            return 0;
        }
        internal static int CheckDesktop() {
            var f=new Tests.Fake();
            var app=new QuickGlossApp(new TranslationClient(f));
            app.InitViews();
            int code=1;
            var frame=new DispatcherFrame();
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try { await app.Exercise(f); code=0; }
                catch(Exception e) { Console.Error.WriteLine(e); }
                finally { frame.Continue=false; }
            }));
            Dispatcher.PushFrame(frame);
            app.Shutdown(); return code;
        }
    }
    internal sealed partial class QuickGlossApp {
        internal async Task Exercise(Tests.Fake fake) {
            prefs=new Options {Key="sk-test_local_000000000",CopyFallback=false,Remember=false};
            var psi=new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"fixture")
                { UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true };
            using (var child=System.Diagnostics.Process.Start(psi)) {
                var line=await child.StandardOutput.ReadLineAsync();
                var parts=Array.ConvertAll(line.Split(' '),long.Parse);
                var c=new Candidate { Window=new IntPtr(parts[0]),Start=new System.Drawing.Point((int)parts[1],(int)parts[2]),
                    End=new System.Drawing.Point((int)parts[3],(int)parts[4]),IBeam=true };
                await Task.Delay(180);
                if (!c.Valid) Console.WriteLine("Waiting for test window focus. Foreground accessible: "+(Native.GetForegroundWindow()!=IntPtr.Zero)+"; document PID matches: "+(Native.Pid(c.Window)==child.Id));
                for(int j=0;j<370 && !c.Valid;j++) await Task.Delay(100);
                if (Native.Pid(c.Window)!=child.Id || !c.Valid) throw new Exception("Test document did not receive focus.");
                var probe=await Selection.Look(c,false,1800);
                Console.WriteLine("Selection probe: "+probe.Kind);
                if(probe.Kind!=State.Found || probe.Text!=null) throw new Exception("Probe did not detect private selection metadata.");
                for(int pass=0;pass<3;pass++) {
                    if(pass==2) {
                        var left=c.Start;
                        c.Start=new System.Drawing.Point(c.End.X+45,c.End.Y);
                        c.End=new System.Drawing.Point(left.X-18,left.Y);
                        c.IBeam=false;
                    }
                    c.Keyboard=pass==1; c.Probe=null;
                    OnCandidate(c);
                    for(int i=0;i<45 && !badge.Window.IsVisible;i++) await Task.Delay(40);
                    if(!badge.Window.IsVisible || !c.Valid || fake.calls!=Math.Min(1,pass)) throw new Exception("Floating icon or early request failure.");
                    Console.WriteLine("PASS "+(pass==0?"pointer":pass==1?"keyboard":"reverse full-line")+" selection, no request before icon activation");
                    badge.Activated();
                    OnScroll();
                    for(int i=0;i<50 && pending!=null;i++) await Task.Delay(40);
                    OnScroll();
                    if (hide.IsEnabled || !view.Window.IsVisible) throw new Exception("Wheel or auto-hide closed translation");
                    Console.WriteLine("PASS wheel during capture and after translation: "+view.Status.Text);
                    if (!view.Window.IsVisible || view.Translation.Text!="你好！" || fake.calls!=1 ||
                        (string)fake.request["input"]!="Hello!" || !c.Valid) throw new Exception("Popup / selection / cache failure: "+view.Translation.Text);
                    Cancel();
                }
                Console.WriteLine("PASS cross-process selection, foreground retained, popup, exact input and session cache");
            }
        }
    }
}
