using System;
using System.Collections.Generic;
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
        // Only self-authored sentences are distributed. Match criteria live
        // in a separate column, outside the translation and timing paths.
        static async Task SpecialtySamples(string project,string root,string test) {
            string split=test=="scope-counts"?"count":test=="scope-terms"?"dev":test=="scope-check"?"test":"zh";
            bool balanced=split=="zh";
            string group=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
            if(String.IsNullOrEmpty(group) || !Regex.IsMatch(group,@"\A[a-zA-Z0-9_-]{1,64}\z"))
                throw new InvalidDataException("Run these cases through CheckBuild.py --round.");
            var folder=Path.Combine(root,group);
            var path=Path.Combine(project,"source",split=="count"?"SpecialtyCounts.tsv":"SpecialtyCases.tsv");
            var inputs=File.ReadAllLines(path,Encoding.UTF8).Skip(1).Select(l=>l.Split('\t'))
                .Where(f=>f.Length==5 && f[1]==split).Select(f=>new {Id=f[0],Source=f[3]}).ToArray();
            Check(inputs.Length==48 && inputs.Select(i=>i.Id).Distinct().Count()==48 &&
                inputs.All(i=>i.Source.Length>10 && i.Source.Length<512),"separate fixed inputs without desired answers");
            var o=new Options {Direction=balanced?2:1};
            o.Local.Disabled=new[]{"user","extra"};
            o.Local.Tier=balanced?Tier.Balanced:Tier.Fast;
            Check(Catalog.Ready(o.Local.Active),"fixed local engine available");
            var fake=new Fake();
            var client=new TranslationClient(fake);
            var json=new JavaScriptSerializer();
            string output=Path.Combine(folder,test+".jsonl");
            using(var log=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false))) {
                log.AutoFlush=true;
                try {
                    foreach(var input in inputs) {
                        string answer="",error="",streamed="";
                        var prompts=new List<object>();
                        var originals=new List<string>();
                        o.RecordLocal=(body,actual)=>{prompts.Add(body);originals.Add(actual);};
                        double first=-1;
                        var watch=Stopwatch.StartNew();
                        using(var scope=new CancellationTokenSource(TimeSpan.FromSeconds(60))) {
                            try {
                                answer=await client.Translate(o,input.Source,s=>{
                                    if(first<0 && !String.IsNullOrEmpty(s)) first=watch.Elapsed.TotalMilliseconds;
                                    streamed=s;
                                },scope.Token);
                            } catch(Problem ex) {error=ex.GetType().Name;}
                        }
                        watch.Stop();
                        if(fake.calls!=0) throw new InvalidDataException("Unexpected provider call");
                        log.WriteLine(json.Serialize(new {id=input.Id,engine=o.Local.Active,source=input.Source,
                            answer=answer,raw=streamed,model_outputs=originals,prompts=prompts,first_ms=first,
                            ms=watch.Elapsed.TotalMilliseconds,error=error,review=Language.Review(input.Source,answer),
                            utc=DateTime.UtcNow.ToString("o")}));
                    }
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
            Check(fake.calls==0 && File.ReadAllLines(output).Length==48,"offline records include retries and failures");
        }

        sealed class EchoStream : Fake {
            internal string first,second;
            protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage msg,CancellationToken stop) {
                string text=calls==0?first:second;
                var data=new StringBuilder();
                var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                foreach(char symbol in text)
                    data.Append("data: ").Append(json.Serialize(new {choices=new[]{new {delta=new {content=symbol.ToString()}}}})).Append("\n");
                body=data.Append("data: [DONE]\n").ToString();
                return base.SendAsync(msg,stop);
            }
        }
        static async Task TemplateEchoChecks() {
            const string original="第8项检查的结果没有发生变化。";
            const string valid="The result of check 8 did not change.";
            const string list="numbers, units, statistical symbols, and abbreviations";
            int filtered=0;
            foreach(string opening in new[]{"Preserve ","Retain ","Accurately retaining ","Please keep ",
                "Maintain ","Carefully preserve ","Please accurately preserve ","Keeping "})
                foreach(string end in new[]{".","; preserve the meaning.\n\n"+valid,", distinguishing mean and median — "+valid}) {
                    string echo=opening+list+end;
                    for(int pos=1;pos<=echo.Length;pos++) {
                        string partial=echo.Substring(0,pos);
                        if(!HyTranslation.Echo(original,partial,true)) throw new Exception("Displayed tentative instruction: "+partial);
                    }
                    if(!HyTranslation.Echo(original,echo)) throw new Exception("Final reply includes its own prompt");
                    filtered++;
                }
            Check(filtered==24,"withhold leaked English instructions during streaming, even if merged into a sentence");
            string signature="Preserve "+list+".";
            Check(!HyTranslation.Echo("请保留数字、单位、统计符号和所有缩写。",signature) &&
                !HyTranslation.Echo("正文中的统计符号和缩写应该保留。",signature) &&
                !HyTranslation.Echo("将下面一段文字翻译成英语。","Translate the following text into English.") &&
                !HyTranslation.Echo("只给出译文。","Return the translation only.") &&
                !HyTranslation.Echo("没有差异。","There is no statistical significance.") &&
                !HyTranslation.Echo(original,"Preserve the existing units and symbols.") &&
                !HyTranslation.Echo(original,"Keep numbers and units together.") &&
                !HyTranslation.Echo(original,"Please check the units.",true),
                "do not mistake real translation guidance or statistical significance for preambles");
            var options=new Options {Direction=2};
            options.Local.Tier=Tier.Balanced;
            var plan=Language.Prepare(options,original,TranslationMode.Auto);
            plan.Terms["检查"]="check";
            plan.Personal.Add("检查");
            plan.Terms["其他"]="unrelated";
            plan.Personal.Add("其他");
            plan.Terms["发生"]="happen";
            var frames=new List<string>();
            foreach(string initial in new[]{signature,"Accurately retaining "+list+", distinguishing the mean — extra text."}) {
                frames.Clear();
                var wire=new EchoStream{first=initial,second=valid};
                using(var client=new System.Net.Http.HttpClient(wire) {BaseAddress=new Uri("http://127.0.0.1/")}) {
                    string reply=await HyTranslation.Translate(client,options,plan,original,frames.Add,CancellationToken.None);
                    var messages=(System.Collections.IList)wire.request["messages"];
                    var info=(Dictionary<string,object>)messages[0];
                    string prompt=(string)info["content"];
                    Check(wire.calls==2 && !wire.hasAuthorization && Convert.ToDouble(wire.request["temperature"])==0 &&
                        prompt.Contains("检查 翻译成 check") && !prompt.Contains("unrelated") && !prompt.Contains("happen") &&
                        prompt.EndsWith(original,StringComparison.Ordinal) && !prompt.Contains("统计符号") &&
                        reply==valid && frames.Last()==valid && frames.All(x=>valid.StartsWith(x,StringComparison.Ordinal)),
                        "one simple local retry after a translated instruction keeps matching private terms and streams only the new text");
                }
            }
            frames.Clear();
            var both=new EchoStream {first=signature,second=signature};
            bool blocked=false;
            using(var client=new System.Net.Http.HttpClient(both) {BaseAddress=new Uri("http://127.0.0.1/")}) {
                try {await HyTranslation.Translate(client,options,plan,original,frames.Add,CancellationToken.None);}
                catch(Problem) {blocked=true;}
                Check(both.calls==2 && blocked && frames.Count==0,"no infinite retry or bogus result after two leaked instructions");
            }
            foreach(string answer in new[]{"Keep","Please","Keep numbers","Please keep numbers, units","Accurately compiled."}) {
                frames.Clear();
                var ok=new EchoStream {first=answer,second="unexpected"};
                using(var client=new System.Net.Http.HttpClient(ok) {BaseAddress=new Uri("http://127.0.0.1/")}) {
                    string reply=await HyTranslation.Translate(client,options,plan,original,frames.Add,CancellationToken.None);
                    Check(ok.calls==1 && answer==reply && frames.Last()==answer,"release a short or incomplete ordinary prefix at end of stream");
                }
            }
        }

        static void SpecialtyChecks() {
            const string reading="A dermatologist met a dentist outside the waiting room.";
            const string both="The report went to both ophthalmology departments.";
            const string clinic="The team requested records from the Department of Nephrology.";
            const string academic="The college sent invitations to both statistics departments.";
            var o=new Options {Direction=1};
            o.Local.Tier=Tier.Fast;
            Func<string,Dictionary<string,string>> terms=s=>Lexicon.Terms(o,s,1).ToDictionary(t=>t.Key,t=>t.Value);
            var title=terms(reading);
            Check(title["A dermatologist"]=="一名皮肤科医生" && title["a dentist"]=="一名牙医" &&
                title["the waiting room"]=="候诊室" && terms(clinic)["records from the Department of Nephrology"]=="来自肾内科的记录",
                "use typed clinical terms for professional titles, waiting areas and records");
            Check(terms(both)["both ophthalmology departments"]=="两个眼科" &&
                !terms("Both ophthalmology departments and primary care staff were invited.").ContainsKey("Both ophthalmology departments") &&
                !terms(academic).ContainsKey("both statistics departments"),"quantified department and coordinated noun controls");
            foreach(string sentence in new[]{"Students received a handbook at admission.",
                "The nurse sat in the waiting room at the train station.",
                "A dentist left early. The waiting room is near the platform.",
                "An internist arrived. Leave the book in the waiting room.",
                "The battery was hot on discharge.",
                "A novelist met an artist near the waiting room."})
                Check(!terms(sentence).Values.Any(t=>t=="入院时" || t=="候诊室" || t=="出院时"),
                    "do not introduce a medical meaning in unrelated clauses");
            Check(terms("The outpatient nurse explained the form on discharge.")["on discharge"]=="出院时",
                "hospital context distinguishes discharge from an electrical event");
            Check(terms("We sent a note to eight neurosurgeons.")["eight neurosurgeons"]=="八名神经外科医生" &&
                terms("Another letter went to 24 geriatricians.")["24 geriatricians"]=="24名老年医学科医生" &&
                terms("The letter named 18 cardiology departments.")["18 cardiology departments"]=="18个心血管内科",
                "recognize nested counts, specialist suffixes, full titles and clinical units");
            foreach(string control in new[]{"1.2 dermatologists","3,456 dermatologists","2021-2023 dermatologists",
                "two scientists","one economist","each waiting room","A specialist in an unrelated field"})
                Check(!terms(control).Keys.Any(k=>k.Contains(" ") && (k.Contains("dermatologist") || k.Contains("scientist") ||
                    k.Contains("economist") || k.Contains("specialist"))),"keep boundaries on unrelated counts, decimals and dates");
            Check(Lexicon.Find(o,"stomatologist").Primary.Contains("口腔科医生") &&
                Lexicon.Find(o,"stomatological departments").Primary.Contains("口腔科") &&
                Lexicon.Find(o,"Shapiro-Wilk test").Primary.Contains("Shapiro-Wilk 检验") &&
                Lexicon.Find(o,"Mann-Whitney U test").Primary.Contains("Mann-Whitney U 检验"),
                "professional cards and plural phrases use the shared dictionary");
            foreach(var tier in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                o.Local.Tier=tier;
                var phrases=terms("Our cardiologist reported a Shapiro-Wilk test.");
                Check(phrases["cardiologist"]=="心血管内科医生" && phrases["Shapiro-Wilk test"]=="Shapiro-Wilk 检验",
                    "all tiers use relevant specialty and method terms "+tier);
                Check(tier==Tier.Fast || !terms(reading).ContainsKey("A dermatologist"),
                    "do not force native-engine classifiers into a generative prompt "+tier);
            }
            o.Local.Tier=Tier.Fast;
            o.Local.Disabled=new[]{"quick"};
            Check(!terms(reading).ContainsKey("A dermatologist") && !terms(clinic).ContainsKey("records from the Department of Nephrology"),
                "disabling this dictionary also disables its contextual expansions");
            o.Local.Disabled=new string[0];
            Lexicon.Change(new[]{new[]{"dermatologist","皮肤专科医师"},new[]{"Shapiro-Wilk test","夏皮罗检验"}});
            try {
                var custom=terms(reading);
                Check(custom["dermatologist"]=="皮肤专科医师" && !custom.ContainsKey("A dermatologist") &&
                    terms("Report the Shapiro-Wilk test.")["Shapiro-Wilk test"]=="夏皮罗检验",
                    "personal wording wins inside longer specialist names");
            } finally {
                Lexicon.Change(new[]{new[]{"dermatologist",""},new[]{"Shapiro-Wilk test",""}});
            }
        }
    }
}
