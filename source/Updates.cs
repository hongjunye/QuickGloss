using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace QuickGloss
{
    // Use GitHub's public latest-release redirect, without a GitHub token or
    // the shared API quota. Pin both downloads to the tag we showed the user.
    internal sealed class Releases : IDisposable {
        internal const string Root="https://github.com/hongjunye/QuickGloss/releases/";
        internal const string Package="QuickGloss-Windows.zip";
        internal static readonly Version Current=typeof(Releases).Assembly.GetName().Version;
        internal static readonly string Label=((AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
            typeof(Releases).Assembly,typeof(AssemblyInformationalVersionAttribute))).InformationalVersion;
        internal static bool NewerStable(Version version) {
            return version>Current || version==Current && Label.StartsWith(Current.ToString(3)+"-",StringComparison.Ordinal);
        }
        readonly HttpClient http;

        internal Releases(HttpMessageHandler handler=null) {
            http=new HttpClient(handler??new HttpClientHandler {
                AllowAutoRedirect=false, UseCookies=false, UseDefaultCredentials=false
            });
            http.Timeout=Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("QuickGloss/"+Label);
            http.DefaultRequestHeaders.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue { NoCache=true };
        }
        public void Dispose() { http.Dispose(); }

        static bool Redirect(HttpResponseMessage response) {
            int code=(int)response.StatusCode;
            return code==301 || code==302 || code==303 || code==307 || code==308;
        }
        internal async Task<Version> Latest(CancellationToken stop) {
            using(var r=await http.GetAsync(Root+"latest",HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false)) {
                var location=r.Headers.Location;
                if(Redirect(r) && location!=null) {
                    string target=new Uri(new Uri(Root),location).AbsoluteUri;
                    var match=Regex.Match(target,@"\A"+Regex.Escape(Root)+@"tag/v([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\z");
                    if(match.Success) {
                        var version=new Version(match.Groups[1].Value+".0");
                        if(version.ToString(3)==match.Groups[1].Value) return version;
                    }
                }
                throw new Problem("无法确认 GitHub 正式版");
            }
        }
        internal static bool AssetHost(Uri uri) {
            return uri!=null && uri.IsAbsoluteUri && uri.Scheme=="https" && uri.IsDefaultPort &&
                uri.UserInfo.Length==0 && (uri.Host=="release-assets.githubusercontent.com" ||
                uri.Host=="objects.githubusercontent.com" || uri.Host=="github-releases.githubusercontent.com");
        }
        async Task<byte[]> Asset(string url,int limit,IProgress<int> progress,CancellationToken stop) {
            stop.ThrowIfCancellationRequested();
            var uri=new Uri(url);
            for(int i=0;i<4;i++) {
                using(var r=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false)) {
                    if(Redirect(r) && AssetHost(r.Headers.Location)) { uri=r.Headers.Location; continue; }
                    if(r.StatusCode!=HttpStatusCode.OK) throw new Problem("无法获取 GitHub 更新文件");
                    long size=r.Content.Headers.ContentLength??-1;
                    if(size>limit) throw new Problem("更新文件过大");
                    using(stop.Register(r.Dispose))
                    using(var stream=await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var result=new MemoryStream()) {
                        var buffer=new byte[65536];
                        int count,last=-1;
                        while((count=await stream.ReadAsync(buffer,0,buffer.Length,stop).ConfigureAwait(false))!=0) {
                            if(result.Length+count>limit) throw new Problem("更新文件过大");
                            result.Write(buffer,0,count);
                            if(progress!=null && size>0) {
                                int percent=(int)(100*result.Length/size);
                                if(percent!=last) { progress.Report(percent); last=percent; }
                            }
                        }
                        if(size>=0 && result.Length!=size) throw new Problem("下载不完整");
                        return result.ToArray();
                    }
                }
            }
            throw new Problem("下载地址异常");
        }
        internal async Task<byte[]> Download(Version version,IProgress<int> progress,CancellationToken stop) {
            string url=Root+"download/v"+version.ToString(3)+"/"+Package;
            string checksum=Encoding.ASCII.GetString(await Asset(url+".sha256",512,null,stop).ConfigureAwait(false));
            var match=Regex.Match(checksum,@"\A([0-9a-fA-F]{64})  QuickGloss-Windows\.zip(?:\r?\n)?\z");
            if(!match.Success) throw new Problem("校验文件格式错误");
            byte[] zip=await Asset(url,64*1024*1024,progress,stop).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            using(var sha=SHA256.Create()) {
                string actual=BitConverter.ToString(sha.ComputeHash(zip)).Replace("-","");
                if(!actual.Equals(match.Groups[1].Value,StringComparison.OrdinalIgnoreCase))
                    throw new Problem("更新包校验失败");
            }
            // Never expand an archive into the program or configuration folder.
            using(var archive=new ZipArchive(new MemoryStream(zip),ZipArchiveMode.Read)) {
                ZipArchiveEntry app=null;
                foreach(var entry in archive.Entries) {
                    if(entry.FullName!="QuickGloss.exe") continue;
                    if(app!=null) throw new Problem("更新包内有重复程序");
                    app=entry;
                }
                if(app==null || app.Length<1 || app.Length>96*1024*1024)
                    throw new Problem("更新包内的程序无效");
                using(var input=app.Open()) {
                    byte[] bytes=new byte[(int)app.Length];
                    for(int pos=0;pos<bytes.Length;) {
                        stop.ThrowIfCancellationRequested();
                        int n=input.Read(bytes,pos,Math.Min(65536,bytes.Length-pos));
                        if(n==0) throw new Problem("程序文件不完整");
                        pos+=n;
                    }
                    if(input.ReadByte()!=-1) throw new Problem("程序长度异常");
                    return bytes;
                }
            }
        }
    }

    internal static class UpdateInstall {
        internal static bool WaitForPrevious(string value) {
            int pid;
            if(!int.TryParse(value,out pid) || pid<=0) return false;
            try {
                using(var parent=Process.GetProcessById(pid)) return parent.WaitForExit(30000);
            } catch(ArgumentException) { return true; } // Already gone.
            catch(InvalidOperationException) { return true; }
            catch(System.ComponentModel.Win32Exception) { return false; }
        }

        internal static void Restart(Version version,byte[] bytes) {
            if(bytes==null || !Releases.NewerStable(version)) throw new Problem("无需更新");
            string path=typeof(UpdateInstall).Assembly.Location;
            if(AssemblyName.GetAssemblyName(path).Version!=Releases.Current)
                throw new Problem("程序已变更，请先重启");
            Replace(path,version,bytes,delegate {
                using(var self=Process.GetCurrentProcess())
                using(var next=Process.Start(new ProcessStartInfo(path,"--after-update "+self.Id) {
                    UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path)
                })) {
                    if(next==null) throw new IOException();
                }
            });
        }

        internal static void Verify(string file,Version version) {
            var name=AssemblyName.GetAssemblyName(file);
            if(name.Name!="QuickGloss" || name.Version!=version) throw new Problem("程序名称或版本不匹配");
        }

        // Keep the swap on one volume. The old process stays alive until the
        // new one starts, and the new process waits before claiming our mutex.
        internal static void Replace(string path,Version version,byte[] bytes,Action launch) {
            string stage=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            string old=path+".v"+Releases.Label+".bak";
            if(File.Exists(old)) old=stage+".bak";
            var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            try {
                using(file) { file.Write(bytes,0,bytes.Length); file.Flush(true); }
                Verify(stage,version);
                try { File.Replace(stage,path,old); }
                catch {
                    if(!File.Exists(path) && File.Exists(old)) File.Move(old,path);
                    throw;
                }
                try { launch(); }
                catch {
                    File.Replace(old,path,null);
                    throw new Problem("无法启动新版，已恢复原版");
                }
            } finally {
                try { File.Delete(stage); } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }
    }

    internal sealed partial class Preferences {
        internal Func<bool> ReaderOpen;
        internal Action Restart;
        Button update;
        TextBlock updateStatus;
        Version offer;
        CancellationTokenSource updating;

        void InitUpdates() {
            ((TextBlock)Window.FindName("Version")).Text="v"+Releases.Label;
            updateStatus=(TextBlock)Window.FindName("UpdateStatus");
            update=(Button)Window.FindName("Update");
            update.Click+=async delegate {
                if(updating!=null) { updating.Cancel(); return; }
                await RunUpdate();
            };
            Window.Closed+=delegate { if(updating!=null) updating.Cancel(); };
        }
        internal bool UnsavedSettings() {
            var candidate=local.Copy();
            candidate.Phonetic=Field<CheckBox>("Phonetic").IsChecked==true;
            candidate.General=Field<CheckBox>("General").IsChecked==true;
            candidate.Voice=Field<CheckBox>("Speak").IsChecked==true;
            candidate.GeneralFirst=Field<RadioButton>("GeneralFirst").IsChecked==true;
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            if(json.Serialize(candidate)!=json.Serialize(original.Local) || key.SecurePassword.Length>0 ||
               direction.SelectedIndex!=original.Direction || fallback.IsChecked!=original.CopyFallback ||
               SelectedMode!=original.DefaultMode || !drafts[1].Same(original.Choice(Scene.Reading)) ||
               !drafts[2].Same(original.Choice(Scene.Printing))) return true;
            if(!EditingCloud) return !drafts[0].Same(original.Choice(Scene.Selection)) ||
                current.Key!=original.Key || current.Remember!=original.Remember;
            return service!=original.Service || !MatchesAddress(original) || EditorModel!=original.Model ||
               speed.Selected(service,EditorPlan,EditorModel)!=original.FastTier ||
               (PlanTab ? signing!=null || EditorPlan!=original.PlanId : remember.IsEnabled && remember.IsChecked!=original.Remember);
        }
        bool CanRestart() {
            if(ReaderOpen!=null && ReaderOpen()) {
                updateStatus.Text="请先关闭对照阅读和文档翻译";
                return false;
            }
            if(UnsavedSettings()) {
                updateStatus.Text="请先保存设置或撤销修改";
                return false;
            }
            return true;
        }
        internal async Task RunUpdate(HttpMessageHandler handler=null) {
            if(updating!=null) return;
            bool install=offer!=null;
            if(install && !CanRestart()) return;
            if(install && ((!current.Remember && current.Key.Length!=0) || current.Others.Exists(p=>!p.Remember && p.Key.Length!=0)) &&
               !Panels.Confirm(Window,"仅本次使用的密钥会在重启时清除。已加密保存的密钥不受影响。\n继续更新吗？",
                   "更新 QuickGloss","继续更新")) return;
            using(var ct=new CancellationTokenSource())
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct.Token))
            using(var releases=new Releases(handler)) {
                updating=ct;
                timeout.CancelAfter(TimeSpan.FromSeconds(install?120:15));
                update.Content="取消";
                update.ToolTip="取消"+(install?"下载":"检查");
                updateStatus.Text=install?"正在下载…":"检查中…";
                try {
                    if(!install) {
                        var version=await releases.Latest(timeout.Token);
                        timeout.Token.ThrowIfCancellationRequested();
                        if(Releases.NewerStable(version)) {
                            offer=version;
                            updateStatus.Text="发现 v"+offer.ToString(3);
                        } else updateStatus.Text="已是最新版";
                        return;
                    }
                    var progress=new Progress<int>(percent=>{
                        if(updating==ct) updateStatus.Text="正在下载 "+percent+"%";
                    });
                    var data=await releases.Download(offer,progress,timeout.Token);
                    timeout.Token.ThrowIfCancellationRequested();
                    if(!CanRestart()) return;
                    update.IsEnabled=false;
                    updateStatus.Text="正在安装…";
                    try { UpdateInstall.Restart(offer,data); }
                    catch(UnauthorizedAccessException) { throw new Problem("请移到可写目录后重试"); }
                    catch(IOException) { throw new Problem("无法替换程序，请检查占用和权限"); }
                    catch(BadImageFormatException) { throw new Problem("更新程序无效"); }
                    Restart();
                } catch(Exception ex) {
                    if(ct.IsCancellationRequested) updateStatus.Text="已取消";
                    else {
                        offer=null;
                        updateStatus.Text=timeout.IsCancellationRequested?"连接超时，请重试":
                            ex is Problem?ex.Message:ex is InvalidDataException?"更新包损坏":"无法更新，请检查网络后重试";
                    }
                } finally {
                    updating=null;
                    update.IsEnabled=true;
                    update.Content=offer==null?"检查更新":"更新并重启";
                    update.ToolTip=offer==null?"从 GitHub 检查正式版":"下载 v"+offer.ToString(3)+" 并重启，保留已保存的设置和密钥";
                }
            }
        }
    }
}
