using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    // UI-thread registry. Windows observe a job, but never own its cancellation token.
    internal sealed class Transfer {
        static readonly Dictionary<string,Transfer> jobs=new Dictionary<string,Transfer>();
        static readonly SemaphoreSlim lane=new SemaphoreSlim(1,1);
        internal readonly AssetInfo[] Parts;
        internal readonly long Total;
        internal string Message="";
        long received;
        CancellationTokenSource pending;
        internal bool Running { get {return pending!=null;} }
        internal bool Complete {get;private set;}
        internal long Received {get {return Interlocked.Read(ref received);}}
        internal double Fraction {get {return Math.Min(1.0,(double)Received/Math.Max(1,Total));}}
        internal static Transfer Find(string id) {
            Transfer job; return jobs.TryGetValue(id,out job)?job:null;
        }
        internal static Transfer Get(AssetInfo[] parts) {
            string key=parts.Last().Id;
            if(key=="bridge") key="babel";
            if(key=="cpu") key="hy3";
            var job=Find(key);
            if(job!=null && job.Running) return job;
            return jobs[key]=new Transfer(parts);
        }
        internal static bool Busy(string id) {
            return jobs.Values.Any(x=>x.Running && x.Parts.Any(p=>p.Id==id));
        }
        internal static void StopAll() {
            foreach(var task in jobs.Values.ToArray()) task.Pause();
        }
        static long Existing(AssetInfo item) {
            if(item.Installed) return item.Bytes;
            if(item.IsGroup) return item.Files.Sum(p=>Existing(p));
            try {
                var file=new FileInfo(item.Partial);
                if(file.Exists && file.Length<=item.Bytes) return file.Length;
            } catch(IOException) {}
            return 0;
        }
        Transfer(AssetInfo[] parts) {
            Parts=parts;Total=parts.Sum(p=>p.Bytes);received=parts.Sum(p=>Existing(p));
            if(received>0) Message="已保存下载进度";
        }
        internal void Pause() {
            if(pending!=null) {Message="正在暂停…";pending.Cancel();}
        }
        internal void Discard() {
            if(Running || Parts.Any(p=>Busy(p.Id))) throw new Problem("请先暂停相关下载。");
            foreach(var p in Parts) foreach(var file in p.Files??new[]{p}) {
                if(File.Exists(file.Partial)) File.Delete(file.Partial);
                if(p.IsGroup && File.Exists(file.Target)) File.Delete(file.Target);
            }
            Interlocked.Exchange(ref received,Parts.Sum(p=>Existing(p))); Message="已移除临时文件";
        }
        internal bool Local {get;private set;}
        internal async Task Run(LocalComponents source=null) {
            if(Running || Complete) return;
            var op=pending=new CancellationTokenSource();
            Local=source!=null;
            Message=Local?"等待本机安装":"等待下载";
            try {
                await lane.WaitAsync(op.Token);
                try {
                    long done=0;
                    foreach(var item in Parts) {
                        op.Token.ThrowIfCancellationRequested();
                        // Installing selected official files never opts in to a
                        // download of a missing dependency. Keep any paused bytes.
                        if(source!=null && source.Individual && !source.Has(item) && !item.Installed) {
                            done+=Existing(item);
                            Interlocked.Exchange(ref received,done);
                            continue;
                        }
                        if(!item.Installed) {
                            Message=item.Name;
                            long start=done;
                            item.CheckSpace(new DriveInfo(Path.GetPathRoot(Catalog.Home)).AvailableFreeSpace,Local);
                            await Task.Run(()=>item.Download(n=>Interlocked.Exchange(ref received,start+n),op.Token,source));
                        }
                        done+=item.Bytes;
                        Interlocked.Exchange(ref received,done);
                    }
                    Complete=Parts.All(p=>p.Installed);
                    Message=Complete?"安装完成":source!=null && source.Individual?
                        "所选文件已安装。还需 "+String.Join("、",Parts.Where(p=>!p.Installed).Select(p=>p.Name))+"。":"安装未完成，请重试";
                } finally {lane.Release();}
            } catch(Exception e) {
                Message=op.IsCancellationRequested?"已暂停":e is Problem?e.Message:Local?"请检查本机组件文件，或手动选择下载。":"下载中断，可继续下载";
                Interlocked.Exchange(ref received,Parts.Sum(p=>Existing(p)));
            } finally {pending=null;op.Dispose();}
        }
    }
}
