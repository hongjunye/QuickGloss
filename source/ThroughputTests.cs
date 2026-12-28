using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace QuickGloss {
    internal sealed partial class DocumentBatch {
        internal Func<Task> GroupReadyForTest;
        internal int CompletedForTest {get {lock(memory)return memory.Count;}}
        internal async Task<string[]> GroupForTest(Item item,Options options,params string[] texts) {
            return await GroupForTest(item,options,CancellationToken.None,texts);
        }
        internal async Task<string[]> GroupForTest(Item item,Options options,CancellationToken token,params string[] texts) {
            var message=texts.Length==1?
                new Dictionary<string,object> {{"event","translate"},{"text",texts[0]}}:
                new Dictionary<string,object> {{"event","translate_many"},{"texts",texts}};
            var group=Fragments(message,api.DocumentWidth(options));
            if(GroupReadyForTest!=null)await GroupReadyForTest();
            await TranslateGroup(item,options,group,token);
            return group.Select(f=>f.Answer).ToArray();
        }
    }
    internal static partial class Tests {
        // No sockets or user profiles. The delay is a controlled network/model
        // stand-in, not a prediction of any provider's throughput.
        sealed class TimedTransport : HttpMessageHandler {
            internal readonly List<string> Inputs=new List<string>();
            internal readonly Stopwatch Timer=new Stopwatch();
            internal int Delay=150,InFlight,Peak,FailAt;
            internal Func<int,int> Latency;
            internal Func<string,int> SourceDelay;
            internal string Reject;
            internal bool SimulateLimit,Approved;
            internal Task HoldRejection;
            internal string RejectionBody="";
            internal int DisconnectAt,Status=429;
            internal readonly List<string> Metered=new List<string>();
            internal readonly List<int> Returned=new List<int>();
            internal int Active {get {lock(Inputs) return InFlight;}}
            internal int Calls {get {lock(Inputs) return Inputs.Count;}}
            internal long First=-1,Last=-1;
            internal static string Answer(string original) {
                return "第"+Regex.Match(original,@"\d+").Value+"组记录了河流水位的季节变化。";
            }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
                var body=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await req.Content.ReadAsStringAsync());
                string input=body["input"] as string;
                bool plan=input==null;
                if(plan) {
                    var envelope=(Dictionary<string,object>)((System.Collections.IList)body["input"])[0];
                    var content=(Dictionary<string,object>)((System.Collections.IList)envelope["content"])[0];
                    input=(string)content["text"];
                }
                int sequence;
                lock(Inputs) {
                    if(First<0) First=Timer.ElapsedMilliseconds;
                    Inputs.Add(input);
                    if(SimulateLimit && !plan) {
                        if(!Approved) throw new Exception("Unapproved metered request");
                        Metered.Add(input);
                    }
                    sequence=Inputs.Count;
                    Peak=Math.Max(++InFlight,Peak);
                }
                try {
                    await Task.Delay(SourceDelay!=null?SourceDelay(input):Latency==null?Delay:Latency(sequence),token);
                    if((sequence==FailAt || sequence==DisconnectAt) && HoldRejection!=null)
                        await HoldRejection;
                    lock(Inputs) Returned.Add(sequence);
                    if(SimulateLimit && plan && sequence==3)
                        return new HttpResponseMessage((HttpStatusCode)429){Content=new StringContent(
                            "{\"error\":{\"code\":\"subscription_sharing_usage_limit_exceeded\"}}")};
                    if(sequence==DisconnectAt) throw new HttpRequestException("lost connection");
                    if(sequence==FailAt || input==Reject)
                        return new HttpResponseMessage((HttpStatusCode)(input==Reject?503:Status)){Content=new StringContent(RejectionBody)};
                    return new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(
                        "data: {\"type\":\"response.output_text.delta\",\"delta\":\""+Answer(input)+"\"}\n\n"+
                        "data: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":20,\"output_tokens\":10}}}\n\n",Encoding.UTF8)};
                } finally {lock(Inputs) {InFlight--;Last=Timer.ElapsedMilliseconds;}}
            }
            internal void Report(string kind,int rows,long firstResult) {
                Console.WriteLine("timing {0} rows={1} calls={2} peak={3} delay_ms={4} first_send_ms={5} first_result_ms={6} last_reply_ms={7} total_ms={8}",
                    kind,rows,Inputs.Count,Peak,Delay,First,firstResult,Last,Timer.ElapsedMilliseconds);
            }
        }
        static string SampleParagraph(int i) {
            return "Group "+i+" recorded seasonal changes in the water level of the river.";
        }
        static async Task TimeReader(int delay) {
            var backend=new TimedTransport{Delay=delay};
            var reader=new DocumentReader(new TranslationClient(backend),DemoOptions(),false,delegate {});
            var w=reader.Window;
            var stop=(Button)w.FindName("Stop");
            Func<bool> idle=()=>stop.Visibility==Visibility.Collapsed;
            var paragraphs=Enumerable.Range(1,60).Select(i=>new Passage(i,SampleParagraph(i+delay))).ToList();
            try {
                reader.Load(t=>Task.FromResult(new Reading("River surveys "+delay,paragraphs)),0);
                await WaitFor(idle);
                backend.Timer.Start();
                ClickReader(w,"TranslateAll");
                await WaitFor(()=>paragraphs[0].Done || idle());
                long first=backend.Timer.ElapsedMilliseconds;
                while(!idle() && backend.Timer.ElapsedMilliseconds<45000) await Task.Delay(10);
                backend.Timer.Stop();
                backend.Report("reader",paragraphs.Count,first);
                Check(idle() && paragraphs.All(p=>p.Done && p.Output==TimedTransport.Answer(p.Source)),
                    "all reader results match the original paragraphs");
                Check(backend.Inputs.Count==paragraphs.Count && backend.InFlight==0,
                    "one reader request per unique paragraph, all settled");
            } finally {w.Close();}
        }
        static string TimedPdf() {
            Func<int,string> page=start=>String.Join("\n",Enumerable.Range(0,14).Select(i=>
                "BT /F 11 Tf 42 "+(725-50*i)+" Td ("+SampleParagraph(i+start)+
                " The complete report) Tj 0 -14 Td (was published in spring.) Tj ET"))+"\n";
            return CreatePdf(page(1),page(15));
        }
        static async Task TimeLayout(string output) {
            var backend=new TimedTransport();
            int approvals=0;
            var batch=new DocumentBatch(new TranslationClient(backend)){
                Destination=output,Output="both",Profile=DemoOptions(),
                Confirm=estimate=>{approvals++;return Task.FromResult(backend.Inputs.Count==0 && estimate.Pages==2);}
            };
            var path=TimedPdf();
            long first=-1;
            var seen=new Dictionary<string,string>();
            var item=new DocumentBatch.Item{File=path,TraceLayout=(input,result)=>{
                lock(seen) {
                    if(first<0) first=backend.Timer.ElapsedMilliseconds;
                    seen.Add(input,result);
                }
            }};
            batch.Files.Add(item);
            try {
                using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
                    backend.Timer.Start();
                    await batch.Run(timeout.Token);
                    backend.Timer.Stop();
                }
                backend.Report("pdf",seen.Count,first);
                if(item.Error!=null) Console.WriteLine(item.Error);
                Check(approvals==1 && item.Error==null && item.Saved.Count==2 && item.Saved.All(File.Exists),
                    "PDF estimate before transport and both files saved");
                Check(seen.Count==28 && seen.All(p=>p.Value==TimedTransport.Answer(p.Key)) &&
                    backend.Inputs.Count==seen.Count && backend.InFlight==0 && !BabelRuntime.Busy,
                    "one matched answer per PDF paragraph and no outstanding work");
                Check(batch.Profile.Usage.Requests==28 && batch.Profile.Usage.Input==560 && batch.Profile.Usage.Output==280,
                    "PDF usage records every request once");
                Console.WriteLine("PDF output "+output);
            } finally {File.Delete(path);}
        }
        static async Task TimePieces() {
            var backend=new TimedTransport{Delay=30};
            var batch=new DocumentBatch(new TranslationClient(backend));
            var item=new DocumentBatch.Item{Direction=1};
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            backend.Timer.Start();
            bool exact=true;
            long first=-1;
            for(int i=1;i<=36;i++) {
                string marker="<b"+i+">",close="</b"+i+">";
                string input=marker+SampleParagraph(i%6+1)+close;
                var result=await batch.TranslateText(item,o,input,CancellationToken.None);
                exact&=result==marker+TimedTransport.Answer(SampleParagraph(i%6+1))+close;
                if(first<0) first=backend.Timer.ElapsedMilliseconds;
            }
            backend.Timer.Stop();
            backend.Report("formatted",36,first);
            Check(exact && backend.Inputs.All(x=>!x.Contains("<")),"formatted repeats keep their own tags out of requests");
        }
        static void TimePreparation() {
            var o=new Options{ReadingText=true,ReaderPassage=true,Direction=1,Local=new PreferencesData{Tier=Tier.Balanced}};
            var samples=Enumerable.Range(1,180).Select(i=>SampleParagraph(i)+
                " The mean was 18.4 mg, whereas the median was 15.2 mg. The difference was not statistically significant.").ToArray();
            Language.Prepare(o,samples[0],TranslationMode.Literal);
            var watch=Stopwatch.StartNew();
            var output=new StringBuilder();
            foreach(string input in samples) {
                var p=Language.Prepare(o,input,TranslationMode.Literal);
                output.Append(p.Direction).Append(p.Hit).Append(p.ReadingSource);
                foreach(var kv in p.Terms) output.Append(kv.Key).Append('=').AppendLine(kv.Value);
            }
            watch.Stop();
            Console.WriteLine("timing local_prep rows={0} total_ms={1} fingerprint={2}",
                samples.Length,watch.ElapsedMilliseconds,ReadingMemory.Hash(Encoding.UTF8.GetBytes(output.ToString())));
            Check(output.Length>samples.Length,"local terminology and normalization exercised without inference");
        }
        static async Task TimeLocal(string project,Tier tier) {
            var apiStub=new TimedTransport();
            var options=new Options{Direction=1,Local=new PreferencesData{Tier=tier,AllowFastDocuments=true}};
            var client=new TranslationClient(apiStub);
            string folder=Path.Combine(project,"source","lib","140","results","speed-"+tier+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            var batch=new DocumentBatch(client){Destination=folder,Pages="2",Output="both",Profile=options};
            var sw=Stopwatch.StartNew();
            long first=-1;
            int runs=0;
            var lines=new List<string>();
            var item=new DocumentBatch.Item {
                File=Path.Combine(project,"source","lib","140","pdf","Layout study.pdf"),
                TraceLayout=(s,t)=>{if(first<0) first=sw.ElapsedMilliseconds;lines.Add(s+"\n"+t);},
                TraceModel=(s,t)=>runs++
            };
            batch.Files.Add(item);
            try {
                using(var stop=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
                    await batch.Run(stop.Token);
                    Console.WriteLine("timing {0}_layout rows={1} model_calls={2} first_result_ms={3} total_ms={4} fingerprint={5}",
                        tier,lines.Count,runs,first,sw.ElapsedMilliseconds,
                        ReadingMemory.Hash(Encoding.UTF8.GetBytes(String.Join("\n",lines))));
                    if(item.Error!=null) Console.WriteLine(item.Error);
                    Check(item.Error==null && item.Saved.Count==2 && lines.Count>=2 && runs>0,"both local outputs "+tier);
                    options.ReadingText=true;
                    runs=0;options.RecordLocal=(s,t)=>runs++;
                    var texts=new List<string>();
                    sw.Restart();
                    for(int i=0;i<12;i++) {
                        string original="<b"+i+">"+SampleParagraph(1+i%3)+"</b"+i+">";
                        string translated=await batch.TranslateText(item,options,original,stop.Token);
                        if(!DocumentBatch.Preserved(original,translated)) throw new Exception("Lost original markup");
                        texts.Add(Regex.Replace(translated,@"</?b\d+>",""));
                    }
                    Console.WriteLine("timing {0}_formatted rows={1} model_calls={2} total_ms={3} fingerprint={4}",
                        tier,texts.Count,runs,sw.ElapsedMilliseconds,
                        ReadingMemory.Hash(Encoding.UTF8.GetBytes(String.Join("\n",texts))));
                    Check(texts.All(t=>t.Length>0) && texts.Distinct().Count()<=3 && apiStub.Inputs.Count==0,
                        "local repeats consistent with no provider "+tier);
                }
            } finally {LocalEngine.Release();}
        }
        static async Task CheckSharedCapacity() {
            var server=new TimedTransport {Delay=8000};
            var api=new TranslationClient(server);
            var doc=DemoOptions();doc.ReadingText=true;doc.Direction=1;
            var quick=DemoOptions();quick.Direction=1;
            var stamp=DateTime.UtcNow;
            api.PaceClock=()=>stamp;
            using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(40))) {
                var jobs=Enumerable.Range(501,8).Select(i=>api.Generate(doc,SampleParagraph(i),
                    "Translate",delegate{},cancel.Token)).ToArray();
                await WaitFor(()=>server.Active==4);
                server.SourceDelay=x=>x==SampleParagraph(900)?15:8000;
                var result=await api.Generate(quick,SampleParagraph(900),"Translate",delegate{},cancel.Token);
                Check(server.Active==4 && server.Calls==5 && server.Peak==5 &&
                    result==TimedTransport.Answer(SampleParagraph(900)),
                    "interactive translation can finish during a full document queue");
                cancel.Cancel();
                try {await Task.WhenAll(jobs);}
                catch(OperationCanceledException) {}
                Check(server.Active==0 && server.Calls==5 && jobs.All(t=>t.IsCanceled),
                    "cancelling waiting document work never sends it");
            }
            server.SourceDelay=null;server.Delay=15;server.FailAt=server.Calls+1;
            bool rejected=false;
            try {await api.Generate(doc,SampleParagraph(802),"Translate",delegate{},CancellationToken.None);}
            catch(Problem) {rejected=true;}
            stamp=stamp.AddSeconds(59);
            var other=DemoOptions();other.Model="separate";
            Check(rejected && api.DocumentWidth(doc)==1 && api.DocumentWidth(other)==4,
                "temporary limit is isolated to the affected route");
            server.Peak=0;
            var resumed=Enumerable.Range(901,3).Select(i=>api.Generate(doc,SampleParagraph(i),"Translate",
                delegate{},CancellationToken.None)).ToArray();
            await Task.WhenAll(resumed);
            Check(server.Peak==1 && server.Active==0,"overlapping manual resumes share a single slot during cooldown");
            stamp=stamp.AddSeconds(2);
            Check(api.DocumentWidth(doc)==4,"a temporary limit does not slow later work");
            // Hold the first response until four document calls are in flight.
            // A sibling already waiting when 429 arrives must not be billed.
            var gate=new TaskCompletionSource<bool>();
            var burst=new TimedTransport {FailAt=1,HoldRejection=gate.Task,Latency=n=>n==1?1:8000};
            var limited=new TranslationClient(burst);
            using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(40))) {
                var queue=Enumerable.Range(101,8).Select(i=>limited.Generate(doc,SampleParagraph(i),
                    "Translate",delegate{},stop.Token)).ToArray();
                try {
                    await WaitFor(()=>burst.Active==4);
                    gate.TrySetResult(true);
                    await WaitFor(()=>queue.Skip(4).All(t=>t.IsCompleted));
                    Check(burst.Calls==4 && burst.Peak==4 && limited.DocumentWidth(doc)==1 &&
                        queue.Skip(4).All(t=>t.IsFaulted && t.Exception.GetBaseException() is Problem),
                        "a rate limit prevents sending already queued siblings");
                } finally {
                    gate.TrySetResult(true);
                    stop.Cancel();
                }
                try {await Task.WhenAll(queue);}
                catch(Problem) {}
                Check(burst.Active==0 && burst.Calls==4 && queue.Count(t=>t.IsCanceled)==3,
                    "after a limit all document slots drain without retries");
            }
            burst.FailAt=5;burst.Latency=null;burst.Delay=10;
            burst.RejectionBody="{\"error\":{\"code\":\"insufficient_quota\"}}";
            bool quota=false;
            try {await limited.Generate(other,SampleParagraph(201),"Translate",delegate{},CancellationToken.None);}
            catch(Problem) {quota=true;}
            Check(quota && limited.DocumentWidth(other)==4 && limited.DocumentWidth(doc)==1 &&
                burst.Calls==5,"a billing refusal is separate from a temporary rate limit");
            using(var sample=new HttpResponseMessage()) {
                var h=sample.Headers;
                var now=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
                h.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(12));
                Check(TranslationClient.SlowPeriod(h,now).TotalSeconds==12,"server delay in seconds");
                h.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(new DateTimeOffset(now.AddMinutes(3)));
                Check(TranslationClient.SlowPeriod(h,now).TotalSeconds==180,"server delay as an HTTP date");
                h.TryAddWithoutValidation("retry-after-ms","2300");
                Check(TranslationClient.SlowPeriod(h,now).TotalMilliseconds==2300,"server delay in milliseconds");
                h.Clear();h.TryAddWithoutValidation("retry-after-ms","-42");h.TryAddWithoutValidation("Retry-After","oops");
                Check(TranslationClient.SlowPeriod(h,now).TotalSeconds==60,"invalid delay uses a brief fallback");
            }
        }
        static async Task ReaderInterruptions() {
            var server=new TimedTransport{Latency=n=>n==1?10:5000};
            var reader=new DocumentReader(new TranslationClient(server),DemoOptions(),false,delegate {});
            var w=reader.Window;
            Func<bool> idle=()=>((Button)w.FindName("Stop")).Visibility==Visibility.Collapsed;
            Func<int,List<Passage>> rows=start=>Enumerable.Range(start,12).Select(n=>new Passage(n,SampleParagraph(n))).ToList();
            var original=rows(1);
            try {
                reader.Load(t=>Task.FromResult(new Reading("First",original)),0);
                await WaitFor(idle);
                ClickReader(w,"TranslateAll");
                await WaitFor(()=>server.Active==4);
                ClickReader(w,"Stop");
                await WaitFor(()=>server.Active==0);
                Check(server.Calls==5 && original[0].Done && original.Skip(1).All(p=>p.Output==null && !p.Running),
                    "Stop clears all pending reader rows without erasing completed work");
                server.Latency=n=>n==6?10:5000;
                ClickReader(w,"TranslateAll");
                await WaitFor(()=>server.Active==4);
                var next=rows(100);
                reader.Load(t=>Task.FromResult(new Reading("Second",next)),0);
                await WaitFor(()=>idle() && server.Active==0);
                Check(server.Calls==10 && original.All(p=>!p.Running) && original.Count(p=>p.Done)==2 && next.All(p=>p.Output==null),
                    "switching books drains outstanding requests and ignores late results");
                server.Reject=next[2].Source;
                server.SourceDelay=s=>s==next[1].Source?180:s==next[2].Source?15:45;
                ClickReader(w,"TranslateAll");
                await WaitFor(idle);
                Check(server.Calls==15 && server.Active==0 && next[0].Done && next[1].Done && next[2].Error!=null &&
                    next[3].Done && next[4].Done && next.Skip(5).All(p=>!p.Done && !p.Running) && server.Returned.IndexOf(server.Inputs.IndexOf(next[2].Source)+1)<server.Returned.IndexOf(server.Inputs.IndexOf(next[1].Source)+1),
                    "out-of-order service failure stops new requests and retains successful siblings");
                server.SourceDelay=null;server.Reject=null;server.Latency=null;server.Delay=25;
                ClickReader(w,"TranslateAll");
                await WaitFor(idle);
                Check(server.Calls==23 && next.All(r=>r.Done && r.Output==TimedTransport.Answer(r.Source)) &&
                    server.Inputs.Count(x=>x==next[2].Source)==2 && server.Inputs.Count(x=>x==next[3].Source)==1,
                    "manual resume retries only unfinished rows");
                server.Latency=n=>n==24?10:5000;
                ClickReader(w,"RefreshTranslations");
                await WaitFor(()=>server.Active==4);
                ClickReader(w,"Stop");
                await WaitFor(()=>server.Active==0);
                Check(next.All(r=>r.Done && r.Output==TimedTransport.Answer(r.Source) && !r.Running),
                    "interrupted refresh keeps all prior answers");
                server.Latency=null;
                var repeats=rows(201);
                repeats[2]=new Passage(3,repeats[1].Source);
                repeats[5]=new Passage(6,repeats[1].Source);
                reader.Load(t=>Task.FromResult(new Reading("Repeats",repeats)),0);
                await WaitFor(idle);
                ClickReader(w,"TranslateAll");await WaitFor(idle);
                Check(server.Inputs.Count(x=>x==repeats[1].Source)==1 && repeats.All(r=>r.Output==TimedTransport.Answer(r.Source)),
                    "duplicates inside and across reader groups are billed once");
                var blocked=rows(301);
                blocked[2]=new Passage(3,DemoOptions().Key);
                reader.Load(t=>Task.FromResult(new Reading("Protected",blocked)),0);
                await WaitFor(idle);
                int before=server.Calls;
                ClickReader(w,"TranslateAll");await WaitFor(idle);
                Check(server.Calls==before+1 && server.Inputs.Last()==blocked[0].Source && blocked.Skip(1).All(r=>!r.Done && !r.Running),
                    "reject sensitive inputs before dispatching the reader group");
                ReadingMemory.Enabled=true;
                var partial=rows(401);
                reader.Load(t=>Task.FromResult(new Reading("Partial",partial)),0);
                await WaitFor(idle);
                int start=server.Calls;
                server.SourceDelay=s=>s==partial[0].Source?10:s==partial[2].Source?100:5000;
                ClickReader(w,"TranslateAll");
                await WaitFor(()=>server.Calls==start+5 && server.Active==3);
                await Task.Delay(200);
                bool visible=partial[2].Done;
                ClickReader(w,"Stop");await WaitFor(()=>server.Active==0);
                Check(visible && partial[0].Done && partial[2].Done && partial.Count(r=>r.Done)==2 && partial.All(r=>!r.Running),
                    "fast sibling is visible immediately and survives Stop while other replies are pending");
                var restored=rows(401);
                reader.Load(t=>Task.FromResult(new Reading("Partial",restored)),0);await WaitFor(idle);
                Check(restored[0].Done && restored[2].Done && restored.Count(r=>r.Done)==2 && server.Calls==start+5,
                    "reopening a cancelled job reuses exactly the completed answers without a request");
                // Stop exactly as the leading result becomes visible, before
                // the next dispatcher continuation has a chance to run.
                var edge=rows(601);
                reader.Load(t=>Task.FromResult(new Reading("Last tick",edge)),0);await WaitFor(idle);
                bool clicked=false;
                edge[1].PropertyChanged+=delegate {
                    if(!clicked && edge[1].Done) {clicked=true;ClickReader(w,"Stop");}
                };
                server.SourceDelay=s=>s==edge[0].Source?10:s==edge[1].Source?60:5000;
                int previous=server.Calls;
                ClickReader(w,"TranslateAll");
                await WaitFor(()=>clicked && idle() && server.Active==0);
                var reopened=rows(601);
                reader.Load(t=>Task.FromResult(new Reading("Last tick",reopened)),0);await WaitFor(idle);
                Check(server.Calls==previous+5 && edge.Count(r=>r.Done)==2 && reopened.Count(r=>r.Done)==2 &&
                    reopened.Take(2).All(r=>r.Output==TimedTransport.Answer(r.Source)) && reopened.Skip(2).All(r=>!r.Running),
                    "stopping at the instant of display saves the leading reply and no partial neighbours");
                ReadingMemory.Enabled=false;
                Check(server.Peak==4 && server.Active==0,"reader concurrency is bounded and fully drained");
                var busy=rows(501);
                server.SourceDelay=null;server.Delay=25;
                server.FailAt=server.Calls+3;
                reader.Load(t=>Task.FromResult(new Reading("Busy",busy)),0);await WaitFor(idle);
                ClickReader(w,"TranslateAll");await WaitFor(idle);
                Check(busy.Count(p=>p.Done)==4 && server.Calls==server.FailAt+2,"no automatic retry after a rate limit");
                server.Peak=0;
                ClickReader(w,"TranslateAll");await WaitFor(idle);
                Check(server.Peak==1 && busy.All(p=>p.Output==TimedTransport.Answer(p.Source)) && server.Active==0,
                    "manual retry on a limited route is serial and skips completed rows");
            } finally {w.Close();}
        }
        static string OneReply(string answer) {
            return "data: "+new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta=answer})+
                "\n\ndata: {\"type\":\"response.completed\"}\n\n";
        }
        static void PassageCoverageChecks() {
            const string question="Do you think you will continue to practise together after school";
            const string task="This procedure builds a DAG from the observations and the selected variables.";
            string shortened=ReadingLanguage.ContextReview(question,"你认为放学后");
            string missing=ReadingLanguage.ContextReview(task,"该过程使用观测数据和所选的变量。");
            Check(shortened!=null && shortened.Contains("提问内容"),"shortened survey question is flagged");
            Check(missing!=null && missing.Contains("DAG"),"omitted model identifier is flagged");
            Check(ReadingLanguage.ContextReview(question,"你认为放学以后你们还会继续一起练习吗？")==null,
                "complete question passes");
            Check(ReadingLanguage.ContextReview(task,"此过程根据观测结果和所选变量构建一个 DAG。")==null,
                "retained model passes");
            Check(ReadingLanguage.ContextReview(task.Replace("a DAG","a network"),"这个过程根据观察结果和所选变量构建网络。")==null,
                "ordinary noun is not an identifier");
            Check(ReadingLanguage.ContextReview("Who participated?","谁参加了？")==null,"short question passes");
            var demo=new DocumentBatch.Item();
            demo.Flag(task,"该过程使用观测数据和所选的变量。",null);
            Check(demo.Warnings==1 && demo.Review.Count==1 && demo.Review[0][1]==task &&
                demo.Review[0][2]=="该过程使用观测数据和所选的变量。","coverage check is advisory");
            demo.Flag(question,"你认为放学后","已有提示");
            Check(demo.Review.Count==2 && demo.Review[1][0]=="已有提示","coverage check leaves prior alert intact");
        }

        static async Task PdfDelimiterChecks() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            var stub=new Fake();
            var client=new TranslationClient(stub);
            var batch=new DocumentBatch(client);
            var item=new DocumentBatch.Item{Direction=1};
            int n=0;
            foreach(var tag in new[]{"[E\u200b\u200bND]","［ \u200dＥ\uFE0FＮ\u00adＤ\uFEFF］",
                "【e\u034fn\tD\u2060】","[\nE\u200cN\u202fD ]"}) {
                string s="a short final clause about survey reports "+(++n)+" and a review";
                stub.body=OneReply("调查报"+tag+"告"+tag);
                string answer=await batch.TranslateText(item,o,s,CancellationToken.None);
                Check(answer=="调查报告" && stub.calls==n && PdfReply.HasStop(tag) &&
                    ((string)stub.request["instructions"]).Contains("literal marker"),
                    "spaced PDF stop is removed without clipping or replay "+n);
                Check(DocumentBatch.ModifiedClause(new[]{"The instrument used a "+tag+" for a ","{v1}"," diameter tube."},0)==null,
                    "a literal stop in a modifier is not reserved for the response");
            }
            const string literal="an [E\u200bND] label";
            stub.body=OneReply("标签 [E\u200bND]");
            string result=await batch.TranslateText(item,o,literal,CancellationToken.None);
            Check(!((string)stub.request["instructions"]).Contains("literal marker") &&
                PdfReply.HasStop(result),"a spaced marker present in the input is preserved");
            stub.body=OneReply("甲\u200b乙[END1]、[EN-D]、[E.N.D]、END 组[END]");
            result=await batch.TranslateText(item,o,"a report of all study labels",CancellationToken.None);
            Check(result=="甲\u200b乙[END1]、[EN-D]、[E.N.D]、END 组",
                "unrelated spacing, labels and literal letters do not change");
            stub.body=OneReply("\u2060[E\u200bND]\u200b");
            bool refused=false;
            try {await batch.TranslateText(item,o,"a longer section that has no translation",CancellationToken.None);}
            catch(InterruptedRequest e) {refused=e.MarkerOnly;}
            Check(refused,"formatting alone after removing a stop cannot pass as a translation");
            var field=new DocumentBatch.Item{Direction=1};
            var resultField=await batch.GroupForTest(field,o,"xyVar");
            Check(resultField.Single()=="xyVar" && field.Review.Count==1 && field.Review[0][0].Contains("短字段原文"),
                "an invisible marker alone on a short field keeps the original with a warning");
            string alias="Ｑ\u200dＺ\uFEFFＸ";
            var reply=new PdfReply();
            Check(reply.Locate("在"+alias+"处。")=="在…处" && reply.Gap==1 && !reply.Check &&
                !reply.NeedsObject("The compound was named "+alias+" and the","") &&
                !reply.NeedsObject("The compound was named after","Term: "+alias),
                "a spaced alias has one position and cannot collide with the source or glossary");
            Check(PdfReply.InsertModifier("直径为"+alias+"的管","{v3}")=="直径为{v3}的管" &&
                PdfReply.InsertModifier("直径为"+alias+"或QZX的管","{v3}")==null,
                "alias placement never guesses between two candidates");
            stub.body=OneReply("测试样品和溶剂的分析");
            const string title="Analysis of Test Samples and Solvents";
            result=await batch.TranslateText(item,o,title,CancellationToken.None);
            Check(result=="测试样品和溶剂的分析" &&
                !((string)stub.request["instructions"]).Contains("literal marker"),
                "a standalone title uses the ordinary request");
            stub.body=OneReply("测试样品和溶剂的分析[END]");
            result=await batch.TranslateText(item,o,title+"{v1}",CancellationToken.None);
            Check(result=="测试样品和溶剂的分析{v1}" &&
                ((string)stub.request["instructions"]).Contains("literal marker"),
                "a title ending at a formula retains its own fragment request");
        }
        static async Task EmptyFieldChecks() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            foreach(string code in new[]{"xvar","x_ID_3","LabelCode","  labelkey  "}) {
                var body=new Fake {body=OneReply(" [END] 【ＥＮＤ】 ")};
                int decisions=0;
                var batch=new DocumentBatch(new TranslationClient(body)){
                    RetryInterrupted=()=>{decisions++;return Task.FromResult(false);}
                };
                for(int file=0;file<2;file++) {
                    var item=new DocumentBatch.Item{Direction=1};
                    var result=await batch.GroupForTest(item,o,code,code);
                    Check(result.SequenceEqual(new[]{code,code}) && item.DoneBlocks==2 &&
                        item.Review.Count==1 && item.Review[0][0].Contains("保留短字段原文") &&
                        item.Review[0][1]==code && item.Review[0][2]==code && decisions==0 &&
                        body.calls==1 && batch.CompletedForTest==0,
                        "short field stays visible, flagged in each PDF, never stored as a translation");
                }
            }
            foreach(var input in new[]{"when they arrived at","somelonguntranslatablefield","cohortname{v1}","This appears in the complete table"}) {
                var stub=new Fake{body=OneReply("[END]")};
                var group=new DocumentBatch(new TranslationClient(stub));
                var item=new DocumentBatch.Item{Direction=1};
                int choices=0;
                group.RetryInterrupted=()=>{choices++;return Task.FromResult(false);};
                bool rejected=false;
                try {await group.GroupForTest(item,o,input);}catch(InterruptedRequest err){rejected=err.MarkerOnly;}
                Check(rejected && stub.calls==1 && choices==1 && item.DoneBlocks==0 &&
                    item.Review.Count==0 && group.CompletedForTest==0,
                    "an unusable reply cannot silently replace prose or a protected slot");
            }
            foreach(string response in new[]{"[END]","  ","译文：[END]"}) {
                var stub=new Fake{body=OneReply(response)};
                var batch=new DocumentBatch(new TranslationClient(stub));
                var item=new DocumentBatch.Item{Direction=1};
                const string saved="The figures were already prepared";
                stub.body=OneReply("图已备好[END]");
                await batch.GroupForTest(item,o,saved);
                stub.body=OneReply(response);
                int decisions=0;
                batch.RetryInterrupted=()=>{
                    decisions++;stub.body=OneReply("这是确认后返回的译文[END]");
                    return Task.FromResult(stub.calls==2);
                };
                var result=await batch.GroupForTest(item,o,"The paragraph below was retained");
                var final=await batch.GroupForTest(item,o,saved);
                Check(decisions==1 && result.Single()=="这是确认后返回的译文" &&
                    final.Single()=="图已备好" && stub.calls==3 && batch.CompletedForTest==2,
                    "empty translation is retried only on confirmation, preserving completed paragraphs");
            }
            foreach(string reply in new[]{OneReply(" "),OneReply("标签[END]"),
                "data: {\"type\":\"response.refusal.delta\"}\n\n",
                "data: {\"type\":\"response.incomplete\"}\n\n"}) {
                var stub=new Fake{body=reply};
                int offers=0;
                var batch=new DocumentBatch(new TranslationClient(stub)){
                    RetryInterrupted=()=>{offers++;return Task.FromResult(false);}
                };
                var item=new DocumentBatch.Item{Direction=1};
                string answer=null;
                try {answer=(await batch.GroupForTest(item,o,"fieldabc")).Single();}catch(Problem){}
                Check(stub.calls==1 && (reply.Contains("标签")?answer=="标签":answer==null) &&
                    offers==(reply==OneReply(" ")?1:0) && item.Review.All(z=>!z[0].Contains("保留短字段原文")),
                    "real content, an empty stream, refusal and incomplete responses remain distinct");
            }
        }
        static async Task CloudFragmentBoundaries() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            string part="The team packed the parcel";
            string expected="小组把包裹打包好";
            string unmapped=Char.ConvertFromUtf32(0x4e880);
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply(expected+"[END]")};
            var client=new TranslationClient(stub);
            var batch=new DocumentBatch(client);
            string original=part+"{v1}";
            string first=await batch.TranslateText(item,o,original,CancellationToken.None);
            string again=await batch.TranslateText(item,o,original,CancellationToken.None);
            Check(first==expected+"{v1}" && first==again && stub.calls==1 &&
                (string)stub.request["input"]==part && ((string)stub.request["instructions"]).Contains("[END]"),
                "fragment marker removed once before caching without a paid retry or a source placeholder");
            stub.body=OneReply("这项[END]研究");
            first=await batch.TranslateText(item,o,"The entire study",CancellationToken.None);
            Check(first=="这项研究","an early response marker never clips valid text");
            stub.body=OneReply("样本［ＥＮＤ］");
            first=await batch.TranslateText(item,o,"The whole sample",CancellationToken.None);
            Check(first=="样本","a fullwidth response marker does not reach the document");
            stub.body=OneReply("完整的答案");
            first=await batch.TranslateText(item,o,"The whole answer",CancellationToken.None);
            Check(first=="完整的答案" && stub.calls==4,"a missing marker keeps usable content without another request");
            stub.body=OneReply("按病例分组END");
            first=await batch.TranslateText(item,o,"classified by case",CancellationToken.None);
            Check(first=="按病例分组","bare suffix on a marked fragment");
            stub.body=OneReply("单词END");
            first=await batch.TranslateText(item,o,"The literal word END",CancellationToken.None);
            Check(first=="单词END","literal unbracketed END stays intact");
            Check(ReadingLanguage.ReviewCloudFragment(part,"样本】【。")=="样本。" &&
                ReadingLanguage.ReviewCloudFragment("x】【。","甲】【。")=="甲】【。","keep sentence endings after stray delimiters");
            stub.body=OneReply("在 [END] 之前");
            first=await batch.TranslateText(item,o,"Before [END] the token",CancellationToken.None);
            Check(first=="在 [END] 之前" && !((string)stub.request["instructions"]).Contains("literal marker"),
                "a literal source marker is ordinary content");
            stub.body=OneReply("末尾[END]");
            first=await client.Translate(o,part,delegate{},CancellationToken.None);
            Check(first=="末尾[END]" && !((string)stub.request["instructions"]).Contains("literal marker"),
                "ordinary translation and reader prompts remain untouched");
            await batch.TranslateText(item,o,"This is a complete sentence.",CancellationToken.None);
            Check(!((string)stub.request["instructions"]).Contains("literal marker"),"complete sentences use the original prompt");
            await batch.TranslateText(item,o,"in the city that also hosts the meetings.",CancellationToken.None);
            Check(!((string)stub.request["instructions"]).Contains("literal marker"),
                "a continuation with a full stop uses the ordinary request");
            await batch.TranslateText(item,o,"in the city that also hosts the meetings",CancellationToken.None);
            Check(((string)stub.request["instructions"]).Contains("literal marker"),
                "a clipped final phrase still requests a marker");
            stub.body=OneReply("[END]");
            bool refused=false;
            try {await batch.TranslateText(item,o,"When they arrived at",CancellationToken.None);} catch(Problem) {refused=true;}
            Check(refused,"an empty marked response cannot become a successful blank translation");
            item=new DocumentBatch.Item{Direction=1};
            stub.body=OneReply(expected+unmapped+"[END]");
            original=part+"{v2}";
            batch=new DocumentBatch(client);
            first=await batch.TranslateText(item,o,original,CancellationToken.None);
            again=await batch.TranslateText(item,o,original,CancellationToken.None);
            Check(first==expected+"{v2}" && first==again && item.Warnings==1 && item.Review[0][2]==expected,
                "an unassigned glyph is removed and flagged once for review");
            Check(ReadingLanguage.ReviewCloudFragment(part,"样本】【")=="样本" &&
                ReadingLanguage.ReviewCloudFragment("Example: "+unmapped,"示例"+unmapped)=="示例"+unmapped &&
                ReadingLanguage.ReviewCloudFragment("A】【","甲】【")=="甲】【" &&
                ReadingLanguage.ReviewCloudFragment(part,"实验组🧫")=="实验组🧫" &&
                ReadingLanguage.ReviewCloudFragment(part,"数学符号𝜷")=="数学符号𝜷" &&
                ReadingLanguage.ReviewCloudFragment(part,"汉字𠀋")=="汉字𠀋",
                "quoted symbols, rare CJK and mathematical letters are preserved");
            int count=stub.calls;
            foreach(string label in new[]{"score{v1}raw{v2}mood{v3}t","scale{v1}patient{v2}test{v3}total{v4}x",
                "SKL{v1}TimePoint","STAT ScoreMean{v1}","tot scale score x{v1}","XQJ"}) {
                first=await batch.TranslateText(item,o,label,CancellationToken.None);
                Check(first==label && stub.calls==count,"keep compact indexed field names out of the model");
            }
            foreach(var fixture in new[]{
                new[]{"Patients aged {v1}years, all male","Patients（{v1}岁）， all male"},
                new[]{"aged {v1}years","年龄为{v1}岁"},
                new[]{"Adults {v1}years of age.","Adults {v1}岁。"},
                new[]{"the {v1}year age group","the {v1}岁年龄组"},
                new[]{"participants (aged 75–84 and {v1}years)","participants（75–84岁和{v1}岁）"},
                new[]{"follow-up for {v1}years","follow-up for {v1}years"},
                new[]{"wine aged {v1}years","wine aged {v1}years"},
                new[]{"the shelf life was {v1}years","the shelf life was {v1}years"},
                new[]{"from 1977 to 2010.{v1}Next","1977至2010.{v1}Next"},
                new[]{"between 1990 and 2011.{v1}","1990至2011.{v1}"},
                new[]{"12.5% ({v1}.8% to 13.2%) and others","12.5% ({v1}.8% 至 13.2%) and others"},
                new[]{"{v1}.6% to {v2}.8%","{v1}.6% to {v2}.8%"},
                new[]{"children aged {v1}years. Men aged {v2}years.","children（{v1}岁）。 Men（{v2}岁）。"}
            }) {
                var units=DocumentBatch.Slots.Split(fixture[0]);
                DocumentBatch.BindUnits(units);
                string joined=String.Concat(units);
                Check(joined==fixture[1] && DocumentBatch.Preserved(fixture[0],joined),"bind split units without moving a protected slot: "+fixture[0]+" / "+joined);
            }
            string data=Catalog.Data;
            Lexicon.Close();
            Catalog.Data=Path.Combine(Path.GetTempPath(),"pdf-glossary-"+Guid.NewGuid().ToString("N"));
            try {
                Directory.CreateDirectory(Catalog.Data);
                Lexicon.Change(new[]{new[]{"XQJ","自选缩写"},new[]{"sample bag","样品袋"},new[]{"rawscore","原始值"}});
                var glossary=new DocumentBatch(client);
                int labelCalls=stub.calls;
                first=await glossary.TranslateText(item,o,"Reg. FE",CancellationToken.None);
                Check(first=="Reg. FE" && stub.calls==labelCalls,"preserve short statistical column codes without guessing a definition");
                first=await glossary.TranslateText(item,o,"XQJ",CancellationToken.None);
                Check(first=="自选缩写","a custom term takes precedence over initialism protection");
                stub.body=OneReply("样品袋[END]");
                first=await glossary.TranslateText(item,o,"They brought a sample bag with",CancellationToken.None);
                Check(first=="样品袋[END]" && !((string)stub.request["instructions"]).Contains("literal marker"),
                    "a personal terminology prompt remains unmodified");
                stub.body=OneReply("测试");
                first=await glossary.TranslateText(item,o,"study{v1}rawscore{v2}item{v3}x",CancellationToken.None);
                Check(first.Contains("{v1}原始值{v2}"),"a glossary still applies to components of an indexed name");
                var reverse=DemoOptions();reverse.Direction=2;reverse.ReadingText=true;
                var chinese=new DocumentBatch.Item{Direction=2};
                stub.body=OneReply("Test [END]");
                first=await glossary.TranslateText(chinese,reverse,"展示结果的 test",CancellationToken.None);
                Check(first=="Test [END]" && !((string)stub.request["instructions"]).Contains("literal marker"),
                    "Chinese to English keeps the original instructions and response");
            } finally {Lexicon.Close();Catalog.Data=data;}
        }
        static async Task WrappedAddressRows() {
            var options=DemoOptions();options.Direction=1;options.ReadingText=true;
            var item=new DocumentBatch.Item{Direction=1};
            const string leading="Details can be found here: ",marker="{v17}.13";
            Func<string,Fake> reply=text=>new Fake {body=
                "data: "+new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta="详见："+text})+
                "\n\ndata: {\"type\":\"response.completed\"}\n\n"};
            int verified=0,rejected=0;
            foreach(string address in new[]{"https://example.org/ resources/DOC","https://example. org/data/AAB",
                       "https://example.org/file-  name","www.example.org/ refs/info?item",
                       "10.12345/ label/AAB","https://example.org/\tdata/report"}) {
                string sample=leading+address+marker;
                string joined=address.Replace(" ","").Replace("\t","");
                var fake=reply(joined);
                var batch=new DocumentBatch(new TranslationClient(fake));
                string answer=await batch.TranslateText(item,options,sample,CancellationToken.None);
                if(fake.calls!=1 || answer!="详见："+address+marker ||
                   !DocumentBatch.Preserved(sample,answer) || DocumentBatch.Preserved(sample,"详见："+joined+marker))
                    throw new Exception("Lost protected link spacing "+address);
                if(await batch.TranslateText(item,options,sample,CancellationToken.None)!=answer || fake.calls!=1)
                    throw new Exception("Incorrect wrapped link cache");
                verified++;
                foreach(string changed in new[]{joined.Replace("example","edited").Replace("12345","67890"),
                                               joined+"-edited",joined+"{v81}"}) {
                    var broken=reply(changed);
                    bool stopped=false;
                    try {await new DocumentBatch(new TranslationClient(broken)).TranslateText(item,options,sample,CancellationToken.None);}
                    catch(Problem err) {stopped=err.Message.Contains("格式标记");}
                    if(!stopped || broken.calls!=1)throw new Exception("Accepted altered wrapped link "+changed);
                    rejected++;
                }
            }
            Check(verified==6,"restore only the original wrapping of six marked PDF links without another model request");
            Check(rejected==18,"edited targets, extensions and injected markers still interrupt the PDF job");
        }
        static async Task RepeatedLayoutRows() {
            var server=new TimedTransport{Delay=80};
            var batch=new DocumentBatch(new TranslationClient(server));
            var o=DemoOptions();o.ReadingText=true;o.Direction=1;
            var item=new DocumentBatch.Item{Direction=1};
            string header="Group 73 did not record any change in the annual report.",other=SampleParagraph(74);
            int checks=0;
            item.Trace=(s,t,note)=>{if(s==header) Interlocked.Increment(ref checks);};
            var output=await batch.GroupForTest(item,o,header,other,header);
            Check(output.SequenceEqual(new[]{header,other,header}.Select(TimedTransport.Answer)) &&
                server.Calls==2 && server.Peak==2 && item.DoneBlocks==3 && item.DoneEnglish==header.Length*2+other.Length,
                "identical headers keep every position and progress while distinct rows run together");
            Check(checks==1 && item.Review.Count(r=>r[1]==header)==1,
                "a repeated page header in one PDF group produces one review entry like a serial cache hit");
            string retry=SampleParagraph(75);
            server.Reject=retry;
            bool failed=false;
            try {await batch.GroupForTest(item,o,retry,retry,retry);}
            catch(Problem) {failed=true;}
            Check(failed && server.Calls==3 && item.DoneBlocks==3,"duplicate group failure is shared without partial progress");
            server.Reject=null;
            var recovered=await batch.GroupForTest(item,o,retry,retry,retry);
            Check(recovered.Length==3 && recovered.All(s=>s==TimedTransport.Answer(retry)) &&
                server.Calls==4 && item.DoneBlocks==6,"retry translates a repeated group once and returns all positions");
        }
        static async Task PieceSharing() {
            var server=new TimedTransport{Delay=100};
            var batch=new DocumentBatch(new TranslationClient(server));
            var item=new DocumentBatch.Item{Direction=1};
            var o=DemoOptions();o.ReadingText=true;o.Direction=1;
            Func<int,string> sample=n=>"<b"+n+">"+SampleParagraph(45)+"</b"+n+">";
            var results=await Task.WhenAll(Enumerable.Range(1,3).Select(n=>
                batch.TranslateText(item,o,sample(n),CancellationToken.None)));
            Check(server.Calls==1 && results.Select((s,n)=>DocumentBatch.Preserved(sample(n+1),s)).All(x=>x),
                "simultaneous formatted duplicates share one request and restore independent tags");
            o.Model="second-model";
            await batch.TranslateText(item,o,sample(4),CancellationToken.None);
            o.Biomedical=true;
            await batch.TranslateText(item,o,sample(5),CancellationToken.None);
            o.DefaultMode=TranslationMode.Extended;
            await batch.TranslateText(item,o,sample(6),CancellationToken.None);
            Check(server.Calls==4,"fragment reuse is isolated by model, terminology context and translation style");
            server.FailAt=5;
            var failed=SampleParagraph(50);
            bool rejected=false;
            try {await batch.TranslateText(item,o,failed,CancellationToken.None);}
            catch(Problem) {rejected=true;}
            var answer=await batch.TranslateText(item,o,failed,CancellationToken.None);
            Check(rejected && server.Calls==6 && answer==TimedTransport.Answer(failed),
                "failed fragment never enters the completed cache");
            var aborted=SampleParagraph(51);
            server.Delay=5000;
            bool cancelled=false;
            using(var stop=new CancellationTokenSource()) {
                var task=batch.TranslateText(item,o,aborted,stop.Token);
                await WaitFor(()=>server.Active==1);
                stop.Cancel();
                try {await task;} catch(OperationCanceledException) {cancelled=true;}
            }
            server.Delay=5;
            var retried=await batch.TranslateText(item,o,aborted,CancellationToken.None);
            Check(cancelled && server.Active==0 && server.Calls==8 && retried==TimedTransport.Answer(aborted),
                "cancelled fragment can be translated again without a stale result or dangling request");
        }
        // Exercise all flush sizes explicitly, independent of how many
        // paragraphs the PDF workers happen to offer in the same 12 ms.
        static async Task InterruptedWindows() {
            foreach(int count in new[]{1,2,3,4}) foreach(bool cancel in new[]{false,true}) {
                var server=new TimedTransport {Delay=8000,FailAt=cancel?0:count,
                    Latency=n=>n==count && !cancel?200:8000};
                var o=DemoOptions();o.Direction=1;o.ReadingText=true;
                var item=new DocumentBatch.Item {Direction=1};
                var batch=new DocumentBatch(new TranslationClient(server));
                string[] inputs=Enumerable.Range(901,count).Select(SampleParagraph).ToArray();
                bool stopped=false;
                using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30))) {
                    var task=batch.GroupForTest(item,o,stop.Token,inputs);
                    if(cancel) {
                        await WaitFor(()=>server.Active==count || task.IsCompleted);
                        stop.Cancel();
                    }
                    try {await task;}
                    catch(OperationCanceledException) {stopped=cancel;}
                    catch(Problem) {stopped=!cancel;}
                }
                Check(stopped && server.Peak==count && server.Active==0 && server.Calls==count &&
                    server.Returned.Count==(cancel?0:1) && item.DoneBlocks==0,
                    (cancel?"cancelled":"limited")+" window of "+count+" settles every pending request");
            }
        }
        static async Task LayoutInterruptions() {
            var path=TimedPdf();
            try {
                foreach(bool cancel in new[]{false,true}) {
                    var pending=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var server=new TimedTransport{Latency=n=>{
                        if(n==2)pending.TrySetResult(true);
                        return n==1?15:n==2 && !cancel?150:8000;
                    },FailAt=cancel?0:2};
                    var folder=Path.Combine(Path.GetTempPath(),"check-"+Guid.NewGuid().ToString("N"));
                    var client=new TranslationClient(server);
                    var batch=new DocumentBatch(client){
                        Profile=DemoOptions(),Destination=folder,Output="both",Confirm=estimate=>Task.FromResult(true)
                    };
                    batch.Files.Add(new DocumentBatch.Item{File=path});
                    batch.Files.Add(new DocumentBatch.Item{File=path});
                    bool stopped=false;
                    using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(60))) {
                        var task=batch.Run(stop.Token);
                        if(cancel) {
                            // The PDF engine loads before any HTTP traffic.
                            // Exercise cancellation at the first outstanding
                            // group, with the same one-minute batch deadline.
                            await Task.WhenAny(task,pending.Task);
                            stop.Cancel();
                        }
                        try {await task;}
                        catch(OperationCanceledException) {stopped=cancel;}
                        catch(Problem) {stopped=!cancel;}
                    }
                    var other=DemoOptions();other.Model="other";
                    Check(client.DocumentWidth(batch.Profile)==(cancel?4:1) && client.DocumentWidth(other)==4 &&
                        client.DocumentWidth(new Options())==1,"only the limited model is slowed on retry");
                    Console.WriteLine("group cancel={0} stopped={1} calls={2} active={3} peak={4} busy={5} saved={6} working={7} output={8}",
                        cancel,stopped,server.Calls,server.Active,server.Peak,BabelRuntime.Busy,batch.Files.Sum(x=>x.Saved.Count),
                        batch.Files.Count(p=>Directory.Exists(p.Folder)),Directory.GetFiles(folder).Length);
                    Check(stopped && server.Calls>=2 && server.Calls<=5 && server.Active==0 &&
                        server.Peak==server.Calls-1 && !BabelRuntime.Busy && batch.Files[0].DoneBlocks==1 &&
                        batch.Files[1].DoneBlocks==0 && server.Returned.SequenceEqual(cancel?new[]{1}:new[]{1,2}) &&
                        batch.Files.All(p=>p.Saved.Count==0 && !Directory.Exists(p.Folder)) && Directory.GetFiles(folder).Length==0,
                        (cancel?"cancelled":"rate-limited")+" PDF group stops all requests, protects the next file and leaves no partial output");
                }
            } finally {File.Delete(path);}
        }
        static async Task RetryPdfJob() {
            // Break the connection near the end of a real two-page layout.
            // Only the transport is simulated. The same Python process must
            // finish both outputs in the original order after the decision.
            var backend=new TimedTransport{DisconnectAt=22,Latency=n=>n==22?40:5};
            var seen=new Dictionary<string,string>();
            int approved=0,retried=0,atBreak=0;
            var batch=new DocumentBatch(new TranslationClient(backend)){
                Destination=Path.Combine(Path.GetTempPath(),"manual-"+Guid.NewGuid().ToString("N")),
                Output="both",Profile=DemoOptions(),
                Confirm=estimate=>{approved++;return Task.FromResult(estimate.Pages==2);},
                RetryInterrupted=async ()=>{
                    retried++;
                    atBreak=backend.Calls;
                    await Task.Delay(80);
                    return atBreak==backend.Calls && backend.Active==0 && BabelRuntime.Busy;
                }
            };
            var path=TimedPdf();
            var item=new DocumentBatch.Item{File=path,TraceLayout=(input,result)=>seen.Add(input,result)};
            batch.Files.Add(item);
            try {
                using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60)))
                    await batch.Run(deadline.Token);
                Check(item.Error==null && approved==1 && retried==1 && atBreak>=22 && atBreak<=25 &&
                    item.Saved.Count==2 && item.Saved.All(File.Exists) && item.DoneBlocks==28 &&
                    seen.Count==28 && seen.All(r=>r.Value==TimedTransport.Answer(r.Key)),
                    "manual resume in a running PDF keeps all rows and saves both output formats");
                Check(backend.Calls>=29 && backend.Calls<=32 && backend.Active==0 &&
                    backend.Inputs.Take(18).All(s=>backend.Inputs.Count(t=>s==t)==1) &&
                    batch.Profile.Usage.Requests==28 && !BabelRuntime.Busy && !Directory.Exists(item.Folder),
                    "resumed PDF does not repeat earlier work or leak streams and temporary files");
            } finally {File.Delete(path);}
        }
        static async Task InterruptedRequests() {
            // No earlier group is replayed. An interrupted sibling may have
            // been sent already, so every retry needs its own user action.
            var o=DemoOptions();o.ReadingText=true;o.Direction=1;
            var texts=new[]{SampleParagraph(11),SampleParagraph(12),SampleParagraph(11),SampleParagraph(13)};
            // Preparation runs in parallel. The first HTTP request need not
            // belong to the first paragraph. Observe the actual completion,
            // then fail the second request while the third is still running.
            var gate=new TaskCompletionSource<bool>();
            var server=new TimedTransport{DisconnectAt=2,HoldRejection=gate.Task,Latency=n=>n==3?30000:0};
            var job=new DocumentBatch(new TranslationClient(server));
            var item=new DocumentBatch.Item{Direction=1};
            int offers=0;
            job.RetryInterrupted=()=>{
                offers++;return Task.FromResult(server.Active==0 && server.Calls==3);
            };
            var interrupted=job.GroupForTest(item,o,texts);
            try {await WaitFor(()=>server.Calls==3 && job.CompletedForTest==1);}
            finally {gate.TrySetResult(true);}
            var result=await interrupted;
            Check(offers==1 && server.Calls==5 && server.Inputs.Count(t=>t==server.Inputs[0])==1 &&
                server.Inputs.Skip(3).OrderBy(t=>t).SequenceEqual(server.Inputs.Skip(1).Take(2).OrderBy(t=>t)) &&
                item.DoneBlocks==4 && item.DoneEnglish==texts.Sum(t=>t.Length) &&
                result.SequenceEqual(texts.Select(TimedTransport.Answer)),"manual retry retains completed slots and restores a cancelled sibling");
            // A separate action can be rate-limited while a full window
            // is being admitted. This forces the first PDF error to arrive
            // before any sibling starts without relying on clock timing.
            server=new TimedTransport{Delay=0,FailAt=1};
            var client=new TranslationClient(server);
            item=new DocumentBatch.Item{Direction=1};
            int decisions=0;
            job=new DocumentBatch(client){
                GroupReadyForTest=async ()=>{
                    bool limited=false;
                    try {await client.Generate(o,SampleParagraph(99),"Translate",delegate{},CancellationToken.None);}
                    catch(Problem){limited=true;}
                    Check(limited && client.DocumentWidth(o)==1,"a second action reduced the in-flight window");
                    server.FailAt=2;server.Status=504;
                },
                RetryInterrupted=()=>{decisions++;return Task.FromResult(server.Calls==2);}
            };
            result=await job.GroupForTest(item,o,texts);
            Check(result.SequenceEqual(texts.Select(TimedTransport.Answer)) && item.DoneBlocks==4 &&
                decisions==1 && server.Peak==1 && server.Calls==5 &&
                server.Inputs.Skip(2).SequenceEqual(texts.Distinct()),
                "gateway timeout before a sibling starts preserves all slots");
            foreach(int status in new[]{408,502,503,504,401,402,403,429,422,404}) {
                var backend=new TimedTransport{Delay=0,FailAt=1,Status=status};
                var batch=new DocumentBatch(new TranslationClient(backend));
                int asked=0;
                batch.RetryInterrupted=()=>{asked++;return Task.FromResult(false);};
                bool rejected=false;
                try {await batch.GroupForTest(new DocumentBatch.Item{Direction=1},o,texts[0]);}
                catch(Problem) {rejected=true;}
                bool recover=status==408 || status>=502;
                Check(rejected && backend.Calls==1 && asked==(recover?1:0),"no automatic retry or change of account after HTTP "+status);
            }
            using(var stop=new CancellationTokenSource()) {
                var backend=new TimedTransport{Delay=0,DisconnectAt=1};
                var batch=new DocumentBatch(new TranslationClient(backend));
                batch.RetryInterrupted=()=>{stop.Cancel();return Task.FromResult(true);};
                bool cancelled=false;
                try {await batch.GroupForTest(new DocumentBatch.Item{Direction=1},o,stop.Token,texts[0]);}
                catch(OperationCanceledException) {cancelled=true;}
                Check(cancelled && backend.Calls==1 && backend.Active==0,"cancellation wins even during approval");
            }
            // Exercise the actual inline decision on the isolated WPF dispatcher.
            var doc=new DocumentWindow(new TranslationClient(new TimedTransport()),()=>new Options(),delegate{});
            try {
                var panel=(Border)doc.Window.FindName("RetryPanel");
                var button=(Button)doc.Window.FindName("RetryMissing");
                Check(panel.Visibility==Visibility.Collapsed && button!=null,"no retry action until an interruption");
                int notes=0;
                doc.Notify=x=>{notes++;};
                var approval=doc.RetryDecision(CancellationToken.None,TimeSpan.FromSeconds(5));
                Check(panel.Visibility==Visibility.Visible && !approval.IsCompleted && notes==1,"background PDF offers an inline decision and one notification");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(await approval && panel.Visibility==Visibility.Collapsed,"only the dedicated retry button approves");
                using(var token=new CancellationTokenSource()) {
                    var pending=doc.RetryDecision(token.Token,TimeSpan.FromSeconds(5));
                    token.Cancel();
                    Check(!await pending && panel.Visibility==Visibility.Collapsed,"cancelling the batch releases a pending decision");
                }
                Check(!await doc.RetryDecision(CancellationToken.None,TimeSpan.FromMilliseconds(20)) &&
                    panel.Visibility==Visibility.Collapsed,"an unattended PDF expires without resubmitting");
            } finally {doc.Window.Close();}
        }
        static async Task GroupQuota() {
            // Synthetic login, transport and working directory. Exercise an
            // actual ticket cancellation racing two other requests in a PDF.
            var signIn=new PlanService();
            PlanAccess.TestClient=new HttpClient(signIn);
            PlanAccess.TestBrowser=signIn.Browse;
            using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(60))) {
                var account=await PlanAccess.SignIn("",false,stop.Token);
                await signIn.Browser;
                var auth=ApiProfile.New(Provider.ChatGPT);
                auth.PlanId=account.Id;auth.Model="model-3";
                var trial=DemoOptions();
                var selected=trial.Select(auth);
                var paid=SceneChoice.From(trial,Tier.Cloud);
                int choices=0,approvals=0;
                var server=new TimedTransport{SimulateLimit=true,Latency=n=>n==3?250:n>=4 && n<=5?5000:20};
                var path=TimedPdf();
                try {
                    var batch=new DocumentBatch(new TranslationClient(server)) {
                        Profile=selected,Destination=Path.Combine(Path.GetTempPath(),"plan-group"),Output="mono",
                        Confirm=estimate=>Task.FromResult(true),
                        SwitchAfterLimit=o=>{choices++;return Task.FromResult(paid);},
                        ApproveRemaining=(o,budget)=>{
                            approvals++;
                            server.Approved=budget.Remaining && !o.Subscription && server.Metered.Count==0;
                            return Task.FromResult(server.Approved);
                        }
                    };
                    var item=new DocumentBatch.Item{File=path};
                    batch.Files.Add(item);
                    await batch.Run(stop.Token);
                    Check(item.Saved.Count==1 && choices==1 && approvals==1 && PlanAccess.Paused(account.Id) &&
                        selected.Subscription && !batch.Profile.Subscription && server.Active==0,
                        "a subscription limit racing an in-flight request prompts once and only changes this job");
                    Check(server.Metered.Count==26 && server.Metered.Distinct().Count()==26 &&
                        !server.Metered.Intersect(server.Inputs.Take(2)).Any() && item.DoneBlocks==28 && batch.Profile.Usage.Requests==26,
                        "continuation excludes both successful paragraphs and meters only remaining requests");
                } finally {File.Delete(path);}
            }
        }
        static void CheckDocumentConditions() {
            var cases=new[] {
                new[]{"Volunteers (≥18 years) were randomly selected.","随机选取志愿者（≥18年）。","随机选取志愿者（≥18岁）。","年龄条件"},
                new[]{"We counted the number of AA observed at the same number of BB.","计算了 AA 的数量达到与上次相同的 BB 数量时的值。","固定 BB 的数量，再统计 AA 数量。","比较条件"},
                new[]{"The press weighs 1.2 tonnes.","压机的压力为 1.2 吨。","压机重 1.2 吨。","重量"}
            };
            var item=new DocumentBatch.Item();
            foreach(var test in cases) {
                var block=new Passage(1,test[0]);
                block.Set(test[1]);
                Check(!block.NeedsReview,"in-progress review stays quiet");
                block.Set(test[1],true);
                Check(block.NeedsReview && block.ReviewTip!=null && block.ReviewTip.Contains(test[3]) &&
                    block.ReviewActionName.Contains("核对") && block.Output==test[1],"context change visible, original response unchanged");
                block.Set(test[2],true);
                Check(!block.NeedsReview && (block.ReviewTip==null || !block.ReviewTip.Contains(test[3])),
                    "corrected condition clears previous flag");
                int old=item.Warnings;
                item.Flag(test[0],test[1],null);
                item.Flag(test[0],test[2],null);
                Check(item.Warnings==old+1 && item.Review[old][0].Contains(test[3]) && item.Review[old][2]==test[1],
                    "PDF flags the original source/target without a retry");
                item.Flag(test[0],test[1],"先前的警告");
                Check(item.Warnings==old+2 && item.Review[old+1][0].Contains("先前的警告"),"preserve prior review");
            }
            foreach(var test in new[]{
                new[]{"Children (5 to 12 years) had 12 years of follow-up.","儿童（5至12岁）随访了12年。"},
                new[]{"Exposure periods (≤3 years) were short.","暴露期（≤3年）很短。"},
                new[]{"The number of AA equals the number of BB.","AA的数量与BB的数量相等。"},
                new[]{"The group applied a force of 2.5 tonnes.","该组施加的压力为2.5吨。"},
                new[]{"The motor weighs 12 kg. The applied load was 18 kg.","电机重12千克。施加的压力为18千克。"}
            }) {
                var block=new Passage(1,test[0]);
                block.Set(test[1],true);
                Check(!block.NeedsReview,"duration, equality or actual load has no spurious condition warning");
            }
        }
        static async Task CitationBoundary() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            const string target="https://example.org/archive{v7}name";
            const string sample=target+". 24. A review of river measurements.";
            foreach(string next in new[]{"24. 河流测量综述。",".24. 河流测量综述。","。24. 河流测量综述。",". 24. 河流测量综述。"}) {
                var fake=new Fake {body="data: "+new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta=next})+
                    "\n\ndata: {\"type\":\"response.completed\"}\n\n"};
                var item=new DocumentBatch.Item{Direction=1};
                var result=await new DocumentBatch(new TranslationClient(fake)).TranslateText(item,o,sample,CancellationToken.None);
                Check(fake.calls==1 && DocumentBatch.Preserved(sample,result) && result.StartsWith(target) &&
                       (result.Substring(target.Length)==". 24. 河流测量综述。" || result.Substring(target.Length)=="。24. 河流测量综述。"),
                    "protected URL stays separate from the same following reference number");
            }
            int failed=0;
            foreach(string bad in new[]{"-altered. 24. 河流测量综述。","25. 河流测量综述。","24x. 河流测量综述。","24. {v2}河流测量综述。"}) {
                var fake=new Fake {body="data: "+new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta=bad})+
                    "\n\ndata: {\"type\":\"response.completed\"}\n\n"};
                var item=new DocumentBatch.Item{Direction=1};
                try {await new DocumentBatch(new TranslationClient(fake)).TranslateText(item,o,sample,CancellationToken.None);}
                catch(Problem e) {if(e.Message.Contains("格式标记"))failed++;}
            }
            Check(failed==4,"reject changed suffixes, reference numbers, alphanumeric labels and injected markers");
        }
        sealed class SlowTestStream : MemoryStream {
            internal readonly TaskCompletionSource<int> Active=new TaskCompletionSource<int>();
            readonly TaskCompletionSource<int> pending=new TaskCompletionSource<int>();
            public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token) {
                Active.TrySetResult(1);
                return pending.Task;
            }
            protected override void Dispose(bool disposing) {
                if(disposing)pending.TrySetException(new ObjectDisposedException("closed stream"));
                base.Dispose(disposing);
            }
        }
        sealed class CancellationTransport : HttpMessageHandler {
            internal int Calls;
            readonly SlowTestStream body=new SlowTestStream();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken stop) {
                Interlocked.Increment(ref Calls);
                string text=await req.Content.ReadAsStringAsync();
                if(text.Contains("801"))
                    return new HttpResponseMessage(HttpStatusCode.OK) {Content=new StreamContent(body)};
                if(await Task.WhenAny(body.Active.Task,Task.Delay(3000))!=body.Active.Task)
                    throw new Exception("missing partner stream");
                throw new Problem("Initial rejection");
            }
        }
        static async Task InitialRejectionWins() {
            var service=new CancellationTransport();
            var batch=new DocumentBatch(new TranslationClient(service));
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            string message="";
            var item=new DocumentBatch.Item{Direction=1};
            try {await batch.GroupForTest(item,o,SampleParagraph(801),SampleParagraph(802));}
            catch(Exception e) {message=e.Message;}
            Check(service.Calls==2 && message=="Initial rejection" && item.DoneBlocks==0,
                 "sibling stream disposal never hides the cause of group cancellation");
        }
        static async Task FullClauseChecks() {
            foreach(var pair in new[]{
                new[]{"adults (mean age 41·{v1}·20 years) from 34 clinics","adults（平均年龄41·{v1}·20岁） from 34 clinics"},
                new[]{"volunteers (aged {v1}–64 years) from here","volunteers（{v1}–64岁） from here"},
                new[]{"adults (aged {v2} to 50 years)","adults（{v2}–50岁）"},
                new[]{"follow-up ({v3}–60 years)","follow-up ({v3}–60 years)"},
                new[]{"(aged {v4}–800 years)","(aged {v4}–800 years)"},
                new[]{"(aged {v5}–59 years of study)","(aged {v5}–59 years of study)"},
                new[]{"users (median age of 31·{v2}·5 years)","users（中位年龄31·{v2}·5岁）"},
                new[]{"time (median 12·{v3}·5 years)","time (median 12·{v3}·5 years)"},
                new[]{"mean age 12·{v3}·5 years","mean age 12·{v3}·5 years"},
                new[]{"Cases fell between 1980 and 1993.{v4}","Cases fell（1980年至1993.{v4}）"},
                new[]{"Costs fell by between 1840 and 1993.{v5}","Costs fell by1840至1993.{v5}"}
            }) {
                var pieces=DocumentBatch.Slots.Split(pair[0]);
                DocumentBatch.BindUnits(pieces);
                string text=String.Concat(pieces);
                Check(text==pair[1] && DocumentBatch.Preserved(pair[0],text),"protected decimals and time spans: "+text);
            }
            foreach(var pair in new[]{
                new[]{"a layer of TiO{v1} under pressure","TiO{v1}"},
                new[]{"the SiN{v2} surface","SiN{v2}"},
                new[]{"SiO{v3}/Si. The layer","SiO{v3}/Si"},
                new[]{"TiO{v4}/Au layer","TiO{v4}/Au"},
                new[]{"SiO{v5}/Signal","SiO{v5}"},
                new[]{"Time{v6}/Si","{v6}"},
                new[]{"at E{v3}.231 eV across the film","E{v3}.231 eV"},
                new[]{"at E{v4}ev. See the scale.","E{v4}ev"},
                new[]{"around {v5}m from the source","{v5}m"},
                new[]{"distance of {v1}m per 30 V applied","{v1}m"},
                new[]{"measured 0.4 (1.8) {v1}m in air","{v1}m"},
                new[]{"Scale bar, {v1}m. The group","{v1}m"},
                new[]{"Scale bar, {v1}most of it","{v1}"},
                new[]{"value {v6}.53 mmol/kg","{v6}.53 mmol/kg"},
                new[]{"the amount {v7}.04 more","{v7}.04"},
                new[]{"costs {v8} ev or less","{v8}"},
                new[]{"from the CEO{v9} about safety","{v9}"}
            }) {
                var parts=DocumentBatch.Slots.Split(pair[0]);
                DocumentBatch.BindUnits(parts);
                Check(parts.Length==3 && parts[1]==pair[1] && String.Concat(parts)==pair[0],"units adjacent to formula: "+String.Join(" | ",parts));
            }
            var opts=DemoOptions();opts.Direction=1;opts.ReadingText=opts.ReaderPassage=true;
            var stub=new Fake{body=OneReply("志愿者年龄在18岁以上。")};
            var client=new TranslationClient(stub);
            Check(ReadingLanguage.ConditionHint("the training set, and 0.94 in the test set.").Contains("previous comparison") &&
                ReadingLanguage.ConditionHint("appeared as a sphere, and 10% when irregular.").Contains("previous comparison") &&
                !ReadingLanguage.ConditionHint("The training set, and 3 other samples, were removed.").Contains("previous comparison") &&
                ReadingLanguage.ConditionHint("with low scores (Panel C, Table 3). Next.").Contains("panel letter") &&
                ReadingLanguage.ConditionHint("Medium 30/120, 25.0%").Contains("count/total") &&
                !ReadingLanguage.ConditionHint("2020/2021 results: 13%").Contains("count/total"),
                "preserve comparisons interrupted by a column break and their original references");
            foreach(var sample in new[]{
                new[]{"We used four blocks of {v1} + 2 bytes each, then encoded them.","（每个{v1} + 2 字节）"},
                new[]{"Divide into sequences of {v9}– 1 bits each and compare.","（每个{v9}– 1 比特）"},
                new[]{"The model was trained on k {v3}folds.","k {v3} 折"},
                new[]{"They tested the baseline on K {v1}folds and measured the scores.","K {v1} 折"},
                new[]{"The minimum error occurred at P {v1}.2 dBm over this range.","P {v1}.2 dBm"},
                new[]{"The best result was achieved with G {v3}:7dB.","G {v3}:7dB"}}) {
                var boundsForCount=DocumentBatch.Slots.Split(sample[0]);
                DocumentBatch.BindUnits(boundsForCount);
                Check(boundsForCount.Length==3 && boundsForCount[1]==sample[1] && DocumentBatch.Preserved(sample[0],String.Concat(boundsForCount)),
                    "protect a discrete count or parameter: "+String.Join("|",boundsForCount));
            }
            foreach(string sample in new[]{"A range of {v1}– 3 bits each","History of {v1} + 1 bytes each",
                "Four blocks of {v1}– 1 bits eachday","with G {v1}:3dB/m","trained on K {v1}foldsheets"}) {
                var boundsForCount=DocumentBatch.Slots.Split(sample);
                var countSnapshot=String.Join("|",boundsForCount);
                DocumentBatch.BindUnits(boundsForCount);
                Check(String.Join("|",boundsForCount)==countSnapshot,"avoid a range or incomplete unit: "+sample);
            }
            string timeWindow="within a 2-week period and 12.5% after 3 months";
            Check(ReadingLanguage.ContextReview(timeWindow,"两周内为 12.5%，三个月后为 12.5％")!=null &&
                ReadingLanguage.ContextReview(timeWindow,"为期两周，三个月后为 12.5%")==null &&
                ReadingLanguage.ContextReview("3 out of 20 sites","20 个地点中的 3 个")==null &&
                ReadingLanguage.ContextReview("3 out of 20 sites","3 个地点")!=null &&
                ReadingLanguage.ContextReview("AþB","AþB")!=null &&
                ReadingLanguage.ContextReview("Þingvellir","辛格维利尔")==null,
                "check repeated ratios, missing totals and unusual math extraction");
            Check(ReadingLanguage.ConditionHint("The distribution of qubit measurement outcomes.").Contains("结果") &&
                  ReadingLanguage.ConditionHint("The clinical outcomes of the study.")=="" &&
                  ReadingLanguage.ConditionHint("A neurocognitive battery was administered twice.").Contains("成套测验") &&
                  ReadingLanguage.ConditionHint("A battery of motor tests was repeated.").Contains("成套测验") &&
                  ReadingLanguage.ConditionHint("The motor battery was charged after testing.")=="" &&
                  ReadingLanguage.ConditionHint("Three-photon states were prepared.").Contains("photons within") &&
                  ReadingLanguage.ConditionHint("The two photons were recorded.")=="",
                  "measurement results, groups of tests and photon counts keep their domain meanings");
            Check(ReadingLanguage.ConditionHint("A phase of treatment, statistical mode and dietary fibre.")=="" &&
                ReadingLanguage.ConditionHint("A phase of matter in a mixed-phase cloud.")=="" &&
                ReadingLanguage.ContextReview("The phase shift","阶段变化")!=null &&
                ReadingLanguage.ContextReview("The phase shift","相位偏移")==null &&
                ReadingLanguage.ContextReview("A waveguide mode","波导众数")!=null &&
                ReadingLanguage.ContextReview("The mode of these scores","这些分数的众数")==null &&
                ReadingLanguage.ContextReview("Single-core fiber","单芯光纤")==null &&
                ReadingLanguage.ContextReview("-core fibre in air.","在空气中")!=null,
                "check wave terminology only in physical context");
            const string dimensions="The change was 10 (2) dB at 880 (1120)–nm excitation. Another test used 1120 nm.";
            Check(ReadingLanguage.ContextReview(dimensions,"用 880（2）dB 激发时变化为 10（2）dB，另测 1120 nm。")!=null &&
                ReadingLanguage.ContextReview(dimensions,"用 880（1120）dB 激发时变化为 10（2）nm，另测 1120 nm。")!=null &&
                ReadingLanguage.ContextReview(dimensions,"用 880（1120）nm 激发时变化为 10（2）dB，另测 1120 nm。")==null,
                "review changed pairs even when every number survives elsewhere");
            Check(ReadingLanguage.ContextReview(dimensions,"用 880 和 1120 纳米激发时变化分别为 10 和 2 分贝，另测 1120 纳米。")==null &&
                ReadingLanguage.ContextReview(dimensions,"用 880 纳米激发时变化分别为 10 和 2 分贝，另测 1120 纳米。")!=null &&
                ReadingLanguage.ContextReview("A 0.1 (0.3) µm layer.","厚度为 0.1（0.3）μm 的层。")==null &&
                ReadingLanguage.ContextReview("See study 12 (19) materials.","参阅研究材料。")==null,
                "permit changed order, expanded units and micro signs without hiding lost numeric conditions");
            string note="The bar (a 12 mm tip) was used.";
            Check(ReadingLanguage.ContextReview(note,"使用了端头长112毫米的棒。")!=null &&
                ReadingLanguage.ContextReview(note,"使用了端头长12毫米的棒。")==null &&
                ReadingLanguage.ContextReview("The index (12 methods)","指数")==null,
                "parenthetical measurement review preserves numeric boundaries");
            string labels="Red (ABC-2: 1; ABC-3: 7), green (ABC-2: 5; ABC-3: 8).";
            Check(ReadingLanguage.ContextReview(labels,"红（ABC‐2：1，ABC‐3：7），绿")!=null &&
                ReadingLanguage.ContextReview(labels,"红（ABC‐2：1，ABC‐3：7），绿（ABC‐2：5，ABC‐3：8）")==null,
                "repeated code labels and punctuation");
            Check(ReadingLanguage.ContextReview("Two charges have opposite signs.","第一个电荷为正，另一个为负。")!=null &&
                ReadingLanguage.ContextReview("Two charges have opposite signs.","两个电荷的符号相反。")==null &&
                ReadingLanguage.ContextReview("Opposite signs, positive on the left.","左为正，右为负。")==null,
                "a relative sign need not imply a specific polarity");
            Check(ReadingLanguage.ContextReview("Annual number of cases","现患病例年数")!=null &&
                ReadingLanguage.ContextReview("Number of years","病例年数")==null &&
                ReadingLanguage.ConditionHint("Annual observations of the number of years.")=="",
                "counts are different from durations");
            string record=" Singh S, Bates A. Observations of rainfall in the river valley. Journal of Research. 2024;12:110–124. doi: 10.1234/abc. ";
            string series=String.Concat(Enumerable.Range(11,5).Select(i=>i+"."+record));
            string cut="16. Liu X, Fang F, et al. Summary measures,";
            Check(ReadingLanguage.Reference(series+cut) &&
                !ReadingLanguage.Reference(series+"16. Discussion of the above results,") &&
                !ReadingLanguage.Reference(series+"57. Liu X, Fang F, et al. Summary measures,"),
                "keep a clipped title only in a dense, consecutive bibliography");
            string part="The program was open to both teachers";
            string joined=part+"{v1}and students.";
            Check(DocumentBatch.NounPair(part,DocumentBatch.Slots.Split(joined),0) &&
                !DocumentBatch.NounPair(part,DocumentBatch.Slots.Split(part+"{v1}during class"),0) &&
                !DocumentBatch.NounPair("both with",DocumentBatch.Slots.Split("both with{v1}and without{v2}"),0),
                "check both sides of a noun pair");
            var groups=new DocumentBatch(client);
            var row=new DocumentBatch.Item{Direction=1};
            var pdf=DemoOptions();pdf.Direction=1;pdf.ReadingText=true;
            int startCalls=stub.calls;
            await groups.TranslateText(row,pdf,part,CancellationToken.None);
            await groups.TranslateText(row,pdf,joined,CancellationToken.None);
            Check(stub.calls==startCalls+3,"a continuation cannot reuse an unrelated standalone reply");
            var reference=DocumentBatch.Slots.Split("Published at arXiv:2301.{v1}math- ph{v2}.");
            DocumentBatch.BindUnits(reference);
            Check(DocumentBatch.BetweenIndices(reference,2,"math- ph")=="math- ph" &&
                DocumentBatch.BetweenIndices(DocumentBatch.Slots.Split("In 2023.{v1}word{v2}"),2,"word")==null,
                "keep an archive classification only in a citation");
            Check(DocumentBatch.FormulaContext("The qubit is measured in a fixed basis.","of the state on the basis")==PdfContinuation.Quantum &&
                DocumentBatch.FormulaContext("A survey was done in this state.","of the state")==PdfContinuation.Plain &&
                DocumentBatch.FormulaContext("The unitary evolution is given by the following operator","and both QWs,")==PdfContinuation.Quantum &&
                DocumentBatch.FormulaContext("An equation","The error decreases as")==PdfContinuation.Expression &&
                DocumentBatch.FormulaContext("A theorem","The bound holds provided that the matrix")==PdfContinuation.Expression &&
                DocumentBatch.FormulaContext("The diagram","for which the model predicts")==PdfContinuation.Expression &&
                DocumentBatch.FormulaContext("Everyday usage","provided by the artist")==PdfContinuation.Plain,
                "distinguish formula continuations from ordinary prose");
            string example="Volunteers (≥18 years) were screened.";
            foreach(var pair in new[]{
                new[]{example,"age criterion"},
                new[]{"A treated bar (a 12 mm tip) was used.","parenthetical measurements"},
                new[]{"A subset of 7 out of 20 regions was reviewed.","denominator"},
                new[]{"within a 2-week period and 12.5% by the end.","initial time window"},
                new[]{"Their modal amplitudes were recorded.","statistical mode"},
                new[]{"The phase differences are small. A phase difference of","oscillations"},
                new[]{"-core fibre was immersed in water.","core or cladding"},
                new[]{"channels 5, 8, 11 and 13 were recorded.","numeric list"},
                new[]{"The currents have opposite signs.","relation between signs"},
                new[]{"Total annual number of recorded visits.","count per year"},
                new[]{"Red (ABC-2: 1; ABC-3: 7), green (ABC-2: 5; ABC-3: 8).","every code list"},
                new[]{"The generator weighs 150 kg.","stated mass"},
                new[]{"The number of AA at the same number of BB was larger.","hold the latter constant"}
            }) {
                int calls=stub.calls;
                await client.Translate(opts,pair[0],delegate{},CancellationToken.None);
                var plain=Language.Prepare(opts,pair[0],opts.DefaultMode);
                Check(stub.calls==calls+1 && (string)stub.request["instructions"]==plain.Prompt &&
                    (string)stub.request["input"]==pair[0],"unchanged reading prompt, same source and one request "+pair[1]);
                await client.Translate(opts,pair[0],opts.DefaultMode,delegate{},CancellationToken.None,new PdfReply());
                Check(stub.calls==calls+2 && ((string)stub.request["instructions"]).Contains(pair[1]) &&
                    ((string)stub.request["instructions"]).Length>plain.Prompt.Length &&
                    (string)stub.request["input"]==pair[0]+(pair[1]=="oscillations"?" QZX.":""),"PDF condition prompt, same source and one request "+pair[1]);
            }
            stub.body=OneReply("周末照常开放 [1, 3]】【。");
            int baseline=stub.calls;
            string answer=await client.Translate(opts,"The doors remain open at weekends [1, 3].",delegate{},CancellationToken.None);
            Check(answer.EndsWith("。",StringComparison.Ordinal) && !answer.Contains("】【") &&
                answer.Contains("1") && answer.Contains("3") && stub.calls==baseline+1,
                "remove a generated terminal delimiter after a reader citation without retranslation");
            Check(ReadingLanguage.ReviewCloudFragment("labels [A][B]","标签【甲】【乙】")=="标签【甲】【乙】" &&
                ReadingLanguage.ReviewCloudFragment("Use ][","使用】【")=="使用】【","retain adjacent brackets in the input");
            opts.ReadingText=opts.ReaderPassage=false;
            await client.Translate(opts,example,delegate{},CancellationToken.None);
            Check(!((string)stub.request["instructions"]).Contains("age criterion"),"selection prompt unchanged");
        }
        static async Task NumericCells() {
            var names=DocumentBatch.Slots.Split("HigherHRNet {v1}SWAHR");
            Check(DocumentBatch.IdentifierPair(names,0,names[0].Trim()) && DocumentBatch.IdentifierPair(names,2,names[2].Trim()),
                "preserve the two model identifiers at paragraph boundaries");
            var compare=DocumentBatch.Slots.Split("Several methods: {v2}EdgeDetect{v3}ACME{v4}DataFormer{v5}and the controls");
            Check(DocumentBatch.IdentifierPair(compare,2,compare[2].Trim()) && DocumentBatch.IdentifierPair(compare,4,compare[4].Trim()) && DocumentBatch.IdentifierPair(compare,6,compare[6].Trim()) &&
                !DocumentBatch.IdentifierPair(compare,8,compare[8].Trim()),"preserve isolated model names but translate prose");
            foreach(string x in new[]{"METHODS{v1}RESULTS","Open{v1}Education","WordNet{v1}of the","ItemOne<b3>ACME"}) {
                var split=DocumentBatch.Slots.Split(x);
                Check(!DocumentBatch.IdentifierPair(split,0,split[0].Trim()),"avoid inferring identifiers in unpaired headings: "+x);
            }
            foreach(var pair in new[]{
                new[]{"The score was 103·{v1}·45 for students","103·{v1}·45"},
                new[]{"a subscale and {v7}·23 in the next","{v7}·23"},
                new[]{"test (P {v6}0·001) higher than controls","(P {v6}0·001)"},
                new[]{"estimate {v3}·29–3·01 per year","{v3}·29–3·01"},
                new[]{"coefficient {v3}·90, ABC {v4}·11","{v3}·90, ABC "},
                new[]{"score {v2}·959 XYZ).","{v2}·959 XYZ)."}
            }) {
                var slots=DocumentBatch.Slots.Split(pair[0]);
                DocumentBatch.BindUnits(slots);
                Check(slots[1]==pair[1] && String.Concat(slots)==pair[0] && DocumentBatch.Preserved(pair[0],String.Concat(slots)),
                    "a protected decimal stays attached: "+String.Join("|",slots));
            }
            foreach(string example in new[]{"ab·{v2}·25 ratio","term {v2}·15k measured","a derivative {v2}·3·4",
                "symbol {v2}·x","a coefficient {v2}·25–unknown"}) {
                var slots=DocumentBatch.Slots.Split(example);
                string original=String.Join("|",slots);
                DocumentBatch.BindUnits(slots);
                Check(String.Join("|",slots)==original,"avoid splitting related expressions: "+example);
            }
            Check(ReadingLanguage.ConditionHint("and total QRS").Contains("acronyms") &&
                ReadingLanguage.ConditionHint("The AQ subscale").Contains("acronyms") &&
                !ReadingLanguage.ConditionHint("The program was a total success").Contains("acronyms"),
                "keep scale identifiers distinct");
            var o=DemoOptions();o.ReadingText=true;o.Direction=1;
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply("结果为 6·5%。")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            string[] examples={"1·02","−2·3–3·0","0.042**","44 (78%)*","0.45†"," 1⋅03; 2⋅3 ",
                "≤ 0·05","1·2 ± 0·4","{v1}1·2{v2}","0·0–14·0‡","<b2>3·4</b2>"};
            foreach(string sample in examples) {
                var answer=await batch.TranslateText(item,o,sample,CancellationToken.None);
                Check(answer==sample && stub.calls==0,"preserve numeric cell without a request: "+sample);
            }
            foreach(string sample in new[]{"*","†","..","***","6·4 years","1·2 kg","P≤0.05","5·6倍","1·5 and 2·0","label*"}) {
                Check(!DocumentBatch.NumericCell(sample),"do not suppress a nonnumeric cell: "+sample);
            }
            item.Pages=8;
            foreach(var pair in new[]{
                new[]{"XSL{v1}FO RenderX","XSL{v1}FO RenderX"},
                new[]{"J Test Sci {v1}vol. {v2}e{v3}p. 4","J Test Sci {v1}vol. {v2}e{v3}p. 4"},
                new[]{"M (ABC)","M (ABC)"},new[]{"2- ABC","2- ABC"},new[]{"BootSE.","BootSE."},
                new[]{"Page 2 of 8","第 2/8 页"},new[]{"A1-2","A1-2"},new[]{"ABC123–49","ABC123–49"},
                new[]{"2 of 8","2/8"}, new[]{"0.15b (0.03)","0.15b (0.03)"},
                new[]{"−6.51E-13","−6.51E-13"},new[]{"(n = 46)","(n = 46)"},
                new[]{"2014 (n 46)","2014 (n 46)"},
                new[]{"2.00 (1.31 to 2.44)*","2.00 (1.31 至 2.44)*"},
                new[]{"1.13 (1.54 to 0.61)","1.13 (1.54 至 0.61)"}}) {
                string value=await batch.TranslateText(item,o,pair[0],CancellationToken.None);
                Check(stub.calls==0 && value==pair[1],"exact standalone numerical label: "+pair[0]);
            }
            foreach(string label in new[]{"2 of 10","9 of 8","2 of 8 samples","Up to 3.25","1.00b (se 0.20)",
                    "XSL{v1}FO RenderX usage","J Test {v1}vol. {v2}e{v3}p. 1 of 2",
                    "J Test {v1}vol. {v2}e{v2}p. 1","J Test {v1}vol. {v2}e{v3}p. 9",
                    "M (ABC scale)","1- Blood pressure","Boot sector","Page 3 of 7","Page 1 of 8 samples","Page 0 of 8","A1-2 levels","one of 8",
                    "5 of 8.","P = 1.5e-4","2014 (n 23) subjects"}) {
                Check(DocumentBatch.ShortLabel(label,8)==null,"do not guess the meaning of a partial label: "+label);
            }
            Check(ReadingLanguage.ReviewPassage("Data sources","数据源【】")!=null &&
                ReadingLanguage.ReviewPassage("Data sources","数据源在线观看")!=null &&
                ReadingLanguage.ReviewPassage("Watch online","在线观看")==null,
                "flag unsolicited insertions while permitting actual media references");
            Check(ReadingLanguage.ContextReview("Statistical coefficient","统计系数 กขค")!=null &&
                ReadingLanguage.ContextReview("data sources","数据源ેણ")!=null &&
                ReadingLanguage.ContextReview("A Gujarati term","古吉拉特语ેણ")==null &&
                ReadingLanguage.ContextReview("A Thai example","泰语示例 กขค")==null &&
                ReadingLanguage.ContextReview("The word пример","单词 пример")==null,
                "flag unexplained third-language text and leave multilingual phrases alone");
            var employment=new[]{"educational level,","{v1}","years of professional experience and","{v2}","income."};
            Check(DocumentBatch.ExperienceLabel(employment,2,employment[2])=="专业经验年数及" &&
                DocumentBatch.ExperienceLabel(employment,2,"years of experience in the field")==null,
                "count of years as a demographic variable in an enumerated list");
            employment[0]="at least 10";
            Check(DocumentBatch.ExperienceLabel(employment,2,employment[2])==null,
                "do not rewrite a measured duration as a variable label");
            foreach(var row in new[]{
                new[]{"lengths ranging from 3 nm to {v1}m or less.","{v1}m"},
                new[]{"for a voltage of {v1}mv, change the scale.","{v1}mv"},
                new[]{"the voltage range from 0 to {v1}V or less","{v1}V"},
                new[]{"a resistance of {v1}cm.","{v1}cm"},
                new[]{"a size of 3.{v1}m particles","3.{v1}m"},
                new[]{"a{v1}H NMR. An observation.","a{v1}H NMR"},
                new[]{"the supplier Qui{v1}mica (Brazil).","Qui{v1}mica"},
                new[]{"Arau{v1}jo, B. S.;","Arau{v1}jo"},
                new[]{"Poli{v1}meros{v2}Cie{v3}ncia Molecular","Poli{v1}meros"},
                new[]{"Wilkie{v1}and Paul Smith","{v1}"},
                new[]{"Figure{v1}based Evaluation","{v1}"},
                new[]{"Canada{v1}to France","{v1}"},
                new[]{"{v1}H NMR spectrum.","{v1}H NMR"},
                new[]{"from ({v1}C NMR) data.","({v1}C NMR"},
                new[]{"a {v1}C NMRspectrum","{v1}"},
                new[]{"pure CDCl{v1} was added.","CDCl{v1}"},
                new[]{"by MeOH{v1}H{v2}O systems","MeOH{v1}H{v2}O"},
                new[]{"with Sn(Oct){v1}catalyst","Sn(Oct){v1}"},
                new[]{"the {v1}-isomer with","{v1}-isomer"},
                new[]{"the {v1}-isomeric rate","{v1}"},
                new[]{"of {v1}g mol{v2}, as shown","{v1}g mol{v2},"},
                new[]{"at 25.2 mg·L{v1} or less","25.2 mg·L{v1}"},
                new[]{"we used Log(M{v1}) for analysis.","Log(M{v1})"},
                new[]{"at 10 g L{v1}onward.","10 g L{v1}"},
                new[]{"see the region of Bele{v1}m, Brazil","Bele{v1}m"},
                new[]{"regional literature, Gesta{v1}o Social","Gesta{v1}o"},
                new[]{"Figure{v1}b, as illustrated","{v1}"},
                new[]{"the rate for MoO{v1}v- HPhPs in water.","MoO{v1}v- HPhPs"},
                new[]{"the rate for MoO{v1}v- section.","MoO{v1}"},
                new[]{"1, 3, 5,{v1}m","{v1}m"},
                new[]{" W {v1}m. The plot shows","{v1}m"},
                new[]{"estimated ({v1}mm), at the sensor.","({v1}mm"},
                new[]{"with length d{v1}nm measured.","d{v1}nm"},
                new[]{"linewidth {v1}MHz, at the maximum.","{v1}MHz"},
                new[]{"the precision is {v1}mm, with multiple measurements.","{v1}mm"},
                new[]{"{v1}cm for males or {v2}cm for females","{v2}cm"},
                new[]{"estimated at 1.3 (1.5) {v1}m under illumination.","{v1}m"},
                new[]{"the mass ({v1}mg) is missing.","({v1}"},
                new[]{"measurements from 0.{v1}cm to 12 k{v2}cm.","0.{v1}cm"},
                new[]{"a median of 3.9 M{v1}cm,","M{v1}cm"},
                new[]{"data, 4.{v1}cm/s with error","4.{v1}"},
                new[]{"See 4.{v1}more data follow.","4.{v1}"},
                new[]{"let k{v1}cm be a label","k{v1}"},
                new[]{"and f{v1}MHz is not given.","f{v1}MHz"},
                new[]{"with L {v1}nm and W {v2}m","W {v2}m"},
                new[]{"lengths of {v1}m or less","{v1}m"},
                new[]{"Derivatives of benzo{v1}- a:2′,3′- d{v2}furo{v3}- b{v4}furan in water.",
                    "benzo{v1}- a:2′,3′- d{v2}furo{v3}- b{v4}furan"}}) {
                var grouped=DocumentBatch.Slots.Split(row[0]);
                DocumentBatch.BindUnits(grouped);
                Check(grouped.Contains(row[1]) && String.Concat(grouped)==row[0],
                    "keep units, dimensions and chemical locants attached: "+row[1]);
            }
            foreach(string word in new[]{"The length of {v1}molecule changes.","The voltage of {v1}varies.",
                    "Use {v1}m as a variable.","A ring{v1}- a:2′,3′- d{v2}furo{v3}- b{v4}furan."}) {
                var grouped=DocumentBatch.Slots.Split(word);
                DocumentBatch.BindUnits(grouped);
                Check(grouped.Contains("{v1}") && String.Concat(grouped)==word,"avoid partial units and unrelated glyphs");
            }
            Check(ReadingLanguage.ContextReview("A small L is more favorable.","小写 L 更有利")!=null &&
                ReadingLanguage.ContextReview("A small L in this font.","此字体中的小写 L。")==null,"symbol value is distinct from lower case");
            string cutoff="The right endpoint is included if";
            stub.body=OneReply("包含右端点，条件是[END]");
            await batch.TranslateText(item,o,cutoff+" {v2}is assumed to be fixed.",CancellationToken.None);
            Check(stub.calls==2,"translate both sides of a conditional expression");
            stub.body=OneReply("如果包含右端点[END]");
            await batch.TranslateText(item,o,cutoff,CancellationToken.None);
            Check(stub.calls==3 && !((string)stub.request["instructions"]).Contains("conjunction introduces"),
                "conditional and standalone fragments use separate cached answers");
            stub.body=OneReply("结果为 6·5%。");
            int already=stub.calls;
            string mixed="The result was 6·5%.";
            string t=await batch.TranslateText(item,o,mixed,CancellationToken.None);
            Check(stub.calls==already+1 && ((string)stub.request["input"])==mixed && t.Contains("结果"),
                "translate the full cell when the value is in a sentence");
        }
        static async Task HeadingAndLinkTests() {
            var probe=new PdfReply();
            Check(!probe.NeedsObject("Resources for Children and Families","") &&
                !probe.NeedsObject("Glossary of Terms and Abbreviations","") &&
                probe.NeedsObject("The groups included North District and North","") &&
                probe.NeedsObject("The articles were published in",""),"complete headings need no synthetic object");
            Check(ReadingLanguage.ConditionHint("for readers in the city and from a local school for residents outside it.").Length>0 &&
                ReadingLanguage.ConditionHint("Measurements were taken for participants at home.").Length==0,"continued lists keep their original scope");
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply("在 QZX 可查阅说明。[END]")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            foreach(string link in new[]{"https:// www. exam ple. org/ docu ments/ user{v1}guide. pdf",
                "http:// exam ple. org/ reports/ item. cgi? id{v2}","https:// example.org/docs/a{v3}short{v4}name.pdf"}) {
                string original="The instructions are available at "+link;
                string actual=await batch.TranslateText(item,o,original,CancellationToken.None);
                Check(actual.Trim()=="在"+link+"可查阅说明" && DocumentBatch.Preserved(original,actual),
                    "keep the complete split address: "+actual);
            }
            Check(stub.calls==1 && !((string)stub.request["input"]).Contains("http"),"do not send address pieces");
            string cross="https:// docs.example.org/input.{v1}p {v2} years of follow-up";
            var layers=DocumentBatch.SplitAddresses(cross,DocumentBatch.Slots.Split(cross));
            DocumentBatch.BindUnits(layers);
            Check(DocumentBatch.Preserved(cross,String.Concat(layers)),"a link cannot bisect a protected value");
        }
        static async Task MetricTests() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply("我们选取了调整后 QZX 最高的模型。[END]")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            string t=await batch.TranslateText(item,o,"We chose the model with the highest adjusted R{v1}",CancellationToken.None);
            Check(t.Trim()=="我们选取了调整后R{v1}最高的模型" && stub.calls==1,"retain the qualifier with the index: "+t);
            stub.body=OneReply("试片用 QZX 包覆。[END]");
            const string coat="The sample was coated with a layer of ";
            foreach(string layer in new[]{"Al{v4}O{v5}","Fe{v8}O{v9}","Ni{v2}Zn{v3}Fe{v4}O{v5}","Al{v1}H{v2}O{v3}"}) {
                string translated=await batch.TranslateText(item,o,coat+layer,CancellationToken.None);
                Check(translated.Trim()=="试片用"+layer+"包覆" && DocumentBatch.Preserved(coat+layer,translated) &&
                    stub.calls==2,"keep adjacent chemical symbols and their indices together: "+translated);
            }
            string limit="Z{v1}approaches X{v2}";
            string fraction="({v1}/3x){v2}";
            Check((await batch.TranslateText(item,o,limit,CancellationToken.None)).Trim()=="Z{v1}趋近于 X{v2}" &&
                (await batch.TranslateText(item,o,fraction,CancellationToken.None))==fraction && stub.calls==2,
                "keep the relation between variables and a fraction with its closing bracket");
            Check(DocumentBatch.BetweenIndices(DocumentBatch.Slots.Split("the{v1}approaches {v2}"),2,"approaches")==null,
                "approaches can be a noun outside paired variables");
            stub.body=OneReply("设计使增益最大，同时保持较小的 QZX。[END]");
            string objective=await batch.TranslateText(item,o,"The design maximizes gain while keeping a small X{v8}",CancellationToken.None);
            Check(objective.Trim()=="设计使增益最大，同时保持较小的X{v8}" &&
                ((string)stub.request["instructions"]).Contains("complete measure"),
                "keep a qualified variable with the stated objective");
            var v=DocumentBatch.Slots.Split("a rate of {v1}per 100,000 residents in the region");
            DocumentBatch.BindUnits(v);
            Check(v[1]=="每100,000名居民{v1}" && v[2]==" in the region","bind a population rate to its denominator");
            v=DocumentBatch.Slots.Split("Our goal is to achieve a 15% reduction by 2030.{v3}");
            DocumentBatch.BindUnits(v);
            Check(v[0]=="Our goal is to achieve a 15% reduction" && v[1]=="（期限为2030.{v3}）","keep explicit deadlines and citations together");
            v=DocumentBatch.Slots.Split("The total fell by 2052.{v3}");
            DocumentBatch.BindUnits(v);
            Check(v[0]=="The total fell by ","a change in count is not necessarily a year");
            Check(DocumentBatch.MarkedByline("ria Stone,{v1}Ana Maria Dong,{v2},{v3}and Nina Smith") &&
                !DocumentBatch.MarkedByline("River School,{v1}Wallace College,{v2}and Miller University") &&
                !DocumentBatch.MarkedByline("Other factors,{v1}Kate Li,{v2}and Alex Wong"),"affiliations identify the author list");
        }
        static async Task DurationAndNameTests() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply("对 QZX 的职工进行了调查。[END]")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            const string prefix="We surveyed staff members with ";
            string a=await batch.TranslateText(item,o,prefix+"{v1}years of employment",CancellationToken.None);
            string b=await batch.TranslateText(item,o,prefix+"{v2}–9 and {v3}years of employment",CancellationToken.None);
            Check(stub.calls==1 && a.Trim()=="对就业{v1}年的职工进行了调查" &&
                b.Trim()=="对就业{v2}–9 和 {v3}年的职工进行了调查","one placeholder for a complete duration: "+a+" / "+b);
            string[] v=DocumentBatch.Slots.Split("{v1}, 4–8, and {v2}years of education");
            DocumentBatch.BindUnits(v);
            Check(String.Concat(v)=="受教育{v1}, 4–8, 和 {v2}年","keep three time intervals together");
            v=DocumentBatch.Slots.Split("{v1}times/week for three months.");
            DocumentBatch.BindUnits(v);
            Check(String.Concat(v)=="{v1}次/周 for three months.","counts per week");
            v=DocumentBatch.Slots.Split("{v1}years of severe weather.");
            DocumentBatch.BindUnits(v);
            Check(String.Concat(v)=="{v1}years of severe weather.","leave other phrases to the translator");
            Check(DocumentBatch.MarkedByline("Eva Doe , Anne Xiao , Lin Chen * and Ida Lee *") &&
                !DocumentBatch.MarkedByline("Eva Doe, Anne Xiao and Ida Lee") &&
                !DocumentBatch.MarkedByline("Observations by Eva Doe, Anne Xiao and Ida Lee *"),"strict author-list boundary");
            Check(ReadingLanguage.ReviewCloudFragment("the arguments","参数#+#+"+"#+")=="参数" &&
                ReadingLanguage.ReviewCloudFragment("uses #+","使用#+#+"+"#+")=="使用#+#+"+"#+","generated tail only");
            Check(!new PdfReply().NeedsObject("College education or above",""),"complete category label");
            foreach(var seq in new[] {
                new[]{"A plate with dimensions of {v1}cm{v2}is shown.","{v1}cm{v2}"},
                new[]{"an area of {v1} m{v2}was used.","{v1} m{v2}"},
                new[]{"tubes of diameter of {v1} mm and radius of 1 mm","{v1} mm"},
                new[]{"a volume of {v1}cm³ was used.","{v1}cm³"},
                new[]{"A value of {v1}cm{v2}is missing.","{v1}"},
                new[]{"a size of {v1}model vectors","{v1}"},
                new[]{"Emission between {v1}.16 and 12.84 nm was measured.","{v1}.16 至 12.84 nm"},
                new[]{"between {v1}.05 and 13 ppm, respectively","{v1}.05 至 13 ppm"},
                new[]{"between {v1}.05 and 13 m/s, respectively","{v1}.05"},
                new[]{"between {v1}.05 and 13 micrograms","{v1}.05"},
                new[]{"between {v1}.05 and 13 m{v2}","{v1}.05"},
                new[]{"a yield of {v1}.05 and 13 ppm","{v1}.05"}
            }) {
                var units=DocumentBatch.Slots.Split(seq[0]);
                DocumentBatch.BindUnits(units);
                Check(units[1]==seq[1] && DocumentBatch.Preserved(seq[0],String.Concat(units)),
                    "keep the bounds and dimension together: "+String.Join("|",units));
            }
            foreach(var band in new[]{
                new[]{"Infants (1 month–{v1}years), children (2–{v2}yrs).","Infants（1个月–{v1}岁）, children（2–{v2}岁）."},
                new[]{"Neonates (0– {v1}month) (n {v2})","Neonates（0–{v1}个月） (n {v2})"},
                new[]{"Age groups (4–{v1}to 9 years old; 10–{v2}to 15 years old)","Age groups（4–{v1}至9岁；10–{v2}至15岁）"},
                new[]{"Duration (1–{v1}year)","Duration (1–{v1}year)"},
                new[]{"Age group (1–{v1}years of schooling)","Age group (受教育1–{v1}年)"},
                new[]{"Change (1–{v1}to 8 years)","Change (1–{v1}to 8 years)"}
            }) {
                var parts=DocumentBatch.Slots.Split(band[0]);
                DocumentBatch.BindUnits(parts);
                Check(String.Concat(parts)==band[1] && DocumentBatch.Preserved(band[0],band[1]),
                    "partial age groups: "+String.Join("|",parts));
            }
            Check(ReadingLanguage.ConditionHint("We use a 4-digit ISCO occupation code.").Contains("digit count") &&
                ReadingLanguage.ConditionHint("Income was regressed on logged monthly prices.").Contains("logarithmic") &&
                ReadingLanguage.ConditionHint("Metrics were logged using a local file.")=="" &&
                ReadingLanguage.ConditionHint("vs. High").Contains("compares groups") &&
                ReadingLanguage.ConditionHint("XY district area").Contains("initial code") &&
                ReadingLanguage.ContextReview("XY district area","地区面积")!=null &&
                ReadingLanguage.ContextReview("XY district area","XY地区面积")==null,
                "distinguish categorical codes, comparison labels and log transforms");
            string trend="Coverage has remained stable at 16% since";
            Check(new PdfReply().NeedsObject(trend,"") && ReadingLanguage.ConditionHint(trend).Contains("starting date") &&
                ReadingLanguage.ConditionHint("Since we started receiving reports, counts doubled.")=="",
                "do not drop the numeric result when the date starts a new span");
            Check(ReadingLanguage.ConditionHint("Acoustic cloaking in water.").Contains("隐身") &&
                ReadingLanguage.ConditionHint("A wool cloak on a chair.")=="" &&
                ReadingLanguage.ContextReview("Magnetic cloaking and shielding","磁屏蔽与屏蔽")!=null &&
                ReadingLanguage.ContextReview("Magnetic cloaking and shielding","磁隐身与屏蔽")==null,
                "distinguish cloaking devices from shields");
            string students="Of the enrolled students, 5 (25%) were in the {v1}year, and 15 (75%) in the {v2}year.";
            string times=students.Replace("students","reports");
            var years=DocumentBatch.Slots.Split(students);
            var durations=DocumentBatch.Slots.Split(times);
            DocumentBatch.BindUnits(years);DocumentBatch.BindUnits(durations);
            Check(String.Concat(years)=="Of the enrolled students，5人（25%）在{v1}年级，另有15人（75%）在{v2}年级." &&
                DocumentBatch.Preserved(students,String.Concat(years)) && String.Concat(durations)==times,
                "keep consecutive academic years with the right count");
            var boride=DocumentBatch.Slots.Split("This is a MgB{v2} wire.");
            var other=DocumentBatch.Slots.Split("This is an xMgB{v2} code.");
            DocumentBatch.BindUnits(boride);DocumentBatch.BindUnits(other);
            Check(boride[1]=="MgB{v2}" && other[1]=="{v2}" && String.Concat(boride)=="This is a MgB{v2} wire.",
                "keep a compound and its subscript together only at a word boundary");
            var field=DocumentBatch.Slots.Split("The field B{v1}irr {v2}T is high.");
            var noUnit=DocumentBatch.Slots.Split("The field B{v1}irr {v2}The samples.");
            Check(DocumentBatch.BetweenIndices(field,2,"irr")=="irr" &&
                DocumentBatch.BetweenIndices(noUnit,2,"irr")==null &&
                DocumentBatch.BetweenIndices(DocumentBatch.Slots.Split("X{v1}irr {v2}T"),2,"irr")==null,
                "subscript between field symbol and measurement");
            string permeability="Magnetic permeability of the sample";
            Check(ReadingLanguage.ConditionHint(permeability).Contains("磁导率") &&
                ReadingLanguage.ContextReview(permeability,"样品的渗透率")!=null &&
                ReadingLanguage.ContextReview(permeability,"样品的磁导率")==null &&
                !ReadingLanguage.ConditionHint("Magnetic resonance was used to measure vascular permeability.").Contains("磁导率"),
                "permeability depends on the medium");
            Check(ReadingLanguage.ConditionHint("We used quadratic Nédélec elements of the second kind.").Contains("element family") &&
                !ReadingLanguage.ConditionHint("A transition of the second kind.").Contains("element family"),
                "finite element family and degree");
            string agesOfChildren="We enrolled 2- to 4-year-old children.";
            Check(ReadingLanguage.ConditionHint(agesOfChildren).Contains("hyphenated age range") &&
                ReadingLanguage.ConditionHint("8- to 10- month- old infants").Contains("个月大") &&
                !ReadingLanguage.ConditionHint("3- to 6-year-old samples were stored here.").Contains("hyphenated age range") &&
                ReadingLanguage.ContextReview(agesOfChildren,"招募了2- to 4-year-old儿童。")!=null &&
                ReadingLanguage.ContextReview(agesOfChildren,"招募了2至4岁儿童。")==null,
                "a shared age suffix qualifies the whole range");
            var deviations=DocumentBatch.Slots.Split("A (4·5 ({v1}·2) v. 4·6 ({v2}·1))");
            Check(DocumentBatch.BetweenIndices(deviations,2,"·2) v. 4·6")=="·2) 对比 4·6" &&
                DocumentBatch.BetweenIndices(deviations,2,"2.1) vs. 1.7")=="2.1) 对比 1.7" &&
                DocumentBatch.BetweenIndices(deviations,2,"Title v. 4")==null &&
                DocumentBatch.BetweenIndices(DocumentBatch.Slots.Split("See {v1}2) v. 6{v2}"),2,"2) v. 6")==null,
                "distinguish a statistical comparison from volume numbering");
            Check(ReadingLanguage.ConditionHint("A magnetic material with low permea- bility.").Contains("磁导率") &&
                ReadingLanguage.ConditionHint("The measured ferromagnetic permeabili- ties varied.").Contains("磁导率"),
                "keep the magnetic context across line-end hyphens");
            foreach(var row in new[]{
                new[]{"a region between {v1}° and 30° longitude.","{v1}° 至 30°"},
                new[]{"bounded by {v1}° to {v2}° latitude.","{v1}° 至 {v2}°"},
                new[]{"low resolution ({v1}°),","({v1}°)"},
                new[]{"air temperature {v1}°C","{v1}"},
                new[]{"a pressure of {v1}° to {v2}°F.","{v1}"},
                new[]{"the shift in ABC{v1}phase during the day","ABC{v1}phase"},
                new[]{"the change in ABC{v1}XYZ was low","ABC{v1}XYZ"},
                new[]{"the change in ABC {v1}phases was low","{v1}"}}) {
                var cells=DocumentBatch.Slots.Split(row[0]);
                DocumentBatch.BindUnits(cells);
                Check(cells.Contains(row[1]) && DocumentBatch.Preserved(row[0],String.Concat(cells)) &&
                    (String.Concat(cells)==row[0] || String.Concat(cells)==row[0].Replace("° and ","° 至 ").Replace("° to ","° 至 ")),
                    "keep angular labels, units and subindices: "+row[1]);
            }
            Check(DocumentBatch.MarkedByline("Jane Barnes{v1}*, Alice Smith{v2}John Doe{v3}Sam J. Jones{v4}") &&
                !DocumentBatch.MarkedByline("Jane Barnes{v1}*, Alice Smith{v2}John Doe{v3}Center Research{v4}"),
                "starred authors with superscripts are preserved without guessing names");
            Check(ReadingLanguage.ConditionHint("Phase susceptibility of the diurnal cycle.").Contains("相位") &&
                !ReadingLanguage.ConditionHint("The susceptibility of a liquid phase.").Contains("相位"),
                "cyclic timing and physical states are distinct");
            Check(ReadingLanguage.ReviewPassage("A timely survey.","一项彩票调查。")!=null &&
                ReadingLanguage.ReviewPassage("A lottery survey.","一项彩票调查。")==null,
                "review unrelated additions without changing legitimate content");
            Check(DocumentBatch.ShortLabel("Incorporation{v1}(mol %)",10)=="掺入量{v1}(mol %)" &&
                DocumentBatch.ShortLabel("Incorporation of a company",10)==null,
                "identify molar incorporation only with its unit");
            string procedure="the process includes evaporation (EV) by a thermal";
            Check(ReadingLanguage.ConditionHint(procedure).Contains("parenthesized") &&
                ReadingLanguage.ContextReview(procedure,"该工艺通过热")!=null &&
                ReadingLanguage.ContextReview(procedure,"该工艺包括蒸发（EV），通过热")==null,
                "an unfinished qualifier must not erase the process name");
            string negatives="Neither hypertension nor diabetes";
            Check(ReadingLanguage.ConditionHint(negatives).Contains("negate both") &&
                ReadingLanguage.ConditionHint("Either hypertension or diabetes")=="" &&
                ReadingLanguage.ConditionHint("Neither of them responded.")=="","paired negation scope");
            Check(ReadingLanguage.ReviewPassage(negatives,"高血压或糖尿病")!=null &&
                ReadingLanguage.ReviewPassage(negatives,"患有高血压或糖尿病")!=null &&
                ReadingLanguage.ReviewPassage(negatives,"高血压和糖尿病均无")==null &&
                ReadingLanguage.ReviewPassage(negatives,"既没有高血压也没有糖尿病")==null,
                "detect a missing double exclusion in table labels");
            string comparison="Comparing MRI and ultrasound-based screening.";
            Check(ReadingLanguage.ConditionHint(comparison).Contains("abbreviations") &&
                ReadingLanguage.ContextReview(comparison,"比较基于超声的筛查。").Contains("MRI") &&
                ReadingLanguage.ContextReview(comparison,"比较MRI和基于超声的筛查。")==null &&
                ReadingLanguage.ContextReview("Companies in the USA and Canada","美国和加拿大的企业")==null,
                "abbreviations beside compound modifiers");
            foreach(var citation in new[] {
                new[]{"(95% CI {v1}.; Fig. 3b), with a range", "(95% CI {v1}.;图3b）, with a range"},
                new[]{"(estimate {v1}; Table S4).", "(estimate {v1};表S4）."},
                new[]{"(P {v1}; Figure 8) and the", "(P {v1};图8） and the"},
                new[]{"(P {v1}; Figure 4b and Table 3)", "(P {v1}; Figure 4b and Table 3)"},
                new[]{"(P {v1}; Figure 8x9)", "(P {v1}; Figure 8x9)"}
            }) {
                string[] markers=DocumentBatch.Slots.Split(citation[0]);
                DocumentBatch.BindUnits(markers);
                Check(String.Concat(markers)==citation[1] && DocumentBatch.Preserved(citation[0],citation[1]),
                    "keep the complete citation with its result: "+String.Join("|",markers));
            }
            string paired="28% (N{v1}) were renters, 23.7% (N{v2}) owners and 48.3% (N{v3}) other residents.";
            var ratios=DocumentBatch.Slots.Split(paired);
            DocumentBatch.BindUnits(ratios);
            Check(ratios[2]=="were renters" && ratios[3]=="，23.7% (N{v2})" &&
                ratios[4]=="owners" && ratios[5]=="和48.3% (N{v3})" &&
                DocumentBatch.Preserved(paired,String.Concat(ratios)),"keep sample sizes with the correct percentage");
            foreach(var seq in new[]{
                new[]{"Respondents were students and their parents ({v1}years).","({v1}岁)"},
                new[]{"We measured follow-up periods ({v1}years).","({v1}"},
                new[]{"We followed the participants ({v1}years) after surgery.","({v1}"},
                new[]{"change (0.016, 90% CI {v1}.018 to 0.046) in the second visit","{v1}.018 至 0.046)"},
                new[]{"change (0.016, 95% confidence interval {v1}.018 to 0.046)","{v1}.018 至 0.046)"},
                new[]{"change from {v1}.018 to 0.046 per year.","{v1}.018"}
            }) {
                var segments=DocumentBatch.Slots.Split(seq[0]);
                DocumentBatch.BindUnits(segments);
                Check(segments[1]==seq[1] && DocumentBatch.Preserved(seq[0],String.Concat(segments)),"preserve the statistical interval or age: "+String.Join("|",segments));
            }
            Check(DocumentBatch.DetachedPoints("The estimate is 3 129, 0 6 95 0 210 . points ( % CI . . )") &&
                !DocumentBatch.DetachedPoints("The estimate is 3.129 (95% CI 0.6, 3.210), then . . ."),
                "a broken interval needs review, never guess where the decimal goes");
            Check(DocumentBatch.DetachedPoints("Estimate 1 06, 1 25, 0 96 followed by . . . .") &&
                !DocumentBatch.DetachedPoints("Estimate 1.06, 1.25, 0.96 followed by . . . .") &&
                !DocumentBatch.DetachedPoints("IDs 1 06, 1 25, 0 96.") &&
                !DocumentBatch.DetachedPoints("The estimated value . . . ."),"do not infer the positions of detached points");
        }
        static async Task MeasurementTests() {
            foreach(var pair in new[]{
                new[]{"Its flux is 4.32 W/m{v2}in June.","4.32 W/m{v2}"},
                new[]{"an estimated {v4}C/cm{v5}).","{v4}C/cm{v5})"},
                new[]{"a value of 0.{v3}F/cm{v4} (1).","0.{v3}F/cm{v4}"},
                new[]{"a power of {v9} mW/mm{v11}.","{v9} mW/mm{v11}"},
                new[]{"The width is {v9}m. Measure it.","{v9}m"},
                new[]{"A minimum voltage of {v2}mV. Verify it.","{v2}mV"},
                new[]{"The thickness must be below {v2}m (10).","{v2}m"}
            }) {
                var units=DocumentBatch.Slots.Split(pair[0]);
                DocumentBatch.BindUnits(units);
                Check(units[1]==pair[1] && String.Concat(units)==pair[0] && DocumentBatch.Preserved(pair[0],String.Concat(units)),
                    "keep the unit and exponent with their quantity: "+String.Join("|",units));
            }
            foreach(string sample in new[]{"{v1}C/model{v2}", "sensitivity {v1}W/data{v2}", "The width is {v1}months",
                "For a voltage of {v1}V/m.", "The value of {v1}mV.", "https://host.test/7W/m{v3}"}) {
                var units=DocumentBatch.Slots.Split(sample);
                string expected=String.Join("|",units);
                DocumentBatch.BindUnits(units);
                Check(String.Join("|",units)==expected,"unrelated text stays separate: "+sample);
            }
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply("达到 BMI QZX 的人较少。[END]")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            const string stem="Fewer people achieved BMI ";
            string first=await batch.TranslateText(item,o,stem+"{v1}kg/m {v2}",CancellationToken.None);
            string second=await batch.TranslateText(item,o,stem+"{v3}kg/m{v4}",CancellationToken.None);
            Check(first.Trim()=="达到 BMI{v1}kg/m {v2}的人较少" && second.Trim()=="达到 BMI{v3}kg/m{v4}的人较少" &&
                stub.calls==1 && (string)stub.request["input"]==stem+"QZX.","bind both glyphs as one unit: "+first+" / "+second);
            stub.body=OneReply("达到 BMI 的人较少。[END]");
            await batch.TranslateText(item,o,stem.Trim(),CancellationToken.None);
            Check(stub.calls==2 && !((string)stub.request["input"]).Contains("QZX"),"standalone label uses a different prompt");
            foreach(string text in new[]{"BMI {v1}kg/ m 2,","{v1}% was lost","BMI (kg/m{v1})","BMI, kg/m {v1}","Rate {v1}kg/m{v2}, then"}) {
                var slots=DocumentBatch.Slots.Split(text);
                DocumentBatch.BindUnits(slots);
                Check(String.Concat(slots)==text && (slots[1].Contains("kg/") || slots[1].EndsWith("%")),
                    "preserve mass and percent notation: "+text);
            }
            foreach(string text in new[]{"A {v1}kg/mm{v2} rate","A {v1}kg/m 25 min","{v1}%%","{v1}kg/m per {v2}"}) {
                var slots=DocumentBatch.Slots.Split(text);
                DocumentBatch.BindUnits(slots);
                Check(String.Concat(slots)==text && slots[1]=="{v1}","avoid unrelated units: "+text);
            }
        }
        static async Task ModifierTests() {
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            const string sample="On testing, 18% (n {v1}) had received payment for their previous work and 12% (n {v2}) had refused.";
            var parts=DocumentBatch.Slots.Split(sample);
            DocumentBatch.BindUnits(parts);
            Check(parts[2]=="had received payment for their previous work" && parts[3]=="，12% (n {v2})" &&
                DocumentBatch.Preserved(sample,String.Concat(parts)),"pair the second percentage with its own sample");
            const string range="Overall 10% (n {v1}) were found in a sample of between and 20% (n {v2}) were poor.";
            parts=DocumentBatch.Slots.Split(range);
            DocumentBatch.BindUnits(parts);
            Check(String.Concat(parts)==range,"do not split a pending comparison");
            var examples=new [] {
                new []{"This ratio is {v1}/{v2} at room temperature.","{v1}/{v2}"},
                new []{"Within the {v1} and {v2} directions.","{v1}和{v2}"},
                new []{"The values for {v1}- MoO{v2} are consistent.","{v1}- MoO{v2}"},
                new []{"As E{v1}increases, the signal decays.","随着E{v1}增大，"},
                new []{"The response fell. As J{v1}decreases, it rises.","随着J{v1}减小，"},
                new []{"Measurements grew from 425 nm at V{v1}.1 V to 595 nm at V{v2}.5 V.","，从425 nm（V{v1}.1 V）至595 nm（V{v2}.5 V）"},
                new []{"The change in V{v1}.9 v, after warming.","V{v1}.9 v"}
            };
            foreach(var row in examples) {
                parts=DocumentBatch.Slots.Split(row[0]);
                DocumentBatch.BindUnits(parts);
                Check(parts[1]==row[1] && DocumentBatch.Preserved(row[0],String.Concat(parts)),
                    "protect connected quantities "+String.Join("|",parts));
            }
            foreach(var row in new []{"The value of {v1} and {v2} is important.",
                "As E{v1}increases the gain, the signal decays.",
                "Measurements grew from 425 nm at V{v1}.1 V to 595 µm at V{v2}.5 V.",
                "The aperture was calibrated for a {v1} placeholder with an unrelated suffix.",
                "The sample QZX was tested for a {v1} diameter tube.",
                "The label [END] was used for the {v1} width of the tube."}) {
                parts=DocumentBatch.Slots.Split(row);
                DocumentBatch.BindUnits(parts);
                Check(String.Concat(parts)==row && DocumentBatch.ModifiedClause(parts,0)==null,
                    "avoid an ambiguous join "+String.Join("|",parts));
            }
            const string lead="The aperture was calibrated for a ";
            const string tail=" diameter tube using 20 mW.";
            string a=lead+"{v1}"+tail, b=lead+"{v9}"+tail;
            var stub=new Fake {body=OneReply("使用 20 mW 对直径为 QZX 的管子校准孔径。[END]")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            var item=new DocumentBatch.Item{Direction=1};
            var first=await batch.TranslateText(item,o,a,CancellationToken.None);
            var second=await batch.TranslateText(item,o,b,CancellationToken.None);
            Check(first=="使用 20 mW 对直径为{v1}的管子校准孔径。" &&
                second==first.Replace("{v1}","{v9}") && stub.calls==1 &&
                (string)stub.request["input"]==lead+"QZX"+tail,"share only the translation and restore each article's own value "+first+" / "+second);
            foreach(var raw in new[]{"该管子。","使用 QZX 和 QZX。","QZX","直径为 QZX3。","额外的 {v2} 和 QZX。"}) {
                var fake=new Fake {body=OneReply(raw+"[END]")};
                var run=new DocumentBatch(new TranslationClient(fake));
                int warnings=item.Warnings;
                string kept=await run.TranslateText(item,o,a,CancellationToken.None);
                Check(kept==a && item.Warnings>warnings && fake.calls==1,
                    "ambiguous value keeps original and warns without a second request "+raw);
            }
            Check(PdfReply.InsertModifier("管径为 Ｑ Ｚ Ｘ 的样品","{v4}")=="管径为{v4}的样品",
                "allow fullwidth placeholder only when unique");
            foreach(var row in new[] {
                "12% (n {v1}) were between and 19% (n {v2}) responded.",
                "12% (n {v1}) declined by and 19% (n {v2}) responded.",
                "12% (n {v1}) responded and 100.01% (n {v2}) declined.",
                "12% (n {v1}) were satisfied with the reading experience and 112% (n {v2}) were unsure.",
                "123% (n {v1}) were satisfied with the reading experience and 14% (n {v2}) were unsure."
            }) {
                parts=DocumentBatch.Slots.Split(row);
                DocumentBatch.BindUnits(parts);
                Check(String.Concat(parts)==row && parts[3]=="(n {v2})","ambiguous sample boundary "+String.Join("|",parts));
            }
            const string select="The study comprising three cohorts selected the model with the highest R{v1}and the smallest error.";
            parts=DocumentBatch.Slots.Split(select);
            DocumentBatch.BindUnits(parts);
            Check(DocumentBatch.ModifiedClause(parts,0)=="and the smallest error." && parts[1]=="R{v1}" &&
                String.Concat(parts)==select,"keep an indexed criterion with the predicate and its parallel metric");
            var fit=new Fake {body=OneReply("这项涵盖三个队列的研究选择了 QZX 最高且误差最小的模型。[END]")};
            var one=new DocumentBatch(new TranslationClient(fit));
            string chosen=await one.TranslateText(item,o,select,CancellationToken.None);
            Check(chosen=="这项涵盖三个队列的研究选择了R{v1}最高且误差最小的模型。" && fit.calls==1 &&
                ((string)fit.request["input"]).Contains("highest QZX and the smallest error."),
                "coordinated criteria returned as a single request "+chosen);
            const string modal="The calculation uses several input values. However, some exceptions must be";
            var last=new Fake {body=OneReply("该计算使用若干输入值。然而，一些例外情况必须")};
            var text=new DocumentBatch(new TranslationClient(last));
            string pending=await text.TranslateText(item,o,modal,CancellationToken.None);
            Check(pending.EndsWith("例外情况必须",StringComparison.Ordinal) && last.calls==1 &&
                (string)last.request["instructions"]==Language.Prepare(o,modal,o.DefaultMode).Prompt,
                "preserve a subject before an incomplete passive verb");
            const string prop="Counts that appeared in {v2}.2% of the reports were removed.";
            parts=DocumentBatch.Slots.Split(prop);
            DocumentBatch.BindUnits(parts);
            Check(parts[1]=="{v2}.2%" && DocumentBatch.ModifiedClause(parts,0)==" of the reports were removed.",
                "keep a percentage with its denominator and predicate");
            const string crossed="The proportion of volunteers who attended was higher among those who achieved BMI {v1}kg/m {v2}at trial end (64%) than in the other group (32%, {v3}).";
            parts=DocumentBatch.Slots.Split(crossed);
            DocumentBatch.BindUnits(parts);
            Check(DocumentBatch.ModifiedClause(parts,0)=="at trial end (64%)" &&
                DocumentBatch.ClauseTail(parts,0)==4 && parts[1]=="{v1}kg/m {v2}" &&
                DocumentBatch.Preserved(crossed,String.Concat(parts)),"keep percentages and group qualifiers together");
            foreach(var value in new[]{"below 23", "at 25.5","of 18–25"}) {
                string sampleMass="We report an index "+value+" kg/m {v1}in adults.";
                parts=DocumentBatch.Slots.Split(sampleMass);
                DocumentBatch.BindUnits(parts);
                Check(parts[1]==value.Split(' ')[1]+" kg/m {v1}" &&
                    String.Concat(parts)==sampleMass,"keep a printed value and exponent together");
            }
            const string attached="The percentage of participants achieving BMI {v1}kg/ m {v2}was reported.";
            var echo=new Fake {body=OneReply("报告了达到 BMI QZX 的受试者比例。[END]")};
            var holder=new DocumentBatch(new TranslationClient(echo));
            var recorded=await holder.TranslateText(item,o,attached,CancellationToken.None);
            Check(recorded=="报告了达到 BMI{v1}kg/ m {v2}的受试者比例。" && echo.calls==1 &&
                (string)echo.request["input"]=="The percentage of participants achieving BMI QZX was reported.",
                "restore both pieces at one insertion point without losing the predicate "+recorded);
            Check(new PdfReply().NeedsObject("The distribution varied under different","") &&
                new PdfReply().NeedsObject("We located the sample at position","") &&
                !new PdfReply().NeedsObject("The distribution never varied",""),
                "an incomplete modifier requires its object");
        }
        sealed class FormulaReplies : HttpMessageHandler {
            internal string First;
            internal readonly List<string> Bodies=new List<string>();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken stop) {
                Bodies.Add(await msg.Content.ReadAsStringAsync());
                string answer=Bodies.Count==1?First+"[END]":"是相应的参照值。";
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(OneReply(answer),Encoding.UTF8)
                };
            }
        }
        static async Task FormulaContextTests() {
            const string source="Here X is the measured value and X{v3}is the corresponding reference value.";
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            string[] planned=null;
            foreach(var first in new[]{"这里 X 是测量值，而 QZX。","这里 X 是测量值，而。","这里 X 是测量值，而 QZX QZX。"}) {
                var wire=new FormulaReplies{First=first};
                var batch=new DocumentBatch(new TranslationClient(wire));
                var item=new DocumentBatch.Item{Direction=1};
                var translated=await batch.TranslateText(item,o,source,CancellationToken.None);
                Check(wire.Bodies.Count==2 && wire.Bodies[0].Contains("QZX") &&
                    wire.Bodies[1].Contains("A formula immediately before this text is the subject") &&
                    DocumentBatch.Preserved(source,translated) && !translated.Contains("QZX") &&
                    translated.Replace(" ","").Contains("X{v3}是相应的参照值") &&
                    (planned==null || planned.SequenceEqual(wire.Bodies)),
                    "a preceding formula remains the subject regardless of reply placement "+translated);
                if(planned==null)planned=wire.Bodies.ToArray();
            }
        }
        static async Task CoordinateTests() {
            const string source="We measured the signal at position {v1}, using a reference source.";
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            string[] planned=null;
            foreach(var first in new[]{"测得信号的位置为 QZX。","我们在 QZX 处测量了信号。","我们测量了信号。","测得信号的位置为 QZX QZX。"}) {
                var wire=new FormulaReplies{First=first};
                var batch=new DocumentBatch(new TranslationClient(wire));
                var item=new DocumentBatch.Item{Direction=1};
                var translated=await batch.TranslateText(item,o,source,CancellationToken.None);
                Check(wire.Bodies.Count==2 && wire.Bodies[0].Contains("at position QZX.") &&
                    wire.Bodies[0].Contains("Express the location") && !wire.Bodies[1].Contains(", using") &&
                    DocumentBatch.Preserved(source,translated) && !translated.Contains("QZX") &&
                    translated.Contains("{v1},") && translated.Split('{').Length==2 &&
                    (planned==null || planned.SequenceEqual(wire.Bodies)),
                    "the coordinate and comma return once as one unchanged slot "+translated);
                if(first.StartsWith("我们在",StringComparison.Ordinal))
                    Check(item.Review.Any(v=>v[0].Contains("逗号")),"review punctuation if the coordinate moved");
                if(planned==null)planned=wire.Bodies.ToArray();
            }
            Check(!DocumentBatch.Preserved(source,"在位置{v1} ，测量了信号。") &&
                !DocumentBatch.Preserved(source,"在位置{v1} ,测量了信号。"),
                "the slot integrity test still enforces the exact comma");
        }
        static async Task ClauseObjectTests() {
            await FormulaContextTests();
            await CoordinateTests();
            Check(ReadingLanguage.ConditionHint("A high intake may be costly, especially when prices are").Contains("main statement") &&
                !ReadingLanguage.ConditionHint("I agree only when prices are low.").Contains("main statement") &&
                ReadingLanguage.ConditionHint("Okay computer skills, no experience").Contains("rating") &&
                !ReadingLanguage.ConditionHint("Okay, let's examine the results.").Contains("rating"),
                "preserve ratings and the main statement of an unfinished condition");
            Check(ReadingLanguage.ConditionHint("Tasks of ABR professionals").Contains("professional roles") &&
                !ReadingLanguage.ConditionHint("A basic review (ABR) by ABR specialists").Contains("professional roles") &&
                !ReadingLanguage.ConditionHint("THE professionals").Contains("professional roles") &&
                !ReadingLanguage.ConditionHint("Ask the researchers involved.").Contains("professional roles"),
                "keep unknown organizational acronyms only where the role qualifies");
            Check(ReadingLanguage.ContextReview("XYZ clinicians joined the study.","牙科医师参加了研究。").Contains("XYZ") &&
                ReadingLanguage.ContextReview("XYZ clinicians joined the study.","XYZ 临床医师参加了研究。")==null,
                "mark a lost professional acronym for review");
            var o=DemoOptions();o.Direction=1;o.ReadingText=true;
            var item=new DocumentBatch.Item{Direction=1};
            var stub=new Fake {body=OneReply("浓度在 QZX 中保持稳定。[END]")};
            var batch=new DocumentBatch(new TranslationClient(stub));
            const string stem="The concentration remained stable in the ";
            string first=await batch.TranslateText(item,o,stem+"{v1}",CancellationToken.None);
            string second=await batch.TranslateText(item,o,stem+"{v2}",CancellationToken.None);
            Check(first.Trim()=="浓度在{v1}中保持稳定" && second.Trim()=="浓度在{v2}中保持稳定" &&
                stub.calls==1 && (string)stub.request["input"]==stem+"QZX." &&
                !((string)stub.request["input"]).Contains("{v"),"one clause serves different protected values: "+first+" / "+second);
            var cached=await batch.TranslateText(item,o,stem.Trim(),CancellationToken.None);
            Check(cached=="浓度在…中保持稳定" && stub.calls==1 && item.Warnings>0,
                "an absent continuation is visible and never reuses a different slot");
            stub.body=OneReply("在 0 和 ＱＺＸ 之间均匀分布。【END】");
            first=await batch.TranslateText(item,o,"uniformly distributed between 0 and {v3}",CancellationToken.None);
            Check(first.Trim()=="在 0 和{v3}之间均匀分布","fullwidth gap normalized");
            stub.body=OneReply("现有 QZX 的单位[END]");
            first=await batch.TranslateText(item,o,"The existing QZX, in units of {v4}",CancellationToken.None);
            Check(first.Contains("QZX") && !((string)stub.request["input"]).EndsWith(" QZX."),"literal source tokens are not placeholders");
            stub.body=OneReply("在 QZX 和 QZX 下，结果保持不变。[END]");
            int notes=item.Warnings;
            first=await batch.TranslateText(item,o,"The result remained the same under {v5}",CancellationToken.None);
            Check(first.IndexOf("QZX",StringComparison.Ordinal)<0 && first.Split('{').Length==2 && item.Warnings>notes,
                "duplicated synthetic marker cannot move a formula");
            stub.body=OneReply("在样本中。[END]");
            notes=item.Warnings;
            first=await batch.TranslateText(item,o,"The difference is not observed among {v6}",CancellationToken.None);
            Check(first.Contains("{v6}") && item.Warnings>notes,"missing synthetic marker never drops the original formula");
            stub.body=OneReply("QZX.[END]");
            bool refused=false;
            try {await batch.TranslateText(item,o,"The following data were collected for {v7}",CancellationToken.None);}
            catch(Problem) {refused=true;}
            Check(refused,"placeholder alone cannot become a translation");
            string source="The smaller test groups (8 and {v9}), followed by the controls";
            var pieces=DocumentBatch.Slots.Split(source);DocumentBatch.BindUnits(pieces);
            Check(pieces[0]=="The smaller test groups" && pieces[1]=="（8和{v9})," &&
                DocumentBatch.Preserved(source,String.Concat(pieces)),"keep a parenthetical value list intact");
        }
        static int ThroughputChecks(string mode) {
            QuietTests.Verify();
            string project=Environment.GetEnvironmentVariable("QG_TEST_ROOT");
            Catalog.Root=Path.Combine(project,"Resources");
            TranslationClient.ConfigureTransport();
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            int exit=1;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    if(mode=="errors") {
                        CheckDocumentConditions();
                        await FullClauseChecks();
                        await NumericCells();
                        await HeadingAndLinkTests();
                        await MetricTests();
                        await DurationAndNameTests();
                        await MeasurementTests();
                        await ModifierTests();
                        await ClauseObjectTests();
                        await InitialRejectionWins();
                        await CitationBoundary();
                        await CheckSharedCapacity();
                        await ReaderInterruptions();
                        await PieceSharing();
                        await RepeatedLayoutRows();
                        await WrappedAddressRows();
                        await CloudFragmentBoundaries();
                        await EmptyFieldChecks();
                        await PdfDelimiterChecks();
                        PassageCoverageChecks();
                        Lexicon.Close();
                        Catalog.Data=Path.Combine(project,"source","lib","130","test");
                        await InterruptedWindows();
                        await LayoutInterruptions();
                        await GroupQuota();
                        await InterruptedRequests();
                        await RetryPdfJob();
                        exit=0;return;
                    }
                    if(mode=="local") {
                        Catalog.Data=Path.Combine(project,"source","lib","130","test");
                        await TimeLocal(project,Tier.Balanced);
                        await TimeLocal(project,Tier.Fast);
                        exit=0;return;
                    }
                    ReadingMemory.Enabled=true;
                    Directory.CreateDirectory(Catalog.Data);
                    bool pdfOnly=Environment.GetEnvironmentVariable("QG_SPEED_PDF_ONLY")=="1";
                    if(!pdfOnly) {
                        await TimeReader(0);
                        await TimeReader(150);
                        await Task.Run((Action)TimePreparation);
                    }
                    ReadingMemory.Enabled=false;
                    Lexicon.Close();
                    Catalog.Data=Path.Combine(project,"source","lib","130","test");
                    if(!pdfOnly) await TimePieces();
                    await TimeLayout(Path.Combine(project,"source","lib","140","results","speed-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
                    exit=0;
                } catch(Exception failure) {Console.WriteLine("Throughput failure "+failure);}
                finally {app.Shutdown();}
            }));
            app.Run();
            return exit;
        }
    }
}
