// Extra acceptance test. This file is compiled only in the offline test executable.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal static partial class Lexicon {
        internal static int CachedLookups {get {lock(gate) return hot.Count;}}
        internal static string[] ExplainLookup(bool reverse) {
            lock(gate) return index.Query("EXPLAIN QUERY PLAN "+(reverse?reverseQuery:forwardQuery),
                reverse?"亲和力":"affinity").Select(row=>row[3]).ToArray();
        }
        internal static string[] ActiveIndexes() {
            lock(gate) return index.Query("PRAGMA database_list").Select(r=>r[1])
                .Where(n=>n.StartsWith("src_",StringComparison.Ordinal)).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
        }
        internal static long CheckIndex(string id) {
            if(!DefaultOrder.Contains(id) || id=="user") throw new ArgumentException();
            lock(gate) {
                var rows=index.Query("PRAGMA src_"+id+".integrity_check");
                if(rows.Count!=1 || rows[0][0]!="ok") throw new InvalidDataException("SQLite integrity check: "+id);
                return Int64.Parse(index.Query("SELECT count(*) FROM src_"+id+
                    (id=="extra"?".stardict":".dict"))[0][0]);
            }
        }
        internal static string SystemSQLite() {lock(gate) return index.Query("SELECT sqlite_version()")[0][0];}
    }

    internal static partial class Tests {
        // Use the application's real query code, a new empty profile, and no model or desktop.
        // Never inspect the user's database. All externally sourced headwords are stored as hashes.
        sealed class LookupProbe {
            public string Name,Text;
            public LookupProbe(string name,string text) {Name=name;Text=text;}
        }
        static List<LookupProbe> ProbeWords(string project,Options off,Options on) {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"affinity"};
            var cases=new List<LookupProbe>();
            var terms=File.ReadAllLines(Path.Combine(project,"source","Glossary.tsv"),Encoding.UTF8)
                .Where(l=>l.Length>0 && !l.StartsWith("#",StringComparison.Ordinal)).Select(l=>l.Split('\t')).ToArray();
            var random=new Random(14075);
            Action<string,IEnumerable<string>,int> add=(group,values,n)=>{
                var selection=values.Distinct(StringComparer.OrdinalIgnoreCase).Where(w=>!seen.Contains(w))
                    .Select(w=>new{Text=w,Rank=random.Next()}).OrderBy(p=>p.Rank).Take(n).ToArray();
                if(selection.Length!=n) throw new InvalidDataException("Insufficient cases for "+group+" "+selection.Length);
                foreach(var item in selection) {seen.Add(item.Text);cases.Add(new LookupProbe(group,item.Text));}
            };
            add("term",terms.Select(t=>t[0]).Where(x=>Regex.IsMatch(x,@"^[a-zA-Z]{4,24}$")),128);
            add("phrase",terms.Select(t=>t[0]).Where(x=>Regex.IsMatch(x,@"^[a-zA-Z]{3,18} [a-zA-Z]{3,18}$")),64);
            add("reverse",terms.Select(t=>t[1]).Where(x=>Regex.IsMatch(x,@"^[\u3400-\u9fff]{2,9}$")),64);
            add("general",("window light shadow kitchen route clock table chair travel street pocket coffee notebook station " +
                "confident success newspaper remote signal channel garden weather morning evening airport meeting company " +
                "message parent tablet number traffic building camera library holiday supermarket luggage passport invoice " +
                "director hotel package budget restaurant breakfast picture mountain october speaker battery drawer option " +
                "nearby document keyboard journalist article exercise author sunset vacation ticket appointment sentence " +
                "pattern envelope candidate primary project simple choice sport future region delivery apartment fast " +
                "winter world city football money idea understand festival shopping score memory calendar office morning").Split(' '),64);
            add("form",("antibodies studies therapies biopsies arteries tissues proteins kinases samples patients " +
                "receptors molecules vaccines inhibitors mutations genes activities studies factors collected " +
                "measured controlled concluded investigated accepted reported randomized repeated altered tested " +
                "tested results cells children mice teeth women men feet data criteria analyses diagnoses hypotheses " +
                "indices matrices stimuli vertebrae nuclei bacteria fungi lives improved houses stories tables buses " +
                "finding carried running moving written chosen treated translated found taking went given seen " +
                "broken brought explained books applications meetings families selected compared replies becoming " +
                "proposed proposed variables libraries available methods procedures specialists discussed theories").Split(' '),64);
            add("miss",Enumerable.Range(1,64).Select(n=>"qglookup"+n.ToString("000")+"zx"),64);
            var extra=new List<string>();
            using(var dictionary=new Lite(Catalog.Items["extra"].Target,true)) {
                foreach(string prefix in "aero cardio neuro dermato haemato hemo micro chrono electro lymph photo tele ortho dent bio myo morph mono psycho pharm eco audio hyper hypo hydro".Split(' ')) {
                    int chosen=0;
                    foreach(var row in dictionary.Query("SELECT word FROM stardict WHERE word>=?1 COLLATE NOCASE AND word<?2 COLLATE NOCASE ORDER BY word COLLATE NOCASE LIMIT 400",prefix,prefix+"{")) {
                        string word=row[0];
                        if(!Regex.IsMatch(word,@"^[a-z]{7,23}$") || seen.Contains(word) || Lexicon.Find(off,word)!=null) continue;
                        var card=Lexicon.Find(on,word);
                        if(card==null || !card.Sources.Contains("扩展版")) continue;
                        extra.Add(word);
                        if(++chosen==6) break;
                    }
                }
            }
            add("extension",extra,64);
            Check(cases.Count==512 && seen.Count==513,"512 different keys across seven cohorts with first query reserved");
            return cases;
        }

        static int QueryTiming(string project) {
            string output=Environment.GetEnvironmentVariable("QG_INDEX_TIMING");
            if(String.IsNullOrWhiteSpace(output) || File.Exists(output)) throw new IOException("Use CheckBuild.py with a new --round");
            Catalog.Data=Path.Combine(Path.GetTempPath(),"index-study",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Catalog.Home);
            string zip=Path.Combine(Catalog.Data,"extension.zip");
            File.Copy(Path.Combine(project,"source","lib","130","ecd-extended.part"),zip);
            var pack=Catalog.Items["extra"];
            var source=LocalComponents.Pick(new[]{zip},new[]{pack});
            Check(source!=null && source.Supports(new[]{pack}),"known ECDICT 1.0.28 archive only");
            var job=Transfer.Get(new[]{pack});
            pack.Url="offline-only";pack.Mirrors=new string[0];
            job.Run(source).GetAwaiter().GetResult();
            Check(job.Local && job.Complete && pack.Installed,"extension installed from disk in a private test profile");
            var off=new Options();
            off.Local.Disabled=new[]{"extra"};
            var on=new Options();
            var order=new[]{false,true,true,false,true,false,false,true};
            try {
                Lexicon.Warm();
                Check(!Lexicon.HasEntries(),"empty user dictionary");
                var cases=ProbeWords(project,off,on);
                var salt=Encoding.UTF8;
                Func<string,string> digest=t=>ReadingMemory.Hash(salt.GetBytes(t));
                var catalog=cases.Select(c=>new {group=c.Name,key=digest(c.Text)}).ToArray();
                var legs=new List<object>();
                var expected=new string[2][];
                for(int pass=0;pass<order.Length;pass++) {
                    bool extra=order[pass];
                    int eq=extra?1:0;
                    var options=extra?on:off;
                    // Adjacent legs share exactly the same permutation, reverse which condition starts.
                    var generator=new Random(14075+pass/2);
                    var permutation=Enumerable.Range(0,cases.Count).OrderBy(i=>generator.Next()).ToArray();
                    Lexicon.Close();
                    Lexicon.Warm();
                    var cards=new EntryCard[cases.Count];
                    var ms=new long[cases.Count];
                    var again=new long[cases.Count];
                    var timer=Stopwatch.StartNew();
                    var first=Lexicon.Find(options,"affinity");
                    timer.Stop();
                    long initial=timer.ElapsedTicks;
                    Check(first!=null && first.Primary=="亲和力；亲和性；亲缘关系" &&
                        first.Sources.Contains("扩展版")==extra,"first lookup after reopening "+pass);
                    foreach(int n in permutation) {
                        string text=cases[n].Text;
                        timer.Restart();
                        var card=Lexicon.Find(options,text);
                        timer.Stop();
                        ms[n]=timer.ElapsedTicks;
                        cards[n]=card;
                    }
                    Check(Lexicon.CachedLookups==cases.Count+1,"all different inputs occupy their own cache entries "+pass);
                    foreach(int n in permutation) {
                        string text=cases[n].Text;
                        timer.Restart();
                        var card=Lexicon.Find(options,text);
                        timer.Stop();
                        again[n]=timer.ElapsedTicks;
                        if(!Object.ReferenceEquals(card,cards[n])) throw new InvalidDataException("unmatched cached lookup");
                    }
                    var answers=cards.Select(card=>card==null?"":digest(card.Primary)).ToArray();
                    if(expected[eq]==null) expected[eq]=answers;
                    else Check(expected[eq].SequenceEqual(answers),"same results in repeated blocks "+pass);
                    Check(cases.Select((c,n)=>c.Name=="extension"?(cards[n]!=null)==extra:
                        c.Name!="miss" || cards[n]==null).All(v=>v),"controlled extra-only and missing keys "+pass);
                    var forward=Lexicon.ExplainLookup(false);
                    var reverse=Lexicon.ExplainLookup(true);
                    var active=Lexicon.ActiveIndexes();
                    Check(active.Length==8+eq && active.Contains("src_extra")==extra,"active source count "+pass);
                    Check(forward.Count(q=>q.StartsWith("SEARCH ",StringComparison.Ordinal))>=8+eq &&
                        reverse.Count(q=>q.StartsWith("SEARCH ",StringComparison.Ordinal))>=8 &&
                        forward.Concat(reverse).All(q=>!q.StartsWith("SCAN ",StringComparison.Ordinal)),
                        "no linear scan in either query plan "+pass);
                    legs.Add(new {extra,initial,permutation,fresh=ms,repeat=again,answers,active,forward,reverse});
                }
                var databases=new List<object>();
                foreach(var asset in Catalog.Items.Values.Where(a=>a.Count>0 || a.Id=="extra").OrderBy(a=>a.Id,StringComparer.Ordinal)) {
                    long count=Lexicon.CheckIndex(asset.Id);
                    Check(count>0 && (asset.Id=="extra"?count>3000000:count==asset.Count),"SQLite integrity and row count "+asset.Id+" "+count);
                    databases.Add(new {id=asset.Id,digest=asset.DatabaseHash,rows=count});
                }
                var data=new {version=1,frequency=Stopwatch.Frequency,sqlite=Lexicon.SystemSQLite(),catalog,legs,databases};
                var serializer=new JavaScriptSerializer{MaxJsonLength=10000000};
                using(var writer=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None),new UTF8Encoding(false)))
                    writer.WriteLine(serializer.Serialize(data));
                return 0;
            } finally {Lexicon.Close();}
        }
    }
}
