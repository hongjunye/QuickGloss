using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace QuickGloss {
    internal static partial class Tests {
        sealed class UpdateServer : HttpMessageHandler {
            internal string target=Releases.Root+"tag/v9.1.2";
            internal string version="9.1.2";
            internal byte[] package;
            internal string checksum;
            internal bool external,receivedSecret;
            internal int requests;
            internal void SetPackage(params string[] paths) {
                using(var output=new MemoryStream()) {
                    using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
                        foreach(string path in paths)
                            using(var stream=zip.CreateEntry(path).Open()) stream.WriteByte(42);
                    package=output.ToArray();
                }
                using(var sha=SHA256.Create())
                    checksum=BitConverter.ToString(sha.ComputeHash(package)).Replace("-","")+"  "+Releases.Package+"\r\n";
            }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken stop) {
                requests++;
                receivedSecret|=req.Headers.Authorization!=null || req.Headers.Contains("Cookie") ||
                    req.Content!=null || req.Method!=HttpMethod.Get;
                string url=req.RequestUri.AbsoluteUri;
                var r=new HttpResponseMessage(HttpStatusCode.Found);
                string asset=Releases.Root+"download/v"+version+"/"+Releases.Package;
                if(url==Releases.Root+"latest") r.Headers.Location=new Uri(target);
                else if(url==asset+".sha256") {
                    r.StatusCode=HttpStatusCode.OK;
                    r.Content=new StringContent(checksum);
                } else if(url==asset)
                    r.Headers.Location=new Uri(external?"https://example.org/danger":"https://release-assets.githubusercontent.com/asset");
                else if(url=="https://release-assets.githubusercontent.com/asset") {
                    r.StatusCode=HttpStatusCode.OK;
                    r.Content=new ByteArrayContent(package);
                } else throw new Exception("Unexpected request");
                return Task.FromResult(r);
            }
        }
        static async Task<bool> RejectedUpdate(Func<Task> run) {
            try { await run(); return false; } catch(Problem) { return true; }
        }
        static async Task UpdateTests() {
            var server=new UpdateServer();
            var stop=CancellationToken.None;
            using(var releases=new Releases(server)) {
                var version=await releases.Latest(stop);
                Check(version==new Version(9,1,2,0),"latest stable version read from project redirect");
                foreach(var invalid in new[]{"https://example.com/tag/v9.1.2",Releases.Root+"tag/v9.1.2-rc",Releases.Root+"tag/v9.1.2?x"})
                {
                    server.target=invalid;
                    Check(await RejectedUpdate(()=>releases.Latest(stop)),"reject invalid/untrusted release target");
                }
                Func<Task<byte[]>> fetch=()=>releases.Download(version,null,stop);
                server.SetPackage("../preferences.dat","QuickGloss.exe","docs/other.exe");
                Check((await fetch()).SequenceEqual(new byte[]{42}) && !server.receivedSecret,
                      "fetch only versioned assets, return root executable, no credentials or settings");
                server.external=true;
                Check(await RejectedUpdate(fetch),"block off-site redirects");
                server.external=false;
                server.package[0]^=1;
                Check(await RejectedUpdate(fetch),"reject modified archive before opening");
                server.checksum="";
                Check(await RejectedUpdate(fetch),"checksum is required");
                server.SetPackage("bin/QuickGloss.exe");
                Check(await RejectedUpdate(fetch),"reject nested executable");
                server.SetPackage("QuickGloss.exe","QuickGloss.exe");
                Check(await RejectedUpdate(fetch),"reject duplicate executable");
                bool cancelled=false;
                try { await releases.Download(version,null,new CancellationToken(true)); }
                catch(OperationCanceledException) { cancelled=true; }
                Check(cancelled,"cancelled download cannot be installed");
            }
            Check(Rejects(()=>UpdateInstall.Restart(Releases.Current,null)),"never replace from an empty payload");
            string folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"QuickGloss-check-"+Guid.NewGuid().ToString("N"))).FullName;
            try {
                string path=Path.Combine(folder,"QuickGloss.exe"), prefs=Path.Combine(folder,"preferences.dat");
                var example=new Options { Key="sk-mock_settings_123456", Direction=2, CopyFallback=false, DefaultMode=TranslationMode.Extended };
                example.Others.Add(new ApiProfile{Service=Provider.DeepSeek,Key="mock-second-key", Model="example-chat"});
                example.Others.Add(new ApiProfile{Service=Provider.Custom,Key="mock-session",Model="one",BaseUrl="https://example.com",Remember=false});
                byte[] encrypted=null;
                if(Options.CanProtect()) { example.Save(prefs); encrypted=File.ReadAllBytes(prefs); }
                string self=typeof(Tests).Assembly.Location;
                byte[] bytes=File.ReadAllBytes(self);
                File.WriteAllText(path,"old");
                Check(Rejects(()=>UpdateInstall.Replace(path,new Version(99,0,0,0),bytes,delegate{})) &&
                    File.ReadAllText(path)=="old","reject mismatched assembly before swap");
                Check(Rejects(()=>UpdateInstall.Replace(path,Releases.Current,bytes,delegate{throw new IOException();})) &&
                    File.ReadAllText(path)=="old","restore original if new process cannot start");
                bool launched=false;
                UpdateInstall.Replace(path,Releases.Current,bytes,delegate { launched=true; });
                Check(launched && File.ReadAllBytes(path).SequenceEqual(bytes) &&
                    File.ReadAllText(Directory.GetFiles(folder,"*.bak").Single())=="old","install verified executable and retain original");
                if(encrypted!=null) {
                    var saved=Options.Read(prefs);
                    Check(encrypted.SequenceEqual(File.ReadAllBytes(prefs)) && saved.Key==example.Key &&
                        saved.For(Provider.DeepSeek).Key=="mock-second-key" && saved.For(Provider.Custom).Key.Length==0 &&
                        saved.Direction==2 && !saved.CopyFallback && saved.DefaultMode==TranslationMode.Extended,
                        "encrypted preferences and saved keys unchanged, temporary key not persisted");
                }
            } finally { Directory.Delete(folder,true); }
        }
        static void UpdateUiTests(Preferences p) {
            var button=(Button)p.Window.FindName("Update");
            var label=(TextBlock)p.Window.FindName("UpdateStatus");
            Check(!p.UnsavedSettings() && (string)button.Content=="检查更新","settings initially ready for on-demand check");
            Check(Releases.Label=="2.0.0-beta1" && Releases.NewerStable(new Version(2,0,0,0)) &&
                !Releases.NewerStable(new Version(1,30,1,0)),"named beta offers its matching stable release only when published");
            var server=new UpdateServer {target=Releases.Root+"tag/v1.30.1"};
            p.RunUpdate(server).GetAwaiter().GetResult();
            Check(label.Text=="已是最新版" && server.requests==1,"up-to-date check never downloads assets");
            server=new UpdateServer();
            p.RunUpdate(server).GetAwaiter().GetResult();
            Check((string)button.Content=="更新并重启" && server.requests==1,"offer manual update before download");
            p.ReaderOpen=()=>true;
            server=new UpdateServer();
            p.RunUpdate(server).GetAwaiter().GetResult();
            Check(server.requests==0 && label.Text.Contains("对照阅读") && label.Text.Contains("文档翻译"),"protect open reader or active document translation before any update request");
            p.ReaderOpen=()=>false;
            var key=(PasswordBox)p.Window.FindName("ApiKey");
            key.Password="pending";
            p.RunUpdate(server).GetAwaiter().GetResult();
            Check(p.UnsavedSettings() && server.requests==0 && label.Text.Contains("保存"),"protect pending password");
            key.Clear();
        }
        // Optional live smoke check. Never install or launch remote content.
        static async Task<int> ReleaseCheck() {
            TranslationClient.ConfigureTransport();
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120)))
            using(var releases=new Releases()) {
                var version=await releases.Latest(timeout.Token);
                Console.WriteLine("GitHub release v"+version.ToString(3));
                var bytes=await releases.Download(version,null,timeout.Token);
                string path=Path.GetTempFileName();
                try {
                    File.WriteAllBytes(path,bytes);
                    UpdateInstall.Verify(path,version);
                    Console.WriteLine("Verified checksum, executable identity and version ("+bytes.Length+" bytes).");
                } finally { File.Delete(path); }
                return 0;
            }
        }
    }
}
