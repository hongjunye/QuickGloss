using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace QuickGloss {
    internal static partial class Tests {
        // Replay only the immutable journal response and downloaded images.
        // No publisher script, credentials, live session or external request.
        sealed class AssetCache : HttpMessageHandler {
            readonly Dictionary<string,string[]> entries=new Dictionary<string,string[]>();
            internal AssetCache(string path) {
                foreach(var row in File.ReadAllLines(path)) {
                    var a=row.Split('\t');
                    if(a.Length!=3 || a[2]!=Path.GetFileName(a[2])) throw new InvalidDataException();
                    a[2]=Path.Combine(Path.GetDirectoryName(path),"assets",a[2]);
                    entries[new Uri(a[0]).AbsoluteUri]=a;
                }
            }
            internal bool Contains(Uri uri) {return uri!=null && entries.ContainsKey(uri.AbsoluteUri);}
            internal byte[] Get(string uri,out string mime) {
                string[] a;
                if(!entries.TryGetValue(uri,out a)) {mime="text/plain";return null;}
                mime=a[1]; return File.ReadAllBytes(a[2]);
            }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken stop) {
                string mime;
                var data=Get(req.RequestUri.AbsoluteUri,out mime);
                var response=new HttpResponseMessage(data==null?HttpStatusCode.NotFound:HttpStatusCode.OK);
                response.Content=new ByteArrayContent(data??new byte[0]);
                response.Content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue(mime);
                return Task.FromResult(response);
            }
        }

        static async Task<Reading> ReplayArticle(Uri url,byte[] source,AssetCache cache) {
            var test=new ImportBrowser(null,url);
            var window=test.Window;
            window.ShowActivated=false; window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.Manual; window.Left=-5000;
            var button=(Button)window.FindName("Import");
            test.View.CoreWebView2InitializationCompleted+=(s,e)=>{
                if(!e.IsSuccess) return;
                var core=test.View.CoreWebView2;
                core.Settings.IsScriptEnabled=false;
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(sender,request)=>{
                    string target=request.Request.Uri,mime="text/html; charset=utf-8";
                    var data=target==url.AbsoluteUri?source:cache.Get(target,out mime);
                    request.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(data??new byte[0]),
                        data==null?404:200,data==null?"Not Found":"OK","Content-Type: "+mime+
                        "\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; img-src https: data:");
                };
            };
            try {
                window.Show();
                await WaitFor(()=>button.IsEnabled);
                ClickReader(window,button.Name);
                for(int i=0;i<1200 && test.Result==null && !button.IsEnabled;i++) await Task.Delay(50);
                if(test.Result==null) throw new Exception("HTML replay failed: "+((TextBlock)window.FindName("Notice")).Text);
                return test.Result;
            } finally { if(window.IsVisible) window.Close(); }
        }

        static int CheckPairedWeb(string dir,string[] files,string[] pages,string cachePath) {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int rc=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    var cache=new AssetCache(cachePath);
                    bool live=Environment.GetEnvironmentVariable("QG_FIGURE_LIVE")=="1";
                    bool failed=false;
                    if(live) TranslationClient.ConfigureTransport();
                    using(var client=new HttpClient(cache)) {
                        for(int p=0;p<files.Length;p++) {
                            var uri=new Uri(pages[p]);
                            var source=Path.ChangeExtension(files[p],".html");
                            var direct=WebSource.Parse(File.ReadAllText(source),uri,CancellationToken.None,null);
                            var rows=direct.AllRows.Where(r=>r.HasFigure && !r.HasTable && r.Figure.Url!=null).ToList();
                            if(Environment.GetEnvironmentVariable("QG_ASSET_SAMPLE")=="1") {
                                int loaded=0;
                                foreach(var row in rows.Where(r=>cache.Contains(r.Figure.Url) || cache.Contains(r.Figure.Fallback))) {
                                    var bmp=await WebSource.LoadFigure(row.Figure,CancellationToken.None,client);
                                    Check(bmp.PixelWidth>=64 && bmp.PixelHeight>=40,"decoded article "+(p+1)+" "+row.Figure.Label);
                                    File.WriteAllBytes(Path.Combine(dir,"sample-"+(p+1)+"-"+(++loaded)+".png"),ReadingFile.Png(bmp));
                                }
                                direct.Close();
                                continue;
                            }
                            if(live) {
                                Reading online=null;
                                try {
                                    online=await WebSource.Load(uri.AbsoluteUri,CancellationToken.None);
                                    var current=online.AllRows.Where(r=>r.HasFigure && !r.HasTable && r.Figure.Url!=null).ToList();
                                    Check(current.Count==rows.Count && current.Count>0,"live article figure count "+(p+1));
                                    for(int i=0;i<rows.Count;i++) {
                                        var f=current[i].Figure;
                                        Check(f.TableVisual==rows[i].Figure.TableVisual && f.Label==rows[i].Figure.Label && current[i].Source==rows[i].Source,
                                            "live caption "+(p+1)+"-"+(i+1));
                                        var image=await WebSource.LoadFigure(f,CancellationToken.None);
                                        File.WriteAllBytes(Path.Combine(dir,"live-"+(p+1)+"-"+(i+1)+".png"),ReadingFile.Png(image));
                                    }
                                    Check(true,"all live assets decoded "+(p+1));
                                } catch(Exception e) {
                                    failed=true; Console.WriteLine("FAIL live {0}: {1}",p+1,e.Message);
                                } finally {if(online!=null) online.Close();}
                                continue;
                            }
                            int count=0;
                            foreach(var row in rows) {
                                var f=row.Figure;
                                Console.WriteLine("IMAGE {0}-{1} {2}",p+1,++count,f.Label);
                                var bmp=await WebSource.LoadFigure(f,CancellationToken.None,client);
                                File.WriteAllBytes(Path.Combine(dir,"web-"+(p+1)+"-"+count+".png"),ReadingFile.Png(bmp));
                            }
                            var replay=await ReplayArticle(uri,File.ReadAllBytes(source),cache);
                            var pictures=replay.AllRows.Where(r=>r.HasFigure && !r.HasTable && r.Figure.Url!=null).ToList();
                            using(var output=new StreamWriter(Path.Combine(dir,(p+1)+".browser.tsv"))) {
                                foreach(var r in pictures) output.WriteLine("{0}\t{1}\t{2}\t{3}",r.Figure.Label,r.Figure.Url,
                                    r.Figure.Fallback,r.Source.Replace('\n',' ').Replace('\r',' ').Replace('\t',' '));
                            }
                            Check(pictures.Count==rows.Count && rows.Count>0,"direct / import figure count "+(p+1));
                            for(int i=0;i<rows.Count;i++) {
                                var f=pictures[i].Figure;
                                var bitmap=f.Picture??await WebSource.LoadFigure(f,CancellationToken.None,client);
                                File.WriteAllBytes(Path.Combine(dir,"browser-"+(p+1)+"-"+(i+1)+".png"),ReadingFile.Png(bitmap));
                                Check(f.TableVisual==rows[i].Figure.TableVisual && f.Label==rows[i].Figure.Label && pictures[i].Source==rows[i].Source,
                                    "matching direct / import label and caption "+(p+1)+"-"+(i+1));
                            }
                            replay.Close();direct.Close();
                        }
                    }
                    if(!failed) rc=0;
                } catch(Exception ex) {Console.WriteLine(ex);}
                finally {app.Shutdown();}
            }));
            app.Run();
            return rc;
        }
    }
}
