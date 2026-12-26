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
        static void CheckFormulaCodes() {
            Func<string,DocumentBatch.FormulaSentence> plan=DocumentBatch.FormulaSentence.Create;
            const string source="The slope of {v4} was less than the slope of {v5} after 3 rounds.";
            var p=plan(source);
            Check(p!=null && p.Request=="The slope of QZA was less than the slope of QZB after 3 rounds.",
                  "no original PDF delimiters in model request");
            const string complete="QZA的斜率小于QZB的斜率，经过3轮。";
            Check(p.Restore(complete)==complete.Replace("QZA","{v4}").Replace("QZB","{v5}"),"ordered restoration");
            foreach(var bad in new[]{
                "",null,source,"QZA QZB 3",complete+"{v0}",complete+"<b2>",complete+"…",complete+"...",
                complete.Replace("QZA",""),complete.Replace("QZA","QZB"),complete.Replace("QZA","QZA QZA"),
                complete.Replace("QZA","QZC"),complete.Replace("QZA","qza"),complete.Replace("QZA"," QZ A"),
                complete.Replace("QZA","AQZA"),complete.Replace("QZB","QZBA"),complete.Replace("3","4"),
                complete.Replace("3",""),"经过3轮，QZA的斜率小于QZB的斜率。","QZB的斜率小于QZA的斜率，经过3轮。"
            }) if(p.Restore(bad)!=null) throw new Exception("accepted damaged code "+bad);
            Check(true,"missing, duplicated, reordered, malformed and displaced PDF values rejected");
            foreach(string unsupported in new[]{
                "The mean of {v1} and {v2} was 2{v3}.34.",
                "The left side of {v1} was <b1>emphasized</b1>.",
                "The part of {v1} appears on https://example.org/data.",
                "The change in {v1} was associated with QZA.",
                "The changes in {v1} and qza did not match.",
                "The change in {v1} was 5...","The size of {v1} was 说明.",
                "The size of {v1} was compared to {v2} {v3} {v4} {v5} {v6} {v7}.",
                "The length of {v1} was "+new string('a',700),
                "The mean of {v1} with n {v2} observations was higher.",
                "No formulas are embedded here.","{v1} and {v2}"
            }) if(plan(unsupported)!=null) throw new Exception("accepted unsuitable layout "+unsupported);
            Check(true,"decimals, text styles, URLs, collisions, counts and dense displays keep separate handling");

            var fraction=plan("The value of {v1} was known for 6 of 15 cases.");
            Check(fraction.Restore("QZA的数值在15例中的6例已知。")=="{v1}的数值在15例中的6例已知。" &&
                  fraction.Restore("QZA的数值在15例中的7例已知。")==null &&
                  fraction.Restore("QZA的数值在6例中的15例已知。")==null &&
                  fraction.Restore("QZA的数值在15例之后6天已知。")==null &&
                  fraction.Restore("15例中的6例已知QZA的数值。")==null,"equivalent numerator and denominator on the same side only");
            for(int j=1;j<50;j++){
                string a="{v"+(j*31)+"}",b="{v"+(j*31+1)+"}";
                var q=plan("The level of PX-"+a+"M exceeded that of PX-"+b+"M.");
                if(q==null || q.Request!="The level of QZA exceeded that of QZB." ||
                   q.Restore("QZA的水平高于QZB。")!="PX-"+a+"M的水平高于PX-"+b+"M。")
                    throw new Exception("lost adjoining letters "+j);
            }
            Check(true,"49 pairs of attached identifiers preserved");
        }
        static async Task FormulaFollowup(string project,string root,string group) {
            var cases=new[]{"FormulaMore.tsv","FormulaImages.tsv"}.SelectMany(name=>
                File.ReadAllLines(Path.Combine(project,"source",name),Encoding.UTF8).Skip(1))
                .Select(l=>l.Split('\t')).ToArray();
            Check(cases.Length==48 && cases.All(r=>r.Length==4) && cases.Select(r=>r[0]).Distinct().Count()==48 &&
                  cases.Count(r=>r[1]=="address")==24,"48 address, mathematical and ordinary readings");
            var json=new JavaScriptSerializer();
            var transport=new Fake();
            int count=0;
            using(var file=new StreamWriter(new FileStream(Path.Combine(root,group,"followup.jsonl"),
                FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)))
            using(var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(10))) {
                file.AutoFlush=true;
                foreach(Tier tier in new[]{Tier.Fast,Tier.Balanced}) {
                    var service=new DocumentBatch(new TranslationClient(transport));
                    string engine=tier==Tier.Fast?"mozilla":"hy3";
                    try {
                        foreach(var row in cases) {
                            if(tier==Tier.Fast && row[1]!="address")continue;
                            int direction=Int32.Parse(row[2]);
                            var item=new DocumentBatch.Item{Direction=direction,Biomedical=true};
                            var options=new Options {Direction=direction,ReadingText=true,Biomedical=true};
                            options.Local.Disabled=new[]{"user","extra"};
                            options.Local.Tier=tier;
                            var calls=new List<object>();var review=new List<string>();
                            options.RecordLocal=(payload,actual)=>calls.Add(new{payload,actual});
                            item.Trace=(s,t,flag)=>{if(flag!=null)review.Add(flag);};
                            string id=row[0],source=row[3];
                            var watch=Stopwatch.StartNew();
                            string answer=await service.TranslateText(item,options,source,deadline.Token);
                            watch.Stop();
                            if(!DocumentBatch.Preserved(source,answer) || String.IsNullOrWhiteSpace(answer) ||
                               answer.Contains("QZ")) throw new Exception("damaged PDF format "+id);
                            file.WriteLine(json.Serialize(new{id,engine,direction,source,answer,
                                calls=calls.ToArray(),review=review.ToArray(),ms=watch.Elapsed.TotalMilliseconds,
                                utc=DateTime.UtcNow.ToString("o")}));
                            count++;
                        }
                    } finally {LocalEngine.Release();Lexicon.Close();}
                }
            }
            Check(count==72 && transport.calls==0,"72 offline follow-up results and no provider requests");
        }
        static async Task FormulaProbes(string project,string root) {
            CheckFormulaCodes();
            string group=Environment.GetEnvironmentVariable("QG_SCOPE_ROUND");
            if(group==null || !Regex.IsMatch(group,@"\A[A-Za-z0-9_-]{1,64}\z"))throw new ArgumentException("test directory");
            string path=Path.Combine(root,group,"formula.jsonl");
            var cases=File.ReadAllLines(Path.Combine(project,"source","FormulaCases.tsv"),Encoding.UTF8)
                .Skip(1).Select(l=>l.Split('\t')).ToArray();
            Check(cases.Length==60 && cases.All(r=>r.Length==4) && cases.Select(r=>r[0]).Distinct().Count()==60 &&
                  cases.Count(r=>r[1]=="independent")==24,"60 formula sentences and controls");
            var transport=new Fake();
            var client=new TranslationClient(transport);
            var options=new Options {Direction=1,ReadingText=true,Biomedical=true};
            options.Local.Disabled=new[]{"user","extra"};
            options.Local.Tier=Tier.Balanced;
            Check(Catalog.Ready("hy3"),"balanced model present");
            var split=new DocumentBatch(client){SeparateFormulas=true};
            var normal=new DocumentBatch(client);
            var json=new JavaScriptSerializer();
            using(var file=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false)))
            using(var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(15))) {
                file.AutoFlush=true;
                try {
                    // Alternate which strategy sees a sentence first.
                    for(int j=0;j<cases.Length;j++)for(int n=0;n<2;n++) {
                        bool joined=(j+n)%2==1;
                        var item=new DocumentBatch.Item{Direction=1,Biomedical=true};
                        var calls=new List<object>();var review=new List<string>();
                        int accepted=0;
                        options.RecordLocal=(payload,actual)=>calls.Add(new{payload,actual});
                        item.Trace=(s,t,flag)=>{if(flag!=null)review.Add(flag);};
                        item.JoinedFormula=()=>accepted++;
                        string id=cases[j][0],input=cases[j][3];
                        var sw=Stopwatch.StartNew();
                        var answer=await (joined?normal:split).TranslateText(item,options,input,deadline.Token);
                        sw.Stop();
                        if(!DocumentBatch.Preserved(input,answer) || String.IsNullOrWhiteSpace(answer) ||
                           (!input.Contains("QZ") && answer.Contains("QZ")) || (!joined && accepted>0))
                            throw new Exception("lost formula or exposed internal code "+id);
                        file.WriteLine(json.Serialize(new{id,source=input,joined,answer,accepted,
                            calls=calls.ToArray(),review=review.ToArray(),ms=sw.Elapsed.TotalMilliseconds,utc=DateTime.UtcNow.ToString("o")}));
                    }
                    Check(true,"120 answers retain layout slots without leaking codes");
                    Check(transport.calls==0,"document controls did not contact a provider");
                } finally {LocalEngine.Release();Lexicon.Close();}
            }
            await FormulaFollowup(project,root,group);
        }
    }
}