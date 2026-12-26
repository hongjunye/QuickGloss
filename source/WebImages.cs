using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace QuickGloss {
    internal static partial class WebSource {
        static readonly SemaphoreSlim webDecoder=new SemaphoreSlim(1,1);
        internal static async Task<BitmapSource> DecodeArticleImage(MemoryStream bytes,string mime,CancellationToken token) {
            if(bytes.Length==0 || bytes.Length>MaxImage) throw new InvalidDataException();
            bool svg=String.Equals(mime,"image/svg+xml",StringComparison.OrdinalIgnoreCase);
            if(!svg) {
                try {return DecodeImage(bytes);}
                catch(NotSupportedException) {}
                catch(FileFormatException) {}
                // Some Windows builds ship without the optional WebP codec.
                var signature=new byte[12];
                bytes.Position=0;
                if(bytes.Read(signature,0,12)!=12 || Encoding.ASCII.GetString(signature,0,4)!="RIFF" ||
                    Encoding.ASCII.GetString(signature,8,4)!="WEBP") throw new InvalidDataException("Unsupported image type");
            }
            var app=Application.Current;
            if(app==null || app.Dispatcher.HasShutdownStarted) throw new InvalidDataException("Image renderer unavailable");
            await webDecoder.WaitAsync(token).ConfigureAwait(false);
            try {
                var data=bytes.ToArray();
                var result=await app.Dispatcher.InvokeAsync(()=>Rasterize(data,svg,token)).Task.Unwrap().ConfigureAwait(false);
                using(var png=new MemoryStream(result,false)) return DecodeImage(png);
            } finally {webDecoder.Release();}
        }

        // Offer the isolated renderer exactly two in-memory resources. The
        // article bytes are an image subresource, never page markup or script.
        static async Task<byte[]> Rasterize(byte[] data,bool svg,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            ImportBrowser.PrepareLoader();
            var env=await CoreWebView2Environment.CreateAsync(null,ImportBrowser.BrowserFolder);
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            using(var host=new HwndSource(new HwndSourceParameters("QuickGloss image"){WindowStyle=0,Width=1,Height=1})) {
                var controller=await env.CreateCoreWebView2ControllerAsync(host.Handle,options);
                try {
                    controller.IsVisible=false;
                    var core=controller.CoreWebView2;
                    core.Settings.IsScriptEnabled=false;
                    core.Settings.AreHostObjectsAllowed=false;
                    core.Settings.IsWebMessageEnabled=false;
                    const string origin="https://quickgloss-image.invalid/";
                    var html=Encoding.ASCII.GetBytes("<!doctype html><img src='/asset'>");
                    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested+=(s,e)=>{
                        string url=e.Request.Uri;
                        bool page=url==origin && e.ResourceContext==CoreWebView2WebResourceContext.Document;
                        bool image=url==origin+"asset" && e.ResourceContext==CoreWebView2WebResourceContext.Image;
                        string type=page?"text/html":(svg?"image/svg+xml":"image/webp");
                        e.Response=env.CreateWebResourceResponse(new MemoryStream(page?html:image?data:new byte[0],false),
                            page||image?200:404,page||image?"OK":"Not Found","Content-Type: "+type+
                            "\r\nContent-Security-Policy: default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'"+
                            "\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store");
                    };
                    var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    core.NavigationCompleted+=(s,e)=>done.TrySetResult(e.IsSuccess);
                    core.Navigate(origin);
                    if(await Task.WhenAny(done.Task,Task.Delay(12000,token))!=done.Task || !await done.Task)
                        throw new InvalidDataException("Image render timed out");
                    token.ThrowIfCancellationRequested();
                    // No text or URL from the article enters this fixed expression.
                    var png=core.ExecuteScriptAsync(@"(()=>{
                        const img=document.images[0],w=img.naturalWidth,h=img.naturalHeight;
                        if(!w||!h||w*h>32000000)return null;
                        const scale=Math.min(2400/Math.max(w,h),"+(svg?"6":"1")+@");
                        const c=document.createElement('canvas');
                        c.width=Math.max(1,Math.round(w*scale));c.height=Math.max(1,Math.round(h*scale));
                        c.getContext('2d').drawImage(img,0,0,c.width,c.height);
                        return c.toDataURL('image/png').split(',')[1];
                    })()");
                    if(await Task.WhenAny(png,Task.Delay(12000,token))!=png) throw new InvalidDataException("Image decode timed out");
                    string result=await png;
                    if(String.IsNullOrEmpty(result) || result=="null" || result.Length>MaxImage*4/3+6) throw new InvalidDataException("Image decode failed");
                    return Convert.FromBase64String(result.Trim('"'));
                } finally {controller.Close();}
            }
        }
    }
}
