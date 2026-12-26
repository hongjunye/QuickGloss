using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Tests {
        // Test builds only. Explicit digest approval of the complete input is
        // required before any cloud request. Not part of --full or --quick.
        sealed class ArticleSample {
            public string id {get;set;}
            public string source {get;set;}
            public int[] math {get;set;}
            public bool? mask {get;set;}
            public string[] near {get;set;}
            public bool heading {get;set;}
            public bool figure {get;set;}
            public int position {get;set;}
            public int style {get;set;}
            public string fixture {get;set;}
        }
        // Reuse actual earlier provider answers offline. This output is
        // a typography check, never an additional model quality sample.
        static void CheckPaperTypography(string root) {
            string label=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND")??"";
            if(!Regex.IsMatch(label,@"\A[a-z0-9_-]{3,48}\z")) throw new InvalidDataException("Trial name");
            var folder=Path.Combine(root,label);
            var json=new JavaScriptSerializer();
            var utf=new UTF8Encoding(false,true);
            int total=0,changed=0,unstable=0,different=0;
            using(var file=new StreamWriter(Path.Combine(folder,"formatted.jsonl"),false,utf)) {
                foreach(string line in File.ReadLines(Path.Combine(folder,"render.jsonl"),utf)) {
                    var record=json.Deserialize<Dictionary<string,object>>(line);
                    string source=(string)record["source"], value=(string)record["answer"];
                    var o=new Options {ReaderPassage=true, ReaderHeading=(bool)record["heading"],
                        ReaderCaption=(bool)record["figure"] || ReadingFormat.IsLabelled(source)};
                    string formatted=ReadingFormat.Present(o,source,value,1);
                    bool stable=ReadingFormat.Present(o,source,formatted,1)==formatted;
                    string pattern=@"[A-Za-z0-9\u3400-\u9fff⁰¹²³⁴⁵⁶⁷⁸⁹₀-₉α-ωΑ-Ω%‰]";
                    Func<string,string> content=s=>String.Concat(Regex.Matches(s,pattern).Cast<Match>().Select(m=>m.Value));
                    bool ok=content(value)==content(formatted) || (!source.Contains("@") &&
                        content(Regex.Replace(value,@"@(?:endsection|endbody|endtranslation)$",""))==content(formatted));
                    if(!ok) different++;
                    if(!stable) unstable++;
                    if(formatted!=value) changed++;
                    file.WriteLine(json.Serialize(new{id=(string)record["id"],ok,stable,formatted,
                        warning=Language.Review(source,formatted),
                        marker=ReadingLanguage.UnexpectedMarkup(source,formatted),
                        missing=ReadingLanguage.MissingRates(source,formatted)}));
                    total++;
                }
            }
            Check(total>0 && unstable==0 && different==0,"paper typography total="+total+" changed="+changed+
                " unstable="+unstable+" content difference="+different);
        }

        // Exercise the real reader and payload builder against an in-memory
        // handler. No network transport or profile from the PC is used.
        // Every provider receives the SAME saved reply as a parser fixture.
        sealed class PaperWire : System.Net.Http.HttpMessageHandler {
            internal Provider Vendor;
            internal string Raw,Body;
            internal int Calls;
            protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage req,CancellationToken token) {
                if(++Calls!=1 || req.Method!=System.Net.Http.HttpMethod.Post)
                    throw new InvalidDataException("Unexpected additional request");
                token.ThrowIfCancellationRequested();
                var json=new JavaScriptSerializer();
                Body=await req.Content.ReadAsStringAsync();
                var body=json.Deserialize<Dictionary<string,object>>(Body);
                bool open=Vendor==Provider.OpenAI, deep=Vendor==Provider.DeepSeek;
                if(!(bool)body["stream"] || !body.ContainsKey("model") ||
                   (open ? (bool)body["store"] || !body.ContainsKey("instructions") || !body.ContainsKey("input") :
                           !body.ContainsKey("messages") || deep!=body.ContainsKey("thinking")))
                    throw new InvalidDataException("Incorrect request fields");
                string head="data: ",tail="\n\n";
                var stream=new StringBuilder();
                int cut=Raw.Length/2;
                if(cut>0 && Char.IsHighSurrogate(Raw[cut-1])) cut--;
                foreach(string part in new[]{Raw.Substring(0,cut),Raw.Substring(cut)}) {
                    if(part.Length==0) continue;
                    string payload=open?json.Serialize(new{type="response.output_text.delta",delta=part})
                        :json.Serialize(new{choices=new[]{new{delta=new{content=part}}}});
                    stream.Append(head).Append(payload).Append(tail);
                }
                stream.Append(open?"data: {\"type\":\"response.completed\"}\n\n":"data: [DONE]\n\n");
                return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                    Content=new System.Net.Http.StringContent(stream.ToString(),Encoding.UTF8,"text/event-stream")};
            }
        }
        static async Task PaperPlans(string root) {
            string label=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND")??"";
            if(!Regex.IsMatch(label,@"\A[a-z0-9_-]{3,48}\z")) throw new InvalidDataException("Trial name");
            var folder=Path.Combine(root,label);
            var json=new JavaScriptSerializer();var utf=new UTF8Encoding(false,true);
            var items=File.ReadAllLines(Path.Combine(folder,"wire-input.jsonl"),utf)
                .Select(s=>json.Deserialize<ArticleSample>(s)).ToArray();
            if(items.Length==0 || items.Length>1000 || items.Select(x=>x.id).Distinct().Count()!=items.Length ||
                items.Any(x=>String.IsNullOrEmpty(x.fixture) || x.near==null || x.position<0 || x.position>=x.near.Length))
                throw new InvalidDataException("Replay input");
            int total=0;
            try {
                using(var sink=new StreamWriter(new FileStream(Path.Combine(folder,"profiles.jsonl"),
                    FileMode.CreateNew,FileAccess.Write,FileShare.Read),utf)) {
                    foreach(var service in new[]{Provider.OpenAI,Provider.DeepSeek,Provider.Custom}) {
                        var preset=ApiProfile.New(service);
                        preset.Key=DemoOptions().Key;
                        if(service==Provider.OpenAI) preset.Model="gpt-6-luna";
                        if(service==Provider.Custom) {preset.BaseUrl="https://profiles.invalid/v1";preset.Model="local-fixture";}
                        var profile=new Options().Select(preset);
                        profile.Local=new PreferencesData{Tier=Tier.Cloud,Private=true,Disabled=new[]{"user","extra"}};
                        using(var stub=new PaperWire{Vendor=service}) {
                            var api=new TranslationClient(stub);
                            foreach(var item in items) {
                                var rows=item.near.Select((t,i)=>new Passage(i+1,t)).ToList();
                                var row=rows[item.position]=new Passage(item.position+1,item.source,item.heading){MathRuns=item.math,TrialMaskMath=item.mask};
                                if(item.figure) row.Figure=new ArticleFigure();
                                var o=profile.ForDocument(Tier.Cloud);
                                o.DefaultMode=(TranslationMode)item.style;
                                o.Biomedical=TranslationStyle.BiomedicalNeighborhood(rows,item.position);
                                stub.Raw=item.fixture;stub.Calls=0;stub.Body=null;
                                await row.Translate(api,o,CancellationToken.None,new PassageMemory());
                                if(!row.Done || stub.Calls!=1 || String.IsNullOrEmpty(row.Output))
                                    throw new InvalidDataException(item.id+" "+service+" fixture dispatch");
                                sink.WriteLine(json.Serialize(new{item.id,provider=service.ToString(),calls=stub.Calls,
                                    body=json.DeserializeObject(stub.Body),display=row.Output}));
                                total++;
                            }
                        }
                        Console.WriteLine("{0} in-memory test, {1} samples",service,items.Length);
                    }
                }
            } finally {Lexicon.Close();}
            Check(total==3*items.Length,"in-memory reader payloads "+total+" / no live service");
        }

        static void ReservePaperAttempt(string root,Options profile) {
            // At most 9 kB serialized input, 7200 generated tokens. Reserve
            // $0.0055 per attempt, including failed calls. A single journal
            // covers every folder, source format, rerun and variant.
            decimal input,output;
            if(profile.Model!="gpt-6-luna" || profile.Service!=Provider.OpenAI ||
                profile.GenerateUrl!="https://api.openai.com/v1/responses" ||
                !PdfEstimate.Rates(profile,out input,out output) || input>.10m || output>.50m)
                throw new InvalidDataException("Unpriced model");
            string ledger=Path.Combine(root,"paper-requests.log");
            // Serialize reservation only, never retry a remote request.
            using(var gate=new Mutex(false,@"Local\QuickGloss-Reading-Trial-Budget")) {
                bool acquired=false;
                try {
                    try {acquired=gate.WaitOne(TimeSpan.FromSeconds(5));}
                    catch(AbandonedMutexException) {acquired=true;}
                    if(!acquired) throw new InvalidDataException("Article trial ledger busy");
                    using(var f=new FileStream(ledger,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
                        if(f.Length>=3000) throw new InvalidDataException("Article trial attempt cap");
                        f.Seek(0,SeekOrigin.End); f.WriteByte(1); f.Flush(true);
                    }
                } finally {if(acquired) gate.ReleaseMutex();}
            }
        }
        static async Task PaperTrial(string root) {
            string label=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND")??"";
            if(!Regex.IsMatch(label,@"\A[a-z0-9_-]{3,48}\z")) throw new InvalidDataException("Trial name");
            string folder=Path.Combine(root,label);
            string path=Path.Combine(folder,"cases.jsonl");
            string digest=BabelRuntime.Digest(path);
            string engine=Environment.GetEnvironmentVariable("QG_PAPER_MODEL");
            if(engine!="mozilla" && engine!="hy3" && engine!="openai") throw new InvalidDataException("Trial engine");
            var utf=new UTF8Encoding(false,true);
            var json=new JavaScriptSerializer();
            var cases=File.ReadAllLines(path,utf).Select(l=>json.Deserialize<ArticleSample>(l)).ToList();
            if(cases.Count==0 || cases.Count>3000 || cases.Any(c=>String.IsNullOrWhiteSpace(c.source) ||
                c.source.Length>1300 || c.near==null || c.near.Length>5 || c.position<0 || c.position>=c.near.Length ||
                c.near.Any(x=>x==null || x.Length>1400) || !Enum.IsDefined(typeof(TranslationMode),c.style) ||
                !Regex.IsMatch(c.id??"",@"\APMC\d{5,10}-[a-z0-9-]{2,40}\z")) ||
                cases.Select(c=>c.id).Distinct().Count()!=cases.Count) throw new InvalidDataException("Paper manifest");
            var profile=new Options();
            bool online=engine=="openai";
            if(online) {
                if(Environment.GetEnvironmentVariable("QG_PAPER_APPROVE_SHA256")!=digest || BabelRuntime.Digest(path)!=digest)
                    throw new InvalidDataException("Explicit public corpus approval required");
                Catalog.Data=Path.Combine(root,"isolated-paper-test");
                Directory.CreateDirectory(Catalog.Data);
                var p=Options.Read(Options.Location).For(Provider.OpenAI);
                if(!p.HasValidKey() || p.Root!="https://api.openai.com/v1") throw new InvalidDataException("Missing OpenAI configuration");
                p.Model="gpt-6-luna";
                profile=profile.Select(p);
            } else if(!Catalog.Ready(engine)) throw new Problem("Missing offline engine "+engine);
            profile.Local=new PreferencesData {Tier=online?Tier.Cloud:engine=="hy3"?Tier.Balanced:Tier.Fast,
                AllowFastDocuments=true,Private=true,Disabled=new[]{"user","extra"}};
            var fake=new Fake();
            var api=online?new TranslationClient():new TranslationClient(fake);
            string output=Path.Combine(folder,"raw.jsonl");
            var saved=new HashSet<string>();
            if(File.Exists(output)) foreach(var line in File.ReadAllLines(output,utf)) {
                var v=json.Deserialize<Dictionary<string,object>>(line);
                if((string)v["digest"]!=digest || (string)v["engine"]!=engine) throw new InvalidDataException("Different manifest");
                saved.Add((string)v["id"]);
            }
            int total=0,requests=0;
            decimal cost=0;
            try {
                foreach(var item in cases) {
                    if(saved.Contains(item.id)) continue;
                    var rows=item.near.Select((t,i)=>new Passage(i+1,t)).ToList();
                    var row=rows[item.position]=new Passage(item.position+1,item.source,item.heading){MathRuns=item.math,TrialMaskMath=item.mask};
                    if(item.figure) row.Figure=new ArticleFigure();
                    var o=profile.ForDocument(profile.Local.Tier);
                    o.DefaultMode=(TranslationMode)item.style;
                    o.Biomedical=TranslationStyle.BiomedicalNeighborhood(rows,item.position);
                    o.CaptureArticle=true;
                    var usage=o.Usage=new ApiUsage();
                    var traces=new List<object>();var repairs=new List<object>();
                    int attempts=0, reserved=0;
                    long first=-1;
                    var timer=Stopwatch.StartNew();
                    o.RecordLocal=(body,raw)=>traces.Add(new{body,raw});
                    o.RecordRepair=(a,b)=>repairs.Add(new{source=a,repaired=b});
                    o.FirstArticleToken=()=>{if(first<0) first=timer.ElapsedMilliseconds;};
                    if(online) {
                        o.TraceArticle=(source,prompt,raw)=>{
                            if(raw==null) {
                                TextRules.CheckSecrets(prompt+" "+source,o);
                                if(++attempts>1) throw new InvalidDataException("More than one call per fragment");
                                ReservePaperAttempt(root,o);reserved++;
                            } else traces.Add(new{source,prompt,raw});
                        };
                    }
                    using(var limit=new CancellationTokenSource(online?90000:300000)) {
                        try {await row.Translate(api,o,limit.Token,new PassageMemory());}
                        catch(Exception ex) {
                            Console.WriteLine("Stopped at "+item.id+" reserved="+reserved+" "+ex.GetType().Name+" "+(ex is Problem?ex.Message:TranslationClient.Describe(ex)));
                            throw new InvalidOperationException("Incomplete article trial");
                        }
                    }
                    timer.Stop();
                    if(!row.Done || fake.calls!=0 || attempts!=usage.Requests || online && attempts!=traces.Count)
                        throw new InvalidDataException("Trial accounting failed");
                    decimal usd=(.1m*usage.Input+.5m*usage.Output)/1000000m;
                    if(usd>attempts*.0055m) throw new InvalidDataException("Unexpected token total");
                    var report=new {item.id,digest,engine,model=online?o.Model:o.Local.Active,style=o.DefaultMode.ToString(),
                        biomedical=o.Biomedical,utc=DateTime.UtcNow.ToString("o"),traces,repairs,display=row.Output,
                        review=row.ReviewTip,ms=timer.Elapsed.TotalMilliseconds,first_ms=first,requests=attempts,
                        input=usage.Input,output=usage.Output,cached=usage.Cached,reasoning=usage.Reasoning,usd};
                    File.AppendAllText(output,json.Serialize(report)+"\n",utf);
                    total++;requests+=attempts;cost+=usd;
                    if(total%10==0 || total==1) Console.WriteLine("{0} {1} {2} calls, USD {3}",engine,total,requests,cost.ToString(CultureInfo.InvariantCulture));
                }
                Console.WriteLine("PASS "+engine+" rows="+total+" calls="+requests+" USD "+cost.ToString(CultureInfo.InvariantCulture));
            } finally {LocalEngine.Release();Lexicon.Close();}
        }
    }
}
