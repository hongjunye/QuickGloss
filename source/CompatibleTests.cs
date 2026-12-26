#if QUICKGLOSS_TEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class LocalEngine {
        internal static bool ProtocolAlias,ProtocolSampling;
        internal static async Task<HttpClient> SessionForProtocolTest(CancellationToken stop) {
            await WaitForServer(Start("hy3",1),stop).ConfigureAwait(false);
            return local;
        }
    }
    internal static partial class Tests {
        // Use a real chat server on an ephemeral test-only port. No user
        // settings are read and no production host or proxy can be reached.
        sealed class SessionRoute:DelegatingHandler {
            readonly Uri origin;
            readonly string session;
            internal const string Address="https://compat.invalid/v1";
            internal int Lists,Checks,Calls;
            internal string RequestedText,SelectedModel,Instruction;
            internal SessionRoute(HttpClient server):base(new HttpClientHandler {
                AllowAutoRedirect=false,UseCookies=false,UseProxy=false
            }) {
                origin=server.BaseAddress;
                session=server.DefaultRequestHeaders.Authorization.Parameter;
                if(origin.Scheme!="http" || origin.Host!="127.0.0.1" || origin.Port<1 ||
                   origin.PathAndQuery!="/" || !origin.IsLoopback || session.Length!=64)
                    throw new InvalidOperationException("Missing private test session");
            }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken stop) {
                var header=msg.Headers.Authorization;
                if(header!=null && (header.Scheme!="Bearer" || header.Parameter!=session))
                    throw new InvalidOperationException("Only a test session token may be used");
                string path;
                if(msg.RequestUri.AbsoluteUri==Address+"/models" && msg.Method==HttpMethod.Get &&
                    msg.Content==null && header!=null) {
                    path="v1/models"; Lists++;
                } else if(msg.RequestUri.AbsoluteUri==Address+"/chat/completions" && msg.Method==HttpMethod.Post &&
                    msg.Headers.Accept.Any(h=>h.MediaType=="text/event-stream")) {
                    path="v1/chat/completions";
                    string body=await msg.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if(header==null && body=="{}") Checks++;
                    else {
                        var payload=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(body);
                        var messages=payload["messages"] as System.Collections.IList;
                        var prompt=messages[0] as Dictionary<string,object>;
                        var input=messages[1] as Dictionary<string,object>;
                        Instruction=prompt["content"] as string;
                        if(header==null || payload.Count!=3 || (string)payload["model"]!=SelectedModel ||
                            !(bool)payload["stream"] || messages.Count!=2 || (string)prompt["role"]!="system" ||
                            (string)input["role"]!="user" || String.IsNullOrWhiteSpace(Instruction) ||
                            (string)input["content"]!=RequestedText || body.Contains(session))
                            throw new InvalidOperationException("Unexpected custom provider message");
                        Calls++;
                    }
                } else throw new InvalidOperationException("Unexpected route");
                msg.RequestUri=new Uri(origin,path);
                return await base.SendAsync(msg,stop).ConfigureAwait(false);
            }
        }
        static async Task<int> CustomDirectionTrials(string project,bool heldOut) {
            Catalog.Data=Path.Combine(project,"source","lib","130","test");
            Check(Catalog.Ready("hy3"),"pinned chat model for local prompt comparison");
            var split=heldOut?"heldout":"dev";
            var inputs=File.ReadAllLines(Path.Combine(project,"source","CompatibleSamples.tsv"))
                .Skip(1).Select(t=>t.Split('\t')).Where(x=>x[1]==split).ToArray();
            Check(inputs.Length==(heldOut?24:12) && inputs.Select(x=>x[4]).Distinct().Count()==inputs.Length &&
                  inputs.Count(x=>x[2]=="zh")==inputs.Length/2,"fixed synthetic prompts in two directions");
            try {
                LocalEngine.ProtocolAlias=true;
                LocalEngine.ProtocolSampling=true;
                using(var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(6))) {
                    var token=deadline.Token;
                    var server=await LocalEngine.SessionForProtocolTest(token);
                    var settings=new Options{Service=Provider.Custom,BaseUrl=SessionRoute.Address,
                        Key=server.DefaultRequestHeaders.Authorization.Parameter,Remember=false};
                    settings.Local.Tier=Tier.Cloud;
                    settings.Local.Disabled=new[]{"user","extra"};
                    using(var route=new SessionRoute(server)) {
                        var client=new TranslationClient(route);
                        settings.Model=route.SelectedModel=(await client.ListModels(settings,token)).Single().Name;
                        int i=0;
                        foreach(var row in inputs) {
                            string text=route.RequestedText=row[4];
                            var style=(TranslationMode)Enum.Parse(typeof(TranslationMode),row[3]);
                            var plan=Language.Prepare(settings,text,style);
                            int direction=Language.DirectionFor(0,text);
                            string original=TextRules.Prompt(0,style,text,Provider.Custom);
                            string direct=TextRules.Prompt(direction,style,text,Provider.Custom);
                            string prefix=plan.Prompt.StartsWith(original,StringComparison.Ordinal)?original:direct;
                            if(plan.Hit!=null || !plan.Prompt.StartsWith(prefix,StringComparison.Ordinal))
                                throw new InvalidOperationException("Unexpected prepass for "+row[0]);
                            var variants=new[]{original,direct};
                            if(i++%2==1) Array.Reverse(variants);
                            foreach(var candidate in variants) {
                                string prompt=candidate+plan.Prompt.Substring(prefix.Length);
                                int chunks=0;
                                long first=-1;
                                string last="";
                                var timer=Stopwatch.StartNew();
                                string answer=await client.Generate(settings,text,prompt,value=>{
                                    if(chunks++==0) first=timer.ElapsedMilliseconds;
                                    last=value;
                                },token);
                                timer.Stop();
                                if(route.Instruction!=prompt || answer!=last.Trim()) throw new InvalidDataException("data stream mismatch");
                                Console.WriteLine("TRIAL "+new JavaScriptSerializer().Serialize(new {
                                    id=row[0],split=split,source=text,target=row[2],mode=row[3],variant=candidate==original?"auto":"direct",
                                    raw=last,prompt=prompt,first_ms=first,ms=timer.ElapsedMilliseconds,chunks=chunks,seed=14049,temperature=0}));
                            }
                        }
                        Check(route.Calls==2*inputs.Length && route.Lists==1,"one local chat request per input and variant, no retries");
                    }
                }
            } finally {LocalEngine.Release();Lexicon.Close();}
            return 0;
        }
        static async Task<int> CompatibleSession(string project) {
            Catalog.Data=Path.Combine(project,"source","lib","130","test");
            Check(Catalog.Ready("hy3"),"isolated llama.cpp test runtime verified");
            try {
                using(var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2))) {
                    var token=deadline.Token;
                    // This pinned server normally publishes the absolute
                    // Windows GGUF path as its ID. Confirm it is filtered,
                    // then repeat with a service-style model alias.
                    var noAlias=await LocalEngine.SessionForProtocolTest(token);
                    using(var pathRoute=new SessionRoute(noAlias)) {
                        var probe=new Options {Service=Provider.Custom,BaseUrl=SessionRoute.Address,
                            Key=noAlias.DefaultRequestHeaders.Authorization.Parameter,Remember=false};
                        var hidden=await new TranslationClient(pathRoute).ListModels(probe,token);
                        Check(hidden.Count==0 && pathRoute.Lists==1,"a server-side filesystem path is not a public model ID");
                    }
                    LocalEngine.Release();
                    LocalEngine.ProtocolAlias=true;
                    var server=await LocalEngine.SessionForProtocolTest(token);
                    var settings=new Options {Service=Provider.Custom,BaseUrl=SessionRoute.Address,
                        Key=server.DefaultRequestHeaders.Authorization.Parameter,Remember=false};
                    settings.Local.Tier=Tier.Cloud;
                    using(var route=new SessionRoute(server)) {
                        var api=new TranslationClient(route);
                        await api.Check(settings,token);
                        Check(route.Checks==1 && route.Calls==0,"keyless connection check without selected text");
                        var models=await api.ListModels(settings,token);
                        Check(models.Count==1 && models[0].Name=="fixture/Hy-MT3-1.8B-Q4_K_M" && route.Lists==1,
                            "list and parse the real chat server model catalog");
                        route.SelectedModel=settings.Model=models[0].Name;
                        var definition=await api.Translate(settings,"affinity",delegate {},token);
                        Check(definition.Contains("亲和力") && route.Calls==0,"hit a local entry without sending a chat request");
                        int partialCount=0;
                        using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                            bool cancelled=false;
                            route.RequestedText="The train leaves at noon. Please arrive a few minutes early and keep your ticket ready for inspection.";
                            try {
                                await api.Translate(settings,route.RequestedText,x=>{partialCount++;cancel.Cancel();},cancel.Token);
                            } catch(OperationCanceledException) {cancelled=true;}
                            Check(cancelled && partialCount==1 && route.Calls==1 && !token.IsCancellationRequested,
                                "cancel a live event stream on the first text chunk without a retry");
                        }
                        int index=0;
                        var sentences=new[]{"The library closes at six on Fridays.","明天我们可以提前十分钟出发。","Do you have a minute to check the new schedule?"};
                        foreach(var mode in new[]{TranslationMode.Literal,TranslationMode.Auto,TranslationMode.Extended}) {
                            var progress=new List<string>();
                            var watch=Stopwatch.StartNew();
                            long first=-1;
                            route.RequestedText=sentences[index];
                            string answer=await api.Translate(settings,route.RequestedText,mode,text=>{
                                if(progress.Count==0) first=watch.ElapsedMilliseconds;
                                progress.Add(text);
                            },token);
                            long elapsed=watch.ElapsedMilliseconds;
                            Check(route.Calls==index+2 && route.Lists==1 && route.Checks==1 &&
                                progress.Count>1 && !String.IsNullOrWhiteSpace(answer) &&
                                progress.Zip(progress.Skip(1),(a,b)=>b.Length>a.Length && b.StartsWith(a,StringComparison.Ordinal)).All(ok=>ok),
                                "single chat POST with growing UTF-8 deltas after cancellation "+mode);
                            Check(answer.Any(c=>c>='\u3400' && c<='\u9fff')==(index!=1),
                                "live chat response contains the requested script "+mode);
                            Console.WriteLine("CHAT "+new JavaScriptSerializer().Serialize(new {
                                source=sentences[index],mode=mode.ToString(),prompt=route.Instruction,
                                raw=progress.Last(),answer=answer,chunks=progress.Count,first_ms=first,elapsed_ms=elapsed}));
                            index++;
                        }
                        Check(settings.BaseUrl==SessionRoute.Address && settings.Cloud && settings.Persistent().Key=="",
                            "test session was not saved and provider selection unchanged");
                    }
                }
            } finally {LocalEngine.Release();Lexicon.Close();}
            return 0;
        }
    }
}
#endif
