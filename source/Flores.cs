using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Tests {
        // Opt-in only. A partial log must be an intact, ordered prefix
        // of the same pinned inputs. Never truncate or replay failed rows.
        static int ResumeCount(string path,string expected,string engine,JavaScriptSerializer json,
                               string input,bool medical,int count,out int raw) {
            raw=0;
            if(String.IsNullOrEmpty(expected)) return 0;
            if(!Regex.IsMatch(expected,@"\A[a-f0-9]{64}\z") || !File.Exists(path) || BabelRuntime.Digest(path)!=expected)
                throw new InvalidDataException("Unexpected benchmark prefix");
            using(var f=File.OpenRead(path)) {
                if(f.Length==0 || f.Length>128*1024*1024) throw new InvalidDataException("Invalid log size");
                f.Position=f.Length-1;
                if(f.ReadByte()!=10) throw new InvalidDataException("Interrupted record");
            }
            int k=0;
            string[] lines=null;
            foreach(var line in File.ReadLines(path,new UTF8Encoding(false,true))) {
                int direction=k/count+1,position=k%count;
                if(direction>2) throw new InvalidDataException("Excess benchmark rows");
                if(position==0) lines=File.ReadAllLines(Path.Combine(input,medical?
                    (direction==1?"en.txt":"zh.txt"):(direction==1?"eng_Latn.devtest":"zho_Hans.devtest")),Encoding.UTF8);
                var row=json.Deserialize<Dictionary<string,object>>(line);
                if((int)row["id"]!=position+1 || (int)row["direction"]!=direction ||
                    (string)row["source"]!=lines[position] || (string)row["engine"]!=engine ||
                    (string)row["error"]!="" || String.IsNullOrWhiteSpace((string)row["answer"]))
                    throw new InvalidDataException("Benchmark row mismatch");
                raw+=((System.Collections.IList)row["model_outputs"]).Count;
                k++;
            }
            if(k>=count*2) throw new InvalidDataException("Benchmark already complete");
            Console.WriteLine("Verified {0} rows, resuming with row {1}",k,k+1);
            return k;
        }
        // Optional local benchmark. The runner only sees the source file
        // for the chosen direction. Reference alignment is done separately.
        static async Task EvaluateFlores(string root,string test) {
            bool balanced=test.EndsWith("-hy3",StringComparison.Ordinal);
            bool medical=test.StartsWith("paired-",StringComparison.Ordinal);
            int count=medical?127:1012;
            string dataset=medical?"biowmt":"flores";
            if(medical && Environment.GetEnvironmentVariable("QG_REPEAT_CLINICAL")=="1") dataset="biowmt-repeat";
            bool acceptance=Environment.GetEnvironmentVariable("QG_FINAL_SAMPLE")=="1";
            bool release=Environment.GetEnvironmentVariable("QG_RELEASE_SAMPLE")=="1";
            bool refreshed=Environment.GetEnvironmentVariable("QG_LATEST_SAMPLE")=="1";
            bool confirmed=Environment.GetEnvironmentVariable("QG_CONFIRMED_SAMPLE")=="1";
            if(new[]{acceptance,release,refreshed,confirmed}.Count(v=>v)>1) throw new InvalidOperationException("Select only one replay group.");
            if(acceptance || release || refreshed || confirmed) {
                if(dataset.EndsWith("-repeat")) throw new InvalidOperationException("Select only one replay group.");
                dataset+=confirmed?"-confirmed":refreshed?"-latest":acceptance?"-final":"-release";
            }
            var input=Path.Combine(root,dataset);
            var output=Path.Combine(input,test+".jsonl");
            var o=new Options();
            o.Local.Disabled=new[]{"user","extra"};
            o.Local.Tier=balanced?Tier.Balanced:Tier.Fast;
            Check(Catalog.Ready(o.Local.Active),"pinned engine available");
            var fake=new Fake();
            var client=new TranslationClient(fake);
            var json=new JavaScriptSerializer {MaxJsonLength=1000000};
            var worker=typeof(LocalEngine).GetField("worker",BindingFlags.Static|BindingFlags.NonPublic);
            int failed=0,rawCount;
            int start=ResumeCount(output,Environment.GetEnvironmentVariable("QG_RESUME_SAMPLE"),o.Local.Active,json,input,medical,count,out rawCount);
            using(var log=new StreamWriter(new FileStream(output,start>0?FileMode.Append:FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false)))
            using(var session=new CancellationTokenSource(TimeSpan.FromHours(4))) {
                log.AutoFlush=true;
                try {
                    foreach(var direction in new[]{1,2}) {
                        o.Direction=direction;
                        string file=Path.Combine(input,medical?(direction==1?"en.txt":"zh.txt"):(direction==1?"eng_Latn.devtest":"zho_Hans.devtest"));
                        string expected=medical?(direction==1?"2ac11deefa3151c6caa5b865d93907fd3d8672e857c36cd934b19b90c7ebfc40":"a756812583b682ab97332f80927d765460fdd0bcddff2ffc0fa48093b0f095b1"):
                            (direction==1?"612e9fbe87997617c0fa8fa8929654a4f49b728d96738112c2b86ef6a1d78d88":"b30158b1b76f7cee08530d8127a9769f4512597c7eefe97ae1ccf630d5b6e7fd");
                        if(BabelRuntime.Digest(file)!=expected) throw new InvalidDataException();
                        var rows=File.ReadAllLines(file,Encoding.UTF8);
                        Check(rows.Length==count && rows.All(r=>!String.IsNullOrWhiteSpace(r) && r.Length<(medical?1024:512)),medical?"held-out paired inputs verified":"public devtest inputs verified");
                        for(int i=Math.Max(0,start-(direction-1)*count);i<rows.Length;i++) {
                            string source=rows[i],answer="",last="",error="";
                            var prompts=new List<object>();
                            var original=new List<string>();
                            o.RecordLocal=(request,response)=>{ prompts.Add(request); original.Add(response); };
                            double first=-1;
                            var watch=Stopwatch.StartNew();
                            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(session.Token)) {
                                limit.CancelAfter(TimeSpan.FromSeconds(75));
                                try {
                                    answer=await client.Translate(o,source,s=>{
                                        if(first<0 && s.Length!=0) first=watch.Elapsed.TotalMilliseconds;
                                        last=s;
                                    },limit.Token);
                                } catch(Problem ex) {error=ex.GetType().Name;}
                                catch(OperationCanceledException) {session.Token.ThrowIfCancellationRequested();error="timeout";}
                            }
                            watch.Stop();
                            if(fake.calls!=0) throw new InvalidDataException("unexpected provider call");
                            if(String.IsNullOrWhiteSpace(answer) || Regex.IsMatch(answer,@"\[QG\d+\]|ZXQ\d+XZ|\uFFFD")) {
                                if(error.Length==0) error="empty or damaged output";
                            }
                            if(error.Length!=0) failed++;
                            rawCount+=original.Count;
                            var current=(Process)worker.GetValue(null);
                            if(current!=null) current.Refresh();
                            log.WriteLine(json.Serialize(new {worker_bytes=current==null?0:current.WorkingSet64,
                                worker_peak=current==null?0:current.PeakWorkingSet64,ram_cache_mib=0,id=i+1,engine=o.Local.Active,direction=direction,source=source,
                                answer=answer,raw=last,model_outputs=original,prompts=prompts,first_ms=first,
                                ms=watch.Elapsed.TotalMilliseconds,review=Language.Review(source,answer),error=error,
                                passageReview=confirmed?ReadingLanguage.ReviewPassage(source,answer):null,
                                statement=confirmed && ReadingLanguage.LostStatement(source,answer),
                                fused=confirmed && direction==2 && ReadingLanguage.FusedChinese(source,answer),
                                utc=DateTime.UtcNow.ToString("o")}));
                            if((i+1)%50==0 || i==rows.Length-1)
                                Console.WriteLine("{0} {1} dir={2} n={3}/{4} errors={5}",medical?"BioWMT subset":"FLORES-200",o.Local.Active,direction,i+1,rows.Length,failed);
                            if(failed>=8) throw new InvalidOperationException("Repeated failed requests");
                        }
                    }
                    Check(fake.calls==0 && rawCount>=(medical?240:2000),"offline paired benchmark without provider");
                    Check(failed==0,"no missing or corrupt benchmark responses");
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
        }
    }
}
