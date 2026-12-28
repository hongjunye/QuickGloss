using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    internal static partial class LocalEngine {
        // Exercise the packaged WinExe entry point and its own native loader.
        // No tray, user configuration, clipboard, selection hooks or network.
        internal static string[] FromPackage(string exe,string direction,string[] sentences) {
            using(var child=ChildProcesses.Start(new System.Diagnostics.ProcessStartInfo {
                FileName=exe,WorkingDirectory=Catalog.Mozilla,Arguments="--cpu-worker "+direction,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=utf8
            })) {
                try {
                    child.BeginErrorReadLine();
                    Func<string[],string[]> request=texts=>{
                        var task=NativeBatch(child,texts,CancellationToken.None);
                        if(!task.Wait(30000)) throw new TimeoutException("Packaged Mozilla worker timed out");
                        return task.GetAwaiter().GetResult();
                    };
                    var batch=request(sentences);
                    var single=request(new[]{sentences[0]});
                    if(single.Length!=1 || single[0]!=batch[0]) throw new InvalidDataException("Unstable batch or stream");
                    child.StandardInput.Close();
                    if(!child.WaitForExit(10000) || child.ExitCode!=0) throw new InvalidOperationException("Worker did not exit normally");
                    return batch;
                } finally {
                    if(!child.HasExited) {child.Kill();child.WaitForExit(5000);}
                }
            }
        }
    }
    internal static partial class Tests {
        static void PackagedProfile(string root) {
            string folder=Environment.GetEnvironmentVariable("QG_VERIFY_PACKAGE");
            if(String.IsNullOrWhiteSpace(folder) || !File.Exists(Path.Combine(folder,"QuickGloss.exe"))) throw new ArgumentException("QG_VERIFY_PACKAGE");
            Catalog.Root=Path.Combine(folder,"Resources");
            Catalog.Data=Path.Combine(Path.GetTempPath(),"verify-profile",Guid.NewGuid().ToString("N"));
            Check(Catalog.Ready("mozilla") && Catalog.Items["bridge"].Installed,"packaged worker and independent document filter");
            Check(!Catalog.Ready("babel") && !Catalog.Ready("hy3") && !Catalog.Ready("extra"),"optional components not bundled");
            string packagedRoot=Catalog.Root;
            try {
                Catalog.Root=Path.Combine(Catalog.Data,"repair");
                string copy=Path.Combine("Recovery","QuickGloss-bridge.zip");
                Directory.CreateDirectory(Path.Combine(Catalog.Root,"Recovery"));
                var recovery=Catalog.Items["bridge"];
                Check(!recovery.Installed,"missing standalone adapter detected");
                File.Copy(Path.Combine(packagedRoot,copy),Path.Combine(Catalog.Root,copy));
                long bytes=0;
                recovery.Download(n=>bytes=n,CancellationToken.None).GetAwaiter().GetResult();
                Check(bytes==recovery.Bytes && recovery.Installed && File.Exists(Path.Combine(recovery.Target,"LICENSE")),
                    "recover the matching PDF adapter and license from the local installation");
            } finally {Catalog.Root=packagedRoot;}
            var program=Path.GetFullPath(Path.Combine(folder,"QuickGloss.exe"));
            var expected=Environment.GetEnvironmentVariable("QG_VERIFY_EXECUTABLE");
            if(String.IsNullOrEmpty(expected) || !String.Equals(BabelRuntime.Digest(program),expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Missing or wrong release executable digest");
            Check(System.Reflection.AssemblyName.GetAssemblyName(program).Version==new Version(2,0,0,0) &&
                System.Diagnostics.FileVersionInfo.GetVersionInfo(program).ProductVersion=="2.0.0-beta5",
                "release executable version matches the distribution");
            foreach(var direction in new[]{"en-zh","zh-en"}) {
                bool chinese=direction=="en-zh";
                string[] input=chinese?new[]{"The train leaves in the morning.","We will meet at the library."}:
                    new[]{"我今天去了图书馆。","明天我们坐火车回家。"};
                var output=LocalEngine.FromPackage(program,direction,input);
                string language=chinese?@"[\u3400-\u9fff]":@"[a-zA-Z]{2,}";
                Check(output.Length==2 && output.Distinct().Count()==2 &&
                    output.All(x=>!input.Contains(x) && System.Text.RegularExpressions.Regex.IsMatch(x,language)),
                    "release WinExe "+direction+" translates a batch and a repeat then exits on EOF");
                Console.WriteLine("WORKER "+new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
                    new {direction=direction,input=input,output=output}));
            }
            var packs=Catalog.Items.Values.Where(x=>x.Count>0).ToArray();
            bool raw=Catalog.Items["quick"].LocalPack.EndsWith(".db");
            Check(packs.Length==7 && packs.All(p=>File.Exists(p.LocalPack) && p.LocalPack.EndsWith(raw?".db":".zip")),"all seven consistent dictionary packs");
            var watch=System.Diagnostics.Stopwatch.StartNew();
            Lexicon.Warm();
            Console.WriteLine("Packs "+(raw?"direct":"ZIP")+" cold index "+watch.ElapsedMilliseconds+"ms");
            var o=new Options();
            Check(o.Local.Tier==Tier.Fast && !o.Local.General && !o.Local.Voice && !o.Local.Phonetic,"compact initial preferences");
            Check(Lexicon.Find(o,"affinity").Primary=="亲和力；亲和性；亲缘关系" && Lexicon.Find(o,"antibodies").Primary.Contains("抗体"),"verified compact word and morphology");
            Check(packs.All(p=>File.Exists(p.Target)!=raw),"packed indexes use only necessary disk space");
            foreach(var pack in packs) {
                string path=raw?pack.LocalPack:pack.Target;
                using(var db=new Lite(path,true)) {
                    Check(db.Query("SELECT count(*) FROM dict")[0][0]==pack.Count.ToString() && db.Query("PRAGMA quick_check")[0][0]=="ok","full SQLite index "+pack.Id+" "+pack.Count);
                }
                Check(BabelRuntime.Digest(path)==pack.DatabaseHash,"released SQLite digest "+pack.Id);
            }
            var professional=Catalog.Items["quick"];
            Lexicon.Manage(professional,false);
            Check(File.Exists(professional.Disabled) && File.Exists(professional.LocalPack),"index removal preserves package files");
            Lexicon.Manage(professional,true);
            Check(!File.Exists(professional.Disabled) && Lexicon.Find(o,"affinity").Primary.Contains("亲和力"),"re-enable index with no download");
            Lexicon.Change(new[]{new[]{"test entry","示例词条"}});Lexicon.Close();
            Check(Lexicon.Find(o,"test entry").Primary=="示例词条","personal glossary persists separately");
            Lexicon.Close();
        }
        // Use copies of verified release files in a unique isolated profile.
        // No registry, user files, credentials or previous installs are changed.
        static async Task DirectInstall(string root) {
            Catalog.Data=Path.Combine(Path.GetTempPath(),"direct-install",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Catalog.Home);
            var model=Catalog.Items["hy3"];
            var cpu=Catalog.Items["cpu"];
            var dict=Catalog.Items["extra"];
            var duo=new[]{cpu,model};
            var store=Path.Combine(Directory.GetParent(root).FullName,"130");
            string engine=Path.Combine(store,"cpu.zip");
            string gguf=Path.Combine(root,"hy3.gguf");
            string zip=Path.Combine(Catalog.Data,"本机 词典.ZIP");
            File.Copy(Path.Combine(store,"ecd-extended.part"),zip);
            var both=LocalComponents.Pick(new[]{gguf,engine},duo);
            Check(both!=null && both.Individual && both.Supports(duo) && !both.Supports(new[]{dict}),
                "reversed ZIP and GGUF file order selected");
            Check(LocalComponents.Pick(new[]{gguf,gguf},duo)==null &&
                  LocalComponents.Pick(new[]{engine},new[]{dict})==null &&
                  LocalComponents.Pick(new[]{zip},new[]{Catalog.Items["babel"]})==null,
                  "disallow duplicates, unrelated ZIP files and loose PDF components");
            string fake=Path.Combine(Catalog.Data,"test.zip");
            File.WriteAllText(fake,"not a package");
            Check(LocalComponents.Pick(new[]{fake},duo)==null &&
                  LocalComponents.Pick(new[]{Path.Combine(Catalog.Home,"..","test.zip")},duo)==null &&
                  LocalComponents.Pick(new[]{@"\\invalid\share\test.zip"},duo)==null &&
                  LocalComponents.Pick(new[]{engine+":alternate"},duo)==null,
                  "reject wrong size, parent, network and stream sources");
            using(var f=File.Create(fake)) f.SetLength(cpu.Bytes);
            string wrong=Path.ChangeExtension(fake,"gguf");
            File.Copy(fake,wrong);
            Check(LocalComponents.Pick(new[]{wrong},duo)==null,"reject mismatched file type of expected length");
            File.WriteAllText(model.Partial,"resume");
            File.WriteAllText(cpu.Partial,"cpu");
            foreach(var part in new[]{cpu,model,dict}) part.Url="disabled";
            var job=Transfer.Get(duo);
            await job.Run(LocalComponents.Pick(new[]{fake},duo));
            Check(job.Local && !job.Complete && !cpu.Installed && !model.Installed && job.Message.Contains("校验") &&
                  File.ReadAllText(cpu.Partial)=="cpu","validate direct file digest before replacing paused bytes");
            var cpuOnly=LocalComponents.Pick(new[]{engine},duo);
            Check(cpuOnly.Individual && !cpuOnly.Supports(duo),"allow the runtime separately");
            await job.Run(cpuOnly);
            Check(job.Local && cpu.Installed && !model.Installed && !job.Complete && job.Received==cpu.Bytes+6 &&
                  job.Message.Contains(model.Name) && File.ReadAllText(model.Partial)=="resume",
                  "CPU only with networking disabled leaves model download paused");
            Check(LocalComponents.Pick(new[]{engine},duo)==null,"do not select an already installed component alone");
            var modelOnly=LocalComponents.Pick(new[]{gguf},duo);
            Check(modelOnly.Individual && !modelOnly.Supports(duo),"allow the model separately");
            await job.Run(modelOnly);
            Check(job.Local && job.Complete && job.Fraction==1 && Catalog.Ready("hy3") &&
                  !File.Exists(cpu.Partial) && !File.Exists(model.Partial),
                  "balanced mode becomes available from both official files");
            job=Transfer.Get(new[]{dict});
            await job.Run(LocalComponents.Pick(new[]{zip},job.Parts));
            Check(job.Local && job.Complete && dict.Installed && Lexicon.Find(new Options(),"affinity").Sources.Contains("扩展版"),
                  "local ZIP installed and queried without component source list");
            Lexicon.Close();
            foreach(var part in new[]{cpu,model,dict}) part.Remove();
            Check(new[]{engine,zip,gguf}.All(File.Exists) && !Directory.EnumerateFiles(Catalog.Home,"*.local").Any(),
                  "uninstall preserves all three input files");
        }

        static async Task OfflineInstall(string root) {
            Catalog.Data=Path.Combine(Path.GetTempPath(),"offline-install",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Catalog.Home);
            var model=Catalog.Items["hy3"];
            var cpu=Catalog.Items["cpu"];
            var dict=Catalog.Items["extra"];
            var babel=Catalog.Items["babel"];
            var list=new[]{cpu,model,dict,babel};
            string location=Environment.GetEnvironmentVariable("QG_LOCAL_SOURCE_INDEX");
            var source=String.IsNullOrEmpty(location)?LocalComponents.Find(root,list):LocalComponents.Read(location);
            Check(source!=null && source.Supports(list),"local list covers all 232 pinned inputs");
            string scratch=Path.Combine(Catalog.Data,"原始资源");
            Directory.CreateDirectory(scratch);
            string sample=Path.Combine(scratch,LocalComponents.FileName);
            string entry=LocalComponents.Header+"\n"+cpu.Hash+"\t";
            foreach(string path in new[]{"../../other","\\network\\share","C:/other","/outside","url:abc","a/../b","nul.zip","blob:stream","a/./b","file. ","dir//file","a\n"+cpu.Hash+"\tb"}) {
                File.WriteAllText(sample,entry+path);
                Check(LocalComponents.Read(sample)==null,"invalid local entry "+path.Split('\n')[0]+" rejected");
            }
            File.WriteAllText(sample,entry+"incoming.zip");
            var bad=LocalComponents.Find(Path.Combine(scratch,"App"),new[]{cpu});
            Check(bad!=null && !bad.Supports(new[]{cpu,model}),"adjacent index detected for matching components only");
            string original=cpu.Url;
            cpu.Url="not-a-uri";
            try {
                File.WriteAllText(cpu.Partial,"paused");
                var job=Transfer.Get(new[]{cpu});
                await job.Run(bad);
                Check(!job.Complete && !cpu.Installed && job.Local && File.ReadAllText(cpu.Partial)=="paused","missing local file stops before download and preserves resume");
                using(var wrong=File.Create(Path.Combine(scratch,"incoming.zip"))) wrong.SetLength(cpu.Bytes);
                await job.Run(bad);
                Check(!job.Complete && !cpu.Installed && job.Message.Contains("校验") && File.ReadAllText(cpu.Partial)=="paused","same size incorrect digest rejected");
                using(var interrupt=new CancellationTokenSource()) {
                    bool stopped=false;
                    try {source.Stage(cpu,copied=>interrupt.Cancel(),interrupt.Token);} catch(OperationCanceledException) {stopped=true;}
                    Check(stopped && File.ReadAllText(cpu.Partial)=="paused" && !Directory.EnumerateFiles(Catalog.Home,"*.local").Any(),"cancel verified local staging and keep existing bytes");
                }
                Check(!Transfer.Busy("cpu") && Transfer.Find("hy3")==job,"CPU repair shares the balanced transfer");
                foreach(var part in list.Concat(babel.Files)) part.Url="not-a-uri";
                foreach(var group in new[]{new[]{cpu,model},new[]{dict},new[]{babel}}) {
                    job=Transfer.Get(group);
                    var sw=System.Diagnostics.Stopwatch.StartNew();
                    await job.Run(source);
                    Console.WriteLine("Local installation {0} {1} bytes {2} ms {3}",group.Last().Id,job.Total,sw.ElapsedMilliseconds,job.Message);
                    Check(job.Complete && job.Fraction==1 && group.All(x=>x.Installed) && job.Local,"local install with disabled URLs "+group.Last().Id);
                }
                Check(Catalog.Ready("hy3") && Catalog.Ready("babel") && Catalog.Ready("extra"),"ready after three offline installs");
                Check(Lexicon.Find(new Options(),"affinity").Sources.Contains("扩展版"),"locally installed index can be queried");
                Lexicon.Close();
                foreach(var part in list) part.Remove();
                Check(list.All(a=>!a.Installed) && File.Exists(source.Index) && !Directory.EnumerateFiles(Catalog.Home,"*.local").Any(),"uninstall does not remove local source");
            } finally {cpu.Url=original;Lexicon.Close();}
        }

        static async Task ComponentLife(string root) {
            Catalog.Data=Path.Combine(root,"components",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Catalog.Home);
            string store=Directory.GetParent(root).FullName;
            var babel=Catalog.Items["babel"];
            var model=Catalog.Items["hy3"];
            var cpu=Catalog.Items["cpu"];
            var dict=Catalog.Items["extra"];
            Check(!BabelRuntime.Parts.IsValueCreated && !babel.Installed,"document manifest stays lazy");
            Check(babel.Files.Length==229 && babel.Files.Sum(a=>a.Bytes)==babel.Bytes,"complete optional runtime manifest");
            string prior=Path.Combine(Catalog.Home,"BabelDOC-111111111111");
            Directory.CreateDirectory(prior);
            File.WriteAllText(Path.Combine(prior,"ready"),"older");
            Check(babel.PreviousVersion && !babel.Installed,"component update detected independently");
            var sample=babel.Files[0];
            Directory.CreateDirectory(Path.GetDirectoryName(sample.Target));
            File.WriteAllText(sample.Partial,"partial");
            var transfer=Transfer.Get(new[]{babel});
            Check(transfer.Received==7,"grouped transfer progress restored");
            transfer.Discard();
            Check(!File.Exists(sample.Partial) && transfer.Received==0,"discard partial assets only");
            foreach(var part in babel.Files) {
                string origin=part.Kind=="python"?Path.Combine(root,"py.zip"):
                    part.Kind=="wheel"?Path.Combine(root,"wheels",part.Path):
                    Path.Combine(root,"test-babel",".cache","babeldoc",part.Path);
                File.Copy(origin,part.Target);
            }
            using(var damaged=File.OpenWrite(sample.Target)) damaged.WriteByte(0);
            bool failed=false;
            try {await babel.Download(delegate{},CancellationToken.None);} catch(Problem){failed=true;}
            Check(failed && !File.Exists(sample.Target) && !babel.Installed && babel.PreviousVersion,"bad component digest rejected, prior version intact");
            File.Copy(Path.Combine(root,"py.zip"),sample.Target);
            await babel.Download(delegate{},CancellationToken.None);
            Check(babel.Installed && File.Exists(Path.Combine(babel.Target,"python312.dll")) && babel.Files.All(p=>!File.Exists(p.Target)),
                "new document runtime activated, download cache reclaimed");
            BabelRuntime.Acquire();
            bool blocked=false;
            try {babel.Remove();} catch(Problem){blocked=true;} finally {BabelRuntime.Release();}
            Check(blocked && babel.Installed,"cannot remove active document runtime");
            var files=new Dictionary<AssetInfo,string> {
                {model,Path.Combine(root,"hy3.gguf")},{cpu,Path.Combine(store,"130","cpu.zip")},
                {dict,Path.Combine(store,"130","ecd-extended.part")}
            };
            foreach(var pair in files) {
                File.Copy(pair.Value,pair.Key.Partial);
                await pair.Key.Download(delegate{},CancellationToken.None);
                Check(pair.Key.Installed && !File.Exists(pair.Key.Partial),"install and verify "+pair.Key.Id);
            }
            Check(Catalog.Ready("hy3") && Catalog.Ready("extra") && Catalog.Ready("babel"),"all optional components ready");
            Lexicon.Change(new[]{new[]{"personal glossary","术语偏好"}});
            var options=new Options();
            Check(Lexicon.Find(options,"affinity").Sources.Contains("扩展版"),"combined index includes extension");
            foreach(var part in new[]{dict,model,cpu,babel}) {
                part.Remove();
                Check(!part.Installed && !File.Exists(part.Target) && !Directory.Exists(part.Target),"uninstall "+part.Id);
            }
            Check(!File.Exists(dict.Target+".version") && Directory.Exists(prior),"uninstall preserves unrelated versions");
            Check(Catalog.Ready("mozilla") && !Catalog.Ready("hy3") && Lexicon.Find(options,"personal glossary").Primary.StartsWith("术语偏好") &&
                !Lexicon.Find(options,"affinity").Sources.Contains("扩展版"),"personal and packaged dictionaries survive uninstall");
            Lexicon.Close();
        }
    }
}
