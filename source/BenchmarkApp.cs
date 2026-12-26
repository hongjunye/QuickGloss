using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace QuickGloss {
    internal static partial class Tests {
        // Exercise the lookup and paragraph preparation paths without creating
        // a translator. All preferences and terms live in a disposable profile.
        static void WordFormProbes(string root) {
            string profile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"form-tests",Guid.NewGuid().ToString("N"));
            Catalog.Data=profile;
            Check(!Directory.Exists(profile) && !Catalog.Items["extra"].Installed,"isolated word form profile");
            var json=new JavaScriptSerializer();
            var lines=File.ReadAllLines(Path.Combine(root,"..","..","WordForms.tsv"),Encoding.UTF8)
                .Skip(1).Select(s=>s.Split('\t')).ToArray();
            Check(lines.Length==170 && lines.All(a=>a.Length==4) && lines.Select(a=>a[0]).Distinct().Count()==lines.Length,
                  "frozen form and protected identifier inputs");
            string path=Path.Combine(root,"words-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".jsonl");
            Console.WriteLine("Word form record "+Path.GetFileName(path));
            var opt=new Options();
            var quick=new Options();
            quick.Local.Disabled=Lexicon.DefaultOrder.Where(x=>x!="quick").ToArray();
            var tests=new[]{opt,quick};
            foreach(var options in tests) Check(Lexicon.Find(options,"affinity").Primary.Contains("亲和力"),"pack index ready");
            bool changed=false;
            using(var log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false))) {
                foreach(var r in lines) {
                    string id=r[0],kind=r[1],input=r[2],lemma=r[3];
                    bool personal=kind=="irregular" || kind=="verbs";
                    if(personal && !changed) {
                        Lexicon.Change(lines.Where(a=>a[1]=="irregular" || a[1]=="verbs")
                            .Select(a=>new[]{a[3],"自定义"+a[3].Replace(" ","_")}).GroupBy(a=>a[0]).Select(g=>g.First()).ToArray());
                        changed=true;
                    }
                    if(personal!=changed)throw new InvalidDataException("Unexpected input order");
                    var o=kind=="quick"?quick:opt;
                    var sw=Stopwatch.StartNew();
                    var result=Lexicon.Find(o,input);
                    sw.Stop();
                    string answer=result==null?"":result.Primary;
                    var reference=Lexicon.Find(o,lemma);
                    string expected=reference==null?"":reference.Primary;
                    if(kind!="restricted" && expected.Length==0)throw new InvalidDataException("Missing reference "+id);
                    if(personal && !expected.StartsWith("自定义"))throw new InvalidDataException("Missing test term "+id);
                    var routed=new List<string>();
                    var injected=new List<string>();
                    foreach(var tier in Catalog.Tiers) {
                        o.Local.Tier=tier;
                        var word=Language.Prepare(o,input,TranslationMode.Auto);
                        routed.Add(word.Hit??"");
                        if(personal || kind=="quick") {
                            var passage=Language.Prepare(o,"We reviewed "+input+" in this paper.",TranslationMode.Auto);
                            string value;
                            injected.Add(passage.Terms.TryGetValue(input,out value)?value:"");
                        }
                    }
                    o.Local.Tier=Tier.Fast;
                    log.WriteLine(json.Serialize(new {id=id,group=kind,input=input,lemma=lemma,
                        word=result==null?"":result.Word,answer=answer,expected=expected,local=routed,terms=injected,ms=sw.Elapsed.TotalMilliseconds}));
                }
            }
            Check(changed && File.ReadAllLines(path).Length==170,"word and phrase routes for all three tiers recorded");
            Lexicon.Close();
        }
        static async Task SwitchFast(string root) {
            var fake=new Fake();
            var o=new Options();
            o.Local.Disabled=new[]{"user","extra"};
            var client=new TranslationClient(fake);
            var active=typeof(LocalEngine).GetField("worker",BindingFlags.Static|BindingFlags.NonPublic);
            var idle=typeof(LocalEngine).GetField("standby",BindingFlags.Static|BindingFlags.NonPublic);
            var json=new JavaScriptSerializer();
            string[] inputs={"The median observation time was 16 months.","中位观察时间为16个月。"};
            var expected=new string[2];
            var path=Path.Combine(root,"switch-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".jsonl");
            Console.WriteLine("Switch test "+Path.GetFileName(path));
            using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2)))
            using(var log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false))) {
                try {
                    foreach(bool disable in new[]{true,false}) {
                        LocalEngine.Release();
                        LocalEngine.DisableStandby=disable;
                        var ids=new int[2];
                        var times=new List<double>();
                        long peak=0;
                        int reused=0;
                        for(int n=0;n<16;n++) {
                            int i=n%2;
                            o.Direction=1+i;
                            var sw=Stopwatch.StartNew();
                            string answer=await client.Translate(o,inputs[i],delegate{},timeout.Token);
                            sw.Stop();
                            var proc=(Process)active.GetValue(null);
                            var spare=(Process)idle.GetValue(null);
                            proc.Refresh();
                            long resident=proc.WorkingSet64;
                            if(spare!=null) {spare.Refresh();resident+=spare.WorkingSet64;}
                            peak=Math.Max(peak,resident);
                            if(n>=2) {
                                times.Add(sw.Elapsed.TotalMilliseconds);
                                if(spare!=null && ids[i]==proc.Id) reused++;
                            }
                            ids[i]=proc.Id;
                            if(expected[i]==null) expected[i]=answer;
                            if(String.IsNullOrWhiteSpace(answer) || answer!=expected[i] || !answer.Contains("16")) throw new Exception("direction changed output");
                            log.WriteLine(json.Serialize(new {source=inputs[i],answer=answer,enabled=!disable,seq=n,
                                ms=sw.Elapsed.TotalMilliseconds,bytes=resident,workers=spare==null?1:2}));
                        }
                        times.Sort();
                        Console.WriteLine("standby={0} median={1:f2}ms peak={2} reused={3}",!disable,(times[6]+times[7])/2,peak,reused);
                        if(disable) Check(idle.GetValue(null)==null,"low-memory path keeps one worker");
                        else if(idle.GetValue(null)!=null) {
                            Check(reused>0,"opposite direction returns to a live process");
                            using(var observer=Process.GetProcessById(ids[0])) {
                                var wait=Stopwatch.StartNew();
                                Check(observer.WaitForExit(19000) && !((Process)active.GetValue(null)).HasExited,"standby released and active direction survives");
                                Console.WriteLine("Spare ended after {0}ms",wait.ElapsedMilliseconds);
                            }
                            string next=await client.Translate(o,inputs[1],delegate{},timeout.Token);
                            Check(next==expected[1] && ((Process)active.GetValue(null)).Id==ids[1],"active worker retains its direction");
                            o.Direction=1;
                            next=await client.Translate(o,inputs[0],delegate{},timeout.Token);
                            Check(next==expected[0],"expired worker restarted lazily");
                        }
                    }
                    Check(fake.calls==0,"alternating offline outputs stable without cloud traffic");
                } finally {LocalEngine.DisableStandby=false;LocalEngine.Release();Lexicon.Close();}
                Check(idle.GetValue(null)==null && active.GetValue(null)==null,"release forgets both workers");
            }
        }
        static async Task BreakControls(string root) {
            Catalog.Data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"line-break-test");
            var reader=new Options {ReadingText=true,Direction=1};
            reader.Local.Disabled=new[]{"user","extra"};
            try {
                Func<string,string> join=t=>Lexicon.JoinWrappedWords(reader,t);
                Check(join("Clini- cal observa- tions and statis- tical anal- ysis.")=="Clinical observations and statistical analysis.",
                    "merge verified gaps before translation");
                Check(join("Open- source, data- driven and long- term research.")=="Open-source, data-driven and long-term research.",
                    "preserve genuine hyphenated forms");
                foreach(string control in new[]{"Short- and long-term rates","pre- or post-treatment","T- cell","RNA- binding","IL- 6",
                    "p- value","HDL- cholesterol","CD4- positive","less- than","x- 100","3- 5","qzxt- fblm","AB- CD",
                    "signal - detector","control– group","abc@clin- ical.org","10.3333/clin- ical","a{v3}b","x_1- signal","anti- IgG"})
                    Check(join(control)==control,"retain source boundaries "+control);
                var popup=new Options();
                Check(Lexicon.JoinWrappedWords(popup,"clini- cal")== "clini- cal","ordinary selections keep literal source");
                var allOff=new Options{ReadingText=true};
                allOff.Local.Disabled=Lexicon.DefaultOrder.ToArray();
                Check(Lexicon.JoinWrappedWords(allOff,"clini- cal")== "clini- cal","disabled dictionary is never consulted for repairs");
                var terms=new[]{new[]{"quixom- betic","个人保留"},new[]{"quixombetic","个人合并"},
                    new[]{"praxov- al","个人原样"},new[]{"modi- fied source","自定义短语"}};
                var personal=new Options{ReadingText=true,Direction=1};
                try {
                    Lexicon.Change(terms);
                    Check(Lexicon.JoinWrappedWords(personal,"quixom- betic")=="quixom- betic" &&
                        Language.Prepare(personal,"praxov- al",TranslationMode.Auto).Hit=="个人原样" &&
                        Lexicon.JoinWrappedWords(personal,"The modi- fied source is here.")=="The modi- fied source is here.",
                        "verbatim personal spellings outrank restoration");
                    Lexicon.Change(new[]{new[]{"quixom- betic",""}});
                    Check(Language.Prepare(personal,"quixom- betic",TranslationMode.Auto).Hit=="个人合并",
                        "custom merged spelling resolved without inference");
                } finally { Lexicon.Change(terms.Select(t=>new[]{t[0],""})); }
                var fake=new Fake();
                var api=new TranslationClient(fake);
                var cloud=new Options{ReadingText=true,Direction=1,Key="sk-test_local_000000000",Model="gpt-5.4-mini"};
                cloud.Local.Tier=Tier.Cloud;
                cloud.Local.Disabled=new[]{"user","extra"};
                // Both spellings exist in this dictionary, including the
                // uncommon commit-tee. Do not erase a potentially meaningful dash.
                Check(join("commit- tee")=="commit-tee" && join("re- sign")=="re-sign" && join("re- lease")=="re-lease",
                    "ambiguous dictionary spellings retain the hyphen");
                Check(join("year- old")== "year-old" && join("month- old")== "month-old" && join("week- old")== "week-old",
                    "age units keep a boundary before old");
                string sentence="The com- mittee reviewed the obser- vations.";
                await api.Translate(cloud,sentence,delegate{},CancellationToken.None);
                Check(fake.calls==1 && (string)fake.request["input"]=="The committee reviewed the observations.",
                    "one mock request with normalized prose and no external spelling service");
                foreach(var tier in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                    cloud.Local.Tier=tier;
                    var answer=await api.Translate(cloud,"affin- ity",delegate{},CancellationToken.None);
                    Check(answer.Contains("亲和力") && fake.calls==1,"restored dictionary hit for "+tier);
                }
                foreach(var item in new[]{
                    new[]{"flores","eng_Latn.devtest","612e9fbe87997617c0fa8fa8929654a4f49b728d96738112c2b86ef6a1d78d88"},
                    new[]{"biowmt","en.txt","2ac11deefa3151c6caa5b865d93907fd3d8672e857c36cd934b19b90c7ebfc40"},
                    new[]{"prose","",""},
                    new[]{"flores","eng_Latn.dev","51a25f527fd81f428b6933d85a2f5e5544af92aa82042c7fbf0c4120327fba0a"}
                }) {
                    string[] raw;
                    if(item[0]=="prose") {
                        var fixedInputs=File.ReadAllLines(Path.Combine(root,"..","..","JournalStudies.tsv"),Encoding.UTF8)
                            .Skip(1).Select(s=>s.Split('\t')).Select(s=>new[]{Path.Combine(root,"journals",s[0]+".txt"),s[5]})
                            .Concat(new[]{
                                new[]{Path.Combine(root,"mmwr","mm7406a1.txt"),"8f3b9f8675670f4ec6a54b85eedca27b12826b4e61b0c395dc7ec59268dbb31b"},
                                new[]{Path.Combine(root,"mmwr","mm7406a2.txt"),"ff0d1b7bae2224fb050b12dfce13a770a788d1e9253caefbe050fe9eaf30c194"}
                            }).ToArray();
                        Check(fixedInputs.Length==8 && fixedInputs.All(row=>BabelRuntime.Digest(row[0])==row[1]),"fixed supplementary medical prose");
                        raw=fixedInputs.Select(row=>File.ReadAllText(row[0],Encoding.UTF8)).ToArray();
                    } else {
                        string path=Path.Combine(root,item[0],item[1]);
                        Check(BabelRuntime.Digest(path)==item[2],"fixed English inputs "+item[1]);
                        raw=File.ReadAllLines(path,Encoding.UTF8);
                    }
                    int unchanged=raw.Count(t=>join(t)==t);
                    string body=String.Join("\n",raw);
                    var positive=Regex.Matches(body,@"(?<![\w\-])[a-z]{7,26}(?![\w\-])").Cast<Match>()
                        .Select(m=>m.Value).Distinct().OrderBy(w=>w,StringComparer.Ordinal).ToArray();
                    var negative=Regex.Matches(body,@"(?<![\w\-])[a-z]{2,32}-[a-z]{2,32}(?![\w\-])").Cast<Match>()
                        .Select(m=>m.Value).Distinct().OrderBy(w=>w,StringComparer.Ordinal).ToArray();
                    var clock=Stopwatch.StartNew();
                    int joined=0,changed=0,removed=0,closed=0;
                    for(int i=0;i<positive.Length;i++) {
                        string w=positive[i],test=w.Insert(2+i%(w.Length-3),"- "),answer=join(test);
                        if(answer==w)joined++;
                        else if(answer!=test)changed++;
                    }
                    foreach(var w in negative) {
                        var test=w.Replace("-","- ");
                        string answer=join(test);
                        if(answer==w)closed++;
                        if(!answer.Contains("-"))removed++;
                    }
                    Console.WriteLine("BREAK dataset={0} raw={1} stable={2} words={3} joined={4} dashed={5} compounds={6} closed={7} removed={8} ms={9}",
                        item[1]=="eng_Latn.dev"?"dev":item[0],raw.Length,unchanged,positive.Length,joined,changed,negative.Length,closed,removed,clock.ElapsedMilliseconds);
                    Check(positive.Length>=50 && negative.Length>=5 && joined>0 && unchanged==raw.Length,"unmodified lines unchanged "+(item[1]=="eng_Latn.dev"?"dev":item[0]));
                    Check(removed==0,"retain compound hyphens in "+(item[1]=="eng_Latn.dev"?"dev":item[0]));
                }
            } finally {Lexicon.Close();}
        }
        // Use the same fragment adapter as the PDF subprocess. Keep the scoring
        // rules outside the model's context, and record every retry, even a
        // discarded first response. The output file is append-only for this run.
        static async Task Fragments(string project,string root,string measureTest=null) {
            var fake=new Fake();
            var client=new TranslationClient(fake);
            var json=new JavaScriptSerializer();
            var utf=new UTF8Encoding(false);
            var path=Path.Combine(root,"fragments-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".jsonl");
            bool measures=measureTest!=null;
            if(measures) {
                string run=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
                if(run==null || !System.Text.RegularExpressions.Regex.IsMatch(run,@"\A[A-Za-z0-9_-]{1,64}\z"))
                    throw new ArgumentException("test directory");
                path=Path.Combine(root,run,measureTest+".jsonl");
            }
            var samples=File.ReadAllLines(Path.Combine(project,"source",measures?"SymbolUnits.tsv":"ReadingFragments.tsv"),Encoding.UTF8)
                .Skip(1).Select(s=>s.Split('\t')).ToArray();
            if(measures)Check(samples.Length==24 && samples.All(s=>s.Length==4 && s[1]=="unseen") &&
                samples.Select(s=>s[0]).Distinct().Count()==24,"24 distinct PDF unit controls");
            else Check(samples.Length==48 && samples.All(s=>s.Length==5) && samples.Select(s=>s[0]).Distinct().Count()==48 &&
                samples.Count(s=>s[1]=="validation")==24,"48 distinct reading fragments with independent controls");
            using(var file=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write),utf))
            using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10))) {
                Console.WriteLine("Record "+Path.GetFileName(path));
                file.AutoFlush=true;
                try {
                    foreach(var tier in new[]{Tier.Fast,Tier.Balanced}) {
                        LocalEngine.Release();
                        var o=new Options {Direction=1,ReadingText=true,Biomedical=true};
                        o.Local.Disabled=new[]{"user","extra"};
                        o.Local.Tier=tier;
                        var pipeline=new DocumentBatch(client){SeparateUnits=measureTest=="scope-measure-split"};
                        foreach(var row in samples) {
                            var calls=new List<object>();var review=new List<string>();
                            o.RecordLocal=(payload,actual)=>calls.Add(new{payload,actual});
                            var item=new DocumentBatch.Item{Direction=1,Biomedical=true};
                            item.Trace=(s,t,flag)=>{if(flag!=null)review.Add(flag);};
                            string answer="",error=null;
                            var sw=Stopwatch.StartNew();
                            try {answer=await pipeline.TranslateText(item,o,row[3],timeout.Token);}
                            catch(Problem e) {error=e.Message;}
                            sw.Stop();
                            var result=new {id=row[0],split=row[1],group=row[2],source=row[3],engine=o.Local.Active,answer=answer,
                                calls=calls.ToArray(),review=review.ToArray(),error=error,ms=sw.Elapsed.TotalMilliseconds,utc=DateTime.UtcNow.ToString("o")};
                            file.WriteLine(json.Serialize(result));
                        }
                        Check(fake.calls==0,"no provider requests for "+o.Local.Active+" fragments");
                    }
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
        }
        static async Task MeasureLocal(string project,string root,string run) {
            var fake=new Fake();
            var client=new TranslationClient(fake);
            var json=new JavaScriptSerializer();
            var options=new Options();
            options.Local.Disabled=new[]{"user","extra"};
            var cases=new[]{"Validation.tsv","Contrast.tsv","Identifiers.tsv","Numbers.tsv","Everyday.tsv","Semantics.tsv","Independent.tsv","Replication.tsv"}.Where(fileName=>run=="accuracy" || run=="evaluate-fast" || run=="evaluate-hy" || (fileName!="Independent.tsv" && fileName!="Replication.tsv")).SelectMany(f=>File.ReadAllLines(Path.Combine(project,"source",f),Encoding.UTF8)
                .Skip(1).Select(row=>row.Split('\t')).Where(fld=>fld.Length>=5)).ToList();
            var passage=File.ReadAllText(Path.Combine(project,"source","Regression537.txt"),Encoding.UTF8).Trim();
            cases.Add(new[]{"fixed","other","537-word substitute",passage,""});
            if(run=="dense-check" || run=="dense-fast" || run.StartsWith("amounts")) {
                cases.Clear();
                foreach(string line in File.ReadAllLines(Path.Combine(project,"source",run.StartsWith("amounts")?"Amounts.tsv":"Dense.tsv"),Encoding.UTF8).Skip(1)) {
                    var fields=line.Split('\t');
                    if(fields.Length!=4 || fields[3].Length==0)throw new InvalidDataException("Incomplete measurement test");
                    cases.Add(new[]{fields[0],fields[1],fields[2],fields[3],""});
                }
            }
            if(run.StartsWith("procedures")) {
                cases.Clear();
                foreach(string line in File.ReadAllLines(Path.Combine(project,"source","Procedures.tsv"),Encoding.UTF8).Skip(1)) {
                    var fields=line.Split('\t');
                    if(fields.Length!=5 || fields[4].Length==0) throw new InvalidDataException("Incomplete term test");
                    cases.Add(new[]{fields[0],fields[1],fields[2],fields[3],""});
                }
                Check(cases.Count==48 && cases.Select(x=>x[0]).Distinct().Count()==48 && cases.Count(x=>x[1]=="validation")==20 &&
                    cases.Count(x=>x[1]=="control")==12,"two medical terminology sets and 12 controls");
            }
            if(run.StartsWith("relations-")) {
                cases.Clear();
                bool fresh=run=="relations-probe" || run=="relations-check";
                bool contexts=fresh && Environment.GetEnvironmentVariable("QG_CONTEXT_SET")=="fields";
                bool units=fresh && Environment.GetEnvironmentVariable("QG_CONTEXT_SET")=="subjects";
                bool senses=fresh && Environment.GetEnvironmentVariable("QG_CONTEXT_SET")=="senses";
                bool verification=fresh && Environment.GetEnvironmentVariable("QG_CONTEXT_SET")=="freshsenses";
                string path=senses?"ContextCases.tsv":verification?"ContextTransfer.tsv":units?"SubjectCases.tsv":contexts?"FieldSenses.tsv":fresh?"StatTransfer.tsv":"StatRelations.tsv";
                foreach(string line in File.ReadAllLines(Path.Combine(project,"source",path),Encoding.UTF8).Skip(1)) {
                    var r=line.Split('\t');
                    if(r.Length!=5 || r[3].Length==0 || r[4].Length==0)throw new InvalidDataException("Statistical case");
                    // Keep criteria and group metadata out of the request.
                    if(run=="relations-dev" && r[1]!="development") continue;
                    cases.Add(new[]{r[0],r[1],r[2],r[3],""});
                }
                Check(cases.Count==(units?32:(contexts||senses||verification)?64:fresh?80:run=="relations-dev"?48:96) && cases.Select(x=>x[0]).Distinct().Count()==cases.Count,
                    "fixed statistics, inference and nontechnical cases");
            }
            if(run=="punctuation") {
                cases.Clear();
                string set=Environment.GetEnvironmentVariable("QG_FORMAT_SET");
                bool fresh=set=="independent",mixed=set=="labels",notes=set=="references",later=set=="crossnotes";
                bool diagnoses=set=="diagnoses"||set=="diagnoses2"||set=="diagnoses3"||set=="diagnoses4";
                bool files=set=="filenames"||set=="attachments";
                string testFile=files?(set=="filenames"?"FileLabels.tsv":"FileAttachments.tsv"):set=="diagnoses4"?"DiagnosisIndependent.tsv":set=="diagnoses3"?"DiagnosisChecks.tsv":diagnoses?(set=="diagnoses"?"DiagnosisCases.tsv":"DiagnosisTransfer.tsv"):notes?"InlineNotes.tsv":later?"InlineTransfer.tsv":mixed?"MixedLabels.tsv":fresh?"FormatTransfer.tsv":"Punctuation.tsv";
                foreach(string line in File.ReadAllLines(Path.Combine(project,"source",testFile),Encoding.UTF8).Skip(1)) {
                    var fields=line.Split('\t');
                    if(fields.Length!=(mixed||notes||later||diagnoses||files?5:4) || fields[1]!="format")throw new InvalidDataException("Punctuation inputs");
                    // Expected tokens and direction are excluded from the request.
                    cases.Add(new[]{fields[0],fields[1],fields[2],fields[3],""});
                }
                Check(cases.Count==(fresh||mixed||notes||later||diagnoses||files?48:60) && cases.Select(c=>c[0]).Distinct().Count()==cases.Count,"spacing stress and controls");
            }
            if(run=="logicpairs") {
                cases.Clear();
                // The criterion lives in a fifth column and is never passed
                // into the translation path. Restrict these tests to plain
                // source selections, separate from the tuning benchmarks.
                foreach(string line in File.ReadAllLines(Path.Combine(project,"source","LogicPairs.tsv"),Encoding.UTF8).Skip(1)) {
                    var fields=line.Split('\t');
                    if(fields.Length!=5 || fields[1]!="paired" || fields[4].Length==0)throw new InvalidDataException("Incomplete logic pair");
                    cases.Add(new[]{fields[0],fields[1],fields[2],fields[3],""});
                }
                Check(cases.Count==30 && cases.Select(x=>x[0]).Distinct().Count()==30,"15 pairs with different logical relations");
            }
            if(run=="journals") {
                cases.Clear();
                cases.Add(new[]{"warm","other","warmup","The committee read both reports and discussed the results.",""});
                foreach(string line in File.ReadAllLines(Path.Combine(project,"source","JournalStudies.tsv"),Encoding.UTF8).Skip(1)) {
                    var key=line.Split('\t');
                    if(key.Length!=10 || !System.Text.RegularExpressions.Regex.IsMatch(key[0],@"^\d{8}$"))
                        throw new InvalidDataException("Journal manifest");
                    string path=Path.Combine(root,"journals",key[0]+".txt");
                    var text=File.ReadAllText(path,Encoding.UTF8);
                    Check(BabelRuntime.Digest(path)==key[5] && text.Split(' ').Length==Int32.Parse(key[4]),"frozen abstract "+key[0]);
                    // Reference criteria are explicitly excluded from the request.
                    cases.Add(new[]{key[0],"independent",key[1],text,""});
                }
                Check(cases.Count==7 && cases.Select(row=>row[0]).Distinct().Count()==7,"six distinct full abstracts and one warmup");
            }
            if(run.StartsWith("clinical")) {
                cases.Clear();
                cases.Add(new[]{"warm","other","warmup","The committee read both reports and discussed the results.",""});
                foreach(var pair in new[]{
                    new[]{"mm7406a1","8f3b9f8675670f4ec6a54b85eedca27b12826b4e61b0c395dc7ec59268dbb31b"},
                    new[]{"mm7406a2","ff0d1b7bae2224fb050b12dfce13a770a788d1e9253caefbe050fe9eaf30c194"}}) {
                    string path=Path.Combine(root,"mmwr",pair[0]+".txt");
                    var fixedText=File.ReadAllText(path,Encoding.UTF8);
                    Check(BabelRuntime.Digest(path)==pair[1] && System.Text.RegularExpressions.Regex.Split(fixedText,@"\s+").Length==537,
                        "unaltered CDC MMWR public passage "+pair[0]);
                    cases.Add(new[]{pair[0],"independent","clinical",fixedText,""});
                }
            }
            if(run=="replay537") {
                string name=Environment.GetEnvironmentVariable("QG_REPLAY_NAME")??"";
                int cycles;
                if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"\Areplay537-[A-Za-z0-9_\-]{1,40}\z") ||
                    !Int32.TryParse(Environment.GetEnvironmentVariable("QG_REPLAY_COUNT"),out cycles) || cycles<1 || cycles>7)
                    throw new InvalidDataException("Start fixed-sample tests with Replay537.py");
                root=Path.Combine(root,name);
                string path=Path.Combine(root,"input.txt");
                string sample=File.ReadAllText(path,new UTF8Encoding(false,true));
                Check(BabelRuntime.Digest(path)==Environment.GetEnvironmentVariable("QG_REPLAY_SHA") &&
                      System.Text.RegularExpressions.Regex.Split(sample,@"\s+").Length==537 && sample.Length<=30000,
                      "verified fixed passage and 537 whitespace-delimited words");
                cases.Clear();
                cases.Add(new[]{"warm","other","warmup","The committee read both reports and discussed the results.",""});
                for(int i=1;i<=cycles;++i) cases.Add(new[]{"sample-"+i,"other","fixed",sample,""});
            }
            bool papersFast=(run=="journals" || run=="clinical") && Environment.GetEnvironmentVariable("QG_PAPERS_FAST")=="1";
            string recordPrefix=run=="journals" && Environment.GetEnvironmentVariable("QG_JOURNALS_REPLAY")=="1"?"journals-checked":run;
            if(run=="clinical" || run=="journals") {
                // An opt-in replay always gets a distinct diagnostic file.
                // Never change or overwrite a previously reviewed data set.
                string label=Environment.GetEnvironmentVariable("QG_REPLAY_CASES");
                if(papersFast && String.IsNullOrEmpty(label)) throw new InvalidDataException("Use a separate replay label");
                if(!String.IsNullOrEmpty(label)) {
                    if(!System.Text.RegularExpressions.Regex.IsMatch(label,@"\A[a-zA-Z0-9_-]{1,32}\z"))
                        throw new InvalidDataException("Invalid replay label");
                    recordPrefix+="-"+label;
                    Console.WriteLine("Record "+recordPrefix+".jsonl");
                }
            }
            if(run.StartsWith("relations-") || run=="punctuation") {
                recordPrefix+="-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                Console.WriteLine("Record "+recordPrefix+".jsonl");
            }
            string file=Path.Combine(root,recordPrefix+".jsonl");
            if((run.StartsWith("clinical") || run.StartsWith("procedures") || run=="logicpairs" || run=="journals") && File.Exists(file))throw new IOException("Archive the previous comparison before a rerun.");
            var utf=new UTF8Encoding(false);
            using(var host=Process.GetCurrentProcess())
            using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(22))) {
                var stop=timeout.Token;
                var wi=typeof(LocalEngine).GetField("worker",BindingFlags.Static|BindingFlags.NonPublic);
                try {
                    if(run=="replay537" || run=="punctuation" || run.StartsWith("relations-") || run.StartsWith("clinical") || run.StartsWith("procedures") || run=="logicpairs" || run=="journals") {using(File.Open(file,FileMode.CreateNew,FileAccess.Write)) {}}
                else File.WriteAllText(file,"",utf);
                    var names=new[]{"affinity","antibodies","cells","protein","studies","human","viral","drug","blood","matrix","kinase","antigen","drug discovery","hazard ratio","B cells","inflammation","vaccine","gene","binding affinity","tissue"};
                    var watch=Stopwatch.StartNew();
                    var a=Lexicon.Find(options,names[0]);
                    double firstLookup=watch.Elapsed.TotalMilliseconds;
                    var series=new List<double>();
                    var counts=new int[names.Length];
                    for(int i=0;i<1000;i++) {
                        watch.Restart();
                        if(Lexicon.Find(options,names[i%names.Length])!=null) {
                            series.Add(watch.Elapsed.TotalMilliseconds);
                            counts[i%names.Length]++;
                        }
                    }
                    Check(a!=null && wi.GetValue(null)==null && fake.calls==0,"word lookups without local or online engine");
                    File.WriteAllText(Path.Combine(root,recordPrefix+"-lookup.json"),json.Serialize(new {first_ms=firstLookup,samples=series.Count,attempts=1000,word_count=names.Length,entries=names.Select((s,i)=>new {word=s,hits=counts[i]}).ToArray(),ms=series.ToArray()}),utf);
                    Console.WriteLine("lookup {0:f2}ms cold, {1} hits",firstLookup,series.Count);
                    foreach(Tier tier in papersFast || run=="punctuation" || run=="amounts-fast" || run=="dense-fast" || run=="clinical-fast" || run=="fastbaseline" || run=="fastcheck" || run=="evaluate-fast"?new[]{Tier.Fast}:(run=="clinical-hy" || run=="hycheck" || run=="evaluate-hy")?new[]{Tier.Balanced}:new[]{Tier.Fast,Tier.Balanced}) {
                        LocalEngine.Release(); options.Local.Tier=tier;
                        if(tier==Tier.Balanced) Check(Catalog.Ready("hy3"),"benchmark model installed");
                        bool cold=true;
                        foreach(var row in cases) {
                            string text=row[3],answer="",raw="",failure=null;
                            var parts=Passage.Parts(text).ToArray();
                            double first=-1;
                            var prompts=new List<object>();var captures=new List<string>();
                            options.RecordLocal=(payload,actual)=>{prompts.Add(payload);captures.Add(actual);};
                            var output=new List<string>();
                            var unedited=new List<string>();
                            watch.Restart();
                            foreach(var s in parts) {
                                raw="";
                                try {
                                    var result=await client.Translate(options,s,x=>{if(first<0 && x.Length!=0) first=watch.Elapsed.TotalMilliseconds;raw=x;},stop);
                                    output.Add(result);unedited.Add(raw.Length==0?result:raw);
                                } catch(Problem ex) {
                                    // Preserve an unusable raw response in format trials.
                                    // Do not treat an empty response as a valid translation.
                                    if(run!="punctuation" || ex.GetType().Name!="EmptyFragment" || captures.Count==0) throw;
                                    stop.ThrowIfCancellationRequested();
                                    failure=ex.GetType().Name;unedited.Add(raw);
                                    break;
                                }
                            }
                            watch.Stop();
                            answer=String.Join("\n",output);
                            var used=(Process)wi.GetValue(null);
                            if(used!=null) used.Refresh();
                            host.Refresh();
                            var plans=parts.Select(s=>Language.Prepare(options,s,options.DefaultMode)).ToArray();
                            var record=new {id=row[0],split=row[1],category=row[2],source=text,required=row[4],forbidden=row.Length>5?row[5]:"",
                                engine=options.Local.Active,mode=options.DefaultMode.ToString(),cpu_threads=tier==Tier.Fast?0:LocalEngine.Threads,
                                ram_cache_mib=0,cold=cold,parts=parts.Length,first_ms=first,ms=watch.Elapsed.TotalMilliseconds,utc=DateTime.UtcNow.ToString("o"),
                                glossary=plans.Select(p=>p.Terms).ToArray(),prompts=prompts.ToArray(),model_outputs=captures.ToArray(),raw=String.Join("\n",unedited),answer=answer,
                                review=failure??Language.Review(text,answer),worker_bytes=used==null?0:used.WorkingSet64,peak_bytes=used==null?0:used.PeakWorkingSet64,app_bytes=host.WorkingSet64};
                            if(run=="punctuation") Console.WriteLine("Direction {0} {1}",row[0],Language.DirectionFor(options.Direction,text));
                            File.AppendAllText(file,json.Serialize(record)+"\n",utf);
                            Console.WriteLine("{0} {1} {2:f1}ms {3}",options.Local.Active,row[0],watch.Elapsed.TotalMilliseconds,record.review??"");
                            if(used!=null) cold=false;
                        }
                    }
                    Check(fake.calls==0,"both local modes isolated from API transport");
                    if(run=="punctuation")
                        Check(File.ReadAllLines(file).Length==cases.Count,"one fast result per punctuation case, including any empty outputs");
                    if(run.StartsWith("relations-"))
                        Check(File.ReadAllLines(file).Length==2*cases.Count,"two outputs per statistical case");
                    if(run=="replay537")
                        Check(File.ReadAllLines(file).Length==2*cases.Count,"both local engines and a separate warm-up per engine");
                    if(run.StartsWith("procedures"))
                        Check(File.ReadAllLines(file).Length==96,"both local engines translated all procedure names and controls");
                    if(run=="logicpairs")
                        Check(File.ReadAllLines(file).Length==60,"two offline answers for each item in each pair");
                    if(papersFast)
                        Check(File.ReadAllLines(file).Length==cases.Count,"one fast result for each public document");
                    else if(run=="journals")
                        Check(File.ReadAllLines(file).Length==14,"two offline engines and six full journal abstracts each");
                    else if(run=="clinical")
                        Check(File.ReadAllLines(file).Length==6,"two engines, one warm-up each and two full public passages each");
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
        }
    }
}
