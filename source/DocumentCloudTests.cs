using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Tests {
        // Test build only. Explicit opt-in for a single page of an immutable
        // generated fixture, one model, with a shared request budget.
        sealed class FixtureHandler:DelegatingHandler {
            internal int Calls;
            internal bool Approved;
            readonly string directory;
            readonly JavaScriptSerializer codec=new JavaScriptSerializer();
            internal FixtureHandler(string root):base(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}) {directory=root;}
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
                if(!Approved || req.Method!=HttpMethod.Post || req.RequestUri.AbsoluteUri!="https://api.openai.com/v1/responses" ||
                    Calls>=50 || !(req.Content is StringContent)) throw new Exception("fixture origin or count");
                var body=await req.Content.ReadAsStringAsync();
                if(Encoding.UTF8.GetByteCount(body)>4096) throw new Exception("unexpected fixture size");
                var fields=codec.Deserialize<Dictionary<string,object>>(body);
                if((string)fields["model"]!="gpt-6-luna" || Convert.ToInt32(fields["max_output_tokens"])>3000 ||
                    (bool)fields["store"] || !(bool)fields["stream"]) throw new Exception("unexpected fixture model");
                using(var budget=new FileStream(Path.Combine(directory,"cloud-requests.log"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
                    if(budget.Length>=320) throw new Exception("experiment request cap");
                    budget.Seek(0,SeekOrigin.End);budget.WriteByte(1);budget.Flush();
                }
                Calls++;
                var timer=Stopwatch.StartNew();
                var reply=await base.SendAsync(req,token);
                try {
                    if(!reply.IsSuccessStatusCode) throw new Exception("fixture HTTP "+(int)reply.StatusCode);
                    // Buffer in the test handler only. The normal client still
                    // consumes the identical SSE events and records its own usage.
                    var stream=await reply.Content.ReadAsStringAsync();
                    var cost=new ApiUsage();
                    string raw=await TranslationClient.ReadStream(new StringReader(stream),delegate{},token,cost);
                    if(cost.Requests!=1) throw new Exception("missing fixture token receipt");
                    var record=new {id="pdf-"+Calls,variant="document",provider="OpenAI",model=fields["model"],
                        source=fields["input"],prompt=fields["instructions"],max_tokens=fields["max_output_tokens"],raw=raw,
                        ms=timer.ElapsedMilliseconds,input=cost.Input,output=cost.Output,cached=cost.Cached,reasoning=cost.Reasoning,
                        usd=(cost.Input*.10m+cost.Output*.50m)/1000000m,utc=DateTime.UtcNow.ToString("o")};
                    File.AppendAllText(Path.Combine(directory,"cloud-oa-document.jsonl"),codec.Serialize(record)+"\n",new UTF8Encoding(false));
                    return reply;
                } catch {reply.Dispose();throw;}
            }
        }
        static async Task CheckCloudPdf(string root) {
            string path=Path.Combine(root,"pdf","Layout study.pdf");
            const string fixture="74f872ac75c0ddbea99de72102969e5e8b15566c4cb2c3798f824532dcb94a8e";
            string dest=Path.Combine(root,"results","docslive-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var profile=Options.Read(Options.Location).For(Provider.OpenAI);
            if(!profile.HasValidKey() || profile.Root!="https://api.openai.com/v1") throw new Exception("OpenAI unavailable");
            profile.Model="gpt-6-luna";
            var options=new Options {Local=new PreferencesData{Tier=Tier.Cloud,Private=true}}.Select(profile);
            options.Local.Disabled=new[]{"extra","user"};
            using(var guard=File.OpenRead(path))
            using(var handler=new FixtureHandler(root))
            using(var time=new CancellationTokenSource(TimeSpan.FromMinutes(6))) {
                Check(BabelRuntime.Digest(path)==fixture,"immutable synthetic layout fixture");
                var watch=Stopwatch.StartNew();
                var job=new DocumentBatch(new TranslationClient(handler)) {Profile=options,Destination=dest,Pages="1",Output="both"};
                job.Files.Add(new DocumentBatch.Item{File=path});
                var estimate=new PdfEstimate();
                job.Confirm=budget=>{
                    estimate=budget;
                    Console.WriteLine("Estimate input={0} output={1} USD={2}",budget.Input,budget.Output,budget.Cost(.10m,.50m));
                    handler.Approved=budget.Pages==1 && budget.Scans==0 && budget.Input>0 && budget.Output>0 && budget.Cost(.10m,.50m)<.05m && handler.Calls==0;
                    return Task.FromResult(handler.Approved);
                };
                job.Update=(doc,pct,label)=>Console.WriteLine("{0}ms {1}% {2}",watch.ElapsedMilliseconds,pct,label);
                await job.Run(time.Token);
                var meter=options.Usage;
                Console.WriteLine("Measured calls={0} input={1} output={2} USD={3} elapsed_ms={4}",meter.Requests,meter.Input,meter.Output,(meter.Input*.10m+meter.Output*.50m)/1000000m,watch.ElapsedMilliseconds);
                Check(job.Files[0].Error==null && job.Files[0].Saved.Count==2 && !BabelRuntime.Busy,"live dual and translated PDF");
                Check(estimate.Pages==1 && handler.Calls>0 && meter.Requests==handler.Calls,"all cloud PDF requests approved and metered");
            }
        }
    }
}
