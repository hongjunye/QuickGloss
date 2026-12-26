using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickGloss {
    internal static partial class Lexicon {
        // Attach each pack once. UNION ALL references the native B-tree of each
        // enabled source; no 3.4M-row copy, full scan, or duplicate master DB.
        static Lite index;
        static string indexKey,forwardQuery,reverseQuery;
        static void ResetIndex() {
            if(index!=null) index.Dispose();
            index=null;indexKey=forwardQuery=reverseQuery=null;
        }
        static void EnsureIndex(Options o) {
            var pack=Catalog.Items["extra"];
            var key=String.Join(",",o.Local.Disabled)+"|"+pack.Installed+"|"+Catalog.Data;
            if(index!=null && key==indexKey) return;
            ResetIndex();
            var db=new Lite(":memory:");
            try {
                var forward=new List<string>();var reverse=new List<string>();
                foreach(string id in DefaultOrder) {
                    if(o.Local.Disabled.Contains(id)) continue;
                    string name="src_"+id,path;
                    if(id=="user") {
                        var live=User;
                        path=Path.Combine(Catalog.Data,"Terms.db");
                    } else if(id=="extra") {
                        if(!pack.Installed) continue;
                        path=pack.Target;
                    } else {
                        try {
                            var source=Source(id);
                            if(source==null) continue;
                            path=source.Filename;
                        } catch(Problem) {continue;}
                    }
                    try {
                        // Enforce read-only in the VFS as well as query_only. Otherwise
                        // ATTACH can hold a write handle on shared compact resources.
                        var uri=new Uri(Path.GetFullPath(path));
                        string file=uri.IsUnc?"file:////"+uri.Host+uri.AbsolutePath:uri.AbsoluteUri;
                        db.Query("ATTACH DATABASE ? AS "+name,file+"?mode=ro");
                        db.Query("PRAGMA "+name+".cache_size=-256");
                        // One stale or damaged optional database must not mask all
                        // enabled dictionaries by invalidating the UNION query.
                        if(id=="extra") db.Query("SELECT word,translation,phonetic,exchange FROM "+name+".stardict LIMIT 0");
                        else if(id!="user") db.Query("SELECT word,src,gloss FROM "+name+".dict LIMIT 0");
                    } catch(Problem) {continue;}
                    if(id=="user") {
                        string direct="SELECT word,'user',gloss,'','','' FROM "+name+".terms WHERE doc='' AND word=?1 COLLATE NOCASE";
                        forward.Add(direct);reverse.Add(direct);
                        reverse.Add("SELECT gloss,'user',min(word),'','','' FROM "+name+".terms WHERE doc='' AND gloss=?1 GROUP BY gloss HAVING count(*)=1");
                    } else if(id=="extra") {
                        forward.Add("SELECT word,'extra',translation,phonetic,exchange,'' FROM "+name+".stardict WHERE word=?1 COLLATE NOCASE");
                    } else {
                        forward.Add("SELECT * FROM "+name+".dict WHERE word=?1");
                        if(id!="base") reverse.Add("SELECT gloss,src,word,'','','' FROM "+name+".dict WHERE gloss=?1");
                    }
                }
                db.Query("PRAGMA query_only=ON");
                index=db;indexKey=key;
                forwardQuery=String.Join(" UNION ALL ",forward); reverseQuery=String.Join(" UNION ALL ",reverse);
            } catch {db.Dispose();throw;}
        }
        // Keep the shipped, checksum-verified indexes unchanged. An erratum
        // applies only to its named source, word and old gloss. An upstream fix
        // or a user's own choice takes effect without touching any database.
        static readonly Lazy<Dictionary<string,string[]>> errata=new Lazy<Dictionary<string,string[]>>(()=>{
            var map=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            using(var reader=new StreamReader(typeof(Lexicon).Assembly.GetManifestResourceStream("DictionaryErrata.tsv"))) {
                string line;
                while((line=reader.ReadLine())!=null) {
                    if(line.Length==0 || line.StartsWith("#")) continue;
                    var fields=line.Split('\t');
                    map.Add(fields[2],fields);
                }
            }
            return map;
        });
        static string[] Correction(string pack,string word,string gloss) {
            string[] e;
            if(pack=="user" || !errata.Value.TryGetValue(word,out e) || e[3]!=gloss) return null;
            // The extended edition can include exactly the same old label.
            if(e[0]=="ecdict") return pack=="base" || pack=="extra"?e:null;
            return e[0]==pack?e:null;
        }
        static void CorrectEntries(List<string[]> entries,string key,bool reverse) {
            if(!reverse) {
                foreach(var r in entries) {
                    var e=Correction(r[1],r[0],r[2]);
                    if(e!=null) {
                        r[2]=e[4];
                        r[5]="QuickGloss 勘误 · "+(e[0]=="ecdict"?"基础版记录 ":"源记录 ")+e[1];
                    }
                }
                return;
            }
            // Preserve the indexed reverse lookup. Only search the forward
            // index again for an exact, corrected target and an enabled pack.
            entries.RemoveAll(r=>Correction(r[1],r[2],r[0])!=null);
            foreach(var e in errata.Value.Values) {
                if(e[0]=="ecdict" || e[4]!=key) continue;
                if(index.Query(forwardQuery,e[2]).Any(r=>Correction(r[1],r[0],r[2])==e))
                    entries.Add(new[]{key,e[0],e[2],"","","QuickGloss 勘误 · 源记录 "+e[1]});
            }
        }
        // Only match an exact entry from a named edition. The same spelling
        // in the personal dictionary, a later revision, or another pack is
        // independent. Original wording stays visible in the expanded card.
        sealed class LocalNames {
            internal readonly Dictionary<string,string[]> Forward=new Dictionary<string,string[]>(StringComparer.Ordinal);
            internal readonly Dictionary<string,List<string[]>> Reverse=new Dictionary<string,List<string[]>>(StringComparer.Ordinal);
            internal static string Key(string id,string term,string old) {return id+"\t"+term+"\t"+old;}
            internal LocalNames() {
                using(var reader=new StreamReader(typeof(Lexicon).Assembly.GetManifestResourceStream("Mainland.tsv"))) {
                    string line;
                    while((line=reader.ReadLine())!=null) {
                        if(line.Length==0 || line.StartsWith("#")) continue;
                        var item=line.Split('\t');
                        Forward.Add(Key(item[0],item[1],item[2]),item);
                        // Single preferred aliases are safe to index. For a
                        // polysemous card add only reviewed technical headwords.
                        string alias=item[3];
                        if(alias.IndexOf('；')>=0) {
                            alias=alias.Split('；')[0];
                            switch(alias) {
                            case "5-羟色胺":case "孕酮":case "血管加压素":case "固有免疫":case "天然免疫":
                case "药代动力学":case "获得性免疫缺陷综合征":
                case "患病率":case "队列":case "随访":case "筛查":case "生存率":
                            case "干预":case "中位数":case "受体":case "患者":case "生物标志物":
                            case "发病率":case "敏感性":case "临床试验":case "放疗":case "化疗":break;
                            default:continue;
                            }
                        }
                        if((alias.Length<2 && alias!="酶") || alias.Length>48 || alias.IndexOfAny(new[]{';','{','['})>=0) continue;
                        List<string[]> rows;
                        if(!Reverse.TryGetValue(alias,out rows)) Reverse.Add(alias,rows=new List<string[]>());
                        rows.Add(item);
                    }
                }
            }
        }
        static readonly Lazy<LocalNames> localNames=new Lazy<LocalNames>(()=>new LocalNames());
        static string PreferredGloss(string pack,string word,string source) {
            if(pack!="medicine" && pack!="pharma" && pack!="life" && pack!="wiki") return source;
            string[] found;
            return localNames.Value.Forward.TryGetValue(LocalNames.Key(pack,word,source),out found)?found[3]:source;
        }
        static void LocalizeEntries(List<string[]> entries,string key,bool reverse) {
            if(!reverse) {
                foreach(var row in entries) {
                    string original=row[2],display=PreferredGloss(row[1],row[0],original);
                    if(display==original) continue;
                    row[2]=display;
                    row[5]="大陆常用译名 · 原词条 "+(String.IsNullOrEmpty(row[5])?original:row[5]);
                }
                return;
            }
            List<string[]> related;
            if(!localNames.Value.Reverse.TryGetValue(key,out related)) return;
            foreach(var item in related) {
                // Use the live forward index so that disabled or uninstalled
                // sources never contribute a reverse translation.
                if(entries.Any(r=>r[1]==item[0] && r[2]==item[1])) continue;
                if(index.Query(forwardQuery,item[1]).Any(r=>r[1]==item[0] && r[0]==item[1] && r[2]==item[2]))
                    entries.Add(new[]{key,item[0],item[1],"","","大陆常用译名 · 原词条 "+item[2]});
            }
        }
        static List<string[]> Lookup(Options o,string key,bool reverse) {
            EnsureIndex(o);
            string sql=reverse?reverseQuery:forwardQuery;
            if(sql.Length==0) return new List<string[]>();
            var entries=index.Query(sql,key);
            CorrectEntries(entries,key,reverse);
            if(!o.Local.OriginalTerms) LocalizeEntries(entries,key,reverse);
            foreach(var r in entries.Where(e=>e[1]=="extra")) r[4]=Regex.Match(r[4],@"(?:^|/)0:([^/]+)").Groups[1].Value;
            // A single uppercase selection can come from an all-caps title.
            // Prefer an exact symbol. Avoid folding short acronyms, mixed-case
            // names, identifiers with digits and unsupported five-letter forms.
            // Reuse the rows returned by the case-insensitive SQLite index.
            bool upper=Regex.IsMatch(key,@"^[A-Z][A-Z0-9\-]{1,}$");
            bool fold=!reverse && upper && Regex.IsMatch(key,@"^[A-Z]{5,}$") && !entries.Any(r=>r[0]==key) &&
                (key.Length>=6 || entries.Any(r=>r[4].Length>=3 && !key.Equals(r[4],StringComparison.OrdinalIgnoreCase)) ||
                 entries.Where(r=>r[1]!="base" && r[1]!="extra" && r[1]!="user").Select(r=>r[1]).Distinct().Take(2).Count()==2);
            return entries.Where(x=>x[2].Length!=0 && !o.Local.Disabled.Contains(x[1]) &&
                (x[0]==key || x[5].StartsWith("Drugs@FDA") || x[5].EndsWith(" · 药企") && key.Length>3 ||
                (x[1]=="user" && !abbreviation.IsMatch(x[0]) && key.Length>3) ||
                !Regex.IsMatch(x[0],@"^[A-Z][A-Z0-9\-]{1,}$") && (!upper || fold && Regex.IsMatch(x[0],@"^[a-z]+$"))))
                .OrderBy(x=>x[1]=="user"?-1:Array.IndexOf(o.Local.Order,x[1])).ThenBy(x=>x[0]!=key).ToList();
        }
        // Prefer the inflection table shipped in ECDICT. Suffix candidates are
        // considered only after direct lookup and must exist in a local index.
        static readonly Dictionary<string,string> irregularNoun=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"mice","mouse"},{"children","child"},{"men","man"},{"women","woman"},{"people","person"},
            {"teeth","tooth"},{"feet","foot"},{"bacteria","bacterium"},{"fungi","fungus"},{"nuclei","nucleus"},
            {"criteria","criterion"},{"phenomena","phenomenon"},{"indices","index"},{"matrices","matrix"},{"vertices","vertex"},
            {"diagnoses","diagnosis"},{"prognoses","prognosis"},{"metastases","metastasis"},{"stimuli","stimulus"},
            {"alveoli","alveolus"},{"loci","locus"},{"bacilli","bacillus"},{"mitochondria","mitochondrion"},
            {"nucleoli","nucleolus"},{"emboli","embolus"},{"thrombi","thrombus"},{"villi","villus"},
            {"appendices","appendix"},{"cortices","cortex"},{"ganglia","ganglion"},{"genera","genus"},
            {"vertebrae","vertebra"},{"larvae","larva"},{"ova","ovum"},{"radii","radius"},
            {"maxillae","maxilla"},{"septa","septum"},{"corpora","corpus"},{"hippocampi","hippocampus"},
            {"foci","focus"},{"bronchi","bronchus"},{"atria","atrium"},{"glomeruli","glomerulus"},
            {"pupae","pupa"},{"cilia","cilium"},{"sarcomata","sarcoma"},{"flagella","flagellum"},
            {"hypotheses","hypothesis"},{"analyses","analysis"},{"syntheses","synthesis"},{"theses","thesis"},
            {"meninges","meninx"},{"phalanges","phalanx"},{"axillae","axilla"},{"papillae","papilla"},
            {"bursae","bursa"},{"scapulae","scapula"},{"fasciae","fascia"},{"foramina","foramen"}
        };
        static readonly Dictionary<string,string> irregularVerb=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"bound","bind"},{"grew","grow"},{"grown","grow"},{"found","find"},{"shown","show"},{"saw","see"},
            {"seen","see"},{"rose","rise"},{"risen","rise"},{"fell","fall"},{"fallen","fall"},{"led","lead"},
            {"took","take"},{"taken","take"},{"gave","give"},{"given","give"}
        };
        static IEnumerable<string> Lemmas(string key,IEnumerable<string> matches) {
            if(key.Length<3 || key.Length>86 || abbreviation.IsMatch(key)) yield break;
            if(matches!=null) foreach(string lemma in matches)
                if(lemma.Length>1 && !key.Equals(lemma,StringComparison.OrdinalIgnoreCase)) yield return lemma;
            var m=Regex.Match(key,@"(?i)([a-z]{3,})(?:['’]s|s['’])?$");
            if(!m.Success) yield break;
            var head=key.Substring(0,m.Index);
            string term=m.Groups[1].Value.ToLowerInvariant();
            if(m.Length!=term.Length) yield return head+term;
            string singular;
            if(irregularNoun.TryGetValue(term,out singular) || irregularVerb.TryGetValue(term,out singular)) yield return head+singular;
            if(term.EndsWith("ies") || term.EndsWith("ied")) yield return head+term.Substring(0,term.Length-3)+"y";
            if(term.EndsWith("ses")) yield return head+term.Substring(0,term.Length-2)+"is";
            if(Regex.IsMatch(term,"(ses|xes|zes|ches|shes)$")) yield return head+term.Substring(0,term.Length-2);
            if(term.EndsWith("s") && !term.EndsWith("ss") && !term.EndsWith("is") && !term.EndsWith("us")) yield return head+term.Substring(0,term.Length-1);
            if(term.EndsWith("ing") || term.EndsWith("ed")) {
                string root=term.Substring(0,term.Length-(term.EndsWith("ing")?3:2));
                if(root.Length<3) yield break;
                if(Regex.IsMatch(root,@"([^aeiou])\1$")) yield return head+root.Substring(0,root.Length-1);
                yield return head+root; yield return head+root+"e";
            }
        }
        static readonly Lazy<Dictionary<string,string[]>> everyday=new Lazy<Dictionary<string,string[]>>(()=>{
            var map=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            using(var reader=new StreamReader(typeof(Lexicon).Assembly.GetManifestResourceStream("WordSenses.tsv"))) {
                string line;
                while((line=reader.ReadLine())!=null) {
                    if(line.StartsWith("#") || line=="") continue;
                    var fields=line.Split('\t');
                    if(fields.Length==4) map[fields[0]]=fields;
                }
            }
            return map;
        });
        static string MeaningKey(string value) {
            return Regex.Replace(value,@"^(?:\[[^\]]{1,8}\]|【[^】]{1,8}】)\s*|\s+|[，,。．.]$","").Trim().Replace("親","亲");
        }
        static void Gloss(EntryCard result,string key,List<string> bio,List<string> general,bool common,bool enabled) {
            string[] item;
            if(enabled && common && everyday.Value.TryGetValue(key,out item)) {
                result.Phone=item[1];result.Pos=item[2];
                result.Sources+="QuickGloss 常用词义  ·  "+item[3]+"\n";
                general.Clear();
                general.AddRange(item[3].Split('；'));
            }
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<List<string>,string> merge=values=>String.Join("；",values.Where(x=>seen.Add(MeaningKey(x))));
            if(result.GeneralFirst) {result.General=merge(general);result.Specific=merge(bio);}
            else {result.Specific=merge(bio);result.General=merge(general);}
        }
    }
}
