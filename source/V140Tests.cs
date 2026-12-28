using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    // Test-only partial. Reproduce damaged or moved native output without
    // starting either worker or granting the release program new entry points.
    internal static partial class LocalEngine {
        internal static void InlineChecks(Action<bool,string> check) {
            foreach(string path in new[]{"vol.01.csv","04.tif","store-2.03.tar.gz","X.png","S2.final.v1.03.PDF","data_001.dcm"})
                check(System.Text.RegularExpressions.Regex.Match("Open "+path+".",Language.FileLabel).Value==path,
                    "protect numbered file names as whole units");
            foreach(string text in new[]{"Fig.3", "Fig. 2", "0.912", "0.93 mg", "version 2.1.6",
                "19.7±2.2", "volume.1.pngx", "x.pdf.other", "a.png@host.net","1.2.3","abc.csv-1"})
                check(!System.Text.RegularExpressions.Regex.IsMatch(text,Language.FileLabel),
                    "file suffix must have exact name boundaries");
            check(Language.DirectionFor(0,"请查看 report.v1.2.xlsx 和 image.17.2025.tif")==2,
                "numbered attachments are not English prose");
            var sample=new CompoundName("主要终点","primary study endpoint");
            const string target="The primary study endpoint was unchanged.";
            check(sample.Confirm("The prinary study endpoint was unchanged.",target)==target &&
                sample.Confirm("The primary endpoint was unchanged.",target)==target,
                "restore exactly one supported word inside the matched term");
            check(sample.Confirm("The prinary study endpoint was unchanged. Keep 11/12.",
                target+" Remove 10/12.")==target+" Keep 11/12.","use only the aligned name from a secondary translation");
            check(sample.Confirm("The prinary study endpoint was unchanged.","Primary study endpoint was unchanged.")==target,
                "a leading English article is retained with an otherwise identical ending");
            check(sample.Confirm("The prinary study endpoint was unchanged.","Primary study endpoint was unchanged yesterday.")==null,
                "require entire suffix if the initial article differs");
            foreach(var old in new[]{"The not study endpoint was unchanged.","The BAD study endpoint was unchanged.",
                "The 101 study endpoint was unchanged.","The low study endpoint was unchanged.",
                "The pro:study endpoint was unchanged.","The other study endpoint was unchanged.",
                "The prinary study endpoint had changed.","Our prinary study endpoint was unchanged.",
                "The prinary study endpoints was unchanged.","The non-study endpoint was unchanged.",
                "The prinary endpoint was unchanged.",target})
                check(sample.Confirm(old,target)==null,"ignore unsafe or uncertain term alignment");
            check(sample.Confirm("The prinary study endpoint was unchanged.",target+" "+target)==null,
                "duplicate alternate term is not evidence");
            foreach(var phrase in new[]{"Repeated tissue tissue damage.","Some tables are missing missing.",
                "An earlier observation observation was ignored.","The legend is blue blue blue.",
                "One line per case per case per case.","每个序列都有两组两组两组参数。","译文中点点点点点可能出错。"})
                check(Language.RepeatedWords("这是一个例子。",phrase),"flag a short word or phrase loop");
            foreach(var phrase in new[]{"He had had a busy day.","I said that that was fine.","That is really really good.",
                "It is very very very late.","Planes landed at Pago Pago.","Three three-point shots.",
                "I can can fruit.","A day in Baden-Baden.","That is where where comes from.",
                "一个一个地数。","我想再考虑考虑。","两个队列分别报告了生活质量和生存质量。","该公司表示表示歉意。"})
                check(!Language.RepeatedWords("这是一个例子。",phrase),"leave ordinary repetitions and names intact");
            check(!Language.RepeatedWords("The label reads 'sample sample'.","请注意 sample sample。") &&
                !Language.RepeatedWords("我们要检查检查。","We should check check."),
                "leave repeated source material alone");
            string both=Language.Review("这次共收到17个文件。","We have 70 files files.");
            check(both!=null && both.Contains("数字") && both.Contains("重复词组"),
                "retain number warning alongside a word loop");
            var unbound=new NativeFragment {Text="At this center, mean survival was 20 months.",Plan=new Language()};
            unbound.Plan.Terms["mean survival"]="平均生存期";
            unbound.Originals.AddRange(new[]{"center","mean survival"});
            unbound.Values.AddRange(new[]{"研究中心","平均生存期"});
            check(RestoreUnwrapped(unbound,"该[QG0]的QG1为20个月。")=="该研究中心的平均生存期为20个月。",
                "one bare glossary identifier with all other markers intact");
            foreach(string bad in new[]{"QG0和QG1为20个月。","[QG1]QG1为20个月。","[QG0]QG4为20个月。",
                "[QG0]AQG1为20个月。","[QG0]QG1a为20个月。","[QG0]QG1为21个月。","[QG0]平均生存期QG1为20个月。"})
                check(RestoreUnwrapped(unbound,bad)==null,"do not guess an uncertain slot or altered quantity");
            unbound.Plan.Personal.Add("center");
            check(RestoreUnwrapped(unbound,"[QG0]QG1为20个月。")==null,"literal user definitions do not participate in a fallback");
            check(ChineseSpacing("第二个研究中心参与了三个临床试验。")=="第二个研究中心参与了三项临床试验。",
                "do not count a study center as a study");
            const string link="https://example.org/view/77?q=2";
            const string caption=" (Supplementary Table S4, "+link+").";
            const string source="Measurements were recorded in May"+caption;
            const string bare="数据记录于五月("+link+").";
            const string fixedNote="数据记录于五月（补充表S4，"+link+"）。";
            check(RestoreLinkedNote(source,bare)==fixedNote && RestoreLinkedNote(source,fixedNote)==fixedNote,
                "same URL recovers only the missing linked caption and is idempotent");
            check(RestoreLinkedNote(source,fixedNote+")")==fixedNote,
                "a duplicate final delimiter after a linked URL cannot outlive the source");
            check(RestoreLinkedNote(source+caption,bare)==bare && RestoreLinkedNote(source,bare+bare)==bare+bare &&
                RestoreLinkedNote(source.Replace("77","7"),bare)==bare,"repeated and unrelated URL references unchanged");
            foreach(string other in new[]{"标签 5,","表 S6,","可参阅该网页以了解版本 S4,","研究组 1，","资料（表S4，"}) {
                string original=bare.Replace("(","("+other);
                check(RestoreLinkedNote(source,original)==original,"conflicting or nested annotation remains unchanged");
            }
            var key=new NativeFragment {Text="Longer visits were rare[19, 24]."};
            key.Originals.Add("[19, 24]");key.Values.Add("[19, 24]");
            check(RestoreEndnote(key,"长时间走访很少见。")=="长时间走访很少见[19, 24]。",
                "reusable sentence and exact endnote, preserving spaces and final punctuation");
            check(new[]{"", " [QG1]", "走访很少见[19,24]。", "11次走访。","No translation","访视[QG0]。"}
                .All(t=>RestoreEndnote(key,t)==null),"altered counts, partial slots, duplicate notes and failed translations rejected");
            key.Text="Longer visits [19, 24] were uncommon.";
            check(RestoreEndnote(key,"长时间走访很少见。")==null,"do not relocate a mid-sentence reference");
            key.Text="The expected costs were lower[19, 24].";
            key.Values.Insert(0,"预期成本");key.Originals.Insert(0,"expected costs");
            check(RestoreEndnote(key,"较低。")==null && RestoreEndnote(key,"[QG0]较低。")=="预期成本较低[19, 24]。",
                "a missing term and an omitted endnote are handled differently");
            check(!System.Text.RegularExpressions.Regex.IsMatch("fig.2.pdf or https://example.org/fig.3",figureCall) &&
                System.Text.RegularExpressions.Regex.IsMatch("See Fig. S4a.",figureCall),"file paths excluded from figure abbreviations");
        }
    }
    internal static partial class Tests {
        // Replay frozen source/translation pairs without starting any model.
        // Output contains only row numbers and diagnostics. The test runner
        // retains the actual literature under its private test directory.
        static void ReplayPassages(string root,string name) {
            if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[a-z0-9-]{1,55}\z"))
                throw new ArgumentException("Choose a fresh passage group");
            var folder=Path.Combine(root,"review-"+name);
            int lines=0,flags=0;
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            using(var stream=new FileStream(Path.Combine(folder,"ratings.jsonl"),FileMode.CreateNew,FileAccess.Write))
            using(var output=new StreamWriter(stream,new UTF8Encoding(false))) {
                foreach(string line in File.ReadLines(Path.Combine(folder,"pairs.jsonl"),Encoding.UTF8)) {
                    var pair=json.Deserialize<string[]>(line);
                    if(pair.Length!=2 || pair.Any(String.IsNullOrWhiteSpace)) throw new InvalidDataException("Invalid pair");
                    string reason=ReadingLanguage.ReviewPassage(pair[0],pair[1]);
                    if(reason!=null) flags++;
                    output.WriteLine(json.Serialize(new {index=lines++,reason=reason,repeat=Language.RepeatedWords(pair[0],pair[1])}));
                }
            }
            Console.WriteLine("Passage comparisons {0}, flagged {1}",lines,flags);
            Check(lines>0,"identical input pairs evaluated locally without translation");
        }
        static void ReadingPerf() {
            // Separate process/profile for each run. Build a deterministic
            // mixed-topic article with a heading shared across subjects.
            Catalog.Data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"memory-tests");
            Directory.CreateDirectory(Catalog.Data);
            const int count=320;
            var o=new Options();
            var inputs=Enumerable.Range(0,count).Select(i=>i%8==3?"A short introduction.":
                i%16<8?"Report "+(i+1)+". Participants were followed for 18 months. The difference between the two cohorts was 3.4% (95% CI, 0.2% to 6.6%).":
                "Report "+(i+1)+". The city opened a new library, a quiet place with several rooms and enough seats for 210 people. Visitors can borrow three books at a time.").ToArray();
            var outputs=Enumerable.Range(0,count).Select(i=>i%8==3?(i%16<8?"研究简介。":"简介。"):
                i%16<8?"报告 "+(i+1)+"。参与者接受了 18 个月的随访。两队列之差为 "+(i%16==2?"8.4":"3.4")+"%（95% CI 为 0.2% 至 6.6%）。":
                "报告 "+(i+1)+"。市里新开了图书馆，里面有几间安静的阅览室，能容纳 210 人。访客每次可借三本书。").ToArray();
            Func<System.Collections.Generic.List<Passage>> make=()=>inputs.Select((text,i)=>new Passage(i+1,text,i%8==3)).ToList();
            var list=make();
            var book=new Reading("mixed",list){Identity="mixed-cache-test"};
            for(int i=0;i<count;i++) {
                var profile=o.Select(o.Snapshot());
                profile.Biomedical=TranslationStyle.BiomedicalNeighborhood(list,i);
                list[i].Set(outputs[i],true);
                ReadingMemory.Put(book.Identity,profile,list[i]);
            }
            string[] notes=list.Select(x=>x.ReviewTip).ToArray();
            Check(notes.Count(x=>x!=null)>=count/16,"fixture includes mismatched quantities for review");
            for(int k=0;k<5;k++) {
                var next=make();
                var sw=Stopwatch.StartNew();
                ReadingMemory.Restore(book,next,0,o);
                double load=sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                var front=next.Take(8).Select(v=>v.ReviewTip).ToArray();
                double first=sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                var all=next.Select(v=>v.ReviewTip).ToArray();
                double rest=sw.Elapsed.TotalMilliseconds;
                Check(next.Select(v=>v.Output).SequenceEqual(outputs) && next.All(v=>v.Done),"all cached paragraphs match their context");
                Check(front.SequenceEqual(notes.Take(8)) && all.SequenceEqual(notes),"restored reviews match the generated reviews");
                Console.WriteLine(String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "REOPEN n={0} load={1:F3} visible={2:F3} remaining={3:F3}",count,load,first,rest));
                var row=next[2];
                Check(row.RefreshHint.Contains(notes[2]) && row.RefreshHint.Contains(o.Engine),"numeric review is available through the paragraph hint");
                row.Set();Check(row.ReviewTip==null && !row.Done,"reset drops outdated review");
                row.Set(outputs[2].Replace("8.4%","3.4%"),true);
                Check(row.ReviewTip!=notes[2],"replacing an answer invalidates old review");
            }
        }
        static async Task PatentHeadingProbes() {
            var recorder=new Fake();
            var batch=new DocumentBatch(new TranslationClient(recorder));
            var options=new Options {ReadingText=true,Direction=1,Local=new PreferencesData {Tier=Tier.Cloud},
                Key="sk-test_local_000000000", Model="gpt-5.4-mini"};
            var item=new DocumentBatch.Item {Direction=1,Patent=true};
            string doc=await batch.TranslateText(item,options,"BACKGROUND",CancellationToken.None);
            string topic=await batch.TranslateText(item,options,"RELATED APPLICATIONS",CancellationToken.None);
            string heading=await batch.TranslateText(item,options,"<b2>Brief description of the drawings</b2>",CancellationToken.None);
            Check(doc=="背景技术" && topic=="相关申请" && heading=="<b2>附图简要说明</b2>" && recorder.calls==0,
                "recognized grant headings preserve style markers and avoid API requests");
            item.Patent=false;
            string paper=await batch.TranslateText(item,options,"BACKGROUND",CancellationToken.None);
            Check(paper=="研究背景" && recorder.calls==0,"a research paper cannot reuse patent headings in the same batch");
            Check(ReadingLanguage.PatentHeading("Cross reference to related applications:")=="相关申请的交叉引用：" &&
                  ReadingLanguage.PatentHeading("II. FIELD OF THE INVENTION")=="II. 技术领域" &&
                  ReadingLanguage.PatentHeading("Examples include one battery.")==null &&
                  ReadingLanguage.PatentHeading("Related application settings") == null,
                  "exact patent section names only, including numbering and colon");
            // All fixture identifiers have artificial format-only values.
            string[] codes={
                "US 2020 / 0017823 A1", "US20230419262A1", "U.S. 2022/0185422 A9",
                "US 11,123,456 B2", "US 5 , 111 , 222 A", "EP 2 456 789 B1",
                "WO 2023 / 135790 A1", "WO2021/989765", "CN 108 654 321 A",
                "JP 2007-098765 A", "DE 10 2019 000 123 A1", "CA 2 123 455 C",
                "GB1234987B", "KR 102312222 B1", "CN 199\t903 342 U",
                "WO2027／101010A2", "JP 2017‐001292", "AU 2023135789 B2",
                "US 7 222 333 B1", "FR 2 734 901 A1", "PMID 39856477",
                "PMCID: PMC1000042", "PMCID：PMC7654321", "ORCID: 0000-0002-1111-333X",
                "ORCID 0000-0002-9999-5555"
            };
            string[] nonCodes={
                "US 2021", "US 2020/2021", "US 2022 / 2023 Q4",
                "US 2025/12/24", "GB 123 000", "US $123,456,789",
                "USD 550000 B2", "US 12,200.50", "US $11,123,456 B2",
                "US 10,000 units", "Figure 2024/10021 A1", "We saw WO 2023/009999 A1.",
                "See EP 2 345 678 B2", "US 2001/1234567 A1 was withdrawn.", "IT 2019/2020 B",
                "CN 2022 / 016231 A1 申请", "orcid is missing", "PMCID: PMC552193; see notes",
                "PMID 12345678 was corrected.", "US 2020/0000500 kg", "PH 7.400 A1",
                "AR 2019/128467", "gene ABC1234567B2", "A 2024/123456 B2",
                "Dose 100 000 IU", "THIS IS US 2021", "U.S. 2020 06 02",
                "IN 2021", "in 2024/000001", "EP 1234",
                "\nUS 11,123,456 B2", "US 1,AA5,083 A", "US 2021 / 1234567 <b1>renamed</b1>",
                "US 2021/1234567 A1\nNext section", "Temperature 999999 C"
            };
            Check(codes.All(ReadingLanguage.PublicationCode) && !nonCodes.Any(ReadingLanguage.PublicationCode),
                "25 isolated publication and researcher identifier formats, 35 negative controls");
            int restored=0,hits=0;
            foreach(string code in codes) {
                string styled="<b12> "+code+" </b12>";
                if(await batch.TranslateText(item,options,styled,CancellationToken.None)==styled) restored++;
                if(Language.Prepare(options,code,TranslationMode.Auto).Hit==code) hits++;
            }
            Check(hits==codes.Length && restored==codes.Length && recorder.calls==0,
                "all codes are copied intact in reading and styled PDF output without a model request");
            var opposite=options.Select(options.Snapshot());
            opposite.Direction=2;
            var chinese=new DocumentBatch.Item {Direction=2};
            Check(await batch.TranslateText(chinese,opposite,codes[8],CancellationToken.None)==codes[8] &&
                recorder.calls==0,"code handling is independent of document direction");
            Lexicon.Change(new[]{new[]{codes[5],"个人索引译法"}});
            try {
                string changed=await batch.TranslateText(item,options,"<b12> "+codes[5]+" </b12>",CancellationToken.None);
                Check(changed=="<b12> 个人索引译法 </b12>" && Language.Prepare(options,codes[5],TranslationMode.Auto).Hit=="个人索引译法" && recorder.calls==0,
                    "a personal code entry outranks a previous unchanged PDF tag and the article number");
            } finally {Lexicon.Change(new[]{new[]{codes[5],""}});}
            item.Patent=true;
            Lexicon.Change(new[]{new[]{"Related applications","申请关联信息"}});
            try {
                var personal=await batch.TranslateText(item,options,"RELATED APPLICATIONS",CancellationToken.None);
                Check(personal=="申请关联信息" && recorder.calls==0,"personal glossary overrides the patent section name and cached answer");
            } finally {Lexicon.Change(new[]{new[]{"Related applications",""}});}
        }
        // Probe the separator logic without a language model. The only text
        // allowed through the mock provider is the sentence preceding a formula.
        // A value may straddle a style end as well as a formula placeholder.
        static async Task MarkerProbes() {
            const string line="Our table records the following result.";
            var recorder=new Fake();
            // Exercise each boundary with a cold cache so the recorded model
            // input is observable. Also compare every result to a shared batch.
            var client=new TranslationClient(recorder);
            var warmRecorder=new Fake();
            var shared=new DocumentBatch(new TranslationClient(warmRecorder));
            var options=new Options {Local=new PreferencesData {Tier=Tier.Cloud},Key="sk-test_local_000000000",Model="gpt-5.4-mini",Direction=1};
            var item=new DocumentBatch.Item {Direction=1};
            int cases=0,rejected=0;
            foreach(int id in new[]{1,23,104,999}) foreach(string suffix in new[]{".0080",".002%","1.500",".3e-5",".714E−03％",".0800e+2%"}) {
                string first="{v"+id+"}",second="{v"+(id+1)+"}";
                string begin="<b"+id+">",end="</b"+id+">";
                foreach(string group in new[]{"p "+first+suffix, "(3."+first+suffix+")", begin+first+suffix+end,
                                                begin+"0"+end+suffix}) {
                    string span=group+" (n "+second+")";
                    string s=line+" "+span;
                    var batch=new DocumentBatch(client);
                    string prior=options.CacheId;
                    string reply=await batch.TranslateText(item,options,s,CancellationToken.None);
                    cases++;
                    if(recorder.calls!=cases || (string)recorder.request["input"]!=line ||
                        !reply.EndsWith(" "+span,StringComparison.Ordinal) || reply.StartsWith(line,StringComparison.Ordinal))
                        throw new Exception("PDF context boundary "+s+" => "+reply+" #"+recorder.calls+" at "+cases);
                    string reuse=await batch.TranslateText(item,options,s,CancellationToken.None);
                    if(await shared.TranslateText(item,options,s,CancellationToken.None)!=reply)
                        throw new Exception("Shared prose changed its surrounding numbers "+span);
                    if(reuse!=reply || recorder.calls!=cases) throw new Exception("repeated PDF segment missed cache "+prior+" / "+options.CacheId+" #"+recorder.calls+" at "+cases);
                    foreach(string bad in new[]{reply.Replace(second,""),reply.Replace(second,second+second),
                            reply.Replace(suffix," "+suffix),reply.Replace(suffix,".71"),reply.Replace(second,"{v0}")}) {
                        if(DocumentBatch.Preserved(s,bad))throw new Exception("unprotected PDF value "+s+" => "+bad);
                        rejected++;
                    }
                }
            }
            Check(cases==96 && recorder.calls==cases,"96 styled numeric boundaries and cached repeats expose only adjacent prose to the mock API");
            Check(rejected==480,"480 deletions, additions and alterations of formula tags and their numeric neighbours rejected");
            int checkedTags=0,changedTags=0,passThroughs=0,attached=0,detached=0;
            foreach(int id in new[]{3,17,168,1002}) {
                string tag="{v"+id+"}",next="{v"+(id+1)+"}";
                foreach(string notation in new[]{
                    "RG-"+tag+"T","V"+tag+"R", "m-K"+tag+"L", "CX"+id%10+"‑"+tag+"K-p54",
                    "U"+tag+"V"+next,"S"+tag+"L2","q"+tag+"f"+next,"(Z"+tag+"J)",
                    "p"+tag+".0046","W-"+tag+"D","K"+tag+"Mu"+next,"f"+tag}) {
                    string sample=line+" "+notation;
                    string translated=await new DocumentBatch(client).TranslateText(item,options,sample,CancellationToken.None);
                    if(await shared.TranslateText(item,options,sample,CancellationToken.None)!=translated)
                        throw new Exception("Shared prose changed its formula label "+notation);
                    checkedTags++;
                    if(recorder.calls!=cases+checkedTags || (string)recorder.request["input"]!=line ||
                       !translated.EndsWith(" "+notation,StringComparison.Ordinal) ||
                       DocumentBatch.Slots.Match(sample).Value!=notation || !DocumentBatch.Preserved(sample,translated))
                        throw new Exception("A formula label changed the prose or escaped "+sample);
                    foreach(string changed in new[]{notation.Replace(tag," "+tag),notation.Replace(tag,"{v0}"),
                                                   notation.Substring(1),notation.Substring(0,notation.Length-1)}) {
                        if(DocumentBatch.Preserved(sample,translated.Replace(notation,changed)))
                            throw new Exception("Accepted modified formula label "+changed);
                        changedTags++;
                    }
                }
                foreach(string sample in new[]{"Study"+tag+"in","A"+tag+" formula","I"+tag+" agree",
                    "rates"+tag+"change","27.6"+tag+" within","Each"+tag+"trial","which"+tag+"was",
                    "active"+tag+"OR inactive","word"+tag+"new","for"+tag+"A","and"+tag+"thus","gain"+tag+"2"}) {
                    if(DocumentBatch.Slots.Match(sample).Value!=tag) throw new Exception("Swallowed context "+sample);
                    passThroughs++;
                }
                foreach(string lead in new[]{"A","I"})
                    foreach(string after in new[]{"is below","under the curve","and","when","in the controls",", then",") first","; limit reached","."}) {
                        attached++;
                        var marker=lead+tag;
                        string sample="Measure "+marker+after;
                        if(!DocumentBatch.Slots.Match(sample).Value.StartsWith(marker,StringComparison.Ordinal) ||
                            DocumentBatch.Preserved(sample,sample.Replace(marker,tag+" "+lead)))
                            throw new Exception("Detached label next to a formula "+sample);
                    }
                foreach(string head in new[]{"A","I"})
                    foreach(string after in new[]{" brief comment"," may follow","AM ready","OR another", "Test", "Book", "42", " = 2"}) {
                        detached++;
                        string sample="Example "+head+tag+after;
                        if(DocumentBatch.Slots.Match(sample).Value!=tag) throw new Exception("Mistook a word for a variable "+sample);
                    }
                if(DocumentBatch.Slots.Match("RX-"+tag+"and others").Value!="RX-"+tag ||
                   DocumentBatch.Slots.Match("r"+tag+"then").Value!="r"+tag ||
                   DocumentBatch.Slots.Match("aZQ-"+tag+"B").Value!="ZQ-"+tag+"B" ||
                   DocumentBatch.Slots.Match("A"+tag+"OR B").Value!=tag ||
                   DocumentBatch.Slots.Match("I"+tag+"AM away").Value!=tag ||
                   DocumentBatch.Slots.Match("G"+tag+"H"+next+"active").Value!="G"+tag+"H"+next)
                    throw new Exception("Split word around short label "+tag);
            }
            Check(checkedTags==48 && passThroughs==48,"48 compact formula labels avoid the mock API and 48 prose controls stay outside tags");
            Check(attached==72 && detached==64,"72 attached A/I labels and 64 controls retain their boundaries");
            Check(changedTags==192,"192 edits to the formula label or its neighbours rejected");
            int links=0,broken=0;
            foreach(int id in new[]{4,76,140,3050}) {
                string v="{v"+id+"}",other="{v"+(id+1)+"}";
                foreach(string uri in new[]{
                    "https://example.org/report/"+v,"HTTP://example.org/p"+v+"-data.pdf",
                    "https://example.org/"+v+"?n="+other+"&step=4","www.example.org/a"+v+"#fig-4",
                    "https://doi.org/10.12345/"+v+".text","10.1234/part."+v+"x",
                    "10.123456789/supplement("+v+")a","https://example.org/reference%20"+v+"/2025",
                    "https://example.org/search?q=doc&lang="+v+"&num=5","https://example.org/"+v+"/"+other,
                    "http://example.org:8080/r/1-"+v+"_B.tif","https://example.org/figure~"+v+"?view=2#note"
                }) {
                    string sample=line+" "+uri;
                    int before=recorder.calls;
                    string result=await new DocumentBatch(client).TranslateText(item,options,sample,CancellationToken.None);
                    if(await shared.TranslateText(item,options,sample,CancellationToken.None)!=result)
                        throw new Exception("Shared prose changed its link "+uri);
                    if(recorder.calls!=before+1 || (string)recorder.request["input"]!=line ||
                       !result.EndsWith(" "+uri,StringComparison.Ordinal) ||
                       DocumentBatch.Slots.Match(sample).Value!=uri || !DocumentBatch.Preserved(sample,result) ||
                       DocumentBatch.FormulaSentence.Create("The address of "+uri+" was missing.")!=null)
                        throw new Exception("Altered marked URL or exposed a partial address "+sample);
                    var plan=DocumentBatch.AddressLine.Create(sample,1);
                    string code="QZA"+(uri.EndsWith(".pdf")?".pdf":uri.EndsWith(".tif")?".tif":"");
                    if(plan==null || plan.Request!=line+" "+code ||
                       plan.Restore("下表给出结果 "+code)!="下表给出结果 "+uri)
                        throw new Exception("Missing address plan "+sample);
                    foreach(string bad in new[]{"",null,"QZA",line+" QZA","地址QZB","地址QZA QZA","地址QZA{v3}",
                        "地址QZA QZB","地址QZA...","地址QZ A","地址XQZA","地址qza","地址QZA< b0 >{v9}"})
                        if(plan.Restore(bad)!=null)throw new Exception("Accepted damaged address label "+bad);
                    foreach(string bad in new[]{"路径"+code+".json","路径"+code+"/etc","路径https://"+code,
                                                   "目标"+code+"?x=2","路径"+code+".txt","路径"+code+"#name"}) {
                        if(plan.Restore(bad)!=null)throw new Exception("Changed label extension or path "+bad);
                    }
                    if(DocumentBatch.Preserved(sample,result+"/etc") || DocumentBatch.Preserved(sample,result+".json") ||
                       DocumentBatch.Preserved(sample,result+"?x=3"))throw new Exception("Altered URL tail "+sample);
                    links++;
                    foreach(string edited in new[]{uri.Replace(v,"获取"+v),uri.Substring(1),uri.Replace(v,""),uri.Replace(v,v+v)}) {
                        if(DocumentBatch.Preserved(sample,result.Replace(uri,edited)))
                            throw new Exception("Accepted damaged address "+sample);
                        broken++;
                    }
                    foreach(string suffix in new[]{" 中文","。下一句","</b3>","；继续","，参见下一页"})
                        if(DocumentBatch.Slots.Match("链接："+uri+suffix).Value!=uri)
                            throw new Exception("Address absorbed nearby text "+suffix);
                }
            }
            Check(links==48 && broken==192,"48 PDF addresses protected, 192 damaged targets rejected, 240 suffix boundaries");
            Check(warmRecorder.calls==1 && (string)warmRecorder.request["input"]==line,
                "192 distinct formula, numeric and URL contexts reuse the same adjacent prose exactly once");
            foreach(string plain in new[]{"https://example.org/check ","/ref/","prefixwww.example.org/","110.1234/tag/","10.123/tag/"})
                if(DocumentBatch.Slots.Match(plain+"{v2}").Value!="{v2}")throw new Exception("Non-address matched "+plain);
            Check(true,"links without a layout slot and incomplete DOI prefixes stay outside the protected range");
            const string firstUrl="https://example.com/items/{v8}/index.html";
            const string secondUrl="10.1234/abc.{v2}";
            var pair=DocumentBatch.AddressLine.Create("Compare "+firstUrl+" with "+secondUrl+".",1);
            var styledUrl=DocumentBatch.AddressLine.Create("查看 <b1>"+firstUrl+"</b1> 中的原始文档。",2);
            Check(pair!=null && pair.Restore("对照QZA与QZB。")=="对照"+firstUrl+"与"+secondUrl+"。" &&
                pair.Restore("对照QZB与QZA。")==null && pair.Restore("对照QZA与QZA。")==null &&
                styledUrl!=null && styledUrl.Restore("Read the original at QZA.")=="Read the original at <b1>"+firstUrl+"</b1>." &&
                styledUrl.Restore("查看原文 QZA。")==null,"ordered URL, DOI, Chinese source and surrounding style");
            foreach(string sample in new[]{"QZA was available at "+firstUrl,"See "+firstUrl+" and {v9}.",
                "See <b3>"+firstUrl+"</b4> for more.","Data from "+firstUrl+" "+new string('a',800),firstUrl})
                if(DocumentBatch.AddressLine.Create(sample,1)!=null) throw new Exception("Unsupported address context "+sample);
            Check(true,"other formula slots, unmatched tags, collisions and long passages use separate slots");
            foreach(string text in new[]{"The sign of a leak was a change in the color.",
                "A sign of failure is not the same as a negative test.", "There was no sign of a change.",
                "A sign of a positive response was noted.","The sign of a negative finding remained unclear.",
                "The figure shows two means of transport.","The data are arranged by means of tables.",
                "This means that more rows are required.","It means estimates were calculated."}) {
                var terms=new Dictionary<string,string>();
                ReadingLanguage.AddPhrases(text,terms);
                if(terms.ContainsValue("符号") || terms.ContainsValue("均值"))throw new Exception("Wrong mathematical sense "+text);
            }
            foreach(string text in new[]{
                "The sales figure appears in chart.png.", "The plot of the film is explained in map.jpg.",
                "The figure of 35% is confirmed by test.tif.", "The plot of land is visible on north.png.",
                "The figure stands at 7 in total.svg.","We need to figure out how to load the file data.png.",
                "The figure in amounts.xlsx is the sum of the two invoices."}) {
                var manualTerms=new Dictionary<string,string>();
                ReadingLanguage.AddPhrases(text,manualTerms);
                if(manualTerms.ContainsValue("图") || manualTerms.ContainsValue("图表"))throw new Exception("Misread non-image sense "+text);
            }
            var imageTerms=new Dictionary<string,string>();
            ReadingLanguage.AddPhrases("The figure and the plot are both available in scan.TIFF.",imageTerms);
            Check(imageTerms["figure"]=="图" && imageTerms["plot"]=="图表","image type cues with seven counterexamples");
            var maths=new Dictionary<string,string>();
            ReadingLanguage.AddPhrases("Both means were listed in the table. The sign of the slope was negative.",maths);
            Check(maths["means"]=="均值" && maths["sign"]=="符号","mathematical labels and nine ordinary-language controls");
            foreach(var questionPair in new[]{
                new[]{"原文描述了车站何时恢复通车。","When will the station reopen?"},
                new[]{"会议讨论了预算是否足够支撑明年的安排。","Is the budget sufficient for next year?"},
                new[]{"这张图展示了读者如何切换页面。","How do readers switch pages?"},
                new[]{"小组研究为什么这些图像看起来太暗。","Why do the images look too dark?"},
                new[]{"The authors assessed whether a change was necessary.","是否需要调整？"},
                new[]{"The diagram explains how both pieces fit together.","两个零件如何组合？"},
                new[]{"We analyzed why the prices changed.","价格为什么发生了变化？"},
                new[]{"The project documented when the museum was open.","博物馆何时开放？"}
            }) {
                if(!ReadingLanguage.LostStatement(questionPair[0],questionPair[1]) ||
                   ReadingLanguage.LostStatement(questionPair[0],questionPair[1].TrimEnd('?','？')+"."))
                    throw new Exception("Indirect question check "+questionPair[0]);
            }
            foreach(string original in new[]{
                "请说明为什么车站没有恢复通车？","会议讨论了议程，预算是否够用？",
                "How did the report explain the difference?", "The report identified the source.",
                "请确认下次会议的日期和时间。","The meeting began at 09:00.",
                "These results were not significant.","Why did the meeting start late."
            }) if(ReadingLanguage.LostStatement(original,"Is this a question?"))throw new Exception("Unexpected review "+original);
            Check((ReadingLanguage.ReviewPassage("报告解释了为什么两次测试的结果不同。","Why were the two sets of results different?")??"").Contains("主句"),
                  "embedded questions, both directions, eight indirect statements and sixteen controls");
            Check(ReadingLanguage.ReviewPassage("这些数据来自三个不同的研究中心。","These data came from different研究中心.")!=null &&
                (ReadingLanguage.ReviewPassage("这些数据来自三个不同的研究中心。","These data came from three different研究中心.")??"").Contains("漏译") &&
                ReadingLanguage.FusedChinese("请检查文件的输出格式是否正确。","Make sure the 输出格式is correct.") &&
                !ReadingLanguage.FusedChinese("请检查中英双语输出格式是否正确。","Make sure the 输出格式is correct.") &&
                !ReadingLanguage.FusedChinese("保留“输出格式”的原有拼写。","Keep the original phrase输出格式 unchanged.") &&
                !ReadingLanguage.FusedChinese("检查输出格式是否正确。","Make sure the output format is correct.") &&
                !ReadingLanguage.FusedChinese("请打开文件 test记录.txt 并确认。","Open the file test记录.txt to confirm.") &&
                !ReadingLanguage.FusedChinese("请打开文件并确认记录。","Open file test记录.txt to confirm.") &&
                !ReadingLanguage.FusedChinese("这条线路需要校验A标记。","Verify the label A标记 on this line.") &&
                !ReadingLanguage.FusedChinese("保存本站截图以供复核。","See https://example.org/p本站 for the current status."),
                "review fused Chinese in English prose, preserve quotations, labels, files and bilingual examples");
            Check(ReadingLanguage.ReviewPassage("The binding strength decreased.","结合의强度降低。")!=null &&
                ReadingLanguage.ReviewPassage("A short example.","简单な例子。")!=null &&
                ReadingLanguage.ReviewPassage("The notice kept notes in Japanese.","通知保留了日语的な用法。")==null &&
                ReadingLanguage.ReviewPassage("A bilingual note: 文の例子.","双语说明，文の例子。")==null &&
                ReadingLanguage.ReviewPassage("The sign read hello.","标牌上写着你好。")==null,
                "warn on an unexpected script inside Chinese prose without changing multilingual examples");
        }
        sealed class ChangeDuringReply:Fake {
            protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request,CancellationToken stop) {
                var answer=await base.SendAsync(request,stop);
                if(calls==1) Lexicon.Change(new[]{new[]{"report","观察报告"}});
                return answer;
            }
        }
        static async Task RevisionProbes() {
            var options=new Options {Local=new PreferencesData {Tier=Tier.Cloud},Key="sk-test_local_000000000",Model="gpt-5.4-mini",Direction=1};
            var transport=new ChangeDuringReply();
            var client=new TranslationClient(transport);
            var memory=new PassageMemory();
            const string s="We received the report during the morning.";
            var row=new Passage(1,s);
            string start=options.Local.Fingerprint();
            await row.Translate(client,options,CancellationToken.None,memory);
            var book=new Reading("revision",new System.Collections.Generic.List<Passage>{row}) {Identity="edits-in-flight"};
            Check(transport.calls==1 && row.Done && start!=options.Local.Fingerprint(),"a glossary edit can arrive before the response is displayed");
            Check(memory.Get(options,s)==null,"an in-flight response must not enter the new glossary revision");
            ReadingMemory.Put(book.Identity,options,row,start);
            Func<System.Collections.Generic.List<Passage>> empty=()=>new System.Collections.Generic.List<Passage>{new Passage(1,s)};
            var rows=empty();
            ReadingMemory.Restore(book,rows,0,options);
            Check(!rows[0].Done,"a late response cannot overwrite the updated vocabulary's disk cache");
            start=options.Local.Fingerprint();
            await rows[0].Translate(client,options,CancellationToken.None,memory);
            ReadingMemory.Put(book.Identity,options,rows[0],start);
            rows=empty();
            ReadingMemory.Restore(book,rows,0,options);
            Check(rows[0].Done && transport.calls==2 && memory.Get(options,s)==rows[0].Output,"a fresh response populates both caches under the revised profile");
            try {Lexicon.Change(new[]{new[]{"report","报告"},new[]{"","无效词条"}});} catch(Problem) {}
            Check(options.Local.Fingerprint()==start && Lexicon.Find(options,"report").ReadingTerm=="观察报告","rolled-back changes leave both vocabulary and version intact");

            Lexicon.Change(new[]{new[]{"patient","参试者"},new[]{"CST","自定标签"},new[]{"Study group","队列\t甲\n组"}});
            var grid=new PdfTable {Title="",Rows=2,Widths=new[]{.5,.5}};
            var figure=new ArticleFigure {Table=grid};
            const string cells="Patients\tCST\nPatients (%)\tStudy group";
            foreach(var tier in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                var profile=options.Select(options.Snapshot());
                profile.Local.Tier=tier;
                var table=new Passage(1,cells) {Figure=figure};
                await table.Translate(client,profile,CancellationToken.None,memory);
                if(table.Output!="参试者\t自定标签\n参试者 (%)\t队列 甲 组")
                    throw new Exception("table glossary "+tier+" => "+table.Output);
                Check(transport.calls==2,"user-defined inflections, units and table labels stay local in "+tier);
            }
            var defaults=new Options {Direction=1};
            defaults.Local.Disabled=new[]{"user"};
            var plain=new Passage(1,"Patients\tCST") {Figure=figure};
            await plain.Translate(client,defaults,CancellationToken.None,memory);
            Check(plain.Output=="患者\tCST","disabled user glossary restores default table literals");
        }
        static int Verify140(string project,string test) {
            string root=Path.Combine(project,"source","lib","140");
            Directory.CreateDirectory(root);
            Catalog.Data=Path.Combine(project,"source","lib","130","test");
            TranslationClient.ConfigureTransport();
            if(test=="scope-plans") {PaperPlans(root).GetAwaiter().GetResult();return 0;}
            if(test=="scope-typography") {CheckPaperTypography(root);return 0;}
            if(test=="scope-papers") {PaperTrial(root).GetAwaiter().GetResult();return 0;}
            if(test=="scope-layers") {ReaderLibraries.Register();LayerTiming(root);return 0;}
            if(test=="scope-reading") {ReaderLibraries.Register();ReadingPapers(root);return 0;}
            if(test=="scope-terms" || test=="scope-check" || test=="scope-counts" || test=="scope-hy3") {SpecialtySamples(project,root,test).GetAwaiter().GetResult();return 0;}
            if(new[]{"replay537","procedures-before","procedures","relations-base","relations-dev","relations-final","relations-retest","relations-probe","relations-check","punctuation","logicpairs","journals","clinical","clinical-fast","clinical-hy","dense-check","dense-fast","amounts","amounts-fast","accuracy","evaluate-fast","evaluate-hy","fastbaseline","fastcheck","hycheck"}.Contains(test)) {
                MeasureLocal(project,root,test).GetAwaiter().GetResult();return 0;
            }
            var replay=Environment.GetEnvironmentVariable("QG_COMPARE_PASSAGES");
            if(test=="v140" && !String.IsNullOrEmpty(replay)) {ReplayPassages(root,replay);return 0;}
            if(test=="readingperf") {ReadingPerf();return 0;}
            if(test=="wordforms") {WordFormProbes(root);return 0;}
            if(test=="wordbreaks") {BreakControls(root).GetAwaiter().GetResult();return 0;}
            if(test=="scope-symbols") {NumericSymbols(root).GetAwaiter().GetResult();return 0;}
            if(test=="scope-formula") {FormulaProbes(project,root).GetAwaiter().GetResult();return 0;}
            if(test=="scope-measure" || test=="scope-measure-split") {Fragments(project,root,test).GetAwaiter().GetResult();return 0;}
            if(test=="fragments") {Fragments(project,root).GetAwaiter().GetResult();return 0;}
            if(test=="citations") {CitationControls(root);return 0;}
            if(test=="switchfast") {SwitchFast(root).GetAwaiter().GetResult();return 0;}
            if(test=="docslive") {CheckCloudPdf(root).GetAwaiter().GetResult();return 0;}
            if(test=="boundarypdf" || test=="boundaryhy" || test=="articlepdf" || test=="articlehy" || test=="articlehyfull" || test=="patentpdf" || test=="patenthy") {PublicPaper(root,test).GetAwaiter().GetResult();return 0;}
            if(test=="flores-mozilla" || test=="flores-hy3" || test=="paired-mozilla" || test=="paired-hy3") {EvaluateFlores(root,test).GetAwaiter().GetResult();return 0;}
            if(test=="soak") {Stability(root).GetAwaiter().GetResult();return 0;}
            if(test=="packaged") {PackagedProfile(root);return 0;}
            if(test=="components") {ComponentLife(root).GetAwaiter().GetResult();return 0;}
            if(test=="directparts") {DirectInstall(root).GetAwaiter().GetResult();return 0;}
            if(test=="localparts") {OfflineInstall(root).GetAwaiter().GetResult();return 0;}
            if(test=="ownership") {
                Catalog.Data=Path.Combine(root,"scratch-test",Guid.NewGuid().ToString("N"));
                string job;
                using(var workspace=new DocumentWorkspace()) {
                    job=workspace.Folder;
                    var child=Path.Combine(job,"document");Directory.CreateDirectory(child);
                    File.WriteAllText(Path.Combine(child,"input.pdf"),"fixture");
                    var foreign=Path.Combine(Path.GetDirectoryName(job),Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(foreign);
                    File.WriteAllText(Path.Combine(foreign,".quickgloss-pdf"),"belongs to someone else");
                    var stale=Path.Combine(Path.GetDirectoryName(job),Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(stale);
                    File.WriteAllText(Path.Combine(stale,".quickgloss-pdf"),"QuickGloss PDF temporary workspace 1");
                    DocumentWorkspace.Recover();
                    Check(Directory.Exists(job) && Directory.Exists(foreign) && !Directory.Exists(stale),"only abandoned owned workspaces removed");
                }
                Check(!Directory.Exists(job),"document files removed on dispose");
                var setup=new ProcessStartInfo(typeof(Tests).Assembly.Location,"test-owned-parent") {
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
                using(var parent=Process.Start(setup)) {
                    var line=parent.StandardOutput.ReadLineAsync();
                    Check(line.Wait(6000) && line.Result!=null,"test helper running");
                    using(var child=Process.GetProcessById(int.Parse(line.Result))) {
                        parent.Kill();parent.WaitForExit(3000);
                        Check(child.WaitForExit(4000),"Windows closes owned worker after abrupt host exit");
                    }
                }
                return 0;
            }
            if(test=="configured") {
                var saved=Options.Read(Options.Location);
                foreach(var kind in new[]{Provider.OpenAI,Provider.DeepSeek}) {
                    var p=saved.For(kind);
                    Console.WriteLine(kind+" available="+p.HasValidKey()+" model="+(p.HasValidKey() && Options.ValidModel(p.Model)?p.Model:"-"));
                }
                return 0;
            }
            if(test=="wire-extra" || test=="wire-hy3" || test=="wire-cpu") {
                // CheckBuild.py creates an isolated TEMP for each run. Do not
                // use the app profile or an already installed release.
                Catalog.Data=Path.Combine(Path.GetTempPath(),"asset-"+Guid.NewGuid().ToString("N"));
                string id=test.Substring(5);
                var item=Catalog.Items[id];
                Directory.CreateDirectory(Catalog.Home);
                Check(!item.Installed && !File.Exists(item.Partial),"clean download profile");
                long prefix=0;
                if(id=="hy3") {
                    prefix=item.Bytes-11900000;
                    var buffer=new byte[262144];
                    using(var input=File.OpenRead(Path.Combine(root,"hy3.gguf")))
                    using(var output=new FileStream(item.Partial,FileMode.CreateNew,FileAccess.Write)) {
                        for(long left=prefix;left>0;) {
                            int n=input.Read(buffer,0,(int)Math.Min(left,buffer.Length));
                            if(n<=0)throw new EndOfStreamException();
                            output.Write(buffer,0,n);
                            left-=n;
                        }
                    }
                }
                Console.WriteLine("Download start {0} {1} {2}",id,prefix,item.Bytes);
                long count=prefix;
                item.TestRequest=(host,position)=>Console.WriteLine("Asset route {0} {1}",host,position);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                using(var limit=new CancellationTokenSource(TimeSpan.FromMinutes(24)))
                    item.Download(n=>{if(n<count || n>item.Bytes)throw new Exception("download progress");count=n;},limit.Token).GetAwaiter().GetResult();
                Console.WriteLine("Received {0} {1} {2}ms",id,item.Bytes-prefix,timer.ElapsedMilliseconds);
                Check(item.Installed && !File.Exists(item.Partial) && count==item.Bytes,"verified HTTPS file and SHA-256 for "+id);
                if(id=="extra") {
                    Check(BabelRuntime.Digest(item.Target)==item.DatabaseHash,"verified extracted dictionary against the pinned database");
                    var word=Lexicon.Find(new Options(),"affinity");
                    Check(word!=null && word.Sources.Contains("扩展版"),"query newly downloaded index");
                    Lexicon.Close();
                }
                return 0;
            }
            if(test=="fetch-components") {
                Catalog.Data=Path.Combine(root,"download-test");
                foreach(string id in new[]{"cpu","hy3","extra"}) {
                    var part=Catalog.Items[id];
                    if(!part.Installed) {
                        Directory.CreateDirectory(Catalog.Home);
                        string origin=id=="hy3"?Path.Combine(root,"hy3.gguf"):Path.Combine(project,"source","lib","130",id=="extra"?"ecd-extended.part":"cpu.zip");
                        if(!File.Exists(part.Partial) && File.Exists(origin)) {
                            using(var input=File.OpenRead(origin)) using(var stream=File.Create(part.Partial)) {
                                long left=part.Bytes-11900000;
                                var buffer=new byte[262144];
                                while(left>0) {
                                    int n=input.Read(buffer,0,(int)Math.Min(left,buffer.Length));
                                    if(n==0) throw new InvalidDataException();
                                    stream.Write(buffer,0,n);left-=n;
                                }
                            }
                        }
                        Console.WriteLine("Resume {0} {1} / {2}",id,File.Exists(part.Partial)?new FileInfo(part.Partial).Length:0,part.Bytes);
                        part.Download(delegate{},CancellationToken.None).GetAwaiter().GetResult();
                    }
                    Check(part.Installed,"verified real HTTPS installation "+id);
                }
                Check(Catalog.Ready("hy3"),"optional model and CPU runner ready");
                var book=Lexicon.Find(new Options(),"affinity");
                Check(book!=null && book.Sources.Contains("扩展版"),"combined base and extended indexes");
                Lexicon.Close();return 0;
            }
            if(test=="fetch-document") {
                // Separate profile. The base app must not depend on the QA wheel cache.
                Catalog.Data=Path.Combine(root,"network-document");
                test="getdocs";
            }
            if(test=="getdocs" || test=="gethy" || test=="getextra") {
                // Opt-in maintainer test. No keys, user data, or production model folder.
                foreach(string id in test=="getdocs"?new[]{"babel"}:test=="getextra"?new[]{"extra"}:new[]{"cpu","hy3"}) {
                    var pack=Catalog.Items[id];
                    var sw=Stopwatch.StartNew();
                    if(!pack.Installed) {
                        long prev=-20000000;
                        pack.Download(done=>{
                            if(done-prev<10000000 && done!=pack.Bytes) return;
                            Console.WriteLine("{0} {1}/{2} in {3}ms",id,done,pack.Bytes,sw.ElapsedMilliseconds);
                            prev=done;
                        },CancellationToken.None).GetAwaiter().GetResult();
                    }
                    Check(pack.Installed,"installed "+pack.Name+" · "+pack.Hash);
                }
                return 0;
            }
            if(test=="docs" || test=="docshy" || test=="docstest") {
                VerifyDocuments(root,test).GetAwaiter().GetResult();return 0;
            }
            if(test=="v140") {
                SelectionPlacementTests();
                var captionOptions=new Options {ReaderPassage=true,ReaderCaption=true};
                string captionSource="Fig. 12b: Samples, 10 mg per vial";
                Check(ReadingFormat.ClinicalTerms("The phase 1/2 RIVER trial enrolled adults.").Single().Value=="1/2期 RIVER" &&
                ReadingFormat.ClinicalTerms("The phase 2b trial enrolled adults.").Single().Value=="2b期" &&
                !ReadingFormat.ClinicalTerms("In phase 2 of a renovation project, a trial run was scheduled.").Any() &&
                !ReadingFormat.ClinicalTerms("Phase 2.7 is a study code, not a clinical trial.").Any(),
                "scope Arabic trial phases to clinical phrases, including study labels");
            Check(ReadingFormat.DataRules("Mortality was 4 per 100,000 adults and 6 per 100,000 children.").Contains("100,000; 100,000") &&
                ReadingFormat.DataRules("Recruitment during phase 3 of this trial").Contains("trial phase") &&
                !ReadingFormat.DataRules("Recruitment for phase 3 of the renovation project in the study.").Contains("trial phase") &&
                !ReadingFormat.DataRules("Costs were $18 per 10.25 miles.").Contains("rate denominator"),
                "avoid altering rate denominators or amounts outside the clinical notation rules");
            Check(ReadingFormat.Present(captionOptions,captionSource,"图12b：样品，每瓶10mg",1)=="图 12b　样品，每瓶10 mg" &&
                      ReadingFormat.Caption("Table 3 | Sample counts","表3. 样本数")=="表 3　样本数" &&
                      ReadingFormat.Caption("FIGURE S2   ·   Flow diagram","图 S2 · 流程图")=="图 S2　流程图",
                      "consistent figure, supplementary and table caption separators");
                Check(ReadingFormat.Caption(captionSource,"图 12a. 说明")=="图 12a. 说明" &&
                      ReadingFormat.Caption(captionSource,"图 12. 说明")=="图 12. 说明" &&
                      ReadingFormat.Caption(captionSource,"表12b：说明")=="表12b：说明" &&
                      ReadingFormat.Caption("Figure 1 is described here.","图1见此处。")=="图1见此处。" &&
                      !ReadingFormat.IsLabelled("Table 1 shows the outcomes.") && !ReadingFormat.IsLabelled("Fig. 1.2: Sample"),
                      "type or label mismatch, decimal figure index and prose are never relabelled");
                var proseOptions=new Options {ReaderPassage=true};
                Check(ReadingFormat.Present(proseOptions,"Methods We compared T cells.","**方法** 我们比较了T细胞。",1)=="方法：我们比较了 T 细胞。" &&
                      ReadingFormat.Present(proseOptions,"Results A total...","结果\n\n共15例,达标率为90 %。",1)=="结果：共15例，达标率为90%。",
                      "reader section labels and percent spacing");
                Check(ReadingFormat.Present(proseOptions,"No additions.","未新增。@endsection",1)=="未新增。" &&
                      ReadingFormat.Present(proseOptions,"The string @endsection","字符串 @endsection",1)=="字符串 @endsection",
                      "strip a spurious terminal template token only when absent in the source");
                Check(ReadingFormat.Present(proseOptions,"OBJECTIVES An open cohort study.","研究目的 一项开放队列研究。",1)=="研究目的：一项开放队列研究。" &&
                ReadingFormat.Present(proseOptions,"OUTCOMES Primary outcome The changes.","研究结果 主要结局 比较变化。",1)=="研究结果 · 主要结局：比较变化。" &&
                ReadingFormat.Present(proseOptions,"OUTCOMES Primary outcome The changes.","研究结果 · 主要结局：比较变化。",1)=="研究结果 · 主要结局：比较变化。" &&
                ReadingFormat.Present(proseOptions,"Findings The team...","研究发现：团队……",1)=="研究发现：团队……",
                "structured headings tolerate case, plurals and nested labels");
            string leadText="Population screening We used the same questionnaire for each of the adults who volunteered for a short interview.";
            Check(ReadingFormat.Present(proseOptions,leadText,"人群筛查 我们采用了同一问卷。",1)=="人群筛查：我们采用了同一问卷。" &&
                ReadingFormat.Present(proseOptions,"We compared two cities in the North Tower.","南区 北区相比较。",1)=="南区 北区相比较。" &&
                ReadingFormat.Present(proseOptions,leadText,"对受访者使用同一份问卷。",1)=="对受访者使用同一份问卷。",
                "run-in headings require corroborating cues in both languages");
            var analysisHeader="ECG data review The trained team classified all records according to a standard set of criteria.";
            Check(ReadingFormat.Present(proseOptions,analysisHeader,"ECG 数据审核 工作人员按统一标准分类。",1)=="ECG 数据审核：工作人员按统一标准分类。" &&
                ReadingFormat.Present(proseOptions,analysisHeader,"ECO 数据审核 工作人员按统一标准分类。",1)=="ECO 数据审核 工作人员按统一标准分类。" &&
                ReadingFormat.Present(proseOptions,"ECG data review","ECG 数据审核 工作人员按统一标准分类。",1)=="ECG 数据审核 工作人员按统一标准分类。",
                "an acronym heading requires matching initials and an independent English clause");
            Check(ReadingFormat.Present(proseOptions,analysisHeader,"ECG数据审核 工作人员按统一标准分类。",1)=="ECG 数据审核：工作人员按统一标准分类。" &&
                ReadingFormat.Present(proseOptions,analysisHeader,"ECGS数据审核 工作人员按统一标准分类。",1)=="ECGS 数据审核 工作人员按统一标准分类。",
                "merged and spaced acronym prefixes have the same heading boundary");
            const string protectedReading="访问https://example.com/path/12mg?code=3，然后取2mL。";
                Check(ReadingFormat.Present(proseOptions,"Read the link.",protectedReading,1)==protectedReading &&
                      ReadingFormat.Present(new Options(),"Word","TT细胞",1)=="TT细胞" &&
                      ReadingFormat.Present(proseOptions,"英译","AB 中文",2)=="AB 中文",
                      "links, non-reader text and the reverse language keep their spacing");
                var titleOptions=new Options {ReaderPassage=true, ReaderHeading=true};
                Check(ReadingFormat.Present(titleOptions,"New developments","## **新进展。**",1)=="新进展" &&
                      ReadingFormat.Present(titleOptions,"A question?","问题？",1)=="问题？" &&
                      ReadingFormat.Present(titleOptions,"Sensor","CD4+ T细胞",1)=="CD4+ T 细胞",
                      "only plain reader titles lose generated punctuation and Markdown");
                Check(ReadingFormat.DataRules("Data at week 4 were available for 7 out of the 19 centres.").Contains("19…中有7") &&
                      ReadingFormat.DataRules("Schools supplied 8 of the 12 records.").Contains("12…中有8") &&
                      !ReadingFormat.DataRules("See page 2 of 5, part 1 of 3 or chapter 1 of 4.").Contains("fraction") &&
                      !ReadingFormat.DataRules("The mean was 2.5 of 4. See Figure 1 of 4 and item 3 of 10.").Contains("fraction") &&
                      !ReadingFormat.DataRules("Events in 12 of 5, 0 of 0 and 2 of 30,000.").Contains("fraction") &&
                      !ReadingFormat.DataRules("Patients completed step 2 of the 6-step process.").Contains("fraction"),
                      "keep single denominators without mistaking ordinals, decimal components or invalid counts for fractions");
                var guidance=ReadingFormat.DataRules("FIGURE 2 XTC-AM and DNA: 11 of 41, then 12 of 41. Never copy arbitrary sentences.");
                Check(guidance.Contains("XTC-AM") && guidance.Contains("DNA") && !guidance.Contains("FIGURE") &&
                      guidance.Contains("11/41, 12/41") && !guidance.Contains("sentences"),
                      "reader hints include bounded symbols and repeated numerator/denominator pairs");
                Check(ReadingFormat.Measurements("Rate 27·5 %, score 8·1 ± 1·2 and p<0·01.")=="Rate 27.5 %, score 8.1 ± 1.2 and p<0.01.",
                      "centred decimals require measurement evidence");
                Check(ReadingFormat.Measurements("P-value = 0·004, β = –0·028, 95% CI: 29·58, 30·16.")=="P-value = 0.004, β = –0.028, 95% CI: 29.58, 30.16." &&
                    ReadingFormat.Measurements("P 值 = 0·01，95% CI：1.06，1·12")=="P 值 = 0.01，95% CI：1.06，1.12" &&
                    ReadingFormat.Measurements("x = 2·3; R = 4·5; P-value = 0·4×10⁻⁵; x: 7·2; V = 2·10²")==
                        "x = 2·3; R = 4·5; P-value = 0·4×10⁻⁵; x: 7·2; V = 2·10²",
                    "distinguish centred clinical decimals from products and powers");
                Check(ReadingFormat.Present(proseOptions,"An 8- to 20-mm ring.", "用8-至20-mm的环。",1)=="用8 至 20 mm 的环。" &&
                    ReadingFormat.Present(proseOptions,"An 8- to 20-mm ring.", "用8-至25-mm的环。",1)=="用8-至25-mm 的环。" &&
                    ReadingFormat.Present(proseOptions,"A 5- or 6-bit field.", "它使用5-或6-bit字段。",1)=="它使用5-或6-bit 字段。" &&
                    ReadingFormat.Present(proseOptions,"BMI, SO₂ and Na⁺.", "25 kg/m²与 SO₂含量及 Na⁺浓度。",1)=="25 kg/m² 与 SO₂ 含量及 Na⁺ 浓度。",
                    "close only independently matched suspended units and space after complete scientific tokens");
                Check(ReadingFormat.Present(proseOptions,"Participant characteristics Of 54 visitors, 8 were new.","受试者特征 54人中有8人初次到访。",1)=="受试者特征：54人中有8人初次到访。" &&
                    ReadingFormat.Present(proseOptions,"An overview of two communities.", "受试者特征 在摘要中列出。",1)=="受试者特征 在摘要中列出。",
                    "evidence for a baseline heading must also occur in the source");
                const string topicSource="Topic 2.3. Transport costs Several residents raised concerns about bus fares during the discussion.";
                Check(ReadingFormat.Present(proseOptions,topicSource,"话题 2.3. 交通费用 多位居民关心票价。",1)=="话题 2.3. 交通费用：多位居民关心票价。" &&
                    ReadingFormat.Present(proseOptions,topicSource,"话题 2.4. 交通费用 多位居民关心票价。",1)=="话题 2.4. 交通费用 多位居民关心票价。",
                    "only matched numbered topics get a labelled boundary");
                Check(ReadingFormat.Present(proseOptions,"Summary (Figure 7; Table 9).","结果（图7；表9)。",1)=="结果（图7；表9）。" &&
                    ReadingFormat.Present(proseOptions,"Summary (Figure 7; Table 9).","结果(图7；表9）。",1)=="结果（图7；表9）。" &&
                    ReadingFormat.Present(proseOptions,"Check f(x).","函数 f(x）。",1)=="函数 f(x）。" &&
                    ReadingFormat.Present(proseOptions,"The citations (3).","参见（图3)。",2)=="参见（图3)。",
                    "repair mixed prose parentheses conservatively");
                const string product="A2·3, 2·3=6, 4·10⁵ cells, 7 mol·L⁻¹, vector a·b, DOI 10.1234/5·9";
                Check(ReadingFormat.Measurements(product)==product,"preserve products, unit dimensions, codes and DOI");
                Check(ReadingFormat.Measurements("95% CI: −0·14, −0·07; 90% CI [0·13, 0·88]")==
                    "95% CI: −0.14, −0.07; 90% CI [0.13, 0.88]" &&
                    ReadingFormat.Measurements("可信区间：−1·88，−1·13")=="可信区间：−1.88，−1.13",
                    "both confidence bounds keep their sign and order");
                Check(Language.Review("The prevalence was 7·1 %.","患病率为7.1%。")==null &&
                      Language.Review("The prevalence was 7·1 %.","患病率为71%。")!=null,"compare decimal percentages without hiding scale errors");
                Check(Language.Review("FDA approvals from 2011 to 2023","2011年至2023年的FDA批准情况")==null &&
                      Language.Review("FDA approvals from 2011 to 2023","2023年至2011年的FDA批准情况")!=null &&
                      Language.Review("AB 16% and CD 21%","CD 16% 和 AB 21%")!=null,"a single identifier can move around ordered calendar years only");
                var legacyDoc=Options.Decode("{\"Local\":{\"Tier\":0}}");
                var docLocal=legacyDoc.Local;
                Check(!docLocal.AllowFastDocuments && docLocal.Tier==Tier.Fast && legacyDoc.ForDocument().Local.Tier==Tier.Balanced &&
                      docLocal.DocumentTiers.SequenceEqual(new[]{Tier.Balanced,Tier.Cloud}),"legacy selection profile keeps Fast locally and defaults documents to Balanced");
                int confirmations=0;
                Check(!Panels.SetFastDocuments(docLocal,true,()=>{confirmations++;return false;}) && confirmations==1 &&
                      !docLocal.AllowsDocument(Tier.Fast),"rejecting the risk prompt leaves Fast disabled");
                bool fastRejected=false;
                try {legacyDoc.ForDocument(Tier.Fast);} catch(Problem) {fastRejected=true;}
                Check(fastRejected,"reject stale Fast window commands");
                Check(Panels.SetFastDocuments(docLocal,true,()=>{confirmations++;return true;}) && confirmations==2 &&
                      legacyDoc.ForDocument().Local.Tier==Tier.Balanced && legacyDoc.ForDocument(Tier.Fast).Local.Tier==Tier.Fast &&
                      docLocal.DocumentTiers.SequenceEqual(Catalog.Tiers),"only explicit Fast requests are eligible after warning");
                var docReload=Options.Decode(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(legacyDoc));
                Check(!Panels.SetFastDocuments(docLocal,false,()=>{throw new Exception("unexpected prompt");}) &&
                      docReload.Local.AllowFastDocuments && !docLocal.AllowFastDocuments,"opt-in roundtrips, turning off needs no prompt");
                var cloudReader=DemoOptions();
                Check(cloudReader.ForDocument().Cloud && cloudReader.ForDocument().Engine==cloudReader.Engine &&
                      !cloudReader.ForDocument(Tier.Balanced).Cloud && cloudReader.Cloud,"document override leaves cloud settings intact");
                Check(Language.DirectionFor(1,"这是中文原文。")==1 && Language.DirectionFor(2,"It is in English.")==2 &&
                      Language.DirectionFor(0,"下载地址是https://example.org/reports/supplements/changes.pdf。")==2 &&
                      Language.DirectionFor(0,"THE SECTION HEADING 受试者 APPEARS IN SMALL TYPE.")==1 &&
                      Language.DirectionFor(0,"Send the note to analyst@example.com.")==1 &&
                      Language.DirectionFor(0,"请填写标识符participant.identifier和sample.population。")==2,
                      "explicit translation direction wins, identifiers are not prose");
                var localSense=new Options {Local=new PreferencesData {Tier=Tier.Fast}};
                Func<string,int,System.Collections.Generic.Dictionary<string,string>> extractSense=(q,dir)=>
                    Lexicon.Terms(localSense,q,dir).ToDictionary(t=>t.Key,t=>t.Value);
                var university=extractSense("Our college will publish the readmission rate next summer.",1);
                var patients=extractSense("University hospital patients had a high readmission rate.",1);
                Check(university["readmission rate"]=="复学率" && patients["readmission rate"]=="再入院率",
                      "readmission depends on the setting, including longer shared dictionary entries");
                Check(extractSense("These cohort studies compare mortality rate ratios.",1)["mortality rate ratios"]=="死亡率比" &&
                      extractSense("The event rate difference among patients was small.",1)["event rate difference"]=="事件发生率差",
                      "preserve the full endpoint rather than splitting off the measure");
                Check(extractSense("Our confidence interval did not exclude 0.",1).Values.Contains("置信区间不排除0") &&
                      extractSense("The credible interval still crossed 1.",1).Values.Contains("可信区间仍跨越1") &&
                      extractSense("The CI did not cross 0.",1).Values.Contains("CI未跨越0"),
                      "distinguish non-exclusion from crossing a bound");
                var contextualTerms=extractSense("全队列随访共12,600人月，未排除残余混杂。",2);
                Check(contextualTerms["12,600人月"]=="12,600 person-months" && contextualTerms["残余混杂"]=="residual confounding" &&
                      !extractSense("有32人年龄相同，其中4人月薪相同。",2).Keys.Any(t=>t.EndsWith("人年")||t.EndsWith("人月")),
                      "person-time and confounding in clinical prose only");
                Check(StatisticalValues.Review("累计观察时间为488人年。","We observed 488 people.")!=null &&
                      StatisticalValues.Review("累计观察时间为488人年。","Follow-up was 488 person-years.")==null &&
                      StatisticalValues.Review("每12人中就有1人年收入较低。","One out of twelve has a lower annual income.")==null,
                      "a person-time denominator never becomes a simple head count");
                Check(StatisticalValues.Review("风险比为0.42，相对风险为0.54。","The risk ratio was 0.42 and the relative risk was 0.54.")!=null &&
                      StatisticalValues.Review("风险比为0.42，相对风险为0.54。","The hazard ratio was 0.42 and relative risk 0.54.")==null &&
                      StatisticalValues.Review("风险比（RR）为0.42。","The risk ratio (RR) was 0.42.")==null &&
                      StatisticalValues.Review("A 95% confidence interval for stock prices.","股价的95%置信区间。")==null,
                      "ambiguous abbreviations are flagged for comparison without forcing the model");
                Check(extractSense("使用Cox比例风险模型推算的风险比为1.02。",2)["风险比"]=="hazard ratio" &&
                      extractSense("风险比（RR）为1.01。",2)["风险比"]=="risk ratio",
                      "the named model or explicit abbreviation supplies a measure sense");
                Check(!extractSense("风险比（HR）与风险比（RR）的含义不同。",2).ContainsKey("风险比"),
                      "one-to-many wording cannot be resolved by a shared replacement");
                Check(StatisticalValues.LostClinicalSubject("随访累计73人年，未发现严重不良事件。","73 person-years of follow-up were not found.") &&
                      StatisticalValues.LostClinicalSubject("随访7人日，无新增事件。","We observed new events over 7 person-days.") &&
                      !StatisticalValues.LostClinicalSubject("随访7人日，无新增事件。","No new events were recorded in 7 person-days.") &&
                      !StatisticalValues.LostClinicalSubject("随访7人日，观察到新的事件。","We saw new events during 7 person-days.") &&
                      !StatisticalValues.LostClinicalSubject("只汇报了部分事件。","Only some events were reported."),
                      "audit the negated object separately from the follow-up denominator");
                Check(StatisticalValues.CountedLimit("The CI excluded 1 but included 0.9.","CI排除了1个，但包含0.9。") &&
                      StatisticalValues.CountedLimit("The prediction interval included 0.","预测区间包含0例。") &&
                      !StatisticalValues.CountedLimit("Our CI included 1.1.","区间包含1.1个单位。") &&
                      !StatisticalValues.CountedLimit("The interval included 1 participant.","该区间内有1名受试者。") &&
                      !StatisticalValues.CountedLimit("The CI excluded 1.","置信区间排除了1。"),
                      "reject count classifiers attached to plain interval bounds, preserve actual quantities");
                Check(StatisticalValues.RegressionTerm("Cox比例风险模型")=="Cox proportional hazards model" &&
                      StatisticalValues.RegressionTerm("Cox回归模型")=="Cox regression model" &&
                      !extractSense("采用Cox回归模型计算。",2).ContainsKey("Cox回归模型") &&
                      StatisticalValues.WrongRegression("采用Cox回归估计。","Cox returns to estimate.") &&
                      !StatisticalValues.WrongRegression("他解释了Cox回归模型。","He explained the Cox regression model.") &&
                      !StatisticalValues.WrongRegression("Cox回归家庭。","Cox returns home."),
                      "retry a named regression only on evidence of an everyday return verb");
                Check(StatisticalValues.LimitWording("The two confidence intervals included 0.","置信区间在两组中均包含0 个。")=="置信区间在两组中均包含0。" &&
                      StatisticalValues.LimitWording("The intervals included 0 observations.","区间内有0个。")=="区间内有0个。" &&
                      TranslationAudit.MissingMedian("The median dose was 80 mg.","平均剂量为80 mg。") &&
                      !TranslationAudit.MissingMedian("The median dose was 80 mg.","中位剂量为80 mg。"),
                      "audit interval reference values and median labels independently");
                Check(StatisticalValues.Review("随访时间不到30人周。","The follow-up period was not 30 person-weeks.")!=null &&
                      StatisticalValues.Review("随访时间不到30人周。","The follow-up period was less than 30 person-weeks.")==null &&
                      TranslationAudit.Semantic("随访期间有多人失访。","Several people missed the visit.")!=null,
                      "review less-than claims and attrition translated as a missed appointment");
                Check(StatisticalValues.LimitWording("The CI excludes 1 but includes 0.8.","该CI排除1个，但包含0.8。")=="该CI排除1，但包含0.8。" &&
                      StatisticalValues.LimitWording("The prediction interval included 0.","预测区间包含了0 个。")=="预测区间包含了0。" &&
                      StatisticalValues.LimitWording("The CI excluded 1.","CI排除了1个月。").Contains("1个月") &&
                      StatisticalValues.LimitWording("The CI excluded 1.","CI排除了0个。").Contains("0个") &&
                      StatisticalValues.LimitWording("The CI included 1, out of 30 patients.","CI包含1个，30名患者。").Contains("1个") &&
                      StatisticalValues.LimitWording("The interval included 1 admission.","区间包含1个。").Contains("1个") &&
                      StatisticalValues.LimitWording("The CI included 1.04.","CI包含1个。").Contains("1个"),
                      "clean only an isolated redundant classifier with an unambiguous matched bound");
                Check(extractSense("A coupon for the second order arrived by e-mail.",1).Values.Contains("第二笔订单") &&
                      extractSense("The system is described by a second order differential equation.",1).Values.Contains("二阶") &&
                      !extractSense("A first order from the court concerned a first order derivative.",1).ContainsKey("first order"),
                      "distinguish orders in purchases, mathematics and conflicting clauses");
                Check(extractSense("Taxonomists placed the species in the third order.",1).Values.Contains("第三个目") &&
                      !extractSense("Our first order of business was dinner.",1).Values.Contains("第一目") &&
                      !extractSense("An unusual first order was recorded.",1).ContainsKey("first order"),
                      "an ambiguous specialist rank is never a context-free sentence override");
                Check(extractSense("The estimates were adjusted for age, treatment and centre.",1).Values.Contains("研究中心") &&
                      !extractSense("We adjusted for the center of gravity in all patients.",1).Values.Contains("研究中心") &&
                      !extractSense("The patient drove to the city center after treatment.",1).Values.Contains("研究中心"),
                      "a study site is distinct from a physical or geographical center");
                Check(extractSense("The study centre reported the number of withdrawals.",1).Values.Contains("退出人数") &&
                      !extractSense("The participating center recorded the number of withdrawals at the bank.",1).Values.Contains("退出人数"),
                      "distinguish clinical withdrawals from bank transactions");
                Check(extractSense("Infants younger than 9 months were assessed.",1).Values.Any(v=>v.Contains("小于9个月")) &&
                      extractSense("Adults no younger than 47 years were assessed.",1).Values.Any(v=>v.Contains("至少为47岁")) &&
                      extractSense("Men were not older than 69 years.",1).Values.Any(v=>v.Contains("不超过69岁")) &&
                      !extractSense("We retained only files older than 27 years.",1).Values.Any(v=>v.Contains("岁")),
                      "age, month thresholds and file age retain the unit and endpoint");
                Check(!extractSense("Mean age at baseline was 4 years lower in the trial.",1).Values.Any(v=>v.Contains("为 4 岁")) &&
                      !extractSense("The patients were older than 12 hours.",1).Values.Any(v=>v.Contains("12岁")) &&
                      !extractSense("The children were younger than 13 at enrollment in school.",1).Values.Any(v=>v.Contains("入组")),
                      "avoid inferring absolute age, years or a study from unrelated comparisons");
                Check(Language.Review("Infants no younger than 12 weeks could participate.","年龄至少为12周的婴儿可参与。")==null &&
                      Language.Review("Infants no younger than 12 weeks could participate.","婴儿年龄小于12周可参与。")!=null &&
                      !extractSense("Students were at a study center before their exams.",1).Values.Contains("研究中心") &&
                      !extractSense("Patients older than 99% of our sample were rare.",1).Values.Any(v=>v.Contains("99岁")),
                      "protect non-year ages without treating scores or study rooms as clinical thresholds");
                Check(Language.Review("Volunteers younger than 32 were selected.","选择了年龄小于32岁的志愿者。")==null &&
                      Language.Review("Adults no younger than 33 years could apply.","年龄至少为33岁的成年人可以申请。")==null &&
                      Language.Review("Adults no younger than 33 years could not apply.","年龄至少为33岁的成年人可以申请。")!=null &&
                      Language.Review("Adults no younger than 33 years could apply.","未满33岁的成年人可以申请。")!=null &&
                      Language.Review("Volunteers younger than 32 years were selected.","选择了32岁以下的志愿者。")!=null &&
                      Language.Review("Volunteers younger than 32 were selected.","选择了年龄小于34岁的志愿者。")!=null,
                      "age validation accepts equivalent limits while detecting inverted signs, lost negations and changed values");
                Check(extractSense("新会员首次下单打六折。",2).Values.Contains("New members get 40% off their first order") &&
                      extractSense("今天下单立省28元。",2).Values.Contains("Order today and save 28 yuan") &&
                      Language.Review("新会员首次下单打六折。","New members get 40% off their first order.")==null &&
                      Language.Review("新会员首次下单打六折。","New members get 60% off their first order.")!=null &&
                      !extractSense("请在订单上填写省份。",2).Values.Any(v=>v.Contains("save")),
                      "scope rates and discounts to an explicit offer and retain customer eligibility");
                Lexicon.Change(new[]{new[]{"second order","客户指定用法"},new[]{"clinical center","临床分部"}});
                try {
                    var choice=extractSense("The shop delivered a second order.",1);
                    var site=extractSense("Results changed after adjustment for clinical center.",1);
                    Check(choice["second order"]=="客户指定用法" && site["clinical center"]=="临床分部" &&
                          !site.Keys.Any(k=>k.StartsWith("adjustment for")),"personal terms take priority over nested hints");
                } finally {Lexicon.Change(new[]{new[]{"second order",""},new[]{"clinical center",""}});}
                Check(ReadingLanguage.ReviewPassage("He waited 14 h and 3 min.","他等了14小时3分钟。")==null &&
                      ReadingLanguage.ReviewPassage("He waited 14 h and 3 min.","他等了14分钟3小时。")!=null &&
                      ReadingLanguage.ReviewPassage("The outage lasted 30s.","中断持续了30。")!=null &&
                      ReadingLanguage.ReviewPassage("The ticket is valid for 3d.","车票有效期为3。")!=null,
                      "only the duration comparison expands abbreviations and checks a missing unit");
                Check(ReadingLanguage.ReviewPassage("December 08, 2018","2018年12月8日")==null &&
                      ReadingLanguage.ReviewPassage("December 08, 2018","2018年8月12日")!=null &&
                      ReadingLanguage.ReviewPassage("February 29, 2019","2019年2月29日")!=null &&
                      ReadingLanguage.ReviewPassage("We met on Apr 3, 2020 and paid 75%.","我们于2020年4月3日见面并支付了79%。")!=null,
                      "compare complete valid dates and keep other amounts independent");
                string repeated=String.Join(" ",Enumerable.Range(1,120).Select(n=>n.ToString()))+" ";
                string detail=Language.Review(repeated+"13% 18",repeated+"31% 18");
                Check(detail.Contains("121 项") && detail.Contains("13% → 31%") && detail.Length<80 &&
                      Language.Review(repeated+"31% 18",repeated+"31% 18")==null,
                      "show the first changed mark beyond a long common prefix");
                Check(Language.Review("28 88 28","88 28 28").Contains("顺序") &&
                      !Language.Review("28 88 28","88 28 88").Contains("顺序") &&
                      Language.Review("8 8 9","8 9").Contains("在译文中未匹配") &&
                      Language.Review("8 9","8 8 9").Contains("在原文中未匹配"),
                      "distinguish permutation, changed multiplicity and unmatched side");
                string linkHint=Language.Review("https://example.org/start?name=sample","https://example.org/end?name=other");
                Check(linkHint.Contains("网址") && !linkHint.Contains("example.org") && !linkHint.Contains("name="),
                      "avoid repeating addresses or URL parameters in the warning");
                Check(ReadingLanguage.ReviewPassage("FIGURE","图")==null &&
                      ReadingLanguage.ReviewPassage("FIGURE","表")!=null &&
                      ReadingLanguage.ReviewPassage("The 1960s were memorable.","1960年代令人难忘。")==null &&
                      ReadingLanguage.ReviewPassage("SD","标准差")!=null,
                      "exact page labels are distinct from potentially ambiguous abbreviations");
                localSense.Local.Disabled=new[]{"quick"};
                Check(!extractSense("My first order shipped.",1).Values.Contains("第一笔订单"),
                      "disabled context glossary cannot inject commercial language");
                Check(!extractSense("A school announced a new readmission rate.",1).Values.Contains("复学率"),
                      "disabled glossary does not override the model with a contextual hint");
                var glossary=new Options();
                glossary.Local.Disabled=Lexicon.DefaultOrder.Where(t=>t!="base" && t!="extra").ToArray();
                var chest=Lexicon.Find(glossary,"pneumotomy");
                var eye=Lexicon.Find(glossary,"trabeculectomy");
                Check(chest.Primary=="肺切开术" && chest.Sources.Contains("基础版记录 538821") &&
                    !chest.Sources.Contains("肺压计") && eye.Primary=="小梁切除术" &&
                    eye.Sources.Contains("基础版记录 709901") && !eye.Sources.Contains("泸帘"),
                    "ECDICT fixes require exact original gloss and leave base and extended data untouched");
                Check(!Catalog.Items["extra"].Installed || (chest.Sources.Contains("扩展版") && eye.Sources.Contains("扩展版")),
                    "the extended dictionary can present corrected senses with the same source marker");
                string sharedFolder=Catalog.Data;
                Lexicon.Close();
                try {
                    Catalog.Data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"marker-profile-"+Guid.NewGuid().ToString("N"));
                    Lexicon.Change(new[]{new[]{"test header","测试标题"}});
                    var revision=Lexicon.Generation;
                    Lexicon.Close();
                    LocalEngine.InlineChecks(Check);
                MarkerProbes().GetAwaiter().GetResult();
                    Check(revision>0 && revision==Lexicon.Generation,"first cache key reads the prior glossary revision even before warmup");
                    RevisionProbes().GetAwaiter().GetResult();
                    PatentHeadingProbes().GetAwaiter().GetResult();
                    SpecialtyChecks();
                    var labels=new Options();
                    Check(Lexicon.Find(labels,"laparotomy").Primary=="开腹术" && Lexicon.Find(labels,"laparoscopy").Primary=="腹腔镜检查" &&
                        Lexicon.Find(labels,"trabeculotomy").Primary=="小梁切开术" && Lexicon.Find(labels,"开腹术").Primary.Contains("laparotomy"),
                        "distinct incision and endoscopy entries are available in both directions");
                    var estimates="Both risk ratio and hazard ratio are reported with the odds ratio.";
                    var qonly=new Options();
                    qonly.Local.Disabled=Lexicon.DefaultOrder.Where(t=>t!="quick").ToArray();
                    var nestedKeys=Lexicon.Terms(qonly,"The adjusted odds ratio was 1.20, while the odds ratio for controls was 1.05.",1)
                        .ToDictionary(p=>p.Key,p=>p.Value);
                    Check(nestedKeys.ContainsKey("adjusted odds ratio") && nestedKeys.ContainsKey("odds ratio"),
                          "a separate shorter statistic remains available to the engines");
                    Check(Lexicon.Find(qonly,"risk ratio").Primary=="相对风险" && Lexicon.Find(qonly,"hazard ratio").Primary=="风险比" &&
                          Lexicon.Find(qonly,"odds ratio").Primary=="比值比","separate RR, HR and OR in the built-in clinical cards");
                    foreach(var use in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                        labels.Local.Tier=use;
                        var measures=Language.Prepare(labels,estimates,TranslationMode.Auto).Terms;
                        Check(measures["risk ratio"]=="相对风险" && measures["hazard ratio"]=="风险比" && measures["odds ratio"]=="比值比",
                              "all three effect measures remain distinct for "+use);
                    }
                    Lexicon.Change(new[]{new[]{"risk ratio","相对危险度"}});
                    Check(Language.Prepare(labels,estimates,TranslationMode.Auto).Terms["risk ratio"]=="相对危险度",
                          "personal terminology overrides the statistical default");
                    Lexicon.Change(new[]{new[]{"risk ratio",""}});
                    var comparison="The appendix lists gastrectomies and visits for gastroscopy.";
                    foreach(var use in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                        labels.Local.Tier=use;
                        var probe=Language.Prepare(labels,comparison,TranslationMode.Auto);
                        Check(probe.Terms["gastrectomies"]=="胃切除术" && probe.Terms["gastroscopy"]=="胃镜检查" &&
                            (use!=Tier.Cloud || (probe.Prompt.Contains("胃切除术") && probe.Prompt.Contains("胃镜检查") && !probe.Prompt.Contains("开腹术"))),
                            "only matching procedure names reach "+use);
                    }
                    Lexicon.Change(new[]{new[]{"gastrectomy","胃部切除手术"}});
                    Check(Language.Prepare(labels,comparison,TranslationMode.Auto).Terms["gastrectomies"]=="胃部切除手术",
                        "personal procedure names outrank curated translations for plural forms");
                    labels.Local.Disabled=new[]{"quick","user"};
                    Check(!Language.Prepare(labels,comparison,TranslationMode.Auto).Terms.ContainsKey("gastroscopy"),
                        "turning off the project glossary removes its procedure hints");
                } finally {Lexicon.Close();Catalog.Data=sharedFolder;}
                Check(Language.Review("Sales grew by 4.2%.","销售额增长至4.2%。")!=null &&
                    Language.Review("Sales grew to 4.2%.","销售额增长了4.2%。")!=null &&
                    Language.Review("The rate fell to 5%.","比率下降至5%。")==null &&
                    Language.Review("The rate fell by 5%.","比率下降了5%。")==null,"percentage change versus final level");
                Check(Language.Review("Ages ranged from 18 to 28 years.","年龄为18至28岁。")==null &&
                    Language.Review("It took over 14 years.","历时14多年。")==null,"plural ages and elapsed years");
                Check(Expressions.Hints("That remix really slaps!").Any() &&
                    !Expressions.Hints("She slaps him across the face.").Any() &&
                    !Expressions.Hints("An officer asked what happens when it slaps the water.").Any() &&
                    Expressions.Hints("My bus is running late.").Any() &&
                    !Expressions.Hints("He was running late last night.").Any() &&
                    !Expressions.Hints("Can the cashier give me a rain check for this item?").Any(),"literal safeguards for praise, transit and shopping");
                Check(TranslationAudit.ReversedContrast("No difference was detected, even after adjustment.","未见差异，即使调整后仍会出现。") &&
                    !TranslationAudit.ReversedContrast("No difference was detected, even after adjustment.","即使调整后也未见差异。") &&
                    TranslationAudit.ReversedContrast("Only observers, not participants, knew the order.","而非受试者知道顺序。"),"contradicted negative and deleted subject are reviewable");
                Check(TranslationStyle.Genre("A device of claim 152.")=="patent" && TranslationStyle.Genre("The passengers filed a claim.")!="patent",
                    "multi-digit patent references and ordinary claims");
                Check(Language.Review("Children aged 7–13 years","7至13 岁的儿童")==null &&
                    Language.Review("From 7 to 13 weeks","7 至 -13 周")!=null,"positive time spans and signed values remain distinct");
                Check(Language.Review("At α = 0.05","当α=0.05时")==null && Language.Review("At α = 0.05","当β=0.05时")!=null,
                    "statistical labels are distinct even with identical numeric values");
                foreach(string[] link in new[]{
                    new[]{"Mean age was 52.0 years; median age was 47 years.","中位年龄为47岁，平均年龄为52岁。","中位年龄为52岁，平均年龄为47岁。"},
                    new[]{"标准偏差为5.20，标准误为1.2","SE 1.2, SD 5.2","SE 5.20, SD 1.20"},
                    new[]{"Standard error of the mean: 0.19 (standard deviation: 1.61).","标准差1.61，均值的标准误0.19。","标准差0.19，均值的标准误1.61。"},
                    new[]{"置信区间为0.61–0.89，预测区间为0.32–1.18。","Prediction interval: 0.32–1.18, CI 0.61–0.89","Prediction interval: 0.61–0.89, CI 0.32–1.18"},
                    new[]{"Lower confidence limit = −3.00; upper limit = 2.","上限为2，下限为-3。","上限为−3，下限为2。"},
                    new[]{"几何均数约为12，算术均数约为15。","Arithmetic mean 15, geometric mean 12","Arithmetic mean 12, geometric mean 15"},
                    new[]{"Variance 1,024, SD 32.","标准差为32，方差为1024。","标准差为1024，方差为32。"},
                    new[]{"Median 37 (IQR 6) days","四分位距为6天，中位数为37天。","四分位距为37天，中位数为6天。"}}) {
                    Check(!StatisticalValues.Swapped(link[0],link[1]) && !StatisticalValues.Swapped(link[1],link[0]) &&
                           StatisticalValues.Swapped(link[0],link[2]) && StatisticalValues.Swapped(link[2],link[0]) &&
                           Language.Review(link[0],link[2])=="请核对统计指标与数值的对应关系",
                           "distinguish reordered clauses from swapped statistical values · "+link[0]);
                }
                Check(!StatisticalValues.Swapped("The SD was 7, the SE was 3 and the SD was 3 elsewhere.","这里标准差为3，标准误为7。") &&
                      !StatisticalValues.Swapped("Mean and median were 2 and 3.","中位数为2，平均值为3。") &&
                      !StatisticalValues.Swapped("Mean = 2, median = 2.","中位数为2，均值为2。") &&
                      !StatisticalValues.Swapped("Mean age was 36, median age was 38.","平均年龄为38岁，中位年龄未报告。") &&
                      !StatisticalValues.Swapped("Median 1e3, mean 4","均值为1，中位数为4。"),
                      "abstain on missing, repeated, tied or unsupported statistical assignments");
                Check(Language.Review("Mean score 43; median score 57.","中位得分57，平均得分43。")==null &&
                      Language.Review("Mean age 54 years; median age 42 years.","中位年龄42岁，平均年龄54岁。")==null &&
                      Language.Review("Mean 43 mg; median 57 g.","中位数57毫克，均值43克。")!=null &&
                      Language.Review("Group A: 9. Group B: 12.","甲组12，乙组9。")!=null &&
                      Language.Review("Mean 11.0; median 12.4.","中位数12.4，均值11。")!=null,
                      "labelled reordering cannot hide unequal units, group swaps or a change in precision");
                Check(Language.Review("The rate fell by 3 percentage points from 19% to 16%.","比率从19%降至16%，下降了3个百分点。")==null &&
                      Language.Review("The rate fell by 3 percentage points from 19% to 16%.","比率从16%降至19%，下降了3个百分点。")!=null &&
                      Language.Review("The rate fell by 3 percentage points from 19% to 16%.","比率从19%降至16%，下降了4个百分点。")!=null &&
                      Language.Review("The change was 2.1 percentage points, or 8 percent.","变化为2.1个百分点，或8%。")==null &&
                      Language.Review("The change was 12 percent.","变化为12个百分点。")!=null,
                      "percent, points, and reordered changes preserve distinct rates and direction");
                Check(Language.Review("95% confidence interval 0.22–1.09, 90% prediction interval 0.17–1.31","95%置信区间0.22至1.09,90%预测区间0.17至1.31")==null &&
                      Language.Review("The rate was 1,032.25%.","比率为1032.25%。")==null &&
                      Language.Review("The rate was 1,032.25%.","比率为1.03225%。")!=null,
                      "comma before a second interval is not a decimal separator");
                Check(Language.Review("这个结果可能改变。","There is a possibility that this result will change.")==null &&
                      Language.Review("这个结果可能改变。","The result will change.")!=null,
                      "nominal expression of possibility retains uncertainty");
                var bilingual=new System.Collections.Generic.Dictionary<string,string>();
                StatisticalValues.ChineseTerms("报告后验分布、后验中位数和95%可信区间。",bilingual,false);
                Check(bilingual["后验分布"]=="posterior distribution" && bilingual["后验中位数"]=="posterior median" &&
                      bilingual["可信区间"]=="credible interval","posterior evidence licenses the Bayesian interval term");
                bilingual.Clear();
                StatisticalValues.ChineseTerms("这份旧报告列出了可信区间。",bilingual,true);
                Check(!bilingual.ContainsKey("可信区间") &&
                      StatisticalValues.ChangedInterval("后验分布给出了可信区间。","The posterior distribution gives a confidence interval.") &&
                      StatisticalValues.ChangedInterval("A credible interval was calculated.","已计算置信区间。") &&
                      !StatisticalValues.ChangedInterval("同时给出后验可信区间和置信区间。","A credible interval and a confidence interval are available.") &&
                      !StatisticalValues.ChangedInterval("The credible interval was reported.","报告了可信区间。"),
                      "unqualified or mixed-source interval names remain context dependent");
                StatisticalValues.EnglishTerms("The event rate ratio and rate difference per 10,000 person-months were reported.",bilingual,true);
                Check(bilingual["rate ratio"]=="率比" && bilingual["rate difference"]=="率差" &&
                      bilingual["per 10,000 person-months"]=="每10,000人月","person-time denominator and rate measures retain their units");
                bilingual.Clear();
                StatisticalValues.EnglishTerms("Interest rate difference after fees and a small benefit from the deposit.",bilingual,true);
                StatisticalValues.EnglishTerms("The school discussed readmission after a long absence.",bilingual,true);
                Check(bilingual.Count==0,"banking and higher education do not force clinical senses");
                Check(!Lexicon.Shadowed("The adjusted odds ratio and odds ratio",new[]{"adjusted odds ratio"},"odds ratio") &&
                      !Lexicon.Shadowed("odds ratio, adjusted odds ratio",new[]{"adjusted odds ratio"},"odds ratio") &&
                      Lexicon.Shadowed("adjusted odds ratio; pooled odds ratio",new[]{"adjusted odds ratio","pooled odds ratio"},"odds ratio") &&
                      Lexicon.Shadowed("unadjusted odds ratio",new[]{"odds ratio"},"unadjusted odds ratio") &&
                      Lexicon.Shadowed("综合比值比和调整比值比",new[]{"综合比值比","调整比值比"},"比值比") &&
                      !Lexicon.Shadowed("合并比值比及比值比",new[]{"合并比值比"},"比值比"),
                      "nested glossary terms respect phrase boundaries and earlier shorter entries");
                foreach(var testMoney in new[]{
                    new[]{"退款12,050.20元。","12,050.20 yuan","$12,050.20"},
                    new[]{"票价1美元。","1 US dollar","1 yuan"},
                    new[]{"需支付900港元。","900 Hong Kong dollars","900 US dollars"},
                    new[]{"利息为5.60欧元。","5.60 euros","5.60 yuan"},
                    new[]{"持有70日元。","70 yen","70 euros"},
                    new[]{"租金为240英镑。","240 pounds","240 US dollars"}}) {
                    Check(Magnitude.ExplicitMoney(testMoney[0]) && Magnitude.ExpandForModel(testMoney[0]).Contains(testMoney[1]) &&
                          Magnitude.Matches(testMoney[0],testMoney[1]) && !Magnitude.Matches(testMoney[0],testMoney[2]),
                          "explicit monetary amount keeps currency and digits · "+testMoney[1]);
                }
                Check(!Magnitude.ExplicitMoney("这是3元一次方程，包括两种元素。") &&
                      !Magnitude.ExplicitMoney("采购10元件和5元素探头。") &&
                      !Magnitude.ExplicitMoney("2026年元旦") && Magnitude.Matches("重量为6磅","The parcel was 6 pounds.") &&
                      !Magnitude.Matches("原价580元，现价450元。","The original price was $580, now 450 yuan.") &&
                      Magnitude.Matches("50元与90美元", "50 yuan and 90 US dollars") &&
                      !Magnitude.Matches("50元与90美元", "50 US dollars and 90 yuan"),
                      "money audit distinguishes missing currencies and ordinary non-money units");
                var contextual=new System.Collections.Generic.Dictionary<string,string>();
                StatisticalValues.EnglishTerms("A car ended up on the median near a bend.",contextual,true);
                Check(contextual["median"]=="中央隔离带","road median in a traffic context");
                contextual.Clear();
                StatisticalValues.EnglishTerms("Median speed for the 15 vehicles was 58 km/h. The meeting used Greenwich Mean Time.",contextual,true);
                StatisticalValues.ChineseTerms("比较两组的风险比，检查结构差异。",contextual,false);
                Check(contextual.Count==0,"ambiguous risk ratio, time zones and median speed do not force a single sense");
                StatisticalValues.ChineseTerms("调整前的比值比为0.42，调整后为0.52，四分位距为7。",contextual,true);
                Check(contextual["调整前的比值比"]=="unadjusted odds ratio" && contextual["调整后"]=="the adjusted odds ratio" &&
                      contextual["四分位距"]=="interquartile range","explicit adjustment modifies the corresponding measure");
                contextual.Clear();
                StatisticalValues.ChineseTerms("调整前的优势比为1.11，调整后访视由护士负责。",contextual,true);
                Check(contextual.Count==1 && !contextual.ContainsKey("调整后"),"unrelated following clause receives no implied numerical label");
                Check(Language.Review("Three patients with ITP","3 例 ITP 患者")==null &&
                    Language.Review("Three patients with ITP","4 例 ITP 患者")!=null && Language.Review("2 groups","两组")==null &&
                    Language.Review("GPUs","GPU")==null && Language.Review("The GPU","CPU")!=null,"count words and plural abbreviations compare equivalent values only");
                Check(ReadingLanguage.Reference("https://doi.org/10.1234/placeholder PMID: 12345678 13.") &&
                    ReadingLanguage.Reference("J Example Biol 2023; 19: e3127.") &&
                    ReadingLanguage.Reference("Smith A, Jones EL, Zhang C, et al. (2018) Title.") &&
                    !ReadingLanguage.Reference("https://example.org/index。图示如下") && !ReadingLanguage.Reference("10.1000/foo，文中提到") &&
                    !ReadingLanguage.Reference("In 2012, Smith et al. reported a finding.") && !ReadingLanguage.Reference("The DOI is 10.1234/test."),
                    "preserve standalone citations, still translate surrounding prose");
                const string citation1="Kumar R. Public spaces in spring. Example Quarterly. 2004; 12:81–89. doi:10.1234/abcd";
                const string citation2="Zhao XJ, Ball S. A second study of public spaces. Sample Reviews. (2014) 6:122–38.";
                string numbered="[11] "+citation1+" [12] "+citation2;
                Check(ReadingLanguage.Reference(numbered) && ReadingLanguage.Reference("References 11. "+citation1+" 12. "+citation2) &&
                    ReadingLanguage.Reference("<b2>11.</b2> "+citation1+" 12. "+citation2),"numbered citations across rich-text markers");
                string column=String.Join(" ",Enumerable.Range(1,15).Select(n=>n+". "+(n%2==0?citation1:citation2)));
                Check(column.Length>1100 && ReadingLanguage.Reference(column),"full reference column retained without a length cutoff at 1100");
                Check(ReadingLanguage.Reference("Third Magazine. 2009; 10:211-219. "+numbered) &&
                    ReadingLanguage.Reference(citation1+" "+citation2+" https://doi.org/10.1234/second"),"split column and unnumbered publication metadata");
                // A page break can drop the final volume number, while a PDF
                // text layer may jumble the next reference number into a DOI.
                string cleanColumn=String.Join(" ",Enumerable.Range(1,5).Select(n=>n+". "+citation1))+" ";
                string broken="44. "+citation1+" "+citation2+" 46. "+citation2+" 47. "+citation1+" 48. "+citation2;
                string hidden="44. "+citation1+" Page 45 of the new report differs from previous research. 46. "+citation2+" 47. "+citation1+" 48. "+citation2;
                Check(ReadingLanguage.Reference(broken) && !ReadingLanguage.Reference(hidden) &&
                    !ReadingLanguage.Reference(broken.Replace("46. ","49. ")),"recover a missing citation number only with independent metadata per lost entry");
                Check(ReadingLanguage.Reference(cleanColumn+"6. Franklin LM, Jin Q. Plant use over time. J Bot.") &&
                    ReadingLanguage.Reference(cleanColumn+"6. Fisher Q. Patterns on the coast. Estuary Res. 1993; 18") &&
                    ReadingLanguage.Reference(cleanColumn+"6. Hayes R. Across the plains. Ecology"),
                    "bibliographies ending mid-journal or mid-volume at a page break");
                Check(!ReadingLanguage.Reference(cleanColumn+"6. Liu V. Here we summarize the findings of the second survey.") &&
                    !ReadingLanguage.Reference(cleanColumn+"6. "+citation1+" Discussion") &&
                    !ReadingLanguage.Reference(cleanColumn+"6. "+citation2+" The main results differed. Summary") &&
                    !ReadingLanguage.Reference("Separate findings. "+cleanColumn+"6. Franklin LM. Freshwater samples. J Water."),
                    "do not suppress prose adjacent to dense citation metadata");
                Check(!ReadingLanguage.Reference("We compared surveys in 2011 and 2025. "+numbered) &&
                    !ReadingLanguage.Reference(numbered+" Our conclusion changed in 2024.") && !ReadingLanguage.Reference(numbered.Replace("[12]","[38]")),
                    "keep prose adjacent to references or nonconsecutive matches translatable");
                Check(!ReadingLanguage.Reference("1. The study was completed in 2013. 2. The second outcome was assessed in 2019. Data for both cohorts were published in 2022.") &&
                    !ReadingLanguage.Reference("During 2014 and 2017 we compared study 10.1234/one with study 10.1234/two. The work continued until 2020.") &&
                    !ReadingLanguage.Reference("We use results from [7] Park L, 2012; 11:210-218 and [8] West A, 2023; 21:14-21."),
                    "numbered findings and in-text literature citations still translate");
                Check(!ReadingLanguage.Reference("1. Group A grew fastest in 2018. 2. Group B changed little in 2019. 3. Group C remained stable (2020).") &&
                    !ReadingLanguage.Reference("１. Chen WA. Example. (2018) 12:52-73. ２. Chen WX. Another paper. (2014) 32:49-53."),
                    "numbered groups and unfamiliar numeral lists fall through without parse errors");
                Check(Language.Review("We study common conditions (e.g., asthma).","我们研究常见疾病（例如哮喘）。")==null &&
                    Language.Review("Total: 7 g","共 7")!=null,"example abbreviation is not a mass unit");
                foreach(var marker in new[]{"{v5}.00093","(3.{v6}2.038)","(n {v1})","p {v17}.0400","IL-{v32}",
                    "TNF-{v41}","{v3}.0042e-3%","</b6>.375","(12.{v18}.507)","{v9}.150％"}) {
                    string sample="The result "+marker+" was recorded.";
                    Check(DocumentBatch.Slots.Match(sample).Value==marker && DocumentBatch.Preserved(sample,"结果"+marker+"已记录。"),
                        "preserve the number or identifier touching "+marker);
                }
                foreach(var joined in new[]{"32 km{v8}","6.4 mm{v2}","2cm{v3}","5.6e-4 µm{v5}","Fe{v1}",
                    "Na{v2}","HCO{v6}","log{v8}","cos{v12}","sin{v3}"})
                    Check(DocumentBatch.Slots.Match("See "+joined+".").Value==joined,"keep notation with its index "+joined);
                Check(DocumentBatch.Slots.Match("The log{v2}Ratio was consistent.").Value=="log{v2}","preserve indexed operator before a label");
                foreach(var ordinary in new[]{"catalog{v1}","logged{v1}","log {v1}","We{v1}","In{v1}","log{v1}in","sincere{v1}","5 cm {v1}"})
                    Check(DocumentBatch.Slots.Match(ordinary).Value=="{v1}","avoid protecting adjacent prose "+ordinary);
                var measuredSlot=DocumentBatch.UnitSentence.Create("The pipe was {v7} meters long.");
                Check(measuredSlot!=null && measuredSlot.Request=="The pipe was 3.75 meters long." &&
                    measuredSlot.Restore("管道长3.75米。")=="管道长{v7}米。" &&
                    measuredSlot.Restore("管道长 3.75 公尺。")=="管道长 {v7} 公尺。","restore one local PDF quantity");
                foreach(var badUnit in new[]{"管道长3.5米。","管道长-3.75米。","管道长负 3.75米。","管道长3.75厘米。",
                    "管道长3.75米，3.75米。","约3.75米。","管道长3.75米，共8次。","3.75米…","3.75米{v9}","3.75米多。",
                    "3.75米/秒。","管道长3.75米²。","管道长3.75米以上。","管道长3.75米 ½。","3.75 meters."})
                    Check(measuredSlot.Restore(badUnit)==null,"reject altered local quantity "+badUnit);
                foreach(var ineligible in new[]{"The pipe was {v2} in long.","The pipe was {v2} to {v3} meters long.",
                    "The 3 pipes span {v2} meters.","The pipe was about {v2} meters long.","The pipe was at least {v2} meters long.",
                    "We waited {v2} hours per day.","We waited two days and {v2} hours.","The pipe was {v2} meters. We left.",
                    "The pipe was ½ plus {v2} meters long.","The pipe cost {v3} dollars.","The pipe was ±{v2} meters long."})
                    Check(DocumentBatch.UnitSentence.Create(ineligible)==null,"separate ambiguous PDF units "+ineligible);
                Check(!DocumentBatch.Preserved("p {v6}.0023 with correction.","p {v6}校正后为.0023") &&
                    !DocumentBatch.Preserved("(13.{v3}.06)","(13。{v3}.06)") &&
                    !DocumentBatch.Preserved("{v4}.001","{v4}0.001"),"reject moved, duplicated or mutated fractions");
                Check(DocumentBatch.Slots.Match("The value is 10.3{v1} and 4.5.").Value=="{v1}" &&
                    DocumentBatch.Slots.Match("Dose {v2} 15.1").Value=="{v2}","nonadjacent decimal values remain in context");
                Check(DocumentBatch.FormulaLink("and s")=="和 s" && DocumentBatch.FormulaLink("where α")=="其中 α" &&
                    DocumentBatch.FormulaLink("and samples")==null && DocumentBatch.FormulaLink("or Y₂")=="或 Y₂","short formula links retain case and indices");
                Check(Language.Review("Save 20% this week.","本周八折。")==null && Language.Review("Save 20% this week.","本周七折。")!=null &&
                    Language.Review("Get 15% off.","享八五折。")==null,"arithmetic discount equivalence retains incorrect-price warning");
                Check(Language.Review("TBH, I agree.","说实话，我同意。")==null && Language.Review("TBH, I agree.","我同意。")!=null,
                    "distinguish translated discourse markers from omitted abbreviations");
                var headingPlan=new Language();
                headingPlan.Terms["Molecular"]="分子";headingPlan.Terms["therapy"]="治疗";
                Check(LocalEngine.GlossaryTitle(headingPlan,"Molecular predictors of targeted therapy")=="靶向治疗的分子预测因素" &&
                    LocalEngine.GlossaryTitle(headingPlan,"Molecular predictors of targeted therapy are lacking")==null &&
                    LocalEngine.GlossaryTitle(headingPlan,"Molecular predictors of unknown therapy")==null,"only recombine fully recognized noun headings");
                Check(LocalEngine.DomainSenses("The function of these proteins dictates affinity.","蛋白的函数指令亲和力。")=="蛋白功能决定亲和力。" &&
                    LocalEngine.DomainSenses("T cells were counted as a function of time.","时间函数")=="时间函数" &&
                    LocalEngine.DomainSenses("This receptor blockade was transient.","受体封锁")=="受体阻断" &&
                    LocalEngine.DomainSenses("A naval blockade delayed delivery.","海上封锁")=="海上封锁" &&
                    LocalEngine.DomainSenses("Save 12% today.","今天保存12%")=="今天节省12%" &&
                    LocalEngine.DomainSenses("Save 12% of the files.","保存12%的文件")=="保存12%的文件","context disambiguates medical and everyday senses");
                Check(TranslationAudit.EnglishCounts("新增5份报告","Five new reports")=="5 new reports" &&
                    TranslationAudit.EnglishCounts("查询12位受试者","twelve subjects")=="12 subjects" &&
                    TranslationAudit.EnglishCounts("涉及2份报告","twenty-two reports")=="twenty-two reports" &&
                    TranslationAudit.EnglishCounts("涉及2份报告","one hundred and two reports")=="one hundred and two reports" &&
                    TranslationAudit.EnglishCounts("涉及2份报告","three reports")=="three reports" &&
                    TranslationAudit.EnglishCounts("涉及2份报告","two reports and two papers")=="two reports and two papers" &&
                    TranslationAudit.EnglishCounts("有1.5个样本","five samples")=="five samples","preserve equivalent count notation, never supply or infer a value");
                Check(Language.Review("18 cm² and 19 km","18 平方厘米和 19 公里")==null && Language.Review("18 cm²","18 厘米")!=null &&
                    Language.Review("0.9 g/mL","0.9 克/毫升")==null,"preserve exponents and ratios in equivalent localized units");
                Check(Language.Review("From 2002–2016","从 2002 年至 2016 年")==null && Language.Review("from -3 to -2","从3到2")!=null,
                    "calendar spans are not negative numbers");
                Check(Expressions.Hints("The forecast aged like milk.").Any() && !Expressions.Hints("That dairy product aged like milk.").Any() &&
                    !Expressions.Hints("The cat is on the fence.").Any(),"context-aware idioms skip literal food and garden descriptions");
                Check(!Expressions.Hints("Prices may drop by 25%.").Any() && Expressions.Hints("Could you drop by tomorrow?").Any(),"quantity change is not a visit");
                Check(Language.Review("请提前十分钟到场。","Please arrive 10 minutes early.")==null && Language.Review("请提前十分钟到场。","Please arrive 15 minutes early.")!=null,"compare verbal duration with numeric equivalent only");
                Check(Language.Review("两组的平均年龄分别为 51 岁和 53 岁。","The average ages were 51 and 53 years.")==null &&
                    Language.Review("两组的平均年龄分别为 51 岁和 53 岁。","The average ages were 53 and 51 years.")!=null,"shared age units preserve order");
                Check(Language.Review("The median was 36 years.","中位数为36岁。")!=null &&
                    Language.Review("The median age was 36 years.","中位年龄为36岁。")==null,"no implicit age");
                var shared=new Options();
                var regional=new Options();
                var localEnzyme=Lexicon.Find(regional,"enzymes");
                Check(Lexicon.Find(regional,"enzyme").Primary=="酶" && localEnzyme.Primary=="酶类" && localEnzyme.Sources.Contains("酵素") &&
                    Lexicon.Find(regional,"hemoglobin").Primary=="血红蛋白" &&
                    Lexicon.Find(regional,"prevalence").Primary.StartsWith("患病率") &&
                    Lexicon.Find(regional,"cohort").Primary.StartsWith("队列") &&
                    Lexicon.Find(regional,"sepsis").Primary=="脓毒症","recognized regional alternatives keep their original labels and use shared plurals");
                Check(Lexicon.Find(regional,"gene expression").Primary.StartsWith("基因表达") &&
                    Lexicon.Find(regional,"metabolic syndrome").Primary=="代谢综合征" &&
                    Lexicon.Find(regional,"DNA sequencing").Primary.StartsWith("DNA测序"),
                    "mainland equivalents for phrases and abbreviations");
                Check(Lexicon.Find(regional,"AIDS").Primary.Contains("获得性免疫缺陷综合征") &&
                Lexicon.Find(regional,"AIDS").Sources.Contains("後天免疫不全症候群") &&
                Lexicon.Find(regional,"normal saline").Primary=="生理盐水" &&
                Lexicon.Find(regional,"cytokines").Primary=="细胞因子" &&
                Lexicon.Find(regional,"hypothalamus").Primary=="下丘脑" &&
                Lexicon.Find(regional,"pituitary gland").Primary=="垂体","verify dictionary source-specific names and plurals");
            var onlyPharma=new Options();
            onlyPharma.Local.Disabled=Lexicon.DefaultOrder.Where(id=>id!="pharma").ToArray();
            Check(Lexicon.Find(onlyPharma,"aids").Primary=="辅助剂" &&
                Lexicon.Find(onlyPharma,"生理盐水").Primary.ToLowerInvariant()=="normal saline",
                "keep the unrelated pharmacy meaning and reverse the mainland alias");
            var atlasKey=regional.Local.Fingerprint();
                regional.Local.Disabled=Lexicon.DefaultOrder.Where(id=>id!="life").ToArray();
                Check(Lexicon.Find(regional,"基因表达").Primary.ToLowerInvariant().Contains("gene expression") &&
                    Lexicon.Find(regional,"基因表现").Primary.ToLowerInvariant().Contains("gene expression") &&
                    Lexicon.Find(regional,"血红蛋白").Primary.ToLowerInvariant().Contains("hemoglobin") &&
                    Lexicon.Find(regional,"代谢综合征").Primary.ToLowerInvariant().Contains("metabolic syndrome"),
                    "reverse lookup accepts the preferred form while retaining original synonyms");
                Check(Lexicon.Terms(regional,"The team measured gene expression.",1).Any(t=>t.Key=="gene expression" && t.Value=="基因表达"),
                    "use the same translation in context without QuickGloss glossary");
                regional.Local.OriginalTerms=true;
                Check(Lexicon.Find(regional,"gene expression").Primary=="基因表现" &&
                    Lexicon.Terms(regional,"The team measured gene expression.",1).Any(t=>t.Key=="gene expression" && t.Value=="基因表现") &&
                    Lexicon.Find(regional,"基因表达")==null,"disabling mainland preference restores each pack");
                regional.Local.Disabled=new string[0];
                Check(regional.Local.Fingerprint()!=atlasKey && regional.Local.Copy().OriginalTerms &&
                    Lexicon.Find(regional,"enzyme").Primary.StartsWith("酵素"),"region choice partitions phrase and word cache");
                regional.Local.OriginalTerms=false;
                regional.Local.Disabled=Lexicon.DefaultOrder.Where(id=>id!="medicine").ToArray();
                Check(Lexicon.Find(regional,"基因表达")==null &&
                    Lexicon.Find(regional,"haemochromatosis").Primary=="血色素沉积症" &&
                    Lexicon.Find(regional,"患病率").Primary.ToLowerInvariant().Contains("prevalence") &&
                    Lexicon.Find(regional,"酶").Primary.ToLowerInvariant().Contains("enzyme") &&
                    Lexicon.Find(regional,"sepsis").Primary=="脓毒症","no contribution from disabled sources or global partial-word substitutions");
                var onlyNaer=new Options();
                onlyNaer.Local.Disabled=Lexicon.DefaultOrder.Where(s=>s!="medicine").ToArray();
                var solution=Lexicon.Find(onlyNaer,"buffer solution");
                Check(solution.Primary=="缓冲溶液" && solution.Sources.Contains("4792") &&
                    Lexicon.Find(onlyNaer,"缓冲溶液").Primary.Contains("buffer solution") &&
                    Lexicon.Find(onlyNaer,"buffer salt solution").Primary=="缓冲盐溶液","corrected liquid gloss in both directions without affecting nearby terms");
                Check(Language.Review("4 millilitres","4毫升")==null && Language.Review("5 microliters","5 µL")==null &&
                    Language.Review("17 ml","17 mL")==null && Language.Review("12 nL","12 纳升")==null &&
                    Language.Review("2.4 litres","2.4升")==null && Language.Review("3 milliliters","3升")!=null &&
                    Language.Review("5 ML","5毫升")!=null && Language.Review("3 mm","3毫升")!=null,
                    "volume spellings, case, different prefixes and unrelated units");
                Check(LocalEngine.DomainSenses("The scores fell by 4.2 points.","评分下降4.2个百分点。")=="评分下降4.2分。" &&
                    LocalEngine.DomainSenses("Of those with good scores, participation rose by 4.2 percentage points.","评分高者参与率上升4.2个百分点。").Contains("百分点") &&
                    LocalEngine.DomainSenses("Scores changed by 3 points in 3 subjects.","3人评分变动3个百分点。").Contains("百分点") &&
                    LocalEngine.DomainSenses("A 32 KB buffer holds the records.","32 KB缓冲液")=="32 KB缓冲区" &&
                    LocalEngine.DomainSenses("The buffer tank holds 32 L.","缓冲液")=="缓冲液",
                    "bind unique scale changes and storage units, preserve rates, ambiguous counts and unrelated senses");
                var wd=Lexicon.Find(onlyNaer,"Weight loss");
                Check(wd.Primary=="体重减轻" && wd.Sources.Contains("勘误") && wd.Sources.Contains("30500") &&
                    Lexicon.Find(onlyNaer,"weeping eczema").Primary=="湿润性湿疹","targeted glossary correction preserves legitimate synonyms");
                Check(Lexicon.Find(onlyNaer,"体重减轻").Primary.Contains("weight loss") &&
                    !Lexicon.Find(onlyNaer,"湿润性湿疹").Primary.Contains("weight loss") &&
                    Lexicon.Find(onlyNaer,"脑脊液").Primary.Contains("cerebrospinal fluid"),"forward and reverse glossary corrections agree");
                Check(Lexicon.Find(onlyNaer,"attic adhesion").Primary=="上鼓室粘连" &&
                    Lexicon.Find(onlyNaer,"attic disease").Primary=="上鼓室疾病" &&
                    Lexicon.Find(onlyNaer,"attrition murmur").Primary=="摩擦杂音" &&
                    Lexicon.Find(onlyNaer,"attenuated tuberculosis").Primary=="弱毒性结核","repeated adjacent-source errors do not suppress the correct medical entry");
                Check(Lexicon.Find(onlyNaer,"epiblepharon").Primary=="睑赘皮" &&
                    Lexicon.Find(onlyNaer,"epicanthus").Primary=="内眦赘皮" &&
                    Lexicon.Find(onlyNaer,"cerebrospinal fluid").Primary=="脑脊液","anatomical distinctions survive lookup");
                var correctionText="The reviewers recorded both weight loss and weeping eczema.";
                foreach(var tier in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                    var choice=new Options();choice.Local.Tier=tier;
                    var fixedText=Language.Prepare(choice,correctionText,TranslationMode.Auto);
                    Check(fixedText.Terms["weight loss"]=="体重减轻" && fixedText.Terms["weeping eczema"]=="湿润性湿疹" &&
                        (tier!=Tier.Cloud || fixedText.Prompt.Contains("体重减轻")),"shared corrections in "+tier);
                }
                onlyNaer.Local.Disabled=Lexicon.DefaultOrder.ToArray();
                Check(Lexicon.Find(onlyNaer,"体重减轻")==null && Lexicon.Find(onlyNaer,"weight loss")==null &&
                    !Lexicon.Terms(onlyNaer,correctionText,1).Any(),"disabled dictionary cannot inject corrections");
                var habitExamples=new[]{
                    "Prevalence and factors associated with regular fast-food consumption among adults.",
                    "We estimated the prevalence of daily coffee intake in the survey.",
                    "E-cigarette use prevalence rose during this period.",
                    "The prevalence and determinants of vaping among teenagers are uncertain.",
                    "What is the prevalence of physical inactivity in adults with diabetes?",
                    "The prevalence of sugar-sweetened beverage consumption was 21%."};
                var diseaseExamples=new[]{
                    "The prevalence of diabetes was higher among people with regular fast-food consumption.",
                    "The prevalence of alcohol use disorder rose over time.",
                    "The prevalence of smoking-related cancers was low.",
                    "The prevalence of smoking cessation attempts was 41%.",
                    "The prevalence of current smoking among adults and the prevalence of lung cancer were estimated.",
                    "The prevalence of physical activity limitations increased.",
                    "Disease prevalence and smoking prevalence were both reported.",
                    "The prevalence of coffee intake intolerance was unknown.",
                    "The prevalence ratio was calculated for smokers and nonsmokers."};
                Check(habitExamples.All(q=>Lexicon.Terms(shared,q,1).Any(t=>t.Key.Equals("prevalence",StringComparison.OrdinalIgnoreCase) && t.Value=="比例")) &&
                    !diseaseExamples.Any(q=>Lexicon.Terms(shared,q,1).Any(t=>t.Key.Equals("prevalence",StringComparison.OrdinalIgnoreCase) && t.Value=="比例")),
                    "behaviour counts, disease modifiers and mixed senses of prevalence");
                Check(!Lexicon.Terms(shared,diseaseExamples[3],1).Any(t=>t.Value=="吸烟率") &&
                    !Lexicon.Terms(shared,diseaseExamples[2],1).Any(t=>t.Value=="吸烟率") &&
                    Lexicon.Terms(shared,"We estimated the prevalence of smoking among students.",1).Any(t=>t.Value=="吸烟率") &&
                    Lexicon.Terms(shared,"Current smoking prevalence was 14%.",1).Any(t=>t.Value=="现在吸烟率"),
                    "separate smoking rates from cessation attempts and related diseases");
                Check(Lexicon.Find(shared,"thromboinflammation").Primary.Contains("血栓炎症") &&
                    Lexicon.Find(shared,"regional lymph nodes").Primary.Contains("区域淋巴结") &&
                    Lexicon.Find(shared,"血栓炎症").Primary.ToLowerInvariant().Contains("thromboinflammation") &&
                    Lexicon.Find(shared,"neem oil").Primary.Contains("印楝油") &&
                    Lexicon.Find(shared,"andiroba oil").Primary.Contains("Andiroba 油"),"medical and plant terms, plural and reverse lookup");
                foreach(var tier in new[]{Tier.Fast,Tier.Balanced,Tier.Cloud}) {
                    var termOption=new Options();termOption.Local.Tier=tier;
                    var termPlan=Language.Prepare(termOption,"Tumour-node-metastasis staging and thromboinflammation were recorded.",TranslationMode.Auto);
                    var behaviour=Language.Prepare(termOption,habitExamples[0],TranslationMode.Auto);
                    Check(termPlan.Terms.Any(t=>t.Value.Contains("区域淋巴结")) &&
                        termPlan.Terms.Any(t=>t.Value=="血栓炎症") &&
                        behaviour.Terms.Any(t=>t.Value=="比例") &&
                        (tier!=Tier.Cloud || termPlan.Prompt.Contains("区域淋巴结") && termPlan.Prompt.Contains("血栓炎症") &&
                         behaviour.Prompt.Contains("比例") && !behaviour.Prompt.Contains("血栓炎症")),
                        "terminology on relevant inputs only in "+tier);
                }
                Check(!Lexicon.Terms(onlyNaer,habitExamples[0],1).Any() &&
                    !Lexicon.Terms(onlyNaer,"The primary tumour was assessed.",1).Any(),
                    "disabled entries cannot introduce behavioural or clinical hints");
                Check(Lexicon.Terms(shared,"The prevalence of low birth weight was 7%.",1).Any(t=>t.Value=="低出生体重率") &&
                    Lexicon.Terms(shared,"In newborns, the prevalence rate for LBW was 9%.",1).Any(t=>t.Value=="低出生体重率（LBW）") &&
                    !Lexicon.Terms(shared,"The prevalence of LBW in cricket was discussed.",1).Any(t=>t.Value.Contains("低出生体重")),
                    "birth weight indicator requires a full term or a newborn context");
                Check(Lexicon.Terms(shared,"Annual IPV prevalence, reporting and help-seeking were surveyed among married women.",1).Any(t=>t.Value=="比例") &&
                    !Lexicon.Terms(shared,"IPV prevalence in the polio vaccination records for married adults was low.",1).Any(t=>t.Value=="比例") &&
                    Lexicon.Terms(shared,"The prevalence of domestic violence among adults was assessed.",1).Any(t=>t.Value=="比例") &&
                    !Lexicon.Terms(shared,"The prevalence of depression after domestic violence was high.",1).Any(t=>t.Value=="比例") &&
                    Lexicon.Terms(shared,"Feature prevalence across health records varied.",1).Any(t=>t.Value=="特征出现比例"),
                    "distinguish experiences and feature counts from disease prevalence and vaccine abbreviations");
            Check(Lexicon.Terms(shared,"The prevalence of online harassment rose.",1).Any(t=>t.Value=="比例") &&
                !Lexicon.Terms(shared,"Prevalence of workplace harassment complaints by year.",1).Any(t=>t.Value=="比例") &&
                !Lexicon.Terms(shared,"The prevalence of depression after school bullying rose.",1).Any(t=>t.Value=="比例"),
                "a reported experience is not necessarily the head of a phrase");
            Check(Lexicon.Terms(shared,"Reports of verbal harassment remained rare.",1).Any(t=>t.Value=="言语骚扰") &&
                Lexicon.Terms(shared,"Reported harassment among workers.",1).Any(t=>t.Value=="骚扰") &&
                Lexicon.Terms(shared,"The study concerned sexual harassment.",1).Any(t=>t.Value=="性骚扰"),
                "do not infer a specific type of harassment from a work setting");
            Check(Lexicon.Terms(shared,"Review of tumour-node-metastasis (TNM)7",1).Any(t=>t.Value.EndsWith("（TNM）7")) &&
                Lexicon.Terms(shared,"Staging by tumor node metastasis (TNM)³ in older subjects.",1).Any(t=>t.Value.EndsWith("（TNM）")) &&
                !Lexicon.Terms(shared,"Staging by tumor node metastasis (TNM)635 in older subjects.",1).Any(t=>t.Value.Contains("（TNM）6")) &&
                Lexicon.Terms(shared,"Tumour deposits in rectal carcinoma.",1).Any(t=>t.Value=="淋巴结外肿瘤结节") &&
                !Lexicon.Terms(shared,"This paper described a tumour deposit near a salivary gland.",1).Any(t=>t.Value=="淋巴结外肿瘤结节"),
                "preserve attached TNM version digits without reinterpreting citations or unrelated deposits");
            var explicitAbbr=new Language{Direction=1};
            explicitAbbr.Terms["the XYZ scale"]="量表（XYZ）";
            explicitAbbr.Terms["XYZ"]="量表（XYZ）";
            explicitAbbr.Terms["use of TST"]="使用皮试";
            explicitAbbr.Terms["XYZ and LMN"]="两项（LMN）";
            Check(explicitAbbr.Hints("Use the XYZ scale. The use of TST. XYZ and LMN.",true).Select(x=>x.Key).SequenceEqual(new[]{"the XYZ scale"}),
                "hy hints may carry a complete labelled phrase but never a bare or partially dropped symbol");
            var exactLabel=new Language{Direction=1};
            exactLabel.Terms["site average for PQX"]="现场平均值（PQX）";
            const string titleLabel="The site average for PQX was recorded.";
            Check(HyTranslation.KeepLabel(exactLabel,titleLabel,"记录现场平均值。")=="记录现场平均值（PQX）。" &&
                HyTranslation.KeepLabel(exactLabel,titleLabel,"现场平均值（PQX）。")=="现场平均值（PQX）。" &&
                HyTranslation.KeepLabel(exactLabel,titleLabel,"现场平均值（另一项）。")=="现场平均值（另一项）。" &&
                HyTranslation.KeepLabel(exactLabel,titleLabel,"现场平均值和现场平均值。")=="现场平均值和现场平均值。" &&
                HyTranslation.KeepLabel(exactLabel,titleLabel+" Use ABC.","现场平均值。")=="现场平均值。" &&
                HyTranslation.KeepLabel(exactLabel,titleLabel,"现场平均值和 HKR。")=="现场平均值和 HKR。" &&
                HyTranslation.KeepLabel(exactLabel,"The site average was recorded.","现场平均值。")=="现场平均值。",
                "only reinstate a unique registered short label on the exact single term");
            exactLabel.Personal.Add("PQX");
            Check(HyTranslation.KeepLabel(exactLabel,titleLabel,"现场平均值。")=="现场平均值。","never append a label to personal terminology");
                Check(Lexicon.Find(shared,"drug discovery").Primary.Contains("药物发现") &&
                    Lexicon.Find(shared,"confidence bands").Primary.Contains("置信带") &&
                    Lexicon.Find(shared,"antibody binding affinity").Primary.Contains("抗体结合亲和力"),"compound entries and plural forms");
                Check(!Lexicon.Terms(shared,"The site is censoring news reports.",1).Any(t=>t.Value=="删失") &&
                    Lexicon.Terms(shared,"The survival analysis assumes independent censoring.",1).Any(t=>t.Value=="删失"),"distinguish censoring from moderation");
                Check(Lexicon.Terms(shared,"Results after 4.5 months of observation in the trial.",1).Any(t=>t.Value=="4.5个月观察") &&
                    !Lexicon.Terms(shared,"A trial of 3 weeks of follow-up visits.",1).Any(t=>t.Value=="3周随访"),"protect the full window without merging visits");
                Check(Lexicon.Terms(shared,"In this trial, the assessors were not blinded.",1).Any(t=>t.Value=="未采用盲法") &&
                    !Lexicon.Terms(shared,"The participants were blinded by the flash.",1).Any(t=>t.Value.Contains("盲法")),"trial blinding differs from vision");
                Check(Lexicon.Terms(shared,"The participants, but not their carers, joined the trial.",1).Any(t=>t.Value=="而非其照护者") &&
                    !Lexicon.Terms(shared,"They founded an association between the clubs.",1).Any(t=>t.Value=="关联"),"possessive contrasts and association controls");
                Check(Language.Review("The museum closed in May.","博物馆于五月关闭。")==null &&
                    Language.Review("The new policy may change.","新政策会变化。")!=null &&
                    Language.Review("Since last June, costs have fallen.","自今年六月以来成本有所下降。")!=null,"calendar month and uncertainty controls");
                Check(TranslationAudit.ReversedQuantity("Less stress.","更多压力。") &&
                    TranslationAudit.ReversedQuantity("More savings.","节省的金额减少了。") &&
                    !TranslationAudit.ReversedQuantity("Fewer errors.","错误更少。") &&
                    !TranslationAudit.ReversedQuantity("More books for less money.","用更少的钱买书。") &&
                    !TranslationAudit.ReversedQuantity("Less than 5% claimed a higher amount.","不到5%的人申请了更高金额。"),"comparative polarity with mixed and numeric controls");
                Check(!Lexicon.Terms(shared,"The association between age and survival is uncertain.",1).Any(t=>t.Key=="The association"),"retain full between-phrase grammar");
                Check(TranslationAudit.YearUnit("Years since diagnosis: 18 years.")=="years" &&
                    TranslationAudit.YearUnit("Adult patients aged 21 years.")==null && TranslationAudit.YearUnit("Our trial lasted 12 months.")==null,"year hint only in unambiguous duration contexts");
                Check(TranslationAudit.Normalize("出发了。明天见。","We're leaving.See you tomorrow.",2,false)=="We're leaving. See you tomorrow." &&
                    TranslationAudit.Normalize("出发了。明天见。","See https://www.Example.com",2,false)=="See https://www.Example.com","space between sentences, protect website names");
                Check(TranslationAudit.Normalize("For 6 months and 12 weeks","六个月和十二周后",1,true)=="6 个月和12 周后","normalize equivalent durations only");
                Check(TranslationAudit.Normalize("After 4 weeks","五周后",1,true)=="五周后" && Language.Review("After 4 weeks","五周后")!=null,"do not silently correct a different time");
                Check(Language.Review("The median was 24","平均值是24")!=null,"median must not become mean");
                Check(Language.Review("The confidence interval excluded 1","置信区间排除了 1 例病例")!=null,"confidence limit is not a head count");
                Check(Language.Review("CD4+ T cells","CD4 T 细胞")!=null && Language.Review("CD4+ T cells","CD4⁺ T 细胞")==null,"positive marker preserved");
                Check(Language.Review("The finding needs further evaluation.","这一发现需要进一步评价。这一发现需要进一步评价。")!=null,"duplicate sentence detected");
                Check(!TranslationAudit.Ratios("See page 3 of 24 for the patients.").Any() &&
                    TranslationAudit.Ratios("Events occurred in 6 of 30 and 3 out of 40 patients.").Select(m=>m.Value).SequenceEqual(new[]{"6/30","3/40"}),"clinical fractions distinct from ordinal labels");
                Check(Language.Review("At day 28, 14 of 60 patients (23.3%) had withdrawn.",
                    "到第28天，60名患者中已有14名（23.3%）退出。")==null &&
                    Language.Review("At day 28, 14 of 60 patients (23.3%) had withdrawn.",
                    "到第28天，60名患者中已有14名退出。")!=null,
                    "a complete denominator-first retry can replace a reply missing its parenthesized rate");
                Check(Language.Review("Records were available for 6 of 42 patients.","6名患者中有42名有记录。")!=null &&
                    Language.Review("Records were available for 6 of 42 patients.","42名患者中仍有6名有记录。")==null,
                    "inverted count roles can have the same digit order as the source");
                Check(Language.Review("Events affected 5 of 20 (25%) and 3 of 30 (10%).",
                    "20例中有5例（25%），30例中有3例（10%）受影响。")==null &&
                    Language.Review("Events affected 5 of 20 (25%) and 3 of 30 (10%).",
                    "20例中有5例，30例中有3例（25%）（10%）受影响。")!=null &&
                    Language.Review("Events affected 5 of 20 (25%) and 3 of 30 (10%).",
                    "20例中有5例（10%），30例中有3例（25%）受影响。")!=null,
                    "keep percentage markers on the correct side of every sample count");
                Check(Language.Review("In this phase 2 trial, 2 of 35 adults agreed.",
                    "在这项2期试验中，35名成人中有2名同意。")==null &&
                    Language.Review("We recorded 6 of 31 cases at site 1 and 8 of 33 at site 2.",
                    "我们在站点1记录了31例中的6例，在站点2记录了33例中的8例。")==null,
                    "separate phase and site numbers from the counts that follow");
                Check(Language.Review("Events affected 8 of 65 patients and 9 of 66 on placebo.",
                    "治疗组65名患者中有8名、安慰剂组66名患者中有9名受影响。")==null &&
                    Language.Review("Events affected 8 of 65 patients and 9 of 66 on placebo.",
                    "治疗组66名患者中有8名、安慰剂组65名患者中有9名受影响。")!=null &&
                    Language.Review("8 of 65 and 9 of 66 patients","患者中的 9/66 与 8/65。")!=null,"equivalent count phrasing accepted, swapped groups flagged");
                Check(Measurement.SameNumbers("12,407  6.5%  −8%  ≥44","≥44岁，12407例（6.5%），−8％") &&
                      !Measurement.SameNumbers("21,009","2109") && !Measurement.SameNumbers("<21 years","21岁") &&
                      !Measurement.SameNumbers("−14%","14%") && !Measurement.SameNumbers("45% vs. 27%","27%和45%") &&
                      !Measurement.SameNumbers("5%","5%（5%）"),"check grouping, threshold, negative sign, series, duplicates");
                Check(Measurement.AgeUnit("Adults ≥50 years with 8 years of follow-up.","成年人≥50年，随访8年。")=="成年人≥50岁，随访8年。" &&
                      Measurement.AgeUnit("Follow-up lasted 23 years.","随访23年。")=="随访23年。","explicit age units are distinct from follow-up");
                var paired=new AnchoredNotes("We enrolled 1,205 (80%) adults and 301 (20%) children.");
                Check(paired.Request=="We enrolled 1,205 adults and 301 children." &&
                    paired.Restore("纳入1205名成人和301名儿童。")=="纳入1205（80%）名成人和301（20%）名儿童。" &&
                    paired.Restore("纳入301名儿童和1205名成人。")==null &&
                    paired.Restore("纳入1205名成人。")==null && paired.Restore("纳入1205名儿童和301名成人（20%）。")==null,
                    "paired counts require unique ordered labels before restoring parenthetical percentages");
                var duplicate=new AnchoredNotes("Results in 70 (28%) and 70 (16%) patients.");
                var ci=new AnchoredNotes("The rate was 31% (95% CI = 26% to 36%) at 5 weeks.");
                Check(duplicate.Request==duplicate.Source &&
                    ci.Request=="The rate was 31% at 5 weeks." && ci.Restore("第5周的比率为31%。")=="第5周的比率为31%（95% CI = 26%至36%）。" &&
                    ci.Restore("第5周的比率为30%。")==null,"do not guess owners for repeated counts or changed intervals");
                Check(Language.TechnicalName.Matches("HER2-positive IL-6–associated CAR-T BRCA1-specific").Cast<System.Text.RegularExpressions.Match>()
                    .Select(m=>m.Value).SequenceEqual(new[]{"HER2","IL-6","CAR-T","BRCA1"}) &&
                    Language.Review("HER2-positive","HER2阳性")==null && Language.Review("HER2-positive","HER3阳性")!=null,"translate adjective, preserve identifier");
                Check(ReadingLanguage.Chunks("Our adjusted estimates were precise.† Additional results were published separately.",1).Count()==2 &&
                    ReadingLanguage.Chunks("Our trial was conducted in the U.S. and Canada.",1).Count()==1,
                    "split after footnote markers without splitting an abbreviation");
                Check(paired.Present("纳入301",true)=="纳入301" && paired.Present("纳入301,0",true)=="纳入301,0" &&
                      paired.Present("纳入301例",true)=="纳入301（20%）例","do not reveal a partial count with a premature annotation");
                Check(Measurement.Equivalent("On July 1, 2023, of 120 records, five (4.2%) were missing.","2023年7月1日，120份记录中有5份（4.2%）缺失。") &&
                      !Measurement.Equivalent("On July 1, 2023, of 120 records, five (4.2%) were missing.","2023年7月1日，120份记录中有6份（4.2%）缺失。") &&
                      !Measurement.Equivalent("One B2B4 and 32 records","B4B2及32份记录"),"localized month and explicit written counts cannot hide altered identifiers or quantities");
                Check(TranslationAudit.LostNegation("Costs fell in group A but not group B.","A组成本降低，B组成本也降低。") &&
                      !TranslationAudit.LostNegation("Costs fell in group A but not group B.","A组成本降低，B组未降低。"),"disallow retries that erase a negated contrast");
                Check(TranslationAudit.FollowUp("42名受试者（12%）失访。","42 subjects (12%) were not visited.")=="42 subjects (12%) were lost to follow-up." &&
                    TranslationAudit.FollowUp("2人失访，1人未就诊。","1 was not visited.")=="1 was not visited." &&
                    TranslationAudit.FollowUp("42名受试者失访。","24 subjects were not visited.")=="24 subjects were not visited.","loss to follow-up retains the original count and clinical context");
                var plain=String.Concat(Enumerable.Repeat("The minutes of the last meeting had not yet been circulated. ",9)).Trim();
                var numerical=String.Concat(Enumerable.Repeat("Attendance was 16% among 105 employees and 32% among 222 other members. ",7)).Trim();
                var mixed=plain+"\r\n\r\n"+numerical+"\r\n\r\n"+plain;
                var sections=HyTranslation.Segments(mixed,1).ToArray();
                Check(HyTranslation.Segments(plain,1).Single()==plain && sections.Length==9 &&
                    sections.First()==plain && sections.Last()==plain &&
                    String.Join(" ",sections.Skip(1).Take(7))==numerical,"isolate only dense paragraphs and keep ordinary context in one request");
                Check(Magnitude.Matches("2,609.5 万元","26.095 million yuan") &&
                    !Magnitude.Matches("2,609.5 万元","2,609.5 million yuan") &&
                    !Magnitude.Matches("2,609.5 万元","26.095 million euros") &&
                    !Magnitude.Matches("2,609.5 万元","26.095 yuan"),"scaled yuan must retain magnitude and currency");
                Check(Magnitude.Matches("−2.68 亿美元","−268 million US dollars") &&
                    !Magnitude.Matches("−2.68 亿美元","268 million US dollars") && Magnitude.Matches("1.002万亿","1.002 trillion") &&
                    Magnitude.Matches("61 thousand people","6.1万人") && Magnitude.Matches("0.75亿","75,000,000"),"lossless signed counts in both directions");
                Check(Magnitude.ExpandForModel("1.8到2.3万份")=="1.8到2.3万份" &&
                    Magnitude.ExpandForModel("5万分之一")=="5万分之一" && Magnitude.ExpandForModel("4万吨")=="40000吨" &&
                    Magnitude.ExpandForModel("1.20亿元")=="120000000元","do not guess the multiplier of a shared range or fraction");
                Check(Language.Review("−6.8 万美元","−68 thousand US dollars")==null &&
                    Language.Review("1.6 万元","1.6 million yuan")!=null &&
                    Language.Review("USD 4.4 billion","44亿美元")==null &&
                    Language.Review("5 million euros and 5 million euros","500万欧元")!=null,"scale review handles signed, duplicate, and equivalent values");
                Check(TranslationAudit.NativePhrasing("The tray can be replaced without loosening the screws.").Contains("without having to loosen") &&
                    !TranslationAudit.NativePhrasing("The tray cannot be replaced without loosening the screws.").Contains("having to") &&
                    TranslationAudit.NativePhrasing("The team reached its goal without knowing the answer.").EndsWith("without knowing the answer."),
                    "optional mechanical actions retain the meaning of without");
                Check(TranslationAudit.InlineFollowUp("截至上周，8人失访，1名患者失访。").Contains("1名患者 was lost to follow-up") &&
                    TranslationAudit.InlineFollowUp("失访率约为15%，没有人退出。")==null &&
                    TranslationAudit.InlineFollowUp("原定于上周复诊的2人未失访。")==null,"attrition terms are not injected into compound nouns or negative statements");
                Check(TranslationAudit.Semantic("Parts may be swapped without removing the cover.","部件可以更换，盖子无法拆除。")!=null &&
                    TranslationAudit.Semantic("随访期内2人失访。","Two people lost access.")!=null,
                    "warn about changes in mechanical possibility and loss to follow-up");
                string mask="Only the names, rather than the dates, were withheld from the review board.";
                Check(TranslationAudit.ScopeDisclosure(mask)=="The only information not disclosed to the review board was the names, rather than the dates." &&
                    TranslationAudit.Semantic(mask,"仅向审查委员会披露了姓名，而不是日期。")!=null &&
                    TranslationAudit.Semantic(mask,"审查委员会未获知的唯一信息是姓名，而非日期。")==null &&
                    TranslationAudit.ScopeDisclosure("Only the funds, not the data, were withheld from the team.").Contains("funds, not"),
                    "separate the scope of informational restrictions and contrast, exclude non-information");
                string pageSuffix;
                Check(ReadingLanguage.RunningTitle("TECHNICAL REPORT / 027",out pageSuffix)=="Technical Report" && pageSuffix==" / 027" &&
                    ReadingLanguage.RunningTitle("IL-6 / 25",out pageSuffix)=="IL-6 / 25" && pageSuffix=="","running page label preserved separately");
                TemplateEchoChecks().GetAwaiter().GetResult();
                Check(HyTranslation.Echo("A report","准确保留数字、单位和统计符号。") &&
                    !HyTranslation.Echo("准确保留数字。","准确保留数字。") && !HyTranslation.Echo("A report","一份报告"),"suppress leaked model instruction");
                Check(HyTranslation.Echo("Panel", "图 6　请正确保留数字、单位、统计符号与缩写") &&
                    HyTranslation.Echo("x7","严格保留数",true) && HyTranslation.Echo("Panel","数字、单位、统计符号与缩写") &&
                    !HyTranslation.Echo("Preserve units and statistical symbols.","保留数字、单位、统计符号与缩写") &&
                    !HyTranslation.Echo("Compare the median and mean.","请区分均值和中位数。"),"detect altered boilerplate without suppressing ordinary translations");
                var reader=new Options {ReadingText=true,Direction=1,Biomedical=true};
                reader.Local.Tier=Tier.Balanced;
                Func<string,string> template=x=>HyTranslation.Instruction(reader,Language.Prepare(reader,x,TranslationMode.Auto),x);
                Check(!template("Lesson 8: Introduction").Contains("中位数") && !template("Modified analysis").Contains("单位、统计") &&
                    template("The median was 5 months.").Contains("中位数"),"use statistical constraints on corresponding input only");
                foreach(var text in new[]{"The 2 sections are joined by means of a bracket.",
                    "A platform with means for supporting 3 trays.","Claim 3 includes a locking means.",
                    "This means 8 people must wait."})
                    Check(!template(text).Contains("中位数"),"skip statistics for other senses of means · "+text);
                Check(template("The two group means were 5 and 6.").Contains("中位数") &&
                    template("The means were compared in 3 cohorts.").Contains("中位数") &&
                    template("The mean age was 32.").Contains("中位数"),"retain statistical terms when means are averages");
                Check(ReadingLanguage.Notation("β-22") && ReadingLanguage.Notation("x₉") && ReadingLanguage.Notation("ZH-EN") &&
                    !ReadingLanguage.Notation("week 5") && !ReadingLanguage.Notation("high-risk") &&
                    !ReadingLanguage.Notation("In 1994") && !ReadingLanguage.Notation("IFN-γ response"),
                    "protect isolated indices and codes only");
                Check(ReadingLanguage.ReviewPassage("Values by sex","各性别的中位数")!=null &&
                    ReadingLanguage.ReviewPassage("The median was 15.","中位数为15。")==null,"review an added median");
                Check(template("A Portuguese-English bilingual dictionary was used.").Contains("葡英") &&
                    !template("The Portuguese-English alliance ended.").Contains("葡英") &&
                    ReadingLanguage.ReviewPassage("A French-German corpus was released.","已发布法英语料库。")!=null &&
                    ReadingLanguage.ReviewPassage("A French-German corpus was released.","已发布法德语料库。")==null,
                    "distinguish language pairs from country names and flag a missing language");
                string caps="METHOD FOR DETECTION OF BRCA1 AND RNA IN CELLS";
                var restoredTitle=Lexicon.ReadingTitle(reader,caps);
                Check(restoredTitle.StartsWith("method for detection of BRCA1 and RNA in ") &&
                    Lexicon.ReadingTitle(reader,"A TITLED MANUSCRIPT with Mixed Case")=="A TITLED MANUSCRIPT with Mixed Case" &&
                    Lexicon.ReadingTitle(reader,"CD8+ CAR-T IFN-γ HIV")=="CD8+ CAR-T IFN-γ HIV",
                    "recognize capitalized headings without changing identifiers and mixed-case phrases");
                var hiddenBase=new Options{ReadingText=true};
                hiddenBase.Local.Disabled=new[]{"base"};
                Check(Lexicon.ReadingTitle(hiddenBase,caps)==caps && Lexicon.ReadingTitle(reader,"CONNECTIONAND SUPPORT FOR A SHAFT").Contains("connection and"),
                    "dictionary-backed title normalization respects opt-out and splits fused conjunctions");
                Check(template("The screw engages the spring washer.").Contains("弹簧垫圈") &&
                    !template("This spring clip shows the live music performance on the base.").Contains("弹簧夹"),
                    "readers distinguish mechanical components from media");
                Check(template("The casing is mounted on the housing.").Contains("外壳") &&
                    !template("The assembly discussed rental housing costs.").Contains("外壳") &&
                    Lexicon.ReadingTitle(reader,"SEALING CAP FOR A ROTATING SHAFT").Contains("cap for a rotating shaft") &&
                    Lexicon.ReadingTitle(reader,"ENZYME ACTIVITY OF KIT IN TUMOR CELLS").Contains(" KIT "),
                    "mechanical labels require physical context and preserve short gene symbols");
                Check(template("A screw fastens the post to the frame.").Contains("立柱") &&
                    template("The latch engages the retaining slot.").Contains("接合") &&
                    !template("The artist's post about the assembly engages the audience on social media.").Contains("立柱") &&
                    !template("The team engages the audience in the forum.").Contains("接合"),
                    "mechanical joints stay distinct from discussion posts and audience engagement");
                var personal=new Options();
                var slotCheck="The committee saw no change in the estimate.";
                var slotRequest=HyTranslation.Payload(personal,Language.Prepare(personal,slotCheck,TranslationMode.Auto),slotCheck);
                Check(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(slotRequest).Contains("\"cache_prompt\":false"),
                    "balanced translation does not reuse the previous selection prefix");
                var terms=new[]{new[]{"neutralizing antibody","定制词条A"},new[]{"matrix","定制词条B"},new[]{"inhibit","定制词条C"},new[]{"unrelated project","不可发出"},new[]{"weight loss","定制词条D"},new[]{"prevalence","定制词条E"},new[]{"thromboinflammation","定制词条F"},new[]{"s9","定制标记9"},new[]{"Portuguese-English","葡萄牙语及英语"}};
                try {
                    Lexicon.Change(terms);
                    Check(Language.Prepare(reader,"s9",TranslationMode.Auto).Hit=="定制标记9" &&
                        template("A Portuguese-English bilingual dictionary was used.").Contains("葡萄牙语及英语"),"personal terms still override symbolic and language-pair labels");
                    Check(Lexicon.Find(personal,"neutralizing antibodies").Primary.Contains("定制词条A") && Lexicon.Find(personal,"matrices").Primary.Contains("定制词条B"),"phrase and irregular noun use personal entries");
                    Check(Lexicon.Find(personal,"weight loss").Primary.Contains("定制词条D") && Language.Prepare(personal,correctionText,TranslationMode.Auto).Terms["weight loss"]=="定制词条D","personal terms override corrected source data");
                    Check(Language.Prepare(personal,habitExamples[0],TranslationMode.Auto).Terms.Values.Contains("定制词条E") &&
                        Language.Prepare(personal,"We reviewed thromboinflammation yesterday.",TranslationMode.Auto).Terms.Values.Contains("定制词条F"),
                        "new context and dictionary entries defer to personal overrides");
                    string sentence="The neutralizing antibodies inhibited migration across matrices.";
                    var info=Language.Prepare(personal,sentence,TranslationMode.Auto);
                    Check(info.Terms["neutralizing antibodies"]=="定制词条A" && info.Terms["inhibited"]=="定制词条C" &&
                        info.Terms["matrices"]=="定制词条B","personal inflection overrides apply across the paragraph");
                    personal.Local.Tier=Tier.Cloud;
                    string rules=Language.Prepare(personal,sentence,TranslationMode.Auto).Prompt;
                    Check(rules.Contains("定制词条A") && !rules.Contains("不可发出"),"cloud glossary limited to source terms");
                    personal.Local.Disabled=new[]{"user"};
                    Check(!Language.Prepare(personal,sentence,TranslationMode.Auto).Prompt.Contains("定制词条"),"disabled user terms absent");
                } finally {Lexicon.Change(terms.Select(r=>new[]{r[0],""}));}
                string path=Path.Combine(root,"pdf","Layout study.pdf");
                Check(PdfShell.Request(new[]{"--translate-pdf",path})==path,"local shell PDF with spaces accepted");
                Check(PdfShell.Request(new[]{"--translate-pdf",path,"--submit"})==null && PdfShell.LocalFile(@"\\server\share\bad.pdf")==null &&
                    PdfShell.LocalFile(path+"\":script")==null && PdfShell.LocalFile(Path.Combine(project,"QuickGloss.exe"))==null,"reject remote, alternate or command input");
                const string oldExe=@"D:\旧 版\QuickGloss.exe", newExe=@"E:\App 1.40\QuickGloss.exe";
                Check(LoginShortcut.Plan(null,false,true,newExe)=="\""+newExe+"\"" &&
                      LoginShortcut.Plan("\""+oldExe+"\"",true,true,newExe)=="\""+newExe+"\"","login registration and relocation quote the new executable");
                Check(LoginShortcut.Plan(null,true,true,newExe)==null && LoginShortcut.Plan("\""+oldExe+"\"",true,false,newExe)==null,
                    "missing login entry is not silently restored and an owned item can be disabled");
                foreach(var other in new object[]{42,"",oldExe,"\"D:\\Other.exe\"","\"D:\\Bad.exe\" \"E:\\QuickGloss.exe\"","\"D:\\QuickGloss.exe\" -x","\"QuickGloss.exe\""}) {
                    bool rejected=false;
                    try {LoginShortcut.Plan(other,true,true,newExe);} catch(IOException) {rejected=true;}
                    Check(rejected,"unrecognized login command preserved");
                }
                string verb=PdfShell.Command(@"D:\My App\QuickGloss.exe");
                Check(verb=="\"D:\\My App\\QuickGloss.exe\" --translate-pdf \"%1\"","current-user command quotes program and PDF");
                using(var pipe=new PdfShell(Guid.NewGuid().ToString("N")))
                using(var got=new ManualResetEvent(false)) {
                    string result=null;
                    pipe.Listen(file=>{result=file;got.Set();});
                    Check(pipe.Send(path) && got.WaitOne(6000) && result==path,"same-user file delivery via isolated named pipe");
                    got.Reset();
                    Check(pipe.Send(path) && got.WaitOne(6000) && result==path,"second PDF reaches running instance");
                    for(int i=0;i<32;i++) {
                        string next=i%2==0?Path.Combine(root,"pdf","Scanned.pdf"):path;
                        got.Reset();result=null;
                        if(!pipe.Send(next) || !got.WaitOne(2000) || result!=next) throw new Exception("delivery "+i);
                    }
                    Check(!pipe.Send(Path.Combine(project,"QuickGloss.exe")),"rapid PDF handoff x32 and invalid-file acknowledgement rejected");
                }
                return 0;
            }
            throw new ArgumentException(test);
        }
        // Published PDF fixtures are local-only. Never log or include their
        // original text, page images or derived PDF files in the report.
        // No model or network. Feed ordinary bilingual text both as individual
        // sentences and as runs of adjacent rows, like multi-line PDF extracts.
        static void CitationControls(string root) {
            int total=0,kept=0,latency=0;
            var clock=Stopwatch.StartNew();
            foreach(var dataset in new[] {
                new[]{"flores","eng_Latn.devtest","1012","612e9fbe87997617c0fa8fa8929654a4f49b728d96738112c2b86ef6a1d78d88"},
                new[]{"flores","zho_Hans.devtest","1012","b30158b1b76f7cee08530d8127a9769f4512597c7eefe97ae1ccf630d5b6e7fd"},
                new[]{"biowmt","en.txt","127","2ac11deefa3151c6caa5b865d93907fd3d8672e857c36cd934b19b90c7ebfc40"},
                new[]{"biowmt","zh.txt","127","a756812583b682ab97332f80927d765460fdd0bcddff2ffc0fa48093b0f095b1"}
            }) {
                string file=Path.Combine(root,dataset[0],dataset[1]);
                var items=File.ReadAllLines(file,Encoding.UTF8);
                Check(items.Length==Int32.Parse(dataset[2]) && BabelRuntime.Digest(file)==dataset[3],"reference negative control "+dataset[1]);
                foreach(int size in new[]{1,3,9}) {
                    for(int i=0;i+size<=items.Length;i++) {
                        string s=String.Join(" ",items,i,size);
                        total++;
                        var start=clock.ElapsedMilliseconds;
                        if(ReadingLanguage.Reference(s) && !ReadingLanguage.SingleReference(s)) {
                            Console.WriteLine("CHECK {0} row {1} length {2}",dataset[1],i+1,size);
                            kept++;
                        }
                        latency=Math.Max(latency,(int)(clock.ElapsedMilliseconds-start));
                    }
                }
            }
            Console.WriteLine("Merged reference controls total={0} skipped={1} elapsed={2}ms max={3}ms",total,kept,clock.ElapsedMilliseconds,latency);
            Check(total==6794 && kept==0,"no new skips among public sentence and sliding-window controls");
            foreach(string file in Directory.GetFiles(Path.Combine(root,"journals"),"*.txt").Concat(Directory.GetFiles(Path.Combine(root,"mmwr"),"mm*.txt"))) {
                Check(!ReadingLanguage.Reference(File.ReadAllText(file)),"full prose not skipped "+Path.GetFileName(file));
                total++;
            }
            Check(total==6802,"six journal abstracts and two MMWR excerpts");
        }
        static async Task PublicPaper(string root,string test) {
            bool boundary=test=="boundarypdf" || test=="boundaryhy";
            bool sample=test=="articlehy",balanced=sample || test=="articlehyfull" || test=="patenthy" || test=="boundaryhy";
            bool patent=test=="patenthy" || test=="patentpdf";
            var output=Path.Combine(root,"results",test+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var files=Path.Combine(Path.GetDirectoryName(root),"130","names5");
            var manifest=new System.Web.Script.Serialization.JavaScriptSerializer()
                .Deserialize<System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>>(
                File.ReadAllText(Path.Combine(root,"..","..","PaperFixtures.json")));
            Directory.CreateDirectory(output);
            var transport=new Fake();
            var options=new Options {Direction=0,Local=new PreferencesData {Tier=balanced?Tier.Balanced:Tier.Fast,AllowFastDocuments=true}};
            options.Local.Disabled=new[]{"user","extra"};
            var sw=Stopwatch.StartNew();
            var batch=new DocumentBatch(new TranslationClient(transport)) {
                Profile=options,Destination=output,Output="both",Pages=boundary?"5":sample?"1-2":"",
                Update=(row,n,s)=>{if(n==1 || n==100) Console.WriteLine("elapsed={0} {1} {2}% {3}",sw.ElapsedMilliseconds,Path.GetFileName(row.File),n,s);}
            };
            Console.WriteLine("PDF test output results/"+Path.GetFileName(output)+"/");
            foreach(string name in boundary?new[]{"frontiers"}:patent?new[]{"US20190162215A1","US4869529"}:sample?new[]{"plosbio"}:new[]{"compbiol","plosbio","frontiers","attention"}) {
                var input=Path.Combine(files,name+".pdf");
                Check(BabelRuntime.Digest(input)==manifest[name]["sha256"],"pinned public article "+name);
                var item=new DocumentBatch.Item {File=input};
                if(Environment.GetEnvironmentVariable("QG_PAPER_TRACE")=="1") {
                    var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                    item.TraceLayout=(s,a)=>File.AppendAllText(Path.Combine(output,"positions.jsonl"),json.Serialize(new {name,source=s,answer=a})+"\n",new UTF8Encoding(false));
                    item.TraceModel=(payload,actual)=>File.AppendAllText(Path.Combine(output,"raw-model.jsonl"),json.Serialize(new {name,payload,actual})+"\n",new UTF8Encoding(false));
                    item.TraceRepair=(source,normalized)=>File.AppendAllText(Path.Combine(output,"wordbreaks.jsonl"),json.Serialize(new {name,source,normalized})+"\n",new UTF8Encoding(false));
                    item.Citation=text=>File.AppendAllText(Path.Combine(output,"citations.jsonl"),json.Serialize(new {name,text})+"\n",new UTF8Encoding(false));
                    item.Trace=(s,a,r)=>File.AppendAllText(Path.Combine(output,"review.jsonl"),json.Serialize(new {name,source=s,answer=a,reason=r})+"\n",new UTF8Encoding(false));
                }
                batch.Files.Add(item);
            }
            using(var stop=new CancellationTokenSource(TimeSpan.FromMinutes(balanced && !sample?235:26))) {
                try {
                    await batch.Run(stop.Token);
                    foreach(var row in batch.Files) {
                        Console.WriteLine("PUBLIC stage={0} pages={1} warnings={2} status={3}",Path.GetFileNameWithoutExtension(row.File),batch.Pages==""?"all":batch.Pages,
                            row.Warnings,row.Error??"ok");
                        Check(row.Saved.Count==2 && row.Error==null && row.Saved.All(f=>new FileInfo(f).Length>2000),"dual/mono "+Path.GetFileName(row.File));
                    }
                    Check(transport.calls==0 && !BabelRuntime.Busy,"real journal PDF has no provider requests or leaked lease");
                    Console.WriteLine("Document run {0}ms",sw.ElapsedMilliseconds);
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
        }
        static async Task VerifyDocuments(string root,string test) {
            var output=Path.Combine(root,"results",test+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(output);
            var fake=new Fake();
            var api=new TranslationClient(fake);
            var option=new Options {Local=new PreferencesData{Tier=test=="docshy"?Tier.Balanced:Tier.Fast,AllowFastDocuments=true}};
            var path=Path.Combine(root,"pdf","Layout study.pdf");
            var scan=Path.Combine(root,"pdf","Scanned.pdf");
            var sw=Stopwatch.StartNew();
            Func<string,DocumentBatch.Item> item=f=>new DocumentBatch.Item{File=f};
            Func<Options,DocumentBatch> create=p=>new DocumentBatch(api) {Profile=p,Destination=output,Output="both",
                Update=(row,n,label)=>Console.WriteLine("{0}ms {1} · {2}% {3}",sw.ElapsedMilliseconds,Path.GetFileName(row.File),n,label)};
            Check(DocumentBatch.Range(" 2， 4 – 6 ")=="2,4-6","normalize page range");
            foreach(string bad in new[]{"0","2-1","1--2","1,","abc","-3","1,0","1/2","1-2-3"}) {
                bool invalid=false;
                try {DocumentBatch.Range(bad);} catch(Problem) {invalid=true;}
                Check(invalid,"invalid range "+bad);
            }
            Check(!DocumentBatch.Preserved("p={v2} {v3}","p={v3} {v2}"),"formula order enforced");
            using(var cts=new CancellationTokenSource(TimeSpan.FromMinutes(12))) {
                try {
                    var ct=cts.Token;
                    var batch=create(option);
                    batch.Files.Add(item(path));
                    var value="Binding affinity {v1} <b2>and cell count</b2> {v3}.";
                    var translated=await batch.TranslateText(batch.Files[0],option,value,ct);
                    Console.WriteLine(translated);
                    Check(DocumentBatch.Preserved(value,translated) && value!=translated && fake.calls==0,"offline formula/format protection");
                    if(test=="docstest") {
                        var cloud=new Options {Local=new PreferencesData {Tier=Tier.Cloud}, Key="sk-test_local_000000000", Model="gpt-5.4-mini"};
                        var confirm=create(cloud);confirm.Files.Add(item(path));confirm.Pages="1,3";
                        var refText=String.Join(" ",Enumerable.Range(1,20).Select(n=>"<b"+n+">"+n+".</b"+n+"> Patel BK. A sample publication. J Tests. 2023; 8:100-108. doi:10.1234/sample"+n));
                        int protectedCount=0;
                        var probe=item(path);probe.Citation=t=>{if(t==refText)protectedCount++;};
                        var original=await confirm.TranslateText(probe,cloud,refText,ct);
                        Check(original==refText && protectedCount==1 && fake.calls==0 && probe.Warnings==0,
                            "one styled bibliography column retained verbatim without provider transport");
                        probe.Direction=1;
                        string axis="<b1>T₃</b1> {v1} G_14 {v12} y-2 {v13} FR-EN";
                        var localAxis=await batch.TranslateText(probe,option,axis,ct);
                        var cloudAxis=await confirm.TranslateText(probe,cloud,axis,ct);
                        Check(localAxis==axis && cloudAxis==axis && fake.calls==0 && probe.Warnings==0,
                            "indices, language labels and formula tokens bypass inference");
                        string numeric="(13.{v1}.0204) {v3}.210 {v4}.002% (n {v5}) p {v6}.013";
                        var remoteProtected=await confirm.TranslateText(probe,cloud,numeric,ct);
                        Check(numeric==remoteProtected && fake.calls==0,"split numeric expressions bypass cloud generation exactly");
                        string method="p {v12}.00075 by a two-sided test.";
                        var methodReply=await confirm.TranslateText(probe,cloud,method,ct);
                        Check(methodReply=="p {v12}.00075 （双侧检验）。" && fake.calls==0 &&
                            DocumentBatch.MethodNote(cloud,"by Alex Smith")==null && DocumentBatch.MethodNote(cloud,"by the late evening.")==null,
                            "dictionary matched method after a split number is not an author byline");
                        string symbol=await confirm.TranslateText(probe,cloud,"\uFFFDx",ct);
                        Check(symbol=="\uFFFDx" && fake.calls==0 && probe.Warnings==1,"unreadable notation gets a review flag without provider transport");
                        bool approved=false;
                        confirm.Confirm=estimate=>{
                            decimal a,b;
                            approved=estimate.Pages==2 && estimate.Input>0 && estimate.Output>0 && PdfEstimate.Rates(cloud,out a,out b) && estimate.Cost(a,b)>0;
                            return Task.FromResult(false);
                        };
                        bool canceled=false;
                        try {await confirm.Run(ct);}catch(OperationCanceledException){canceled=true;}
                        Check(approved && canceled && fake.calls==0 && !Directory.GetFiles(output).Any(),"cloud preview and refusal contain no outgoing request");
                        string drawingPath=Path.Combine(root,"..","130","names5","US4869529.pdf");
                        var drawings=create(cloud);drawings.Files.Add(item(drawingPath));drawings.Pages="2-3";
                        int asked=0;
                        drawings.Confirm=estimate=>{asked++;return Task.FromResult(false);};
                        await drawings.Run(ct);
                        Check(asked==0 && fake.calls==0 && drawings.Files[0].Plates==2 && drawings.Files[0].Saved.Count==2 &&
                            drawings.Files[0].Error==null,"drawing-only selection exports without billing or provider access");
                        var header=create(cloud);header.Files.Add(item(drawingPath));header.Pages="1-3";header.Output="mono";
                        header.Confirm=estimate=>{
                            var control=new PdfEstimate();
                            control.Add(1,1,100,0,2,1);
                            var paired=new PdfEstimate();
                            paired.Add(3,3,100,0,2,1,2,1);
                            approved=estimate.Pages==3 && estimate.Forms==1 && estimate.Plates==2 &&
                                estimate.Input>0 && paired.Input==control.Input && paired.Output==control.Output;
                            return Task.FromResult(false);
                        };
                        canceled=approved=false;
                        try {await header.Run(ct);}catch(OperationCanceledException){canceled=true;}
                        Check(canceled && approved && fake.calls==0 && !header.Files[0].Saved.Any(),
                            "review cost for title and abstract excludes preserved drawings");
                        var mixed=create(cloud);mixed.Files.Add(item(scan));mixed.Files.Add(item(path));mixed.Pages="3";mixed.Output="mono";
                        mixed.Confirm=estimate=>Task.FromResult(estimate.Pages==1);
                        await mixed.Run(ct);
                        Check(mixed.Files[0].Error!=null && mixed.Files[1].Saved.Count==1 && fake.calls>0,"invalid page isolated, synthetic cloud batch with approval");
                        var failure=create(option);failure.Pages="1";failure.Output="mono";
                        failure.Files.Add(item(path));failure.Files.Add(item(path));
                        failure.BeforeTranslate=doc=>{if(doc==failure.Files[0]) throw new Problem("forced local fragment failure");};
                        await failure.Run(ct);
                        Check(failure.Files[0].Error=="forced local fragment failure" && !failure.Files[0].Saved.Any() &&
                            failure.Files[1].Error==null && failure.Files[1].Saved.Count==1,"local render error isolated to one document");
                        var fatal=create(cloud);fatal.Pages="1";fatal.Output="mono";fatal.Confirm=e=>Task.FromResult(true);
                        fatal.Files.Add(item(path));fatal.Files.Add(item(path));
                        int attempted=0;
                        fatal.BeforeTranslate=doc=>{attempted++;throw new Problem("forced cloud failure");};
                        bool failed=false;
                        try {await fatal.Run(ct);} catch(Problem p) {failed=p.Message=="forced cloud failure";}
                        Check(failed && attempted==1 && fatal.Files.All(d=>!d.Saved.Any()) && !BabelRuntime.Busy,"cloud failure stops the batch before more charges");
                        var cancel=create(option);cancel.Files.Add(item(path));
                        using(var stop=new CancellationTokenSource()) {
                            cancel.Update=(i,n,s)=>{if(n>=1) stop.Cancel();};
                            canceled=false;
                            try {await cancel.Run(stop.Token);} catch(OperationCanceledException) {canceled=true;}
                            Check(canceled && !cancel.Files[0].Saved.Any() && !BabelRuntime.Busy,"cancel during render, release child and staging");
                        }
                    } else {
                        if(test=="docs") {
                            batch.Files.Add(item(scan));
                            batch.Files.Add(item(Path.Combine(root,"pdf","中文阅读.pdf")));
                        } else batch.Pages="1,3";
                        await batch.Run(ct);
                        foreach(var doc in batch.Files) {
                            Check(doc.Error==null && doc.Saved.Count==2 && doc.Saved.All(f=>File.Exists(f) && new FileInfo(f).Length>1000),"two PDF outputs for "+Path.GetFileName(doc.File));
                            foreach(var issue in doc.Review) Console.WriteLine("REVIEW "+String.Join(" | ",issue));
                            foreach(var file in doc.Saved) Console.WriteLine(file);
                        }
                        Check(fake.calls==0 && !BabelRuntime.Busy,"no cloud or lingering document worker");
                        if(test=="docs") {
                            Check(batch.Files[1].Scans==1,"image-only page OCR");
                            Check(batch.Files[2].Direction==2 && batch.Files[0].Direction==1,"both directions detected per document in the same batch");
                        }
                    }
                    Console.WriteLine("Document run {0}ms",sw.ElapsedMilliseconds);
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
        }
    }
}
