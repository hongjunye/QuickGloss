using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace QuickGloss {
    internal sealed class WebAccess : Problem {
        internal WebAccess(string reason):base(reason) {}
    }
    internal static partial class WebSource {
        internal static bool ScienceLink(Uri address) {
            if(address.Scheme!="https" || !address.IsDefaultPort || address.UserInfo.Length!=0) return false;
            return address.Host=="www.science.org" || address.Host=="science.org" ||
                ((address.Host=="doi.org" || address.Host=="dx.doi.org") &&
                 address.AbsolutePath.StartsWith("/10.1126/",StringComparison.OrdinalIgnoreCase));
        }
        internal static bool IsAccessPage(string title) {
            return Regex.IsMatch(title??"", @"(?i)^\s*(?:just a moment|checking your browser|attention required|verify (?:you are|that you are) human|access denied|security (?:verification|check)|please (?:sign in|log in)|sign in|log in|login|CSTCloud ID|中国科技云通行证|请先登录|安全验证|人机验证)(?:\s|[.!…|:\-]|$)");
        }
        internal static Reading FromClipboard(string input,Options options) {
            if(String.IsNullOrWhiteSpace(input) || input.Length>2000000)
                throw new Problem("请先在浏览器中选中并复制正文，最多 200 万字符。");
            string clean=input.Trim();
            Uri uri;
            if(Uri.TryCreate(clean,UriKind.Absolute,out uri) && (uri.Scheme=="http" || uri.Scheme=="https") && !clean.Contains("\n"))
                throw new Problem("复制的是网址。请选中网页中的正文并复制。");
            TextRules.CheckSecrets(clean,options);
            var rows=new List<Passage>();
            foreach(string line in clean.Replace("\r\n","\n").Replace('\r','\n').Split('\n')) {
                string text=line.Trim();
                if(text.Length==0) continue;
                if(rows.Count>=15000) throw new Problem("段落过多，请只复制需要阅读的正文。");
                rows.Add(new Passage(rows.Count+1,text));
            }
            return new Reading("粘贴的正文",rows);
        }
        internal static void OpenExternal(Uri target) {
            string address=Address(target.AbsoluteUri).AbsoluteUri;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address){ UseShellExecute=true });
        }
    }

    internal sealed partial class DocumentReader {
        Uri accessAddress;
        Border access;
        BrowserSession browserSession;
        void InitBrowser(BrowserSession session) {
            browserSession=session??new BrowserSession();
            if(session==null) Window.Closed+=delegate { browserSession.End(); };
            access=Find<Border>("Access");
            Btn("Browser").Click+=delegate {
                if(String.IsNullOrWhiteSpace(url.Text)) { ShowAccess(null,null); return; }
                try {
                    var target=WebSource.Address(url.Text);
                    TextRules.CheckSecrets(target.AbsoluteUri,options);
                    ShowAccess(target,null);
                } catch(Problem ex) { Note(ex.Message); url.Focus(); }
            };
            Btn("DismissAccess").Click+=delegate { HideAccess(); Note(Hint()); };
            Btn("OpenGate").Click+=delegate { StartBrowser(false); };
            Btn("OpenSession").Click+=delegate { StartBrowser(true); };
            Btn("External").Click+=delegate {
                try { WebSource.OpenExternal(accessAddress); }
                catch { Note("无法启动系统浏览器。请复制上方网址打开。"); }
            };
            Btn("PasteWelcome").Click+=PasteArticle;
            Btn("PasteArticle").Click+=PasteArticle;
        }
        void PasteArticle(object sender,RoutedEventArgs e) {
            try {
                var article=WebSource.FromClipboard(Clipboard.GetText(TextDataFormat.UnicodeText),options);
                Load(t=>Task.FromResult(article),0);
            } catch(Problem ex) { Note(ex.Message); }
              catch { Note("无法读取剪贴板，请重新复制正文。"); }
        }
        void HideAccess() {
            access.Visibility=Visibility.Collapsed;
            accessAddress=null;
            Update();
        }
        void ShowAccess(Uri address,string reason) {
            accessAddress=address;
            if(address!=null && WebSource.ScienceLink(address))
                reason="机构登录可选 CSTCloud ID。登录后若未显示全文，点「返回原文」。";
            Label("AccessSite").Text=address==null?"在上方粘贴网址，或直接粘贴正文。":
                address.Host+(reason==null?"":"   ·   "+reason);
            UpdateBrowserChoices();
            Btn("OpenGate").IsEnabled=Btn("External").IsEnabled=address!=null;
            Btn("OpenGate").Visibility=Btn("External").Visibility=Visible(address!=null);
            Btn("DismissAccess").Content=book==null?"返回":"返回阅读";
            access.Visibility=Visibility.Visible;
            Update();
            Note(null);
        }
        bool CanRetainLogin {
            get { return accessAddress!=null && accessAddress.Scheme=="https" && !options.Local.Private; }
        }
        void UpdateBrowserChoices() {
            Btn("OpenSession").IsEnabled=CanRetainLogin;
            Btn("OpenSession").Visibility=Visible(CanRetainLogin);
            var hint=Label("SessionHint");
            hint.Visibility=Visible(accessAddress!=null);
            hint.Text=CanRetainLogin?"保留登录会在本机保存网站数据和浏览记录。是否保存密码由你确认。\nQuickGloss 在托盘运行时，关闭阅读窗口后仍可沿用登录，直至网站要求重新验证。":
                options.Local.Private?"隐私模式已开启。内置浏览器仅使用私密窗口，不会保留登录。":
                "如需保留登录，请使用 HTTPS 网址。";
        }
        internal ImportBrowser CreateBrowser(bool retainLogin) {
            if(accessAddress==null || loading!=null || (retainLogin && !CanRetainLogin)) return null;
            return new ImportBrowser(Window,accessAddress,retainLogin?browserSession:null);
        }
        void StartBrowser(bool retainLogin) {
            try {
                var browser=CreateBrowser(retainLogin);
                if(browser==null) return;
                browser.Window.ShowDialog();
                if(browser.Result!=null) {
                    if(browser.Result.ArticleUrl!=null) url.Text=browser.Result.ArticleUrl.AbsoluteUri;
                    Load(t=>Task.FromResult(browser.Result),0);
                }
            } catch { Note("内置浏览器不可用。请使用系统浏览器复制正文或下载 PDF。"); }
        }
    }

    // Closing the last WebView ends session cookies. The tray app owns a
    // blank controller on its own hidden HWND, never a reader or article.
    // WebView2 alone manages cookies and their original expiration times.
    internal sealed class BrowserSession {
        HwndSource host;
        CoreWebView2Controller anchor;
        int generation;
        internal async Task KeepAlive(CoreWebView2Environment environment,CoreWebView2ControllerOptions options) {
            if(anchor!=null) return;
            int id=generation;
            var window=new HwndSource(new HwndSourceParameters("QuickGloss reader login"){WindowStyle=0,Width=1,Height=1});
            CoreWebView2Controller controller=null;
            try {
                controller=await environment.CreateCoreWebView2ControllerAsync(window.Handle,options);
                if(id!=generation) throw new OperationCanceledException();
                if(anchor!=null) return;
                controller.IsVisible=false;
                host=window;
                anchor=controller;
            } finally {
                if(host!=window) {
                    try { if(controller!=null) controller.Close(); }
                    finally { window.Dispose(); }
                }
            }
        }
        internal void End() {
            generation++;
            if(anchor==null) return;
            var controller=anchor;
            anchor=null;
            var window=host;
            host=null;
            try { controller.Close(); }
            finally { window.Dispose(); }
        }
    }

    internal sealed class ImportBrowser {
        internal readonly Window Window=UI.Load("Browser.xaml");
        internal Reading Result;
        internal readonly WebView2 View=new WebView2();
        readonly Uri initial;
        readonly BrowserSession session;
        readonly bool isPopup;
        ImportBrowser popup;
        readonly TextBlock notice,location;
        readonly Button go,print,back,reload,expand,returnArticle,clearSession;
        bool closed,ready,working;
        int revision;
        ulong navigation;
        // WebView2 needs GetContentAsync during the response event. Keep a
        // bounded, memory-only cache per navigation, never cookies or request headers.
        readonly Dictionary<string,byte[]> images=new Dictionary<string,byte[]>();
        readonly Dictionary<string,string> redirects=new Dictionary<string,string>();
        int cachedBytes,inFlight;
        void ClearImages() {
            images.Clear(); redirects.Clear(); cachedBytes=inFlight=0;
        }
        async void ImageResponse(object sender,CoreWebView2WebResourceResponseReceivedEventArgs e) {
            const int budget=32*1024*1024;
            if(closed || cachedBytes>=budget || images.Count>=128 || inFlight>=12) return;
            int id=revision;
            try {
                var response=e.Response;
                if(response.StatusCode!=200) {
                    if(response.StatusCode>=300 && response.StatusCode<400 && redirects.Count<128 &&
                        e.Request.Headers.Contains("Sec-Fetch-Dest") && e.Request.Headers.GetHeader("Sec-Fetch-Dest")=="image" &&
                        response.Headers.Contains("Location")) {
                        var from=new Uri(e.Request.Uri);
                        var to=new Uri(from,response.Headers.GetHeader("Location"));
                        if(WebSource.ImageAddress(initial,from) && WebSource.ImageAddress(initial,to))
                            redirects[from.AbsoluteUri]=to.AbsoluteUri;
                    }
                    return;
                }
                if(!response.Headers.Contains("Content-Type") ||
                    !response.Headers.GetHeader("Content-Type").StartsWith("image/",StringComparison.OrdinalIgnoreCase)) return;
                var uri=new Uri(e.Request.Uri);
                if(!WebSource.ImageAddress(initial,uri)) return;
                int size,limit=Math.Min(WebSource.MaxImage,budget-cachedBytes);
                if(response.Headers.Contains("Content-Length") && Int32.TryParse(response.Headers.GetHeader("Content-Length"),out size)
                    && size>limit) return;
                inFlight++;
                try {
                    using(var stream=await response.GetContentAsync())
                    using(var bytes=new MemoryStream()) {
                        if(stream==null || closed || id!=revision) return;
                        var chunk=new byte[65536];
                        int n;
                        while((n=stream.Read(chunk,0,chunk.Length))>0) {
                            if(bytes.Length+n>Math.Min(limit,budget-cachedBytes)) return;
                            bytes.Write(chunk,0,n);
                        }
                        if(bytes.Length==0 || closed || id!=revision) return;
                        cachedBytes+=(int)bytes.Length;
                        images[uri.AbsoluteUri]=bytes.ToArray();
                    }
                } finally { if(id==revision) inFlight--; }
            } catch { } // Unsupported responses still have the ordinary URL loader.
        }
        // A native table and an embedded bitmap both have a Figure but no URL.
        // Publishers also commonly link a high-resolution file while the
        // in-page image is the only one available in the browser's session.
        bool PictureBytes(Uri address,out byte[] data) {
            data=null;
            if(address==null) return false;
            string key=address.AbsoluteUri.Split('#')[0];
            for(int j=0;j<5 && redirects.ContainsKey(key);j++) key=redirects[key];
            return images.TryGetValue(key,out data);
        }
        async Task ImportPictures(Reading article,int id) {
            var pending=article.AllRows.Where(r=>r.HasFigure && !r.HasTable && r.Figure.Url!=null &&
                r.Figure.Picture==null).Select(r=>r.Figure).ToArray();
            if(pending.Length==0) return;
            int remaining=24000000;
            // Do not wait for unrelated images, logos or ads.
            for(int t=0;t<10 && !closed && id==revision && inFlight>0;t++) {
                byte[] found;
                if(pending.All(f=>PictureBytes(f.Url,out found) || PictureBytes(f.Fallback,out found))) break;
                await Task.Delay(50);
            }
            foreach(var figure in pending) {
                if(closed || id!=revision || remaining<=0) return;
                foreach(var address in new[]{figure.Url,figure.Fallback}) {
                    byte[] data;
                    if(!PictureBytes(address,out data)) continue;
                    try {
                        using(var bytes=new MemoryStream(data,false)) {
                            string mime=address.AbsolutePath.EndsWith(".svg",StringComparison.OrdinalIgnoreCase)?"image/svg+xml":"";
                            var picture=await Task.Run(()=>WebSource.DecodeArticleImage(bytes,mime,CancellationToken.None));
                            if(closed || id!=revision) return;
                            remaining-=picture.PixelWidth*picture.PixelHeight;
                            figure.BrowserPreview=address!=figure.Url;
                            figure.Set(picture,null);
                            break;
                        }
                    } catch { } // Isolate a bad response; the reader can still load its URL.
                }
            }
        }
        static bool configured;
        static readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QuickGloss");
        internal static string BrowserFolder=Path.Combine(root,"BrowserData");
        internal static void PrepareLoader() {
            if(configured) return;
            string arch=!Environment.Is64BitProcess?"x86":
                String.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"),"ARM64",StringComparison.OrdinalIgnoreCase)?"arm64":"x64";
            string path=Path.Combine(root,"WebView2","1.0.4402.50",arch);
            Directory.CreateDirectory(path);
            string dll=Path.Combine(path,"WebView2Loader.dll");
            byte[] bytes;
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(arch+".WebView2Loader.dll"))
            using(var r=new BinaryReader(s)) bytes=r.ReadBytes((int)s.Length);
            if(!File.Exists(dll)) {
                var temp=dll+"."+Guid.NewGuid().ToString("N");
                File.WriteAllBytes(temp,bytes);
                try { File.Move(temp,dll); } catch(IOException) { if(!File.Exists(dll)) throw; }
                finally { if(File.Exists(temp)) File.Delete(temp); }
            }
            if(!File.ReadAllBytes(dll).SequenceEqual(bytes)) throw new InvalidDataException();
            CoreWebView2Environment.SetLoaderDllFolderPath(path);
            configured=true;
        }
        Button Btn(string name) { return (Button)Window.FindName(name); }
        internal ImportBrowser(Window owner,Uri address,BrowserSession session=null,bool isPopup=false) {
            initial=address;
            this.session=session;
            this.isPopup=isPopup;
            if(owner!=null) Window.Owner=owner;
            Window.Width=Math.Min(1140,SystemParameters.WorkArea.Width-36);
            Window.Height=Math.Min(800,SystemParameters.WorkArea.Height-38);
            notice=(TextBlock)Window.FindName("Notice"); location=(TextBlock)Window.FindName("Location");
            go=Btn("Import"); print=Btn("Print"); back=Btn("Back"); reload=Btn("Reload");
            returnArticle=Btn("ReturnArticle"); clearSession=Btn("ClearSession");
            ((TextBlock)Window.FindName("SessionMode")).Text=session!=null?"保留登录":"私密浏览";
            if(session!=null && !isPopup) clearSession.Visibility=Visibility.Visible;
            location.Text=isPopup?"":address.GetLeftPart(UriPartial.Authority);
            notice.Text="正在打开浏览器…";
            expand=Btn("ExpandCaptions");
            expand.Click+=delegate {ExpandCaptions();};
            go.Click+=delegate { Import(false); };
            print.Click+=delegate { Import(true); };
            back.Click+=delegate { if(View.CanGoBack) View.GoBack(); };
            reload.Click+=delegate { View.Reload(); };
            returnArticle.Click+=delegate { OpenArticle(); };
            clearSession.Click+=delegate { ClearSession(); };
            Btn("Outside").Click+=delegate {
                try { WebSource.OpenExternal(initial); notice.Text="在系统浏览器里复制正文后，关闭此窗口并点「粘贴正文」。"; }
                catch {notice.Text="无法打开系统浏览器。";}
            };
            if(!isPopup) Window.Loaded+=delegate { Start(); };
            Window.Closed+=delegate { closed=true; revision++; ClearImages(); View.Dispose(); };
        }
        void Update() {
            if(closed) return;
            go.IsEnabled=print.IsEnabled=expand.IsEnabled=ready && !working;
            back.IsEnabled=!working && View.CanGoBack;
            reload.IsEnabled=!working && View.CoreWebView2!=null;
            returnArticle.IsEnabled=reload.IsEnabled;
            clearSession.IsEnabled=reload.IsEnabled && popup==null;
        }
        bool restoreFragment;
        void OpenArticle() {
            if(working || closed) return;
            try {
                // A history entry can contain the pre-login abstract. Always
                // revalidate a GET, never replay a login POST. A same-document
                // fragment navigation would just scroll without requesting HTML.
                var core=View.CoreWebView2;
                Uri current;
                restoreFragment=initial.Fragment.Length!=0 && Uri.TryCreate(core.Source,UriKind.Absolute,out current) && current==initial;
                string address=restoreFragment?initial.GetLeftPart(UriPartial.Query):initial.AbsoluteUri;
                var request=core.Environment.CreateWebResourceRequest(address,"GET",null,
                    "Cache-Control: no-cache\r\nPragma: no-cache");
                core.NavigateWithWebResourceRequest(request);
            } catch { restoreFragment=false; notice.Text="无法返回原文，请刷新或重新打开文章。"; }
        }
        async void ClearSession() {
            if(session==null || closed || working || popup!=null || isPopup) return;
            if(!Panels.Confirm(Window,"将关闭本窗口，清除内置浏览器中所有网站的登录状态、保存的密码、历史记录和缓存。收藏及系统浏览器不受影响。",
                "清除登录数据","清除并关闭")) return;
            working=true; Update();
            notice.Text="正在清除内置浏览器数据…";
            try {
                var core=View.CoreWebView2;
                core.Stop();
                await core.Profile.ClearBrowsingDataAsync();
                session.End();
                if(!closed) Window.Close();
            } catch {
                if(closed) return;
                working=false; Update();
                notice.Text="未能清除全部数据，请关闭其他内置浏览器窗口后重试。";
            }
        }
        async void Start() {
            try {
                PrepareLoader();
                var environment=await CoreWebView2Environment.CreateAsync(null,BrowserFolder);
                if(closed) return;
                var core=await Initialize(environment);
                if(closed) return;
                if(session!=null) OpenArticle();
                else core.Navigate(initial.AbsoluteUri);
            } catch {
                if(closed) return;
                notice.Text="内置浏览器无法启动。请用系统浏览器打开文章，复制正文后返回 QuickGloss 粘贴。";
            }
        }
        async Task<CoreWebView2> Initialize(CoreWebView2Environment environment) {
            var options=environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=session==null;
            if(session!=null) {
                options.ProfileName="ReaderLogin";
                await session.KeepAlive(environment,options);
                if(closed) throw new OperationCanceledException();
            }
            ((Grid)Window.FindName("BrowserHost")).Children.Add(View);
            await View.EnsureCoreWebView2Async(environment,options);
            if(closed) throw new OperationCanceledException();
            var core=View.CoreWebView2;
            // Passwords stay in the browser's own password manager. No form
            // values or cookies are copied to QuickGloss or its HTTP client.
            if(session!=null) {
                core.Profile.IsGeneralAutofillEnabled=false;
                core.Profile.IsPasswordAutosaveEnabled=true;
            }
            if(isPopup) core.WindowCloseRequested+=delegate {
                Window.Dispatcher.BeginInvoke(new Action(()=>{if(!closed) Window.Close();}));
            };
            else if(session!=null || WebSource.ScienceLink(initial)) core.NewWindowRequested+=NewWindow;
            ObservePage(core);
            return core;
        }
        // Keep window.opener, form targets and postMessage working throughout
        // federated sign-in. A second Navigate(e.Uri) would lose the POST.
        async void NewWindow(object sender,CoreWebView2NewWindowRequestedEventArgs e) {
            e.Handled=true;
            if(closed || working || popup!=null) return;
            using(var pending=e.GetDeferral()) {
                ImportBrowser child=null;
                try {
                    if(e.Uri!="about:blank" && !String.IsNullOrEmpty(e.Uri)) WebSource.Address(e.Uri);
                    child=new ImportBrowser(Window,initial,session,true);
                    popup=child; Update();
                    child.Window.Closed+=delegate {
                        popup=null;
                        if(closed) return;
                        if(child.Result!=null) { Result=child.Result; Window.Close(); return; }
                        Update();
                        notice.Text="若已完成登录，请点「返回原文」重新加载文章。";
                    };
                    child.Window.Show();
                    var core=await child.Initialize(View.CoreWebView2.Environment);
                    if(!closed && !child.closed) e.NewWindow=core;
                } catch {
                    if(child!=null && popup==child) child.Window.Close();
                    if(!closed) notice.Text="无法打开新窗口，请在当前窗口中登录。";
                }
            }
        }
        void ObservePage(CoreWebView2 core) {
            core.WebResourceResponseReceived+=ImageResponse;
            core.NavigationStarting+=(s,e)=>{
                if(isPopup && e.Uri=="about:blank") return;
                try { WebSource.Address(e.Uri); }
                catch { e.Cancel=true; notice.Text="仅支持 HTTP 或 HTTPS 网页。"; return; }
                navigation=e.NavigationId;
                revision++; incompletePrint=-1; ClearImages(); ready=false; expand.Visibility=Visibility.Collapsed; Update();
                notice.Text="正在加载网页…";
            };
            core.SourceChanged+=delegate {
                Uri current;
                if(Uri.TryCreate(core.Source,UriKind.Absolute,out current))
                    location.Text=current.GetLeftPart(UriPartial.Authority);
            };
            // An article may be readable long before third-party resources
            // finish. Keep validation of the actual visible page on click.
            core.DOMContentLoaded+=async (s,e)=>{
                int id=revision;
                if(closed || e.NavigationId!=navigation || working || ready) return;
                try {
                    if(WebSource.IsAccessPage(core.DocumentTitle)) return;
                    var usable=await core.ExecuteScriptAsync(@"(()=>{
                        if(!document.body || document.querySelector('#challenge-form')) return false;
                        if([...document.querySelectorAll('input[type=password],input[autocomplete=one-time-code]')].some(n=>n.getClientRects().length)) return false;
                        const body=document.querySelector('article,main,[role=main]');
                        return !!body && body.getClientRects().length>0 && !!body.querySelector('p,figure,table') && body.innerText.length>=80;
                    })()");
                    if(closed || working || ready || id!=revision || usable!="true") return;
                    ready=true; Update();
                    notice.Text=WebSource.ScienceLink(initial)?"请确认已显示全文。登录后若仍只有摘要，请点「返回原文」。":"正文已就绪，可先导入。网页其余资源仍在加载。";
                    ShowCaptions(core,id);
                } catch { } // NavigationCompleted remains the fallback.
            };
            core.NavigationCompleted+=(s,e)=>{
                if(closed || e.NavigationId!=navigation) return;
                ready=e.IsSuccess && e.HttpStatusCode<400;
                if(restoreFragment) {
                    restoreFragment=false;
                    if(ready && core.Source==initial.GetLeftPart(UriPartial.Query)) core.Navigate(initial.AbsoluteUri);
                }
                Update();
                if(working) return;
                notice.Text=ready?"待正文显示后导入。登录后若未显示全文，请点「返回原文」。":
                    e.HttpStatusCode==403?"网站要求验证或拒绝访问（HTTP 403）。请等待正文显示后导入。":
                    "尚未加载正文，可在系统浏览器中复制正文或下载 PDF。";
                ShowCaptions(core,revision);
            };
        }
        static bool TablePage(string source) {
            Uri uri;
            return Uri.TryCreate(source,UriKind.Absolute,out uri) && uri.Scheme==Uri.UriSchemeHttps &&
                uri.IsDefaultPort && uri.UserInfo=="" && uri.Host=="www.ahajournals.org" &&
                Regex.IsMatch(uri.AbsolutePath,@"(?i)^/doi/10\.1161/JAHA\.\d{3}\.\d{6}/?$");
        }
        static bool CaptionPage(string source) {
            Uri uri;
            return Uri.TryCreate(source,UriKind.Absolute,out uri) && uri.Scheme==Uri.UriSchemeHttps &&
                uri.IsDefaultPort && uri.UserInfo=="" &&
                (TablePage(source) || (uri.Host=="elifesciences.org" &&
                  System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath,@"^/articles/\d+/?$")) ||
                 (uri.Host=="rupress.org" &&
                  System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath,@"^/jem/article/\d+/\d+/e\d+/\d+(?:/[^/]*)?$")));
        }
        async Task<int> CaptionCount(CoreWebView2 core) {
            int n;
            return CaptionPage(core.Source) && Int32.TryParse(await core.ExecuteScriptAsync(importScript.Value+"('folded')"),out n)?n:0;
        }
        async void ShowCaptions(CoreWebView2 core,int id) {
            if(closed || working || !ready || id!=revision || !CaptionPage(core.Source)) return;
            try {
                int count=await CaptionCount(core);
                if(closed || working || !ready || id!=revision) return;
                expand.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
                if(count>0) {
                    bool table=TablePage(core.Source);
                    expand.Content=(table?"展开表格 (":"展开图注 (")+count+")";
                    notice.Text=table?"网页只显示了部分表格行，可先展开再导入正文或 PDF。":"有图表说明被折叠。可先展开，再导入正文或 PDF。";
                }
            } catch { } // A publisher script or navigation cannot block ordinary import.
        }
        async void ExpandCaptions() {
            if(closed || working || !ready || expand.Visibility!=Visibility.Visible) return;
            int id=revision;
            working=true;Update();
            try {
                var core=View.CoreWebView2;
                if(!CaptionPage(core.Source)) return;
                bool table=TablePage(core.Source);
                notice.Text=table?"正在展开表格…":"正在展开图表说明…";
                int before=await CaptionCount(core);
                if(closed || id!=revision) return;
                if(before>0) await core.ExecuteScriptAsync(importScript.Value+"('expand')");
                int remaining=before;
                for(int i=0;remaining>0 && i<8;i++) {
                    await Task.Delay(130);
                    if(closed || id!=revision) return;
                    remaining=await CaptionCount(core);
                }
                if(closed || id!=revision) return;
                expand.Visibility=remaining>0?Visibility.Visible:Visibility.Collapsed;
                if(remaining>0) expand.Content=(table?"展开表格 (":"展开图注 (")+remaining+")";
                notice.Text=remaining>0?"部分内容仍折叠，可在网页中手动展开。":
                    table?"请确认所需行已显示，再导入文章。":"请确认图表说明已显示，再导入文章。";
            } catch {
                if(!closed && id==revision) notice.Text="请在网页中手动展开图表内容。";
            } finally { working=false;Update(); }
        }
        static readonly Lazy<string> importScript=new Lazy<string>(delegate {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("VisibleArticle.js"))
            using(var reader=new StreamReader(stream,Encoding.UTF8)) return reader.ReadToEnd();
        });
        int incompletePrint=-1;
        async Task<string> VisibleHtml(CoreWebView2 core,bool asPdf,int id) {
            if(WebSource.IsAccessPage(core.DocumentTitle)) throw new WebAccess("当前是验证或登录页，请等到正文显示后再导入。");
            string script=importScript.Value;
            string status=await core.ExecuteScriptAsync(script+(asPdf?"('preparePrint')":"('prepare')"));
            bool confirmed=asPdf && incompletePrint==id;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            int budget=asPdf?(confirmed?500:12000):2200;
            while(status=="\"pending\"" && clock.ElapsedMilliseconds<budget) {
                if(closed || id!=revision) throw new OperationCanceledException();
                if(asPdf && clock.ElapsedMilliseconds>500) notice.Text="正在等待正文插图加载，完成后生成 PDF…";
                await Task.Delay(125);
                if(closed || id!=revision) throw new OperationCanceledException();
                status=await core.ExecuteScriptAsync(script+"('status')");
            }
            if(closed || id!=revision) throw new OperationCanceledException();
            if(asPdf && !confirmed && (status=="\"pending\"" || status=="\"failed\"")) {
                incompletePrint=id;
                throw new Problem("部分插图未加载完成。可刷新重试，或再次点「按 PDF 导入」保留当前可见内容。");
            }
            if(asPdf) notice.Text="正在生成 PDF…";
            string json=await core.ExecuteScriptAsync(script+"("+(asPdf?"true":"false")+")");
            if(String.IsNullOrEmpty(json) || json=="null" || json.Length>14000000)
                throw new WebAccess("请完成验证并打开文章正文，或用系统浏览器复制需要的段落。");
            string article=new JavaScriptSerializer{MaxJsonLength=14000000}.Deserialize<string>(json);
            if(String.IsNullOrWhiteSpace(article) || article.Length>6000000)
                throw new Problem("正文为空或过长，请在浏览器中选择需要的段落复制。");
            return article;
        }
        internal static async Task<Reading> PrintPage(CoreWebView2 core,string title) {
            using(var stream=await core.PrintToPdfStreamAsync(null))
            using(var output=new MemoryStream()) {
                if(stream==null) throw new Problem("网页未提供打印内容，请改用「导入正文」。");
                byte[] block=new byte[65536];
                int n;
                while((n=stream.Read(block,0,block.Length))>0) {
                    if(output.Length+n>PdfPreview.Limit) throw new Problem("打印内容超过 160 MB。");
                    output.Write(block,0,n);
                }
                var data=output.ToArray();
                return await Task.Run(()=>PdfSource.FromPrint(title+" · PDF",data));
            }
        }
        async void Import(bool asPdf) {
            if(!ready || working || closed) return;
            working=true; Update();
            int id=revision;
            try {
                var core=View.CoreWebView2;
                Uri current=WebSource.Address(core.Source);
                notice.Text=asPdf?"正在生成 PDF…":"正在读取正文和插图…";
                string html=await VisibleHtml(core,asPdf,id);
                if(closed || id!=revision) throw new OperationCanceledException();
                var article=asPdf?await PrintPage(core,core.DocumentTitle):
                    await Task.Run(()=>WebSource.Parse(html,current,CancellationToken.None,initial));
                if(!asPdf) await ImportPictures(article,id);
                if(closed || id!=revision) { article.Close(); throw new OperationCanceledException(); }
                Result=article;
                Window.Close();
            } catch(Exception ex) {
                if(!closed && id==revision) notice.Text=ex is Problem?ex.Message:"无法导入此页。请尝试另一种导入方式，或在系统浏览器中复制正文。";
            }
            if(!closed && id==revision) {
                try {await View.CoreWebView2.ExecuteScriptAsync(importScript.Value+"('restore')");} catch { }
            }
            working=false; Update();
            if(!closed && id!=revision && ready) notice.Text="网页已切换，请重新导入。";
        }
    }
}
