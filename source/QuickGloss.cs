using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using D=System.Drawing;

[assembly: AssemblyTitle("QuickGloss")]
[assembly: AssemblyDescription("Selection, PDF and web translator")]
[assembly: AssemblyVersion("1.20.1.0")]
// Use the installed framework's URI rules. Legacy 4.0 mode unescapes %2F
// inside a path segment and breaks publishers' encoded figure identifiers.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace QuickGloss
{
    internal static class Program {
        [STAThread]
        public static int Main(string[] args) {
            if(args.Length==1 && args[0]=="--render-pdf") return PdfPreview.Run();
            if(args.Length==2 && args[0]=="--after-update" && !UpdateInstall.WaitForPrevious(args[1])) return 1;
            QuickGlossApp.Launch();
            return 0;
        }
    }
    internal sealed partial class QuickGlossApp : Application
    {
        internal static void Launch()
        {
            ReaderLibraries.Register();
            bool first, selectionAvailable;
            using (var mutex = new Mutex(true, @"Local\QuickGloss_Reader_116_8F7F10A1", out first))
            using (var bring = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\QuickGloss_Reader_116_Show_8F7F10A1"))
            using (var selection = new Mutex(true, @"Local\QuickGloss_8F7F10A1", out selectionAvailable))
            {
                if (!first) { bring.Set(); return; }
                try {
                    TranslationClient.ConfigureTransport();
                    Forms.Application.EnableVisualStyles();
                    var app = new QuickGlossApp { readerOnly=!selectionAvailable };
                    var watcher = ThreadPool.RegisterWaitForSingleObject(bring,delegate {
                        app.Dispatcher.BeginInvoke(new Action(app.Configure));
                    }, null, Timeout.Infinite, false);
                    app.Run(); watcher.Unregister(null);
                } catch (Exception) {
                    MessageBox.Show("QuickGloss could not start or stopped unexpectedly. Check that .NET Framework 4.8 is installed and restart QuickGloss.", "QuickGloss");
                }
            }
        }
        readonly TranslationClient api;
        readonly bool selfTest;
        readonly Recent recent = new Recent();
        readonly DispatcherTimer hide = new DispatcherTimer();
        readonly DispatcherTimer expire = new DispatcherTimer();
        readonly DispatcherTimer active = new DispatcherTimer();
        Forms.NotifyIcon tray;
        Forms.ToolStripMenuItem pause;
        Listener listener;
        bool pdfCopyListener;
        int copyEvent;
        IntPtr badgeHandle, pdfSource;
        Options prefs = new Options();
        Badge badge;
        ResultView view;
        Preferences settings;
        DocumentReader reader;
        bool readerOnly;
        Candidate candidate;
        CancellationTokenSource pending;
        bool preview, quitting, paused;
        int revision, lastPointer;
        D.Point anchor;
        string source;
        TranslationMode currentMode;
        internal QuickGlossApp() : this(new TranslationClient()) { selfTest=false; }
        internal QuickGlossApp(TranslationClient client) {
            api=client; selfTest=true;
            UI.LoadStyles(this);
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            hide.Tick += delegate {
                if (!badge.Window.IsMouseOver && !view.Window.IsMouseOver && !view.Window.IsActive) Cancel();
            };
            active.Interval=TimeSpan.FromMilliseconds(150);
            active.Tick += delegate {
                if (!badge.Window.IsVisible || candidate==null || candidate.Valid) return;
                // Let an in-progress click finish if Windows temporarily activates the badge.
                if (candidate.PdfPage && Native.GetForegroundWindow()==badgeHandle) return;
                Cancel();
            };
            expire.Interval=TimeSpan.FromSeconds(30); expire.Tick += delegate { recent.Prune(); };
        }
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (selfTest) return;
            InitViews();
            string error=null;
            try { prefs=Options.Read(Options.Location); }
            catch { error="无法读取设置，请重新输入密钥。"; }
            // Older releases own the global listener until the user exits them.
            if (readerOnly) {
                Configure();
                settings.Note(error ?? "旧版运行中。退出旧版并重启后可全局划词。");
                return;
            }
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("设置…",null,delegate { Configure(); });
            pause=new Forms.ToolStripMenuItem("暂停翻译");
            pause.Click += delegate {
                if (!paused) { Stop(); paused=true; } else { if (!Start()) return; paused=false; }
                if(reader!=null) reader.SetOptions(prefs,paused);
                UpdateTray();
            };
            menu.Items.Add(pause);
            menu.Items.Add("清空翻译缓存",null,delegate {
                recent.Clear(); Cancel();
                if(reader!=null) reader.ClearTranslationCache();
            });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出 QuickGloss",null,delegate { Quit(); });
            tray = new Forms.NotifyIcon { Icon=D.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                ContextMenuStrip=menu, Text="QuickGloss", Visible=true };
            tray.MouseClick += (s,x) => { if (x.Button==Forms.MouseButtons.Left) Configure(); };
            if (prefs.Key.Length==0 || !Start()) {
                Configure(); if (error!=null) settings.Note(error);
            } else if(e.Args.Length==2 && e.Args[0]=="--after-update") {
                tray.ShowBalloonTip(3200,"QuickGloss","已更新至 v"+Releases.Current.ToString(3)+"，划词翻译已启用",Forms.ToolTipIcon.Info);
            } else { Ready(); }
            UpdateTray();
        }
        internal void InitViews()
        {
            badge=new Badge(); view=new ResultView();
            badge.Activated=Activate;
            badgeHandle=new System.Windows.Interop.WindowInteropHelper(badge.Window).Handle;
            System.Windows.Interop.HwndSource.FromHwnd(badgeHandle).AddHook(PdfCopyMessage);
            view.OpenSettings=Configure; view.Dismiss=Cancel;
            view.ModeChanged=SwitchMode;
            view.Submit=delegate(string text) {
                if (String.IsNullOrWhiteSpace(text) || pending!=null) return;
                view.ResetManual(); Begin(null,text,prefs.DefaultMode);
            };
            view.Retry=delegate {
                if (String.IsNullOrEmpty(source) || pending!=null) return;
                // Retry in the same popup, preserving the user's placement.
                Begin(null,source,currentMode);
            };
        }
        void WatchPdfCopies(bool enable) {
            if (enable==pdfCopyListener || badgeHandle==IntPtr.Zero) return;
            if (!enable) {
                Selection.RemoveClipboardFormatListener(badgeHandle);
                pdfCopyListener=false;
            } else pdfCopyListener=Selection.AddClipboardFormatListener(badgeHandle);
        }
        IntPtr PdfCopyMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled) {
            if (msg==0x031D && pdfCopyListener && prefs.CopyFallback && !paused && !preview &&
                !quitting && pending==null && !view.Window.IsVisible) {
                IntPtr root=Native.GetForegroundWindow();
                if (Native.IsActive(root) && (Acrobat.FrameClass(Native.Class(root)) ||
                    Acrobat.PageClass(Native.Class(Native.FocusOf(root)))) && Acrobat.ReaderWindow(root))
                    CheckPdfCopy(root,++copyEvent,revision);
            }
            return IntPtr.Zero;
        }
        async void CheckPdfCopy(IntPtr root,int serial,int request) {
            try {
                // The Acrobat broker can still be publishing formats at the first
                // notification. Never read clipboard data in the notification handler.
                foreach (int delay in new[]{35,75,140}) {
                    await Task.Delay(delay);
                    if (serial!=copyEvent || request!=revision || !pdfCopyListener || paused || quitting ||
                        !Native.IsActive(root) || pending!=null || preview || view.Window.IsVisible) return;
                    var pdf=Selection.PdfCopyCandidate(root);
                    if (pdf==null) continue;
                    int side=candidate!=null && candidate.PdfPage && candidate.Reverse?-1:1;
                    Cancel(); candidate=pdf; anchor=pdf.End;
                    badge.Show(anchor,side); AutoHide(9); active.Start();
                    return;
                }
            } catch { }
        }
        bool Start()
        {
            if (listener!=null) return true;
            try { listener=new Listener(Cancel,OnCandidate,OnScroll,ForegroundChanged); expire.Start(); WatchPdfCopies(prefs.CopyFallback); return true; }
            catch {
                if (settings!=null) settings.Note("无法启用划词，请重启 QuickGloss。");
                else MessageBox.Show("Couldn’t start the selection listener. Try restarting QuickGloss.", "QuickGloss");
                return false;
            }
        }
        void Stop() {
            WatchPdfCopies(false);
            if (listener!=null) { listener.Dispose(); listener=null; }
            Cancel(); recent.Clear(); expire.Stop();
        }
        void UpdateTray() {
            pause.Enabled=prefs.Key.Length>0;
            pause.Text=paused?"恢复翻译":"暂停翻译";
            tray.Text=paused?"QuickGloss  •  已暂停":prefs.Key.Length==0?"QuickGloss  •  设置":
                prefs.Direction==0?"QuickGloss  •  English ⇄ 简体中文":prefs.Direction==1?"QuickGloss  •  简体中文":"QuickGloss  •  English";
        }
        void Ready() {
            tray.ShowBalloonTip(3200,"QuickGloss","划词翻译已启用",Forms.ToolTipIcon.Info);
        }
        internal void ConnectReader(DocumentReader document) {
            document.TranslateSelection=(text,point)=>{
                if(quitting || paused) return;
                Cancel();
                anchor=point;
                view.Show(anchor);
                Begin(null,text,prefs.DefaultMode);
            };
            document.Window.PreviewMouseDown+=delegate { if(view.Window.IsVisible || badge.Window.IsVisible) Cancel(); };
            document.Window.Closed+=delegate { Cancel(); };
        }
        void OpenReader() {
            if(quitting) return;
            Cancel();
            if(reader==null) {
                reader=new DocumentReader(api,prefs,paused,Configure);
                ConnectReader(reader);
                reader.Window.Closed+=delegate {
                    reader=null;
                    if(settings==null && (readerOnly || prefs.Key.Length==0)) Quit();
                };
            }
            reader.Show();
        }
        void Configure() {
            if (quitting) return;
            Cancel();
            if (settings==null) {
                settings=new Preferences(prefs,api);
                ((System.Windows.Controls.Button)settings.Window.FindName("OpenReader")).Click+=delegate { OpenReader(); };
                settings.Preview=ShowPreview;
                settings.ReaderOpen=()=>reader!=null;
                settings.Restart=Quit;
                settings.Commit=delegate(Options o) {
                    bool remove=o.Key.Length==0;
                    bool wasStopped=listener==null;
                    if (!readerOnly && !remove && !Start()) return false;
                    try {
                        o.Save(Options.Location);
                    } catch {
                        if (wasStopped) Stop();
                        settings.Note("无法在 LocalAppData 中保存设置。"); return false;
                    }
                    Cancel(); recent.Clear(); prefs=o; paused=false;
                    if(reader!=null) reader.SetOptions(prefs,paused);
                    if(readerOnly) {
                        if(reader==null && !remove) OpenReader();
                        return true;
                    }
                    if (remove) Stop(); else { WatchPdfCopies(prefs.CopyFallback); Ready(); }
                    UpdateTray(); return true;
                };
                settings.Closed=delegate {
                    settings=null;
                    if (preview) Cancel();
                    if (reader==null && (readerOnly || prefs.Key.Length==0)) Quit();
                };
            }
            settings.Show();
        }
        void Quit() {
            if (quitting) return;
            quitting=true; Stop();
            if (tray!=null) { tray.Visible=false; tray.Dispose(); tray=null; }
            Shutdown();
        }
        protected override void OnExit(ExitEventArgs e) {
            Stop(); if (tray!=null) tray.Dispose(); base.OnExit(e);
        }
        void AutoHide(int seconds) { hide.Stop(); hide.Interval=TimeSpan.FromSeconds(seconds); hide.Start(); }
        void OnScroll() {
            // Scrolling invalidates the not-yet-clicked icon only. Leave streamed and finished text alone.
            if (!view.Window.IsVisible && pending==null) Cancel();
        }
        void ForegroundChanged() {
            // Hiding a focused badge raises another foreground event for the PDF.
            // This is the same document returning, not a switch to another app.
            IntPtr pdf=candidate!=null && candidate.PdfPage?candidate.Window:pdfSource;
            if (pdf!=IntPtr.Zero && Acrobat.KeepFocus(pdf,badgeHandle,Native.GetForegroundWindow())) return;
            Cancel();
        }
        void Cancel() {
            pdfSource=IntPtr.Zero;
            revision++;
            hide.Stop(); active.Stop();
            if (pending!=null) { pending.Cancel(); pending=null; }
            if (badge!=null) badge.Hide();
            if (view!=null) view.Hide();
            preview=false; candidate=null; source=null;
        }
        internal void ShowPreview(D.Point p,TranslationMode mode) {
            Cancel(); preview=true; currentMode=mode; anchor=p;
            view.Show(p); view.SetMode(mode); view.SetSource(TextRules.Sample);
            view.SetText("Offline preview",TextRules.SampleTranslation(mode),true,false);
            AutoHide(12);
        }
        async void OnCandidate(Candidate c) {
            // Ignore delayed accessibility echoes of the drag that just showed an icon.
            if (c.Keyboard && candidate!=null && candidate.CopiedPdf.HasValue && candidate.Valid) return;
            if (c.Keyboard && candidate!=null && unchecked((uint)(Environment.TickCount-lastPointer))<750 && lastPointer!=0) return;
            if (!c.Keyboard) lastPointer=Environment.TickCount;
            if (quitting || paused || preview || (c.Keyboard && (pending!=null || view.Window.IsVisible))) return;
            Cancel();
            int id=revision;
            try {
                await Task.Delay(c.Keyboard?75:16);
                if (id!=revision || Native.Down(1) || !c.Valid) return;
                c.Focus=Native.FocusOf(c.Window);
                if (Native.PasswordEdit(c.Focus)) return;
                if (!c.Keyboard && !Acrobat.Check(c)) return;
                if (!c.Adobe) c.CheckBrowser();
                var result=await Selection.Look(c,false,c.Keyboard?480:c.PdfPage?95:150);
                if (id!=revision || !c.Valid || Native.Down(1)) return;
                if (c.Browser && c.WideDrag && result.Kind!=State.Found && result.Kind!=State.Protected &&
                    (!prefs.CopyFallback || !Selection.MayFallback(c,result.Kind))) {
                    await Task.Delay(55);
                    if (id!=revision || !c.Valid || Native.Down(1)) return;
                    result=await Selection.Look(c,false,330);
                }
                if (id!=revision || !c.Valid || Native.Down(1)) return;
                if (result.Kind==State.Found) {
                    if (c.Keyboard && !result.Position.HasValue) return;
                } else if (!prefs.CopyFallback || !Selection.MayFallback(c,result.Kind)) return;
                c.Probe=result;
                anchor=c.Keyboard?result.Position.Value:c.End;
                candidate=c;
                badge.Show(anchor,c.PdfPage?(c.Reverse?-1:1):0); AutoHide(9); active.Start();
            } catch { if (id==revision) Cancel(); }
        }
        void Activate() {
            if (!badge.Window.IsVisible) return;
            active.Stop(); hide.Stop();
            Candidate c=candidate;
            if (c!=null && c.PdfPage) pdfSource=c.Window;
            badge.Hide();
            candidate=null;
            if (c==null || (!c.PdfPage && !c.Valid)) { Cancel(); return; }
            Begin(c,null,prefs.DefaultMode);
        }
        void SwitchMode(TranslationMode mode) {
            if (mode==currentMode) return;
            if (preview) {
                currentMode=mode;
                view.SetText("Offline preview",TextRules.SampleTranslation(mode),true,false);
                return;
            }
            if (String.IsNullOrEmpty(source)) return;
            // Keep the same validated source and window position, even in a PDF.
            // Invalidate queued progress before cancelling a slow stream.
            var previous=pending;
            if (previous!=null) { revision++; pending=null; previous.Cancel(); }
            Begin(null,source,mode);
        }
        async void Begin(Candidate c, string known,TranslationMode mode) {
            currentMode=mode;
            var elapsed=Stopwatch.StartNew();
            int id=++revision;
            var stop=new CancellationTokenSource();
            pending=stop;
            stop.CancelAfter(TimeSpan.FromSeconds(35));
            bool loaded=false;
            try {
                string text=known;
                if (c!=null) {
                    if (c.PdfPage) {
                        // Wait for the non-activating icon to leave the input queue.
                        // Do not send a copy command to a different window.
                        for(int n=0; n<12 && !c.Valid; n++) {
                            IntPtr fg=Native.GetForegroundWindow();
                            if (fg!=IntPtr.Zero && fg!=badgeHandle && fg!=c.Window) break;
                            await Task.Delay(12,stop.Token);
                            if (id!=revision) return;
                        }
                        if (!Native.IsActive(c.Window)) { Cancel(); return; }
                        view.Show(anchor);
                        if (!c.Valid) { view.Manual(true); return; }
                    }
                    // Non-PDF apps still probe before placing any window over the text.
                    var result=c.CopiedPdf.HasValue ? new Hit(State.Unsupported) :
                        c.PdfPage && !c.Confirmed && prefs.CopyFallback ? c.Probe :
                        await Selection.Look(c,true,c.Confirmed?320:210);
                    if (id!=revision) return;
                    if (!c.Valid || result.Kind==State.Protected) throw new Problem("未获取选区，请重新划词。");
                    if (result.Kind==State.Oversize) throw new Problem(TextRules.TooLong);
                    if (c.CopiedPdf.HasValue) text=await Selection.FromPdfCopy(c,stop.Token);
                    else if (result.Kind==State.Found) text=result.Text;
                    else if (prefs.CopyFallback && Selection.MayFallback(c,result.Kind))
                        text=await Selection.Copy(c,stop.Token);
                    if (id!=revision) return;
                    if (!c.Valid || String.IsNullOrWhiteSpace(text)) {
                        if (!view.Window.IsVisible) view.Show(anchor);
                        view.Manual(c.Adobe);
                        return;
                    }
                    if (!view.Window.IsVisible) view.Show(anchor);
                }
                source=TextRules.Validate(text,prefs);
                loaded=true;
                view.SetMode(mode);
                view.SetSource(source);
                string cached=recent.Get(source,mode);
                if (cached!=null) { view.SetText("QuickGloss  ·  Cached",cached,true,false); return; }
                view.SetText("Translating…","",false,false);
                string content=source;
                Options options=prefs;
                long first=-1;
                string last=null;
                var watch=Stopwatch.StartNew();
                Action<string> progress = part => {
                    if (first<0 && !String.IsNullOrEmpty(part)) first=elapsed.ElapsedMilliseconds;
                    if (last!=null && watch.ElapsedMilliseconds<18) return;
                    last=part; watch.Restart();
                    Dispatcher.BeginInvoke(new Action(delegate {
                        if (revision==id && pending==stop)
                            view.SetText("Translating…",part,false,false);
                    }));
                };
                string resultText=await Task.Run(() => api.Translate(options,content,mode,progress,stop.Token));
                if (id!=revision) return;
                stop.Token.ThrowIfCancellationRequested();
                recent.Add(content,resultText,mode);
                string speed=first<0?"":"  ·  "+(first/1000.0).ToString("0.00")+" s";
                view.SetText("QuickGloss"+speed,resultText,true,false);
                view.Status.ToolTip="首字响应时间  ·  "+options.Name+"  ·  "+options.Model;
            } catch (Exception ex) {
                if (id!=revision) return;
                string reason=stop.IsCancellationRequested?"翻译超时，请重试。":
                    ex is Problem ? ex.Message :
                    ex is HttpRequestException || ex is IOException || ex is WebException ?
                    TranslationClient.Describe(ex) : "翻译未完成，请重试。";
                if (!view.Window.IsVisible) view.Show(anchor);
                view.SetText("Couldn’t translate",reason,false,loaded);
            } finally {
                if (pending==stop) pending=null;
                stop.Dispose();
                // Close results on dismissal, a new selection or switching apps.
            }
        }
    }
}

