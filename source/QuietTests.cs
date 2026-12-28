using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Collections.Generic;

namespace QuickGloss {
    // Only included by Build.cmd test. A private Windows desktop hosts the test WPF
    // dispatcher and its fixture processes. No input switching or external apps.
    internal static class QuietTests {
        static readonly Dictionary<string,string> suites=new Dictionary<string,string> {
            {"throughput","throughput"},{"throughput-local","throughput local"},{"throughput-errors","throughput errors"},
            {"scope-paired","scope-paired"},{"subscription","subscription"},{"report","report"},{"installer","installer"},{"startup","offline startup"},{"articlepdf","offline articlepdf"},{"articlehy","offline articlehy"},{"docs","offline docs"},{"docshy","offline docshy"},{"docstest","offline docstest"},{"v140","offline v140"},{"accuracy","offline accuracy"},
            {"gallery","gallery"},{"panels","native all"},{"tiers","offline tiers"},{"screens","offline screens"},
            {"desktop","desktop"},{"web","field web"},{"web-back","field web-back"},{"web-plain","field web-plain"},{"web-zoom","field web-zoom"},{"rich","field rich"},
            {"browser","browser"},{"library","library"},{"pdf","longpdf"},{"papers","papers"},{"figures","figures"},{"reading","offline reading"},{"exports","exports"},{"surfaces","surfaces"},
            {"integration","offline integration"},{"transfer","offline background"},{"transfer-python","offline background-python"},{"challenge","offline challenge"},
            {"offline","offline"},{"samples","offline samples"},{"bundle","offline bundle"},
            {"models","offline models"},{"resilience","offline resilience"}
        };
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Startup {
            public int cb;
            public string reserved,desktop,title;
            public uint x,y,width,height,columns,rows,fill,flags;
            public ushort show,reservedSize;
            public IntPtr reserved2,stdin,stdout,stderr;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Child { public IntPtr proc,thread;public uint id,tid; }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr security);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetUserObjectInformation(IntPtr h,int type,StringBuilder data,int length,out int needed);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateProcess(string path,StringBuilder command,IntPtr processAcl,IntPtr threadAcl,bool inherit,
            uint flags,IntPtr env,string cwd,ref Startup startup,out Child child);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out uint exit);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h,uint status);

        static string DesktopName(IntPtr handle) {
            int size;var name=new StringBuilder(256);
            if(handle==IntPtr.Zero || !GetUserObjectInformation(handle,2,name,name.Capacity*2,out size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return name.ToString();
        }
        static void RequireSeparateInput(string expected) {
            IntPtr input=OpenInputDesktop(0,false,1);
            if(input==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                if(DesktopName(input)==expected) throw new InvalidOperationException("Refusing to run on the input desktop.");
            } finally {CloseDesktop(input);}
        }
        internal static bool Enabled { get {return Environment.GetEnvironmentVariable("QG_TEST_DESKTOP")!=null;} }
        internal static void Verify() {
            var expected=Environment.GetEnvironmentVariable("QG_TEST_DESKTOP");
            if(String.IsNullOrEmpty(expected) || DesktopName(GetThreadDesktop(GetCurrentThreadId()))!=expected)
                throw new InvalidOperationException("Test desktop not inherited. Stopping before UI initialization.");
            RequireSeparateInput(expected);
        }
        static string Log(string name) {return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".txt");}
        internal static string[] Open(string suite,string name) {
            if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"\AQGTest[0-9a-f]{32}\z")) throw new ArgumentException();
            Environment.SetEnvironmentVariable("QG_TEST_DESKTOP",name);
            Verify();
            if(!suites.ContainsKey(suite)) throw new ArgumentException("Unknown desktop suite");
            ImportBrowser.BrowserFolder=Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),
                "source","lib","130","quiet-web",suite));
            var output=new StreamWriter(Log(name),false,new UTF8Encoding(false)){AutoFlush=true};
            Console.SetOut(output);Console.SetError(output);
            Console.WriteLine("PASS isolated desktop verified before UI startup: "+suite);
            if(suite=="gallery") {
                var galleryDir=Environment.GetEnvironmentVariable("QG_FIXTURE_IMAGES");
                if(String.IsNullOrEmpty(galleryDir)) throw new ArgumentException("Missing gallery destination");
                return new[]{"gallery",Path.GetFullPath(galleryDir)};
            }
            if(suite=="exports") return new[]{"exports",Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"source","lib","130","names5","export-check"))};
            string folder=Environment.GetEnvironmentVariable("QG_RENDER_LIBRARY");
            if(suite=="library" && folder!=null && System.Text.RegularExpressions.Regex.IsMatch(folder,@"\A[A-Za-z0-9_-]{1,64}\z")) {
                string dir=Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),
                    "source","lib","140",folder,"rendered"));
                Directory.CreateDirectory(dir);
                return new[]{"library",dir};
            }
            return suites[suite].Split(' ');
        }
        internal static int Run(string suite) {
            if(suite=="guard") {
                bool refused=false;
                try { RequireSeparateInput(DesktopName(GetThreadDesktop(GetCurrentThreadId()))); }
                catch(InvalidOperationException) {refused=true;}
                if(!refused) throw new Exception("Start this guard test from the input desktop.");
                Console.WriteLine("PASS input desktop was rejected before window creation");
                return 0;
            }
            if(!suites.ContainsKey(suite)) throw new ArgumentException("Choose one of "+String.Join(", ",suites.Keys));
            string name="QGTest"+Guid.NewGuid().ToString("N");
            IntPtr desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0xCF,IntPtr.Zero);
            if(desktop==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                RequireSeparateInput(name);
                var start=new Startup {cb=Marshal.SizeOf(typeof(Startup)),desktop=name};
                var exe=typeof(QuietTests).Assembly.Location;
                var command=new StringBuilder("\""+exe+"\" isolated-suite "+suite+" "+name);
                Child child;
                if(suite=="startup") Environment.SetEnvironmentVariable("QG_TEST_CLOCK",Stopwatch.GetTimestamp().ToString());
                if(!CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,null,ref start,out child))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                CloseHandle(child.thread);
                try {
                    if(WaitForSingleObject(child.proc,suite=="scope-paired"?14000000u:suite=="articlehy" || suite=="articlepdf" ? 1650000u : suite.StartsWith("docs") || suite=="accuracy" ? 1380000u:300000u)!=0) {
                        TerminateProcess(child.proc,2);
                        throw new TimeoutException("Isolated test timed out.");
                    }
                    uint exit;
                    if(!GetExitCodeProcess(child.proc,out exit)) throw new Win32Exception();
                    if(!File.Exists(Log(name))) throw new Exception("Isolated test failed before opening its log. No interactive retry.");
                    Console.Write(File.ReadAllText(Log(name)));
                    RequireSeparateInput(name);
                    Console.WriteLine("PASS input desktop remained separate at shutdown");
                    return (int)exit;
                } finally {CloseHandle(child.proc);}
            } finally {CloseDesktop(desktop);}
        }
    }

    internal sealed partial class QuickGlossApp {
        // Isolated desktops cannot own input focus. Query only the test child which returned its HWND
        // over our private pipe. Never bypass Candidate.Valid in the live selection listener.
        internal async Task CheckIsolatedSelection(Process child,Candidate c,string expected,Tests.Fake fake) {
            QuietTests.Verify();
            if(child.HasExited || Native.Pid(c.Window)!=child.Id || c.Valid) throw new Exception("Fixture isolation failed");
            Console.WriteLine("PASS selection listener refuses a non-foreground window");
            string selected=null;
            for(int i=0;i<10 && selected==null;i++) {
                await Task.Delay(160);
                selected=await Task.Run(delegate {
                    if(child.HasExited || Native.Pid(c.Window)!=child.Id) throw new Exception("Fixture disappeared");
                    var root=AutomationElement.FromHandle(c.Window);
                    if(root.Current.ProcessId!=child.Id) throw new Exception("Unexpected fixture owner");
                    foreach(AutomationElement el in root.FindAll(TreeScope.Subtree,new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty,true))) {
                        if(el.Current.IsPassword) continue;
                        var pattern=(TextPattern)el.GetCurrentPattern(TextPattern.Pattern);
                        var ranges=pattern.GetSelection();
                        if(ranges!=null && ranges.Length==1) {
                            if(c.Browser && c.BrowserDrag) {
                                var geometry=ranges[0].GetBoundingRectangles();
                                System.Drawing.Point? anchor;
                                if(geometry==null || geometry.Length<2) continue;
                                Tests.ModeCheck(c.WideDrag && c.Start.Y>c.End.Y && c.Reverse,"reverse selection spans multiple rendered rows");
                                System.Drawing.Rectangle? outline;
                                Tests.ModeCheck(Selection.RangeAnchor(c,geometry,out anchor,out outline) && anchor.HasValue && outline.HasValue,
                                    "real UIA bounds intersect reverse gesture");
                                var work=System.Windows.Forms.Screen.FromPoint(c.End).WorkingArea;
                                var card=new System.Drawing.Size(366,148);
                                var placed=UI.BesideText(c.End,card,work,6,outline);
                                var shown=new System.Drawing.Rectangle(placed,card);
                                Tests.ModeCheck(work.Contains(shown) && !shown.IntersectsWith(outline.Value),
                                    "place a popup clear of every selected WebView2 line");
                                var away=new Candidate {Start=new System.Drawing.Point(-10000,-10000),End=new System.Drawing.Point(-9700,-9900)};
                                Tests.ModeCheck(!Selection.RangeAnchor(away,geometry,out anchor),"reject unrelated UIA geometry");
                            }
                            var raw=c.BrowserDrag?ranges[0].GetText(256):null;
                            var hit=Selection.ReadRange(ranges[0],c,new Hit(State.Found));
                            if(raw!=null && hit.Kind==State.Found)
                                Console.WriteLine("Fixture characters UIA={0} after={1} expected={2}",raw.Trim().Length,hit.Text.Trim().Length,expected.Length);
                            if(hit.Kind==State.Found) return System.Text.RegularExpressions.Regex.Replace(hit.Text,@"\s+"," ").Trim();
                        }
                    }
                    return null;
                });
            }
            Console.WriteLine("Fixture text length={0}",(selected??"").Length);
            Tests.ModeCheck(selected==expected,"isolated child selected text, no system input or clipboard");
            prefs=new Options {CopyFallback=false,Remember=false};
            Catalog.Root=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources");
            view.Window.ShowActivated=false;view.Window.Show();
            Begin(null,selected,TranslationMode.Literal);await WaitTier();
            Tests.ModeCheck(view.Window.IsVisible && view.Translation.Text.Contains(expected=="Hello!"?"你好":"贝林妥欧单抗") && fake.calls==0,"isolated CPU translation of exact fixture");
            Cancel();LocalEngine.Release();Lexicon.Close();
        }
    }
}
