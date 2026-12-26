using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    // Python, wheels, CMaps and fonts are installed together. Neither the WPF
    // app nor its ordinary PDF reader imports or starts Python.
    internal static class BabelRuntime {
        static int leases;
        internal static bool Busy {get {return Interlocked.CompareExchange(ref leases,0,0)!=0;}}
        internal static void Acquire() {Interlocked.Increment(ref leases);}
        internal static void Release() {Interlocked.Decrement(ref leases);}
        // Full builds ship the independent filter as editable source. Older
        // updaters can only replace QuickGloss.exe and fetch the same source
        // separately. Never start a stale adapter after a protocol upgrade.
        static string knownScript;
        static long knownStamp;
        static readonly object scriptGate=new object();
        internal static string Bridge {get {
            var info=Catalog.Items["bridge"];
            lock(scriptGate) foreach(string root in new[]{Path.Combine(Catalog.Root,"BabelBridge"),info.Target}) {
                string path=Path.Combine(root,"pdf_stdio.py");
                try {
                    if(!File.Exists(path)) continue;
                    long stamp=File.GetLastWriteTimeUtc(path).Ticks;
                    if(path==knownScript && stamp==knownStamp) return path;
                    if(Digest(path)!=info.ScriptHash) continue;
                    knownScript=path;knownStamp=stamp;return path;
                } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
            return null;
        }}
        internal static string Digest(string path) {
            using(var sha=SHA256.Create()) using(var input=File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
        // The full optional manifest is expensive to deserialize on every
        // selection worker startup. Load and verify it only on demand.
        internal static readonly Lazy<AssetInfo[]> Parts=new Lazy<AssetInfo[]>(LoadParts);
        static AssetInfo[] LoadParts() {
            string json;
            using(var r=new StreamReader(typeof(BabelRuntime).Assembly.GetManifestResourceStream("Babel.lock.json"))) json=r.ReadToEnd();
            var files=new JavaScriptSerializer().Deserialize<AssetInfo[]>(json);
            string hash;
            using(var sha=SHA256.Create()) hash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                String.Join("\n",files.Select(f=>f.Kind+"|"+f.Path+"|"+f.Hash))))).Replace("-","").ToLowerInvariant();
            var group=Catalog.Items["babel"];
            if(group.Hash!=hash || group.Bytes!=files.Sum(f=>f.Bytes)) throw new Problem("文档组件清单与程序版本不符。");
            return files;
        }
        static string Inside(string folder,string relative) {
            var root=Path.GetFullPath(folder)+Path.DirectorySeparatorChar;
            var path=Path.GetFullPath(Path.Combine(root,relative));
            if(relative.Contains(":") || !path.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                throw new Problem("组件包含无效路径。");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return path;
        }
        static void Extract(AssetInfo part,string stage,CancellationToken stop) {
            if(!part.Installed || Digest(part.Target)!=part.Hash) {
                if(File.Exists(part.Target)) File.Delete(part.Target);
                throw new Problem("组件完整性校验失败，请继续下载。");
            }
            if(part.Kind=="asset") {
                File.Copy(part.Target,Inside(stage,".cache/babeldoc/"+part.Path));
                return;
            }
            if(part.Kind!="wheel" && part.Kind!="python") throw new Problem("组件类型无效。");
            using(var archive=new ZipArchive(File.OpenRead(part.Target))) {
                foreach(var entry in archive.Entries) {
                    stop.ThrowIfCancellationRequested();
                    if(entry.Name=="") continue;
                    string path=Inside(stage,entry.FullName);
                    using(var file=entry.Open()) using(var output=File.Create(path)) file.CopyTo(output);
                }
            }
        }
        static readonly object progressGate=new object();
        internal static async Task Install(AssetInfo group,Action<long> report,CancellationToken stop,LocalComponents source) {
            var files=group.Files;
            long[] totals=files.Select(f=>f.Installed?f.Bytes:0L).ToArray();
            int index=-1;
            using(var pending=CancellationTokenSource.CreateLinkedTokenSource(stop)) {
                Func<Task> lane=async delegate {
                    int n;
                    while((n=Interlocked.Increment(ref index))<files.Length) {
                        pending.Token.ThrowIfCancellationRequested();
                        var item=files[n];
                        if(item.Installed) continue;
                        try {
                            await item.Download(done=>{lock(progressGate) {totals[n]=done;report(totals.Sum());}},pending.Token,source).ConfigureAwait(false);
                        } catch(Exception e) {
                            if(pending.IsCancellationRequested) throw;
                            pending.Cancel();
                            throw new Problem(source!=null?"本机组件缺失或损坏 · "+item.Name:"下载未完成 · "+item.Name+"。已保留进度。"+(e is Problem?e.Message:"请检查网络后继续。"));
                        }
                    }
                };
                await Task.WhenAll(Enumerable.Range(0,4).Select(n=>lane())).ConfigureAwait(false);
            }
            // Same volume for atomic activation, with room for long wheel paths on Windows.
            var stage=Path.Combine(Catalog.Home,".b"+Guid.NewGuid().ToString("N").Substring(0,12));
            Directory.CreateDirectory(stage);
            try {
                foreach(var item in files) Extract(item,stage,stop);
                if(!File.Exists(Path.Combine(stage,"python.exe")) || !File.Exists(Path.Combine(stage,"babeldoc","_rust_il.pyd")))
                    throw new Problem("缺少文档翻译运行库。");
                File.WriteAllText(Path.Combine(stage,"ready"),group.Hash);
                stop.ThrowIfCancellationRequested();
                if(Busy) throw new Problem("请在文档任务结束后重试。");
                AssetInfo.Activate(stage,group.Target);
            } finally {if(Directory.Exists(stage)) Directory.Delete(stage,true);}
            foreach(var item in files) try {File.Delete(item.Target);} catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }
}
