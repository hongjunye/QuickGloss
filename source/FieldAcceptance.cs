// Built ONLY by Build.cmd field-app. Real selections should be made manually
// in the three synthetic FieldFixtures. This test never generates user input.
#if QUICKGLOSS_FIELD
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickGloss {
    internal sealed partial class QuickGlossApp {
        sealed class DenyNetwork:HttpMessageHandler {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage m,CancellationToken t) {
                throw new InvalidOperationException("No provider in field checks");
            }
        }
        [STAThread]
        internal static int Main(string[] args) {
            string folder=AppDomain.CurrentDomain.BaseDirectory;
            Catalog.Root=Path.GetFullPath(Path.Combine(folder,@"..\..\..\..\Resources"));
            Catalog.Data=Path.Combine(folder,"isolated");
            if(args.Length==2 && args[0]=="--cpu-worker") return LocalEngine.Worker(args[1]);
            if(args.Length!=0) return 2;
            ReaderLibraries.Register();
            bool own;
            using(var mutex=new Mutex(true,@"Local\QuickGloss_8F7F10A1",out own)) {
                if(!own) return 3;
                var q=new QuickGlossApp(new TranslationClient(new DenyNetwork()));
                q.PrepareField(folder);
                return q.Run();
            }
        }
        string fieldHost="";
        int gesture,shown,activated,done;
        string fieldLog;
        void FieldEvent(string message) {
            if(fieldHost=="") return;
            File.AppendAllText(fieldLog,DateTime.UtcNow.ToString("o")+" "+gesture+" "+fieldHost+" "+message+Environment.NewLine,Encoding.UTF8);
        }
        // Match just the originating top-level fixture. MainWindowHandle may
        // refer to a transient Word toolbar or another document in the process.
        [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetWindowText(IntPtr w,StringBuilder s,int n);
        static string FieldFixture(Candidate c) {
            if(c==null || !c.Valid) return null;
            using(var p=Process.GetProcessById((int)Native.Pid(c.Window))) {
                if(!new[]{"WINWORD","Acrobat","AcroRd32","chrome","msedge","firefox"}.Contains(p.ProcessName,StringComparer.OrdinalIgnoreCase))return null;
                var title=new StringBuilder(384);
                int n=GetWindowText(c.Window,title,title.Capacity);
                if(n<=0 || n==title.Capacity-1 || !Regex.IsMatch(title.ToString(),
                    @"^QuickGloss-Field-140(?:\.(?:rtf|pdf|html))?(?:$|\s{1,3}[-—·\[(])",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase))return null;
                return c.Valid && Native.Pid(c.Window)==p.Id?p.ProcessName:null;
            }
        }
        static string OverText(Window w,System.Drawing.Rectangle? outline) {
            if(!outline.HasValue || !w.IsVisible)return "unknown";
            Native.Box b;
            var handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if(handle==IntPtr.Zero || !Native.GetWindowRect(handle,out b))return "unknown";
            return System.Drawing.Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom).IntersectsWith(outline.Value)?"yes":"no";
        }
        bool FieldPdfCopyAllowed(IntPtr root) {
            // Only an active badge from this exact PDF gesture can be
            // refreshed by a deliberate new copy in the test fixture.
            var c=candidate;
            if(c==null || !c.PdfPage || c.Window!=root || c.CopiedPdf.HasValue ||
                !badge.Window.IsVisible || !Acrobat.Host(fieldHost)) return false;
            try {return FieldFixture(c)==fieldHost;}
            catch(ArgumentException){return false;} catch(InvalidOperationException){return false;}
        }
        void PrepareField(string folder) {
            fieldLog=Path.Combine(folder,"run-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".txt");
            prefs.CopyFallback=false;
            prefs.Local.Tier=Tier.Fast;
            prefs.Local.Disabled=new[]{"user","extra"};
            InitViews();
            view.OpenSettings=delegate{};
            view.Pick=delegate{};
            var status=new TextBlock {Text="Waiting for a test selection.",TextWrapping=TextWrapping.Wrap};
            var content=new StackPanel {Margin=new Thickness(18)};
            content.Children.Add(new TextBlock {Text="QuickGloss   /   OFFLINE TEST",FontSize=16,FontWeight=FontWeights.Bold});
            content.Children.Add(new TextBlock {Text="QuickGloss-Field-140   ·   PDF / RTF / HTML",Margin=new Thickness(0,10,0,10)});
            content.Children.Add(status);
            var follow=new CheckBox {Content="Call the badge action on these test files only",
                Margin=new Thickness(0,12,0,0)};
            content.Children.Add(follow);
            var manual=new CheckBox {Content="Acrobat fixture only · wait for manual copy",
                Margin=new Thickness(0,8,0,0)};
            content.Children.Add(manual);
            manual.Unchecked+=delegate {WatchPdfCopies(false);prefs.CopyFallback=false;Cancel();};
            var close=new Button {Content="End test",Margin=new Thickness(0,14,0,0),Height=30};
            content.Children.Add(close);
            var panel=new Window {Title="QuickGloss 140 · Field check",Content=content,Width=360,SizeToContent=SizeToContent.Height,
                ResizeMode=ResizeMode.CanMinimize,WindowStartupLocation=WindowStartupLocation.CenterScreen};
            panel.Closed+=delegate {Quit();};close.Click+=delegate{panel.Close();};
            var timeout=new DispatcherTimer {Interval=TimeSpan.FromMinutes(30)};
            timeout.Tick+=delegate {timeout.Stop();panel.Close();};timeout.Start();
            // Use the shipping candidate probe and real activation path. No
            // simulated keys, settings, provider or tray. Manual PDF copy
            // observation is off by default and requires the fixture above.
            listener=new Listener(Cancel,c=>{
                try {
                    string kind=FieldFixture(c);
                    if(kind==null) return;
                    fieldHost=kind;
                    prefs.CopyFallback=manual.IsChecked==true && Acrobat.Host(kind);
                    WatchPdfCopies(prefs.CopyFallback);
                    if(!c.Keyboard) {
                        gesture++;
                        FieldEvent("gesture "+(c.End.X<c.Start.X?"left":"right")+" lines="+(Math.Abs(c.End.Y-c.Start.Y)>20)+
                            (c.LineClick?" action=single":c.Multiple?" action=multi":" action=drag"));
                    }
                    OnCandidate(c);
                } catch(ArgumentException) {} catch(InvalidOperationException) {}
            },OnScroll,ForegroundChanged);
            // A passive no-activate tool window is not always targetable by a
            // desktop tester. Opt in locally to invoke the app callback instead.
            // This is never enabled in a shipping build, injects no input, and
            // is ignored if the foreground host, file or selection changes.
            badge.Window.IsVisibleChanged+=async delegate {
                if(!badge.Window.IsVisible || candidate==null)return;
                var current=candidate;
                var serial=gesture;
                shown++;
                FieldEvent("badge "+candidate.Probe.Kind+" keyboard="+candidate.Keyboard+" browser="+candidate.Browser+" pdf="+candidate.PdfPage+
                    (candidate.CopiedPdf.HasValue?" copied=True":""));
                await Dispatcher.InvokeAsync(new Action(delegate {
                    // Keep the badge visible while a tester inspects capture.
                    if(badge.Window.IsVisible)AutoHide(60);
                }));
                if(follow.IsChecked!=true || current.Keyboard ||
                    (prefs.CopyFallback && !current.CopiedPdf.HasValue)) return;
                await Task.Delay(800);
                if(quitting || serial!=gesture || follow.IsChecked!=true || candidate!=current ||
                    !current.Valid || !badge.Window.IsVisible || Native.Down(1)) return;
                try {
                    if(FieldFixture(current)!=fieldHost) {FieldEvent("skip fixture");return;}
                } catch(ArgumentException){return;} catch(InvalidOperationException){return;}
                FieldEvent("callback");
                badge.Activated();
            };
            System.Drawing.Rectangle? selected=null;
            var click=badge.Activated;
            badge.Activated=delegate {
                try {
                    if(FieldFixture(candidate)!=fieldHost) return;
                } catch(ArgumentException){return;} catch(InvalidOperationException){return;}
                if(prefs.CopyFallback && !candidate.CopiedPdf.HasValue) return;
                WatchPdfCopies(false);
                selected=candidate.PdfPage?candidate.SelectionBounds:candidate.Probe.Bounds;
                activated++;
                FieldEvent("activate overlap="+OverText(badge.Window,selected));
                click();
            };
            var watch=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
            int logged=0;
            watch.Tick+=delegate {
                if(activated>logged && pending==null && view.Window.IsVisible) {
                    logged=activated;
                    string s=Regex.Replace(source??"",@"\s+"," ").Trim();
                    string kind=s=="affinity"?"word":s=="The study lasted 12 weeks."?"sentence":
                        s=="The results were published yesterday."?"second":
                        s=="The study lasted 12 weeks. The results were published yesterday."?"both":"unmatched";
                    bool valid=kind!="unmatched" && !String.IsNullOrWhiteSpace(lastValid) &&
                        (kind!="word" || lastValid.Contains("亲和力")) &&
                        (kind!="both" && kind!="sentence" || lastValid.Contains("12"));
                    if(valid)done++;
                    FieldEvent("result "+kind+" completed="+valid+" chars="+s.Length+
                        " term="+(lastValid??"").Contains("亲和力")+" number="+(lastValid??"").Contains("12")+
                        " overlap="+OverText(view.Window,selected));
                }
                status.Text=String.Format("Icons {0}    Actions {1}    Matched {2}",shown,activated,done);
            };
            watch.Start();panel.Show();
        }
    }
}
#endif
