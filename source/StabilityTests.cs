using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Tests {
        // Repeat interactive requests in an isolated profile for one or two hours.
        // Part of that time is deliberately idle, as during actual reading.
        static async Task Stability(string root) {
            Catalog.Data=Path.Combine(root,"download-test");
            Check(Catalog.Ready("hy3") && Catalog.Ready("extra") && Catalog.Ready("mozilla"),"soak profile ready");
            var fake=new Fake();
            var client=new TranslationClient(fake);
            var o=new Options();
            o.Local.Disabled=new[]{"user"};
            var wi=typeof(LocalEngine).GetField("worker",BindingFlags.Static|BindingFlags.NonPublic);
            var sentences=new[]{
                "Data collection ended after 24 weeks.",
                "There was no increase in the risk of adverse events.",
                "This finding may reflect selection bias.",
                "We compared the two groups at baseline.",
                "The mean was 15.1 mg and the median was 13.2 mg.",
                "A sustained response was observed in three patients with refractory ITP.",
                "The results were published yesterday.",
                "The study involved 128 participants.",
                "The team will meet tomorrow."
            };
            var words=new[]{"affinity","human","children","proteins","binding affinity","antibodies","cancer","gene","mice","vaccine"};
            var json=new JavaScriptSerializer();
            int step=0,lookups=0,issued=0,changes=0,stopped=0,flags=0,failures=0;
            string file=Path.Combine(root,"soak-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".jsonl");
            int hours=Environment.GetEnvironmentVariable("QG_SOAK_HOURS")=="2"?2:1;
            var timer=Stopwatch.StartNew();
            using(var host=Process.GetCurrentProcess())
            using(var session=new CancellationTokenSource(TimeSpan.FromMinutes(60*hours+12)))
            using(var log=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false))) {
                log.AutoFlush=true;
                try {
                    while(timer.Elapsed<TimeSpan.FromHours(hours)) {
                        var watch=Stopwatch.StartNew();
                        bool cancel=step%120==81 || step%120==111;
                        bool cold=step%120==0 || step%120==80 || step%120==110;
                        if(cold) changes++;
                        o.Local.Tier=step%120>=80 && step%120<110?Tier.Balanced:Tier.Fast;
                        // Query English headwords with auto direction, then
                        // explicitly select the sentence translation direction.
                        o.Direction=0;
                        int hits=0;
                        foreach(string word in words) if(Lexicon.Find(o,word)!=null) hits++;
                        lookups+=hits;
                        o.Direction=step%120>=110?2:1;
                        string source=o.Direction==2?"我们记录了两组的随访时间。":sentences[step%sentences.Length];
                        long lookup=watch.ElapsedMilliseconds,first=-1;
                        string answer="",state="ok",flag="";
                        watch.Restart();
                        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Token)) {
                            timeout.CancelAfter(cancel?2:30000);
                            try {
                                answer=await client.Translate(o,source,t=>{if(first<0 && t.Length!=0) first=watch.ElapsedMilliseconds;},timeout.Token);
                                if(String.IsNullOrWhiteSpace(answer) || Regex.IsMatch(answer,@"\[QG\d+\]|ZXQ\d+XZ") ||
                                   !Regex.IsMatch(answer,o.Direction==1?@"[\u3400-\u9fff]":"[a-zA-Z]")) {
                                    state="invalid";failures++;
                                }
                                flag=Language.Review(source,answer);
                                if(flag!=null) flags++;
                            } catch(OperationCanceledException) {
                                if(!cancel) throw;
                                state="cancel";stopped++;
                            }
                            issued++;
                        }
                        watch.Stop();
                        if(fake.calls!=0) throw new Exception("Unexpected cloud transport");
                        if(hits<6) throw new Exception("Unexpected lookup count "+hits+" at step "+step);
                        var worker=(Process)wi.GetValue(null);
                        long working=0;
                        if(worker!=null) {worker.Refresh();working=worker.WorkingSet64;}
                        host.Refresh();
                        log.WriteLine(json.Serialize(new {step=step++,utc=DateTime.UtcNow.ToString("o"),elapsed=timer.ElapsedMilliseconds,
                            engine=o.Local.Active,direction=o.Direction,transition=cold,lookup=lookup,hits=hits,
                            first_ms=first,ms=watch.ElapsedMilliseconds,worker_bytes=working,host_bytes=host.WorkingSet64,
                            commit=host.PrivateMemorySize64,handles=host.HandleCount,threads=host.Threads.Count,state=state,source=source,answer=answer,flag=flag}));
                        if(step%60==0) Console.WriteLine("Soak step {0} queries {1} failures {2}",step,lookups,failures);
                        await Task.Delay((int)Math.Max(500L,5000L-watch.ElapsedMilliseconds-lookup),session.Token);
                    }
                    Console.WriteLine("Soak seconds={0:N1} translations={1} lookup_hits={2} switches={3} cancelled={4} flags={5} failures={6}",
                        timer.Elapsed.TotalSeconds,issued,lookups,changes,stopped,flags,failures);
                    Check(step>=480*hours && stopped>0 && fake.calls==0 && failures==0,
                        (hours==1?"one hour":"two hours")+" with both engines, cancellation, switching, no provider");
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
        }
    }
}
