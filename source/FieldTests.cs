using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Threading;
using D=System.Drawing;
using Forms=System.Windows.Forms;
using Microsoft.Web.WebView2.Wpf;

namespace QuickGloss {
    internal static partial class Tests {
        internal const string MultiText="The study evaluated blinatumomab and the results were published yesterday.";
        internal static int FieldDocument(string kind) {
            if(kind=="rich") {
                Forms.Application.EnableVisualStyles();
                var host=new Forms.Form {Text="QuickGloss test rich text",Width=740,Height=265,StartPosition=Forms.FormStartPosition.CenterScreen};
                var doc=new Forms.RichTextBox {Text=MultiText+" Extra.",Font=new System.Drawing.Font("Segoe UI",14),Dock=Forms.DockStyle.Fill};
                host.Controls.Add(doc);
                host.Shown+=delegate {
                    host.Activate();doc.Focus();doc.Select(0,MultiText.Length);
                    var start=doc.PointToScreen(doc.GetPositionFromCharIndex(0));
                    var end=doc.PointToScreen(doc.GetPositionFromCharIndex(MultiText.Length-1));
                    Console.WriteLine("{0} {1} {2} {3} {4}",host.Handle,start.X+3,start.Y+4,end.X,end.Y+4);
                    Task.Run(()=>{Console.ReadLine();host.BeginInvoke(new Action(host.Close));});
                };
                var timer=new Forms.Timer {Interval=35000};
                timer.Tick+=delegate{host.Close();};timer.Start();Forms.Application.Run(host);
                return 0;
            }
            var app=new Application();
            ImportBrowser.PrepareLoader();
            var web=new WebView2();
            web.CreationProperties=new CoreWebView2CreationProperties { UserDataFolder=Path.Combine(Catalog.Data,"fixture-web"),IsInPrivateModeEnabled=true };
            bool backward=kind=="web-back" || kind=="web-zoom" || kind=="web-plain";
            bool zoomed=kind=="web-zoom";
            var window=new Window {Width=zoomed?515:560,Height=zoomed?400:235,WindowStartupLocation=WindowStartupLocation.CenterScreen,Title="QuickGloss test web",Content=web};
            window.Loaded+=async delegate {
                await web.EnsureCoreWebView2Async();
                if(zoomed) {
                    int factor;
                    if(!Int32.TryParse(Environment.GetEnvironmentVariable("QG_TEST_WEB_SCALE"),out factor) || factor<100 || factor>175) factor=145;
                    web.ZoomFactor=factor/100.0;
                }
                web.CoreWebView2.NavigationCompleted+=async (s,e)=>{
                    window.Activate();web.Focus();
                    await Task.Delay(250);
                    var data=await web.CoreWebView2.ExecuteScriptAsync(@"(()=>{
                        const p=document.querySelector('p'),s=getSelection();
                        s.removeAllRanges();
                        if(p.hasAttribute('data-backward')){
                            s.setBaseAndExtent(p.lastChild,p.lastChild.length,p.firstChild,0);
                            if(s.focusNode!==p.firstChild || s.anchorNode!==p.lastChild)throw Error('direction');
                        }else s.selectAllChildren(p);
                        const b=Array.from(s.getRangeAt(0).getClientRects()).filter(v=>v.width>1 && v.height>1);
                        const a=b[0],z=b[b.length-1];
                        return [a.left+3,a.top+6,z.right-4,z.top+6];
                    })()");
                    var values=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<double[]>(data);
                    double zoom=web.ZoomFactor;
                    var start=web.PointToScreen(new Point(values[0]*zoom,values[1]*zoom));
                    var end=web.PointToScreen(new Point(values[2]*zoom,values[3]*zoom));
                    if(backward) {var swap=start;start=end;end=swap;}
                    Console.WriteLine("{0} {1} {2} {3} {4}",new System.Windows.Interop.WindowInteropHelper(window).Handle,(int)start.X,(int)start.Y,(int)end.X,(int)end.Y);
                    await Task.Run(()=>Console.ReadLine());window.Close();
                };
                string attrs=backward?" data-backward":"";
                if(zoomed) attrs+=" style='word-break:break-all'";
                string body=kind=="web-plain"?MultiText:"The study evaluated <b>blinatumomab</b> and the <i>results</i> were published yesterday.";
                web.CoreWebView2.NavigateToString("<body style='font:23px Segoe UI'><p"+attrs+">"+body+"</p>Extra.</body>");
            };
            var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(35)};
            timeout.Tick+=delegate {window.Close();};timeout.Start();app.Run(window);return 0;
        }
        internal static int NativeRun(string kind) {
            ReaderLibraries.Register();
            var root=Environment.GetEnvironmentVariable("QG_TEST_ROOT");
            Catalog.Root=Path.Combine(root,"Resources");
            Catalog.Data=Path.Combine(root,"source","lib","130","test");
            var client=new Fake();
            var app=new QuickGlossApp(new TranslationClient(client));
            app.InitViews();
            app.Dispatcher.BeginInvoke(new Action(delegate {
                var owner=new Preferences(new Options()).Window;
                owner.WindowStartupLocation=WindowStartupLocation.Manual;
                owner.Left=-7000;owner.Top=0;owner.ShowActivated=false;owner.Show();
                Action<Window> show=w=>{
                    w.ShowActivated=false;
                    w.Show();w.UpdateLayout();
                    var x=w.Left;var y=w.Top;
                    w.WindowStartupLocation=WindowStartupLocation.Manual;
                    w.Left=x+32;w.Top=y+21;w.UpdateLayout();
                    Check(w.IsVisible && Math.Abs(w.Left-x-32)<1 && Math.Abs(w.Top-y-21)<1,w.Title+" accepts location change");
                    ((Button)w.FindName("Dismiss")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!w.IsVisible,w.Title+" header close");
                };
                var settings=new PreferencesData();
                if(kind=="all" || kind=="dict") Panels.Dictionaries(owner,settings,show);
                if(kind=="all" || kind=="settings") Panels.Advanced(owner,settings,show);
                if(kind=="all" || kind=="models") Panels.Models(owner,settings,show);
                if(kind=="all" || kind=="download") Panels.DownloadView(owner,new[]{Catalog.Items["extra"]},show);
                owner.Close();app.Shutdown();
            }));
            app.Run();
            Check(client.calls==0,"no network translations in desktop test");
            return 0;
        }
        internal static int TierTest(string project,bool online=false) {
            ReaderLibraries.Register();
            var mock=new ModeBackend();
            if(online) TranslationClient.ConfigureTransport();
            var app=new QuickGlossApp(online?new TranslationClient():new TranslationClient(mock));
            app.InitViews();
            Exception error=null;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    if(online) {await app.CheckOnlineTier();return;}
                    foreach(int dpi in new[]{96,120,144,192}) {
                        var area=new D.Rectangle(-1920,-210,1920,1080);
                        var size=new D.Size(366*dpi/96,400*dpi/96);
                        foreach(var point in new[]{area.Location,new D.Point(area.Right,area.Bottom)}) {
                            var pos=UI.Fit(point,size,area);
                            Check(area.Contains(new D.Rectangle(pos,size)),"popup bounds on simulated negative monitor at "+dpi+" dpi");
                        }
                    }
                    Check(ResultView.EnglishVoice(new[]{"zh-CN","en-GB","en-US"})==2 &&
                        ResultView.EnglishVoice(new[]{"zh-CN","en-AU"})==1,"prefer US voice then any English voice");
                    Check(ResultView.EnglishVoice(new[]{"zh-CN"})==-1 && ResultView.EnglishVoice(new string[0])==-1,"simulate missing English voice");
                    var o=new Options();
                    Lexicon.Change(new[]{new[]{"binding affinity","自定义亲和力"},new[]{"blinatumomab","个人译名"}});
                    Check(Lexicon.Find(o,"Binding affinity").Primary.StartsWith("自定义亲和力"),"priority user first");
                    string phrase="The researchers measured Binding affinity.";
                    Check(Language.Prepare(o,phrase,TranslationMode.Auto).Terms["Binding affinity"]=="自定义亲和力","user priority in sentence ignores normal casing");
                    var owner=new Preferences(o).Window;
                    owner.WindowStartupLocation=WindowStartupLocation.Manual;
                    owner.Left=-8000;owner.Top=35;owner.ShowActivated=false;owner.Show();
                    try {
                        Panels.Dictionaries(owner,o.Local,w=>{
                            var root=(FrameworkElement)w.Content;
                            ArrangeWindow(w,550);
                            var down=ChildrenOfType<Button>(root).First(b=>Equals(b.Content,"↓"));
                            down.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Check(o.Local.Order[0]=="user" && o.Local.Order[2]=="quick","dictionary page can reorder built-ins without moving user");
                            w.Close();
                        });
                    } finally {owner.Close();}
                    string file=Path.Combine(Catalog.Data,"priority-test.dat");
                    o.Save(file);o=Options.Read(file);
                    Check(o.Local.Order[0]=="user" && o.Local.Order[2]=="quick","persist and reload dictionary priority");
                    Check(Lexicon.Find(o,"Binding affinity").Primary.StartsWith("自定义亲和力") && Language.Prepare(o,phrase,TranslationMode.Auto).Terms["Binding affinity"]=="自定义亲和力","user overrides reordering in card and sentence");
                    Lexicon.Change(new[]{new[]{"binding affinity","统一译名"}});
                    o.Document="fixture";
                    Check(Lexicon.Find(o,"Binding affinity").Primary.StartsWith("统一译名") &&
                        Language.Prepare(o,phrase,TranslationMode.Auto).Terms["Binding affinity"]=="统一译名","reader follows shared dictionary priority");
                    o.Local.Disabled=new[]{"quick"};
                    Check(Language.Prepare(o,phrase,TranslationMode.Auto).Terms["Binding affinity"]=="统一译名","edited shared term in article");
                    o.Local.Disabled=new[]{"user"};
                    Check(!Lexicon.Find(o,"Binding affinity").Primary.Contains("统一译名"),"disabled user dictionary also excluded from reader");
                    o.Document="";o.Local.Disabled=new[]{"quick"};
                    Check(Lexicon.Find(o,"Blinatumomab").Primary.StartsWith("个人译名"),"disabling top source takes effect");
                    o=new Options();
                    o.Local.Order=new[]{"base"}.Concat(o.Local.Order.Where(x=>x!="base")).ToArray();
                    Check(Lexicon.Find(o,"affinity").GeneralFirst,"explicit general dictionary moved above biomedical");
                    o=new Options();
                    Check(!Lexicon.Find(o,"affinity").GeneralFirst && Lexicon.Find(o,"BLINCYTO").Sources.Contains("125557"),"biomedical default and drug provenance");
                    Lexicon.Change(new[]{new[]{"gene expression","个人首选表达"}});
                    Check(Lexicon.Find(o,"gene expression").Primary.StartsWith("个人首选表达") &&
                        Language.Prepare(o,"The change in gene expression was small.",TranslationMode.Auto).Terms["gene expression"]=="个人首选表达",
                        "regional alternatives cannot override the personal glossary");
                    o.Local.OriginalTerms=true;
                    o.Save(file);
                    Check(Options.Read(file).Local.OriginalTerms && Lexicon.Find(o,"gene expression").Primary.StartsWith("个人首选表达"),
                        "remember regional display preference and preserve personal aliases");
                    Lexicon.Close();
                    Catalog.Data=Path.Combine(project,"source","lib","130","test");
                    Directory.SetCurrentDirectory(Path.Combine(project,"source","lib","130","renders"));
                    await app.CheckTierActions(mock);
                } catch(Exception ex) {error=ex;}
                finally {LocalEngine.Release();Lexicon.Close();app.Shutdown();}
            }));
            app.Run();
            if(error!=null) throw new Exception("Popup tests",error);
            Console.WriteLine("Passed "+count+" priority and tier checks.");
            return 0;
        }
        internal static void RenderMenu(ContextMenu menu) {
            menu.UpdateLayout();
            var bm=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth*2),(int)Math.Ceiling(menu.ActualHeight*2),192,192,PixelFormats.Pbgra32);
            bm.Render(menu);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bm));
            using(var output=File.Create("tiers.png")) png.Save(output);
        }
    }

    internal sealed partial class QuickGlossApp {
        internal async Task CheckField(string kind,Tests.Fake fake) {
            prefs=new Options {CopyFallback=false,Remember=false};
            Catalog.Root=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources");
            Lexicon.Warm();
            var start=new System.Diagnostics.ProcessStartInfo(typeof(Tests).Assembly.Location,"field-document "+kind)
                { UseShellExecute=false, RedirectStandardInput=true, RedirectStandardOutput=true, CreateNoWindow=true };
            using(var child=System.Diagnostics.Process.Start(start))
            using(var pipe=child.StandardInput) {
                var line=await child.StandardOutput.ReadLineAsync();
                if(line==null) throw new Exception("No fixture window");
                var parts=Array.ConvertAll(line.Split(' '),long.Parse);
                var c=new Candidate {Window=new IntPtr(parts[0]),Start=new System.Drawing.Point((int)parts[1],(int)parts[2]),
                    End=new System.Drawing.Point((int)parts[3],(int)parts[4]),IBeam=true};
                if(Native.Pid(c.Window)!=child.Id) throw new Exception("Wrong test process.");
                if(QuietTests.Enabled) {
                    c.Browser=kind.StartsWith("web",StringComparison.Ordinal);
                    c.BrowserDrag=kind=="web-back" || kind=="web-zoom" || kind=="web-plain";
                    if(kind=="web-zoom") Console.WriteLine("Browser zoom parameter "+(Environment.GetEnvironmentVariable("QG_TEST_WEB_SCALE")??"145"));
                    await CheckIsolatedSelection(child,c,Tests.MultiText,fake);return;
                }
                for(int j=0;j<120 && !c.Valid;j++) await Task.Delay(100);
                Tests.ModeCheck(c.Valid,kind+" selection owns foreground");
                await Task.Delay(150);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                OnCandidate(c);
                for(int j=0;j<220 && !badge.Window.IsVisible;j++) await Task.Delay(10);
                Console.WriteLine("{0} icon {1}ms browser={2}",kind,timer.ElapsedMilliseconds,c.Browser);
                Tests.ModeCheck(badge.Window.IsVisible && c.Confirmed && c.Probe.Text==null && fake.calls==0,kind+" metadata only, no clipboard fallback");
                badge.Activated();
                await WaitTier();
                string normalized=System.Text.RegularExpressions.Regex.Replace(source??"",@"\s+"," ").Trim();
                Console.WriteLine("Fixture selection length="+normalized.Length+", status="+view.Status.Text+", expected substring index="+Tests.MultiText.IndexOf(normalized,StringComparison.Ordinal));
                if(normalized.Length>0 && normalized.All(ch=>Tests.MultiText.Contains(ch))) Console.WriteLine("Selection: "+normalized);
                Console.WriteLine("Capture exact={0}, popup={1}, local={2}",normalized==Tests.MultiText,view.Window.IsVisible,fake.calls==0);
                Tests.ModeCheck(normalized==Tests.MultiText && view.Window.IsVisible && view.Translation.Text.Contains("贝林妥欧单抗") && fake.calls==0,kind+" multiline capture and translation");
                Cancel();LocalEngine.Release();Lexicon.Close();
            }
        }
        async Task WaitTier() {
            for(int i=0;i<1500 && pending!=null;i++) await Task.Delay(20);
            if(pending!=null) throw new TimeoutException("Tier timeout");
        }
        // Opt-in only. Use the OpenAI profile with a fresh settings object and the isolated test dictionary.
        internal async Task CheckOnlineTier() {
            var p=Options.Read(Options.Location).For(Provider.OpenAI);
            if(!p.HasValidKey()) throw new Exception("OpenAI profile unavailable");
            prefs=new Options().Select(p);
            prefs.Local.Tier=Tier.Fast;prefs.Direction=1;
            prefs.Local.Disabled=new[]{"user"};
            const string sample="The report mentioned blinatumomab on Monday.";
            view.Window.ShowActivated=false;view.Window.Left=-5000;view.Window.Top=48;view.Window.Show();
            Begin(null,sample,TranslationMode.Literal);await WaitTier();
            Tests.ModeCheck(view.Translation.Text.Contains("贝林妥欧单抗"),"offline source before cloud");
            var ctrl=(Button)view.Window.FindName("PickTier");
            ctrl.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu=ctrl.ContextMenu;menu.IsOpen=false;
            ((MenuItem)menu.Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitTier();
            string answer=view.Translation.Text;
            Tests.ModeCheck(temporaryTier==Tier.Cloud && prefs.Local.Tier==Tier.Fast && source==sample &&
                Convert.ToString(view.Status.ToolTip).Contains("OpenAI") && view.Status.Text!="上次译文" &&
                answer.Contains("贝林妥欧单抗") && (answer.Contains("周一") || answer.Contains("星期一")),
                "real OpenAI popup result includes term and weekday");
            view.Pick(Tier.Fast);await WaitTier();
            Tests.ModeCheck(temporaryTier==Tier.Fast && view.Status.Text=="已缓存" &&
                Convert.ToString(view.Status.ToolTip).Contains("Mozilla"),"real cloud back to local");
            Cancel();
        }
        internal async Task CheckTierActions(Tests.ModeBackend mock) {
            prefs=new Options {Key="sk-demo_local_0000000",Remember=false,DefaultMode=TranslationMode.Auto};
            Lexicon.Warm();
            const string selected="Blinatumomab";
            var ctrl=(Button)view.Window.FindName("PickTier");
            view.Window.ShowActivated=false;view.Window.Left=-5000;view.Window.Top=48;view.Window.Show();
            Begin(null,selected,prefs.DefaultMode);
            await WaitTier();
            Tests.ModeCheck(view.Translation.Text.Contains("贝林妥欧单抗") && ctrl.Visibility==Visibility.Visible && mock.Requests==0,"dictionary hit still offers tier switch");
            var panel=(FrameworkElement)view.Window.Content;
            panel.Measure(new Size(366,800));panel.Arrange(new Rect(0,0,366,panel.DesiredSize.Height));panel.UpdateLayout();
            ctrl.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu=ctrl.ContextMenu;
            Console.WriteLine("Menu opened="+(menu!=null && menu.IsOpen)+"; count="+(menu==null?0:menu.Items.Count));
            Tests.ModeCheck(menu!=null && menu.IsOpen && menu.Items.Count==4 && ((MenuItem)menu.Items[0]).IsChecked &&
                menu.Items.Cast<MenuItem>().Take(3).Select((m,i)=>m.Header.ToString().StartsWith(Catalog.TierName(Catalog.Tiers[i]))).All(x=>x) &&
                ((MenuItem)menu.Items[2]).Header.ToString().Contains("另计费") &&
                ((MenuItem)menu.Items[3]).Header.ToString()=="设为划词翻译默认模型",
                "three translation tiers and a distinct command to remember the selection default");
            Tests.RenderMenu(menu);
            menu.IsOpen=false;
            ((MenuItem)menu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitTier();
            Console.WriteLine("Balanced: "+view.Translation.Text);
            string balanced=view.Translation.Text;
            Tests.ModeCheck(temporaryTier==Tier.Balanced && view.Status.Text!="已缓存" && !view.Status.Text.Contains("失败") && prefs.Local.Tier==Tier.Fast && Convert.ToString(view.Status.ToolTip).Contains("Hy-MT3") && view.Translation.Text.Contains("贝林妥欧单抗"),"dictionary to actual Hy-MT3 worker");
            Tests.ModeCheck(mock.Requests==0,"balanced stays offline");
            int approvals=0;
            try {
                Panels.TestPaid=(o,scope)=>{approvals++;return false;};
                ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Tests.ModeCheck(approvals==1 && mock.Requests==0 && temporaryTier==Tier.Balanced,
                    "declining a paid menu action leaves the local translation in place");
                Panels.TestPaid=(o,scope)=>{approvals++;return o.Cloud && !o.Subscription && scope=="本次划词";};
                view.Pick(Tier.Cloud);await WaitTier();
                Tests.ModeCheck(approvals==2 && mock.Requests==1 && mock.LastSource==selected && temporaryTier==Tier.Cloud && prefs.Local.Tier==Tier.Fast,
                    "explicit cloud uses same source and mock only");
                view.Pick(Tier.Fast);await WaitTier();
                string fast=view.Translation.Text;
                Tests.ModeCheck(view.Status.Text!="已缓存" && Convert.ToString(view.Status.ToolTip).Contains("Mozilla"),
                    "a definition and a different tier's translation do not fill the fast engine cache");
                view.Pick(Tier.Cloud);await WaitTier();
                Tests.ModeCheck(approvals==2 && mock.Requests==1 && view.Status.Text=="已缓存" && view.Translation.Text=="直译版",
                    "a cached cloud answer requires no extra request or consent");
                view.Pick(Tier.Balanced);await WaitTier();
                Tests.ModeCheck(view.Status.Text=="已缓存" && view.Translation.Text==balanced &&
                    Convert.ToString(view.Status.ToolTip).Contains("Hy-MT3"),"balanced restores its own word translation");
                view.Pick(Tier.Fast);await WaitTier();
                Tests.ModeCheck(view.Status.Text=="已缓存" && view.Translation.Text==fast && view.HasWord &&
                    Convert.ToString(view.Status.ToolTip).Contains("Mozilla"),"fast restores its own result without losing the card");
            } finally {Panels.TestPaid=null;}
            Cancel();
            Begin(null,selected,prefs.DefaultMode);await WaitTier();
            Tests.ModeCheck(view.HasWord && view.Status.Text!="已缓存" && !temporaryTier.HasValue,
                "reselecting a dictionary entry never substitutes the explicit engine result");
            Cancel();
            Begin(null,"The trial ended yesterday.",TranslationMode.Literal);await WaitTier();
            Tests.ModeCheck(!temporaryTier.HasValue && ctrl.Content.ToString().Contains("极速") && mock.Requests==1,"new selection resets to default");
            view.Pick(Tier.Balanced);await Task.Delay(60);
            view.Pick(Tier.Fast);await WaitTier();await Task.Delay(250);
            Tests.ModeCheck(temporaryTier==Tier.Fast && view.Status.Text=="已缓存" && view.Translation.Text.Contains("昨天") && mock.Requests==1,"rapid local switching drops cancelled output");
            Cancel();
            Begin(null,"The report appeared on Monday.",TranslationMode.Literal);await WaitTier();
            view.Pick(Tier.Balanced);Cancel();await Task.Delay(250);
            Tests.ModeCheck(source==null && pending==null && !temporaryTier.HasValue && !view.Window.IsVisible,"close cancels pending inference");
            Func<string,Button> button=key=>(Button)view.Window.FindName(key);
            Action<string> click=key=>button(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.Window.Show();
            context="The binding affinity was higher than expected.";
            Begin(null,"affinity",TranslationMode.Auto);await WaitTier();
            click("MoreWord");string expanded=view.Translation.Text;
            Tests.ModeCheck(view.Window.FindName("WordSources")==null && !expanded.Contains("来源") &&
                button("Explain").Content.ToString()=="翻译上下文","fixed engine describes actual context action, no source control");
            click("Explain");await WaitTier();
            Tests.ModeCheck(view.Translation.Text.Contains("上下文译文") && button("Explain").Content.ToString()=="返回词典" &&
                new[]{"Say","MoreWord","PickTier","Star","Explain"}.All(k=>button(k).Visibility==Visibility.Visible),"context keeps pronunciation, expand, tier, favorite and return");
            click("Explain");
            Tests.ModeCheck(view.Translation.Text==expanded && !explain && pending==null,"one-click restores expanded definition without translation");
            click("Explain");await WaitTier();
            Tests.ModeCheck(view.Status.Text=="已缓存" && view.Translation.Text.Contains("上下文译文"),
                "a repeated explanation uses its own context cache");
            click("Explain");
            context="The researchers measured the binding affinity again.";
            Tests.ModeCheck(LookupSelection(source,currentMode,null,true).Cached==null,"a new context cannot reuse the previous explanation");
            click("Explain");click("Explain");await Task.Delay(200);
            Tests.ModeCheck(view.Translation.Text==expanded && pending==null && !explain,"return cancels late context results");
            view.Pick(Tier.Balanced);await WaitTier();click("Explain");
            Tests.ModeCheck(view.Translation.Text==expanded && button("Explain").Content.ToString()=="结合原句释义" && temporaryTier==Tier.Balanced,"switch back to dictionary keeps temporary tier");
            click("Explain");click("MoreWord");await Task.Delay(150);
            var inline=(TextBox)view.Window.FindName("InlineWord");
            Tests.ModeCheck(inline.Visibility==Visibility.Visible && inline.Text==expanded && explain && button("Explain").Content.ToString()=="返回词典","inline definition coexists with inference");
            click("MoreWord");
            Tests.ModeCheck(inline.Visibility==Visibility.Collapsed && explain,"collapsing inline definition keeps context");
            click("MoreWord");click("Explain");
            Tests.ModeCheck(inline.Visibility==Visibility.Collapsed && view.Translation.Text==expanded && !explain && prefs.Local.Tier==Tier.Fast && mock.Requests==1,"return dismisses inline definition and restores dictionary");
            Cancel();view.Window.Show();
            Begin(null,"Warner–Lambert",TranslationMode.Auto);await WaitTier();
            Tests.ModeCheck(button("Explain").Content.ToString()=="单独翻译" && view.Translation.Text=="华纳-兰伯特","no false claim of context for a standalone company");
            string company=view.Translation.Text;
            click("Explain");await WaitTier();click("Explain");
            Tests.ModeCheck(view.Translation.Text==company && !explain && !temporaryTier.HasValue && mock.Requests==1,"standalone engine and back remain local");
            Cancel();
            view.Window.Show();
            view.SetSource("A long selection.");
            string lines=String.Join("\n",Enumerable.Range(1,40).Select(i=>"第 "+i+" 行"));
            view.SetText("QuickGloss",lines,true,false);
            view.Window.UpdateLayout();
            view.Translation.ScrollToEnd();
            view.Window.UpdateLayout();
            Tests.ModeCheck(view.Translation.VerticalOffset>0,"long popup result can scroll");
            view.SetText("QuickGloss  ·  Cached","另一档\n"+lines,true,false);
            view.Window.UpdateLayout();
            Tests.ModeCheck(view.Translation.VerticalOffset==0,"a different cached result starts at the top after scrolling");
            Cancel();
        }
    }
}
