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
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyInformationalVersion("2.0.0-beta3")]
// Use the installed framework's URI rules. Legacy 4.0 mode unescapes %2F
// inside a path segment and breaks publishers' encoded figure identifiers.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace QuickGloss
{
    internal static class Program {
        [STAThread]
        public static int Main(string[] args) {
            if(args.Length==2 && args[0]=="--cpu-worker") return LocalEngine.Worker(args[1]);
            if(args.Length==1 && args[0]=="--render-pdf") return PdfPreview.Run();
            if(args.Length==2 && args[0]=="--after-update" && !UpdateInstall.WaitForPrevious(args[1])) return 1;
            QuickGlossApp.Launch(args);
            return 0;
        }
    }
    internal static class LoginShortcut {
        // An update can be extracted into a different directory. Repair only
        // entries written by QuickGloss, and only when preferences are saved.
        internal static string Plan(object value,bool previous,bool enabled,string exe) {
            if(value==null && previous==enabled) return null;
            if(value!=null) {
                var command=value as string;
                if(command==null || command.Length<6 || command[0]!='"' || command[command.Length-1]!='"')
                    throw new IOException("Unknown startup entry");
                var path=command.Substring(1,command.Length-2);
                if(!Char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
                    path.IndexOfAny(Path.GetInvalidPathChars())>=0 ||
                    !String.Equals(Path.GetFileName(path),"QuickGloss.exe",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Unknown startup application");
            }
            return enabled?"\""+exe+"\"":null;
        }
        internal static void Save(bool previous,bool enabled) {
            if(!previous && !enabled) return;
            using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) {
                var value=key.GetValue("QuickGloss",null,Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
                string command=Plan(value,previous,enabled,Assembly.GetExecutingAssembly().Location);
                if(Equals(value,command)) return;
                if(command==null) key.DeleteValue("QuickGloss",false);
                else key.SetValue("QuickGloss",command);
            }
        }
    }
    internal sealed partial class QuickGlossApp : Application
    {
        internal static void Launch(string[] args)
        {
            ReaderLibraries.Register();
            bool first, selectionAvailable;
            using (var mutex = new Mutex(true, @"Local\QuickGloss_Reader_116_8F7F10A1", out first))
            using (var bring = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\QuickGloss_Reader_116_Show_8F7F10A1"))
            using (var selection = new Mutex(true, @"Local\QuickGloss_8F7F10A1", out selectionAvailable))
            {
                if (!first) {
                    string file=PdfShell.Request(args);
                    if(file==null) bring.Set();
                    else using(var sender=new PdfShell()) {
                        if(!sender.Send(file)) Panels.StartupError("无法连接文档窗口，请从托盘打开文档翻译并拖入 PDF。");
                    }
                    return;
                }
                try {
                    TranslationClient.ConfigureTransport();
                    Forms.Application.EnableVisualStyles();
                    var app = new QuickGlossApp { readerOnly=!selectionAvailable };
                    var watcher = ThreadPool.RegisterWaitForSingleObject(bring,delegate {
                        app.Dispatcher.BeginInvoke(new Action(app.Configure));
                    }, null, Timeout.Infinite, false);
                    app.Run(); watcher.Unregister(null);
                } catch (Exception) {
                    Panels.StartupError("QuickGloss 未能正常运行。请确认已安装 .NET Framework 4.8，然后重启 QuickGloss。");
                }
            }
        }
        readonly TranslationClient api;
        readonly bool selfTest;
        readonly BrowserSession readerLogin=new BrowserSession();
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
        Tier? temporaryTier;
        bool explain;
        string lastValid;
        string context="",documentId="";
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr h,int id);
        void SetupShortcut() {
            UnregisterHotKey(badgeHandle,1301);
            if(!String.IsNullOrEmpty(prefs.Local.Shortcut) && !RegisterHotKey(badgeHandle,1301,0x4003,0x51))
                tray.ShowBalloonTip(2000,"QuickGloss","Ctrl + Alt + Q 已被占用。",Forms.ToolTipIcon.Warning);
        }
        internal QuickGlossApp() : this(new TranslationClient()) { selfTest=false; }
        // Avoid initializing a heavyweight WPF graphics context for two small tray surfaces.
        // This affects WPF composition only. Inference backends are independent of this setting.
        internal static void ReaderRendering(bool reading) {
            System.Windows.Media.RenderOptions.ProcessRenderMode=reading?
                System.Windows.Interop.RenderMode.Default:System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        internal QuickGlossApp(TranslationClient client) {
            ReaderRendering(false);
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
                if (Native.GetForegroundWindow()==badgeHandle) return;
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
            try { prefs=Options.FirstRead(Options.Location); }
            catch { error="无法读取或导入设置，旧版设置已保留。请核对 Windows 账户和用户目录权限。"; }
            recent.Configure(prefs.Local.SelectionCacheMinutes);
            StartPriceUpdates();
            PlanAccess.Recovered+=SubscriptionReady;
            pdfShell=new PdfShell();
            pdfShell.Listen(file=>Dispatcher.BeginInvoke(new Action(()=>OpenDocuments(file))));
            string shellFile=PdfShell.Request(e.Args);
            if(shellFile!=null) Dispatcher.BeginInvoke(new Action(()=>OpenDocuments(shellFile)));
            // Older releases own the global listener until the user exits them.
            if (readerOnly) {
                Configure();
                settings.Note(error ?? "旧版运行中。退出旧版并重启后可全局划词。");
                return;
            }
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("设置…",null,delegate { Configure(); });
            menu.Items.Add("文档翻译…",null,delegate {OpenDocuments();});
            menu.Items.Add("对照阅读…",null,delegate {OpenReader();});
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
            Task.Run((Action)Lexicon.Warm);
            Task.Run((Action)DocumentWorkspace.Recover);
            SetupShortcut();

            if (!prefs.Ready || !Start() || !File.Exists(Options.Location) || (!prefs.Cloud && !Catalog.Ready(prefs.Local.Active))) {
                Configure(); if (error!=null) settings.Note(error);
                else if(!prefs.Cloud && !Catalog.Ready(prefs.Local.Active)) settings.Note("请在组件管理中补全离线资源，或解压完整离线包。");
            } else if(prefs.Migrated) {
                tray.ShowBalloonTip(4200,"QuickGloss","已启用极速离线翻译。已保留云端配置，可随时切换。",Forms.ToolTipIcon.Info);
            } else if(e.Args.Length==2 && e.Args[0]=="--after-update") {
                tray.ShowBalloonTip(3200,"QuickGloss","已更新至 v"+Releases.Label+"，划词翻译已启用",Forms.ToolTipIcon.Info);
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
            view.Pick=SwitchTier;
            view.PickModel=pick=>PickModel(pick);
            view.RememberModel=pick=>{
                choosingModel=true;
                try {if(Pin(view.Window,Scene.Selection,pick)) view.Status.Text="已设为划词默认模型";}
                finally {choosingModel=false;}
            };
            view.ReturnWord=delegate {
                if(!view.HasWord || String.IsNullOrEmpty(source)) return;
                ++revision;
                var old=pending;pending=null;
                if(old!=null) old.Cancel();
                explain=false;
                lastValid=view.RestoreWord();
            };
            view.Explain=delegate {
                if(String.IsNullOrEmpty(source)) return;
                if((temporaryTier??prefs.Local.Tier)==Tier.Cloud && context.Length>0 &&
                   !Panels.Confirm(view.Window,"将以下上下文发送至 "+SelectionProfile().Name+"？\n\n"+context,"结合原句释义","确认发送")) return;
                if(pending!=null) return;
                explain=true; Begin(null,source,currentMode);
            };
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
            if(msg==0x0312 && wp.ToInt32()==1301) {handled=true;Configure();return IntPtr.Zero;}
            if (msg==0x031D && pdfCopyListener && prefs.CopyFallback && !paused && !preview &&
                !quitting && pending==null && !view.Window.IsVisible) {
                IntPtr root=Native.GetForegroundWindow();
#if QUICKGLOSS_FIELD
                if (!FieldPdfCopyAllowed(root)) return IntPtr.Zero;
#endif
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
                    int side=pdf.InheritPdfGeometry(candidate);
                    Cancel(); candidate=pdf; anchor=pdf.End;
                    badge.Show(anchor,side,pdf.SelectionBounds,true); AutoHide(9); active.Start();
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
                else Panels.Tell(null,"无法启用划词，请重启 QuickGloss。");
                return false;
            }
        }
        void Stop() {
            WatchPdfCopies(false);
            if (listener!=null) { listener.Dispose(); listener=null; }
            Cancel(); recent.Clear(); expire.Stop();
        }
        void UpdateTray() {
            pause.Enabled=prefs.Ready;
            pause.Text=paused?"恢复翻译":"暂停翻译";
            tray.Text=paused?"QuickGloss  •  已暂停":!prefs.Ready?"QuickGloss  •  设置":
                prefs.Direction==0?"QuickGloss  •  English ⇄ 简体中文":prefs.Direction==1?"QuickGloss  •  简体中文":"QuickGloss  •  English";
        }
        void Ready() {
            tray.ShowBalloonTip(3200,"QuickGloss","划词翻译已启用",Forms.ToolTipIcon.Info);
        }
        internal void ConnectReader(DocumentReader document) {
            document.ConfigureSelection=Configure;
            document.TranslateSelection=(text,point)=>{
                if(quitting || paused) return;
                Cancel();
                context=document.SelectedContext??"";documentId=document.CurrentId;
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
                ReaderRendering(true);
                try {
                    reader=new DocumentReader(api,prefs,paused,()=>ConfigureScene(Scene.Reading),session:readerLogin);
                    reader.RememberModel=pick=>Pin(reader.Window,Scene.Reading,pick);
                }
                catch {ReaderRendering(false);throw;}
                ConnectReader(reader);
                reader.Window.Closed+=delegate {
                    reader=null;
                    ReaderRendering(false);
                    if(settings==null && documents==null && (readerOnly || !prefs.Ready)) Quit();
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
                ((System.Windows.Controls.Button)settings.Window.FindName("OpenDocuments")).Click+=delegate {OpenDocuments();};
                settings.Preview=ShowPreview;
                settings.ReaderOpen=()=>reader!=null || (documents!=null && documents.Running);
                settings.Restart=Quit;
                settings.Commit=o=>SavePreferences(o,settings.Window,false);
                settings.Closed=delegate {
                    settings=null;
                    if (preview) Cancel();
                    if (reader==null && documents==null && (readerOnly || !prefs.Ready)) Quit();
                };
            }
            settings.Show();
        }

        bool SavePreferences(Options o,Window owner,bool fromBasic) {
            bool remove=!o.Ready;
            bool wasStopped=listener==null;
            if(!fromBasic && !readerOnly && !remove && !Start()) return false;
            bool menuChanged=o.Local.PdfMenu!=prefs.Local.PdfMenu;
            if(menuChanged || o.Local.PdfMenu) try {PdfShell.Register(o.Local.PdfMenu);}
            catch {
                if(!fromBasic && wasStopped) Stop();
                throw new Problem("无法更改 PDF 右键菜单。请检查当前用户的注册表权限。");
            }
            try {o.Save(Options.Location);}
            catch {
                if(menuChanged) try {PdfShell.Register(prefs.Local.PdfMenu);} catch {}
                if(!fromBasic && wasStopped) Stop();
                throw new Problem("无法在 LocalAppData 中保存设置。");
            }
            try { LoginShortcut.Save(prefs.Local.AutoStart,o.Local.AutoStart); }
            catch {
                const string message="设置已保存，无法更改 Windows 登录启动项。请检查同名项目或注册表权限。";
                if(tray==null) Panels.Tell(owner,message);
                else tray.ShowBalloonTip(3200,"QuickGloss",message,Forms.ToolTipIcon.Warning);
            }
            Cancel();
            if(prefs.Key!=o.Key || prefs.Service!=o.Service || prefs.PlanId!=o.PlanId) recent.Clear(Tier.Cloud);
            if(o.Local.Private && !prefs.Local.Private) recent.Clear();
            // The user can turn on privacy mode while the reader is closed.
            if(o.Local.Private) readerLogin.End();
            recent.Configure(o.Local.SelectionCacheMinutes);
            bool readerChanged=!prefs.Choice(Scene.Reading).Same(o.Choice(Scene.Reading)) || (!fromBasic && paused);
            bool shortcutChanged=prefs.Local.Shortcut!=o.Local.Shortcut;
            prefs=o;
            if(!fromBasic) paused=false;
            if(!selfTest) CheckPrices();
            if(documents!=null) documents.SetTiers();
            if(!readerOnly && (shortcutChanged || !fromBasic)) SetupShortcut();
            if(!BabelRuntime.Busy && reader==null) LocalEngine.Release();
            if(reader!=null) reader.UpdateDefaults(prefs,readerChanged,paused);
            if(fromBasic) {
                if(settings!=null) settings.SyncBasic(o);
                return true;
            }
            if(readerOnly) {
                if(reader==null && !remove) OpenReader();
                return true;
            }
            if(remove) Stop();
            else {
                WatchPdfCopies(prefs.CopyFallback);
                if(wasStopped) Ready();
            }
            UpdateTray();return true;
        }
        void Quit() {
            if (quitting) return;
            quitting=true; Stop();
            if(documents!=null) documents.Shutdown();
            if(pdfShell!=null) pdfShell.Dispose();
            if (tray!=null) { tray.Visible=false; tray.Dispose(); tray=null; }
            Shutdown();
        }
        protected override void OnExit(ExitEventArgs e) {
            readerLogin.End();
            PlanAccess.Recovered-=SubscriptionReady;
            priceTimer.Stop();
            if(documents!=null) documents.Shutdown();
            if(pdfShell!=null) pdfShell.Dispose();
            UnregisterHotKey(badgeHandle,1301);Stop(); Transfer.StopAll(); LocalEngine.Release(); if (tray!=null) tray.Dispose(); base.OnExit(e);
        }
        void AutoHide(int seconds) { hide.Stop(); hide.Interval=TimeSpan.FromSeconds(seconds); hide.Start(); }
        void OnScroll() {
            // Scrolling invalidates the not-yet-clicked icon only. Leave streamed and finished text alone.
            if (!view.Window.IsVisible && pending==null) Cancel();
        }
        void ForegroundChanged() {
            if(choosingModel) return;
            // Hiding a focused badge raises another foreground event for the PDF.
            // This is the same document returning, not a switch to another app.
            IntPtr pdf=candidate!=null && candidate.PdfPage?candidate.Window:pdfSource;
            if (candidate!=null && Native.GetForegroundWindow()==badgeHandle) return;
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
            temporaryModel=null;temporaryTier=null;lastValid=null;explain=false;context=documentId="";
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
                await Task.Delay(c.Keyboard?45:16);
                if (id!=revision || Native.Down(1) || !c.Valid) return;
                c.Focus=Native.FocusOf(c.Window);
                if (Native.PasswordEdit(c.Focus)) return;
                if (!c.Keyboard && !Acrobat.Check(c)) return;
                if (!c.Adobe) c.CheckBrowser();
                c.WordPane=c.InWordPane();
                if(c.LineClick && !c.WordPane) return;
                // A cold Word accessibility provider can need more than
                // 150 ms. A ready selection still completes immediately.
                var result=await Selection.Look(c,false,c.Keyboard?480:c.PdfPage?95:c.WordPane?400:150);
                if (id!=revision || !c.Valid || Native.Down(1)) return;
                bool wordGesture=c.WordPane && (c.WideDrag || c.Multiple);
                if (!c.PdfPage && (wordGesture || (c.Browser || c.IBeam) && c.WideDrag) &&
                    (result.Kind==State.Unsupported || result.Kind==State.Empty) &&
                    (wordGesture || !prefs.CopyFallback || !Selection.MayFallback(c,result.Kind))) {
                    await Task.Delay(55);
                    if (id!=revision || !c.Valid || Native.Down(1)) return;
                    result=await Selection.Look(c,false,330);
                }
                if (id!=revision || !c.Valid || Native.Down(1)) return;
                if (c.LineClick && (result.Kind!=State.Found || !result.Bounds.HasValue)) return;
                if (result.Kind==State.Found) {
                    if (c.Keyboard && !result.Position.HasValue) return;
                } else if (!prefs.CopyFallback || !Selection.MayFallback(c,result.Kind)) return;
                c.Probe=result;
                anchor=c.Keyboard?result.Position.Value:c.End;
                candidate=c;
                bool word=!c.Keyboard && !c.PdfPage && result.Bounds.HasValue &&
                    (Native.Class(c.Window)=="OpusApp" || Native.Class(c.Focus)=="_WwG");
                var badgePoint=anchor;
                int side=c.PdfPage || word?(c.Reverse?-1:1):0;
                if(word) {
                    // Word displays a floating formatting toolbar just above
                    // the pointer. Keep the badge alongside the selected word.
                    var box=result.Bounds.Value;
                    if(c.WordPane && anchor.X<box.Left) {
                        side=-1;
                    } else if(c.Multiple || c.Start==c.End) {
                        side=anchor.X-box.Left<box.Right-anchor.X?-1:1;
                        badgePoint.X=side<0?box.Left:box.Right;
                    }
                }
                badge.Show(badgePoint,side,c.SelectionBounds,c.PdfPage); AutoHide(9); active.Start();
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
        void SwitchTier(Tier tier) {
            if(String.IsNullOrEmpty(source) || tier==(temporaryTier??prefs.Local.Tier)) return;
            int stamp=revision;
            if(tier!=Tier.Cloud && !Panels.Ensure(view.Window,Catalog.Engine(tier))) return;
            if(tier==Tier.Cloud && !prefs.HasValidKey()) {
                var cloud=prefs.Select(prefs.Snapshot());cloud.FreezeScenes();cloud.Local.Tier=Tier.Cloud;
                var setup=new Preferences(cloud,api,true);
                setup.Window.Owner=view.Window;
                setup.Commit=edited=>{
                    if(!edited.Cloud || !edited.HasValidKey()) return false;
                    // The cloud-only editor remains open after saving. Restore the
                    // global tier on a separate copy, not on its draft.
                    var next=edited.Select(edited.Snapshot());
                    next.Local=prefs.Local.Copy();
                    try {next.Save(Options.Location);} catch {setup.Note("无法保存云端配置。");return false;}
                    prefs=next;recent.Clear(Tier.Cloud);
                    if(reader!=null) reader.UpdateDefaults(prefs,false,paused);
                    if(documents!=null && !documents.Running) documents.SetTiers();
                    if(!selfTest) CheckPrices();
                    return true;
                };
                setup.Window.ShowDialog();
                if(!prefs.HasValidKey()) return;
            }
            if(stamp!=revision || String.IsNullOrEmpty(source)) return;
            PickModel(SelectionProfile().Choice(Scene.Selection).At(tier));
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
        void ReviewTranslation(string content,string output,Options options) {
            if(options.Explain || content.Length<12) return;
            var tip=ReadingLanguage.ReviewPassage(content,output);
            if(tip==null) return;
            view.Status.Text="请核对";view.Status.ToolTip=tip+"\n"+options.Engine;
        }
        async void Begin(Candidate c, string known,TranslationMode mode,bool retranslate=false) {
            if(reader!=null) reader.InterruptAhead();
            currentMode=mode;
            var elapsed=Stopwatch.StartNew();
            int id=++revision;
            var stop=new CancellationTokenSource();
            pending=stop;
            stop.CancelAfter(TimeSpan.FromSeconds((temporaryTier??prefs.Local.Tier)==Tier.Cloud?35:200));
            bool loaded=false;
            Options attempted=null;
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
                        view.Show(anchor,c);
                        if (!c.Valid) { view.Manual(true); return; }
                    }
                    // Non-PDF apps still probe before placing any window over the text.
                    var result=c.CopiedPdf.HasValue ? new Hit(State.Unsupported) :
                        c.PdfPage && !c.Confirmed && prefs.CopyFallback ? c.Probe :
                        await Selection.Look(c,true,c.Confirmed?320:210);
                    if (id!=revision) return;
                    // A browser's UIA tree can be rebuilt between mouse-up and icon click.
                    if(!c.PdfPage && c.Valid && (c.Confirmed || c.Browser) && Selection.Eligible(c,result.Kind)) {
                        await Task.Delay(35,stop.Token);
                        if(id!=revision || !c.Valid) return;
                        result=await Selection.Look(c,true,700);
                        if(id!=revision) return;
                    }
                    if (!c.Valid || result.Kind==State.Protected) throw new Problem("未获取选区，请重新划词。");
                    if (result.Kind==State.Oversize) throw new Problem(TextRules.TooLong);
                    if (c.CopiedPdf.HasValue) text=await Selection.FromPdfCopy(c,stop.Token);
                    else if (result.Kind==State.Found) text=result.Text;
                    else if (prefs.CopyFallback && Selection.MayFallback(c,result.Kind))
                        text=await Selection.Copy(c,stop.Token);
                    if (id!=revision) return;
                    if (!c.Valid || String.IsNullOrWhiteSpace(text)) {
                        if (!view.Window.IsVisible) view.Show(anchor,c);
                        view.Manual(c.Adobe);
                        return;
                    }
                    if (!view.Window.IsVisible) view.Show(anchor,c);
                }
                if(c!=null && c.PdfPage) view.PdfSource(text);
                source=TextRules.Validate(text,prefs);
                loaded=true;
                var options=attempted=SelectionProfile();
                options.Explain=explain && !String.IsNullOrWhiteSpace(context);
                options.ForceEngine=temporaryTier.HasValue || (explain && !options.Explain);
                options.Document=documentId;
                if(explain) options.Context=context;
                string content=source;
                // The two buttons show the suggested rendering. Preserve
                // Auto for tier changes, retries, prompts and cache entries.
                view.SetMode(Language.Style(mode,content));
                bool keepWord=view.HasWord && (explain || options.ForceEngine);
                view.SetSource(source,keepWord);
                if(!explain && !options.ForceEngine) {
                    var card=await Task.Run(()=>Lexicon.Find(options,content),stop.Token);
                    if(id!=revision) return;
                    if(card!=null) {lastValid=card.Primary;view.DisplayTools(options,card,!String.IsNullOrWhiteSpace(context));return;}
                }
                view.DisplayTools(options,null,false,keepWord);
                string cacheKey=options.CacheId+"|"+options.ForceEngine+"\n"+options.Document+"\n"+options.Explain+"\n"+options.Context+"\n"+content;
                string cached=retranslate?null:recent.Get(cacheKey,mode,options.Local.Tier);
                if (cached!=null) { lastValid=cached;view.SetText("QuickGloss  ·  Cached",cached,true,false);ReviewTranslation(content,cached,options);return; }
                view.SetText("Translating…","",false,false);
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
                lastValid=resultText;
                recent.Add(cacheKey,resultText,mode,options.Local.Tier);
                string speed=first<0?"":"  ·  "+(first/1000.0).ToString("0.00")+" s";
                view.SetText("QuickGloss"+speed,resultText,true,false);
                view.Status.ToolTip="首字响应时间  ·  "+options.Engine;
                ReviewTranslation(content,resultText,options);
            } catch (Exception ex) {
                if (id!=revision) return;
                if(loaded && !stop.IsCancellationRequested && PlanAccess.Limited(attempted,ex)) {
                    if(pending==stop) pending=null;
                    view.SetText("订阅已暂停",lastValid??"订阅用量已达上限。请手动选择翻译方式。",lastValid!=null,true);
                    SceneChoice next=null;
                    choosingModel=true;
                    try {next=Panels.OnLimit(view.Window,attempted,Scene.Selection,"本次划词");}
                    catch(Problem problem) {view.Status.ToolTip=problem.Message;}
                    finally {choosingModel=false;}
                    if(next!=null && revision==id) PickModel(next,true);
                    return;
                }
                string reason=stop.IsCancellationRequested?"翻译超时，请重试。":
                    ex is Problem ? ex.Message :
                    ex is HttpRequestException || ex is IOException || ex is WebException ?
                    TranslationClient.Describe(ex) : "翻译未完成，请重试。";
                if (!view.Window.IsVisible) view.Show(anchor,c);
                if(loaded && !String.IsNullOrEmpty(lastValid)) {
                    view.SetText("上次译文",lastValid,true,true);
                    view.Status.ToolTip=reason+"  ·  已保留上次译文";
                } else view.SetText("Couldn’t translate",reason,false,loaded);
            } finally {
                if (pending==stop) pending=null;
                stop.Dispose();
                // Close results on dismissal, a new selection or switching apps.
            }
        }
    }
}

