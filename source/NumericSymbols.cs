using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Tests {
        static async Task NumericSymbols(string root) {
            string group=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
            if(group==null || !Regex.IsMatch(group,@"\A[A-Za-z0-9_-]{1,64}\z"))throw new ArgumentException("test directory");
            var folder=Path.Combine(root,group);
            var input=Path.Combine(folder,"numeric-symbols.pdf");
            var transport=new Fake();
            var json=new JavaScriptSerializer();
            var utf8=new UTF8Encoding(false);
            using(var stop=new CancellationTokenSource(TimeSpan.FromMinutes(15))) {
                foreach(var tier in new[]{Tier.Fast,Tier.Balanced}) {
                    string id=tier==Tier.Fast?"mozilla":"hy3";
                    string output=Path.Combine(folder,id);
                    Directory.CreateDirectory(output);
                    var opts=new Options{Direction=1,Local=new PreferencesData{Tier=tier,AllowFastDocuments=true}};
                    opts.Local.Disabled=new[]{"user","extra"};
                    var item=new DocumentBatch.Item{File=input};
                    var job=new DocumentBatch(new TranslationClient(transport)) {
                        Profile=opts,Destination=output,Output="both",Pages="",Update=(a,b,c)=>{}};
                    job.Files.Add(item);
                    using(var raw=new StreamWriter(new FileStream(Path.Combine(output,"raw.jsonl"),FileMode.CreateNew,FileAccess.Write),utf8))
                    using(var trace=new StreamWriter(new FileStream(Path.Combine(output,"layout.jsonl"),FileMode.CreateNew,FileAccess.Write),utf8)) {
                        item.TraceLayout=(s,a)=>trace.WriteLine(json.Serialize(new{source=s,answer=a}));
                        item.TraceModel=(p,a)=>raw.WriteLine(json.Serialize(new{payload=p,actual=a}));
                        var watch=Stopwatch.StartNew();
                        try {
                            await job.Run(stop.Token);
                            watch.Stop();
                            Check(item.Error==null && item.Saved.Count==2 && item.Saved.All(p=>new FileInfo(p).Length>2000),
                                id+" numeric PDF, both formats");
                            Check(!BabelRuntime.Busy && transport.calls==0,id+" offline and worker closed");
                            File.WriteAllText(Path.Combine(output,"info.json"),json.Serialize(new {
                                id,ms=watch.Elapsed.TotalMilliseconds,utc=DateTime.UtcNow.ToString("o"),
                                warnings=item.Warnings,requests=transport.calls,adapter=BabelRuntime.Digest(BabelRuntime.Bridge)
                            }),utf8);
                        } finally {LocalEngine.Release();Lexicon.Close();}
                    }
                }
            }
        }
    }
}
