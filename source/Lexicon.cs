using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    // Windows 10/11 ship SQLite. Use bound UTF-16 parameters for all user data.
    internal sealed class Lite:IDisposable {
        const string Dll="winsqlite3.dll";
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] name,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare16_v2(IntPtr db,[MarshalAs(UnmanagedType.LPWStr)]string sql,int length,out IntPtr stmt,IntPtr tail);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_bind_text16(IntPtr stmt,int column,[MarshalAs(UnmanagedType.LPWStr)]string value,int size,IntPtr dispose);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int index);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        IntPtr handle;
        internal readonly string Filename;
        internal Lite(string path,bool readOnly=false) {
            Filename=path;
            if(!readOnly && path!=":memory:") Directory.CreateDirectory(Path.GetDirectoryName(path));
            // Only the private in-memory index attaches file: URIs. Terms,
            // filenames and search strings never become SQL text.
            const int openUri=0x40;
            int flags=(readOnly?1:6)|(path==":memory:"?openUri:0);
            if(sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out handle,flags,IntPtr.Zero)!=0) {
                Dispose();throw new Problem("无法打开本地数据库。");
            }
        }
        internal List<string[]> Query(string sql,params string[] args) {
            lock(this) {
                var rows=new List<string[]>();
                IntPtr stmt;
                if(sqlite3_prepare16_v2(handle,sql,-1,out stmt,IntPtr.Zero)!=0) throw Error();
                try {
                    for(int i=0;i<args.Length;i++)
                        if(sqlite3_bind_text16(stmt,i+1,args[i]??"",-1,new IntPtr(-1))!=0) throw Error();
                    int state;
                    while((state=sqlite3_step(stmt))==100) {
                        var row=new string[sqlite3_column_count(stmt)];
                        for(int i=0;i<row.Length;i++) row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,i))??"";
                        rows.Add(row);
                    }
                    if(state!=101) throw Error();
                    return rows;
                } finally {sqlite3_finalize(stmt);}
            }
        }
        Problem Error() {return new Problem("本地数据库  ·  "+Marshal.PtrToStringUni(sqlite3_errmsg16(handle)));}
        public void Dispose() {lock(this) {if(handle!=IntPtr.Zero) sqlite3_close(handle);handle=IntPtr.Zero;}}
    }
    internal sealed class EntryCard {
        internal string Word,Phone="",Pos="",Specific="",General="",Sources="";
        internal bool GeneralFirst;
        internal string ExactGeneric,ReadingTerm;
        internal bool CustomTerm;
        internal string Primary {get {return GeneralFirst && General.Length!=0 || Specific.Length==0?General:Specific;}}
        internal string Display(bool showAll,bool phonetic,bool general) {
            var lines=new List<string>();
            if((showAll || phonetic) && Phone.Length!=0) lines.Add("/"+Phone.Trim('/')+"/  "+Pos);
            if((general || showAll) && Specific.Length!=0 && General.Length!=0) {
                string a="生物医学\n"+Specific,b="通用释义\n"+General;
                lines.Add(GeneralFirst?b:a);lines.Add(GeneralFirst?a:b);
            } else lines.Add(Primary);
            return String.Join("\n",lines);
        }
    }
    internal static partial class Lexicon {
        internal static readonly string[] DefaultOrder={"user","quick","cross","medicine","pharma","life","wiki","base","extra"};
        internal static readonly string[] Labels={"用户词典","QuickGloss 生物医学专业词典","NAER 两岸医学对照","NAER 医学","NAER 药学","NAER 生命科学","Wikidata 生物医学精选","ECDICT 基础版","ECDICT 扩展版"};
        internal static string Label(string src) {return Labels[Array.IndexOf(DefaultOrder,src)];}
        static readonly object gate=new object();
        static Lite user;
        static readonly Dictionary<string,Lite> sources=new Dictionary<string,Lite>();
        static Lite Source(string id) {
            Lite db;
            if(sources.TryGetValue(id,out db)) return db;
            var pack=Catalog.Items[id];
            if(File.Exists(pack.Disabled)) return null;
            // Compact builds already contain the exact SQLite file. Verify it
            // before opening read-only instead of creating a second 55 MB copy.
            if(!pack.Installed) {
                string file=pack.LocalPack;
                if(!File.Exists(file)) return null;
                pack.InstallBuiltIn(file);
                if(file.EndsWith(".db",StringComparison.OrdinalIgnoreCase)) return sources[id]=new Lite(file,true);
            }
            return sources[id]=new Lite(pack.Target,true);
        }
        internal static void Warm() {
            lock(gate) {
                try {
                    var store=User;
                    foreach(var pack in Catalog.Items.Values.Where(x=>x.Count>0)) Source(pack.Id);
                } catch(Exception) {}
            }
        }
        internal static void Manage(AssetInfo asset,bool install) {
            lock(gate) {
                ResetIndex();
                Lite db;
                if(sources.TryGetValue(asset.Id,out db)) {db.Dispose();sources.Remove(asset.Id);}
                if(install) asset.InstallBuiltIn(asset.LocalPack);
                else {
                    Directory.CreateDirectory(Path.GetDirectoryName(asset.Target));
                    File.WriteAllText(asset.Disabled,asset.Hash);
                    if(File.Exists(asset.Target)) File.Delete(asset.Target);
                }
                hot.Clear();quick=null;reverseQuick=null;compoundNamesZh=null;
                var store=User;
                long stamp=NextRevision();
                store.Query("INSERT OR REPLACE INTO revision VALUES(1,?)",stamp.ToString());
                Interlocked.Exchange(ref generation,stamp);
            }
        }
        static Dictionary<string,string[]> quick;
        static Regex compoundNames;
        static string[][] reverseQuick;
        static volatile CompoundName[] compoundNamesZh;
        static CompoundName[] DiagnosticNames(IEnumerable<string[]> rows) {
            // Use only unambiguous compound names from the authored pack.
            // Skip names with digits, negation or a single generic modifier.
            const string head=@" (?:disease|cancer|leukemia|syndrome|lymphoma|carcinoma|arthritis|colitis|erythematosus|myeloma)$";
            return rows.Where(r=>r[1].Length>=4 && String.IsNullOrEmpty(r[2]) &&
                          !abbreviation.IsMatch(r[0]) && Regex.IsMatch(r[1],@"^[㐀-鿿A-Z ]+$") &&
                          Regex.IsMatch(r[1],@"(?:病|癌|炎|综合征|瘤|疮)$"))
                .GroupBy(r=>r[1]).Where(g=>g.Count()==1).Select(g=>g.First())
                .Where(r=>Regex.IsMatch(r[0],@"^[A-Za-z]+(?:[ -][A-Za-z]+){2,6}$") &&
                          !Regex.IsMatch(r[0],@"(?i)non") && Regex.IsMatch(r[0],head,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                .SelectMany(r=>new[]{r[1],r[1].Replace(" ","")}.Distinct().Select(x=>new CompoundName(x,r[0])))
                .GroupBy(n=>n.Source).Where(g=>g.Count()==1).Select(g=>g.First()).ToArray();
        }
        internal static CompoundName MissingName(string source,string answer) {
            var names=compoundNamesZh;
            if(names==null)return null;
            CompoundName result=null;
            foreach(var term in names) {
                int at=source.IndexOf(term.Source,StringComparison.Ordinal);
                if(at<0)continue;
                if(at>0 && source[at-1]=='非')return null;
                if(result!=null || source.LastIndexOf(term.Source,StringComparison.Ordinal)!=at)return null;
                result=term;
            }
            return result!=null && result.Missing(answer)?result:null;
        }
        static readonly Regex wordToken=new Regex(@"[A-Za-z0-9α-ω]+(?:[‐‑–\-'][a-zA-Z0-9α-ω]+)*[⁺+]?|[a-zA-Z]+");
        static readonly Regex abbreviation=new Regex(@"^[A-Z][A-Z0-9\-α-ω]+$|^[a-z]+[A-Z]{2,}$");
        static readonly Regex clinical=new Regex(@"(?i)\b(?:cohorts?|trials?|patients?|participants?|clinical|randomi[sz]ed|outcomes?|(?:primary|secondary|efficacy|trial|clinical|safety) endpoints?|follow[- ]up|mortality|risk|placebo|baseline|hazard|incidence|control group|study population|group [a-z0-9]|group with a score|adverse events?)\b");
        static string Singular(string term) {
            int at=Math.Max(term.LastIndexOf(' '),term.LastIndexOf('-'))+1;
            string noun;
            if(irregularNoun.TryGetValue(term.Substring(at),out noun)) return term.Substring(0,at)+noun;
            if(term.EndsWith("ies",StringComparison.OrdinalIgnoreCase)) return term.Substring(0,term.Length-3)+"y";
            if(term.EndsWith("analyses",StringComparison.OrdinalIgnoreCase))
                return term.Substring(0,term.Length-2)+"is";
            if(term.EndsWith("s") && !term.EndsWith("ss") && !term.EndsWith("is")) return term.Substring(0,term.Length-1);
            return term;
        }
        // Translate the relation as one unit. A number following a statistical
        // interval is a boundary or reference value, never a participant count.
        static readonly Regex intervals=new Regex(@"(?i)\b(?<type>confidence interval|credible interval|prediction interval|interval|CI)\s+(?<still>still\s+)?(?<verb>(?:(?:did|does|do)\s+not\s+)?(?:includ(?:e[ds]?|ing)|exclud(?:e[ds]?|ing)|contain(?:s|ed)?|cross(?:es|ed)?|span(?:s|ned)?))\s+(?<value>[−-]?\d+(?:\.\d+)?%?|zero|one)\b(?!\s+(?:patients?|participants?|cases?|people|trials?|subjects?|observations?)\b)");
        static void StatisticalTerms(string text,Dictionary<string,string> terms,bool fixedSlots) {
            foreach(Match m in Regex.Matches(text,@"(?i)\b(?:(?:the )?(?:lack|absence) of statistical significance|not statistically significant|did not reach statistical significance|no statistically significant (?:difference|change|association))\b")) {
                string key=m.Value.ToLowerInvariant();
                terms[m.Value]=key.EndsWith("difference")?"无统计学显著差异":key.EndsWith("change")?"无统计学显著变化":
                    key.EndsWith("association")?"无统计学显著关联":key=="not statistically significant"?"无统计学显著性":"未达到统计学显著性";
            }
            if(fixedSlots && !Regex.IsMatch(text,@"(?i)\b(?:algebra|arithmetic|mathematical|regular|facial|artistic|logical|boolean|syntax|code|calculation|freedom of|political)\b")) {
                foreach(Match phrase in Regex.Matches(text,@"(?<![A-Za-z0-9])(?<name>[A-Z]{2,}[A-Z0-9]*(?:[-–][A-Za-z0-9α-ω]+)*|[a-z]{1,3}RNA|[a-z]{1,3}[A-Z]{2,}[\dα-ω]*) (?i:expression)\b")) {
                    string name=phrase.Groups["name"].Value;
                    if(Regex.IsMatch(name,@"\d|RNA$") || Regex.IsMatch(text,@"(?i)\b(?:genes?|protein|receptor|cells?|tissues?|transcript|serum|mice|plasma|tumor|tumour|patient)\b"))
                        terms[phrase.Value]=name+" 表达";
                }
            }
            if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:caus\w+|infer\w*|correlat\w*|analyses|analysis|between|evidence|adjusted|statistic\w+|exposure|risk|outcomes?)\b") &&
                !Regex.IsMatch(text,@"(?i)\b(?:members?|clubs?|professional|trade|national|medical association|nonprofit|founded|federation|president|board|association of|association for)\b")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:an |the )?association(?=[,.;]|$|\s+(?:can(?:not)?|could|may|might|was|is|has)\s+(?:(?:not|never)\s+)?(?:be\s+|been\s+)?(?:ruled out|excluded|observed|detected|found|established)\b)"))
                    terms[m.Value]="关联";
            }
            if(TranslationStyle.Genre(text)=="patent") {
                foreach(Match claim in Regex.Matches(text,@"(?i)\b(?:according to )?claims?(?=\s+\d+\b)"))
                    terms[claim.Value]=claim.Value.IndexOf(' ')>0?"根据权利要求":"权利要求";
                bool mechanical=Regex.IsMatch(text,@"(?i)\b(?:housing|assembly|mechanical|support|supports|coupled|mounting|attached|shaft|fastener|hinge|bearing|flange|frame|brackets?|enclosure|removable|rigid|sliding|screws?)\b") &&
                    !Regex.IsMatch(text,@"(?i)\b(?:browser|markup|punctuation|mathematic\w*|software|file|smartphone|GUI|interface|displaying|text editor|financial|tax)\b");
                if(mechanical)
                    foreach(Match token in Regex.Matches(text,@"(?i)\b(?:(?:support|mounting) brackets?|brackets?|(?:locking|retaining) tabs?|tabs?|flanges?|bearings?|fasteners?|pivot shafts?|retaining rings?|gaskets?|hinges?|washers?|latches|latch|guide rails?)\b")) {
                        string key=token.Value.ToLowerInvariant().TrimEnd('s');
                        terms[token.Value]=key=="bracket"?"支架":key=="support bracket"?"支撑架":key=="mounting bracket"?"安装支架":
                            key=="tab"?"凸片":key=="locking tab"?"锁定片":key=="retaining tab"?"固定片":key=="flange"?"法兰":
                            key=="bearing"?"轴承":key=="fastener"?"紧固件":key=="pivot shaft"?"枢轴":key=="retaining ring"?"挡圈":
                            key=="gasket"?"密封垫":key=="hinge"?"铰链":key=="washer"?"垫圈":key=="guide rail"?"导轨":"锁扣";
                    }
                foreach(Match phrase in Regex.Matches(text,@"(?i)\b(?:contacts? the|in contact with the|outer housing|inner housing|electrical connector|removably connected to)\b"))
                    if(phrase.Value.IndexOf("contact",StringComparison.OrdinalIgnoreCase)<0 || !Regex.IsMatch(text,@"(?i)\b(?:phone|email|information|address|directory|list)\b"))
                        switch(phrase.Value.ToLowerInvariant()) {
                            case "contacts the":case "contact the":case "in contact with the":terms[phrase.Value]="接触";break;
                            case "outer housing":terms[phrase.Value]="外壳";break;
                            case "inner housing":terms[phrase.Value]="内壳";break;
                            case "electrical connector":terms[phrase.Value]="电连接器";break;
                            case "removably connected to":terms[phrase.Value]="可拆卸地连接至";break;
                        }
            }
            if(TranslationStyle.Research.IsMatch(text)) {
                // Treat a measured observation window as a single noun
                // phrase. An unprotected measure next to a terminology slot
                // can otherwise vanish even when every slot was restored.
                if(fixedSlots) {
                    foreach(Match duration in Regex.Matches(text,@"(?i)(?<![A-Za-z0-9.,–—-])(\d+(?:\.\d+)?)\s+(hours?|days?|weeks?|months?|years?)\s+of (follow[- ]up|observation|monitoring|treatment|therapy|exposure|surveillance|rehabilitation)\b(?!\s+(?:visits?|examinations?|assessments?|tests?|sessions?|data|records?)\b)")) {
                        string unit=duration.Groups[2].Value.ToLowerInvariant().TrimEnd('s');
                        string field=duration.Groups[3].Value.ToLowerInvariant();
                        string period=unit=="day"?"天":unit=="week"?"周":unit=="month"?"个月":unit=="hour"?"小时":"年";
                        string noun=field.StartsWith("follow")?"随访":field=="observation"?"观察":
                            field=="treatment" || field=="therapy"?"治疗":field=="exposure"?"暴露":field=="rehabilitation"?"康复":"监测";
                        terms[duration.Value]=duration.Groups[1].Value+period+noun;
                    }
                }
                if(Regex.IsMatch(text,@"(?i)\b(?:randomi[sz]\w*|trials?|participants?|placebo|reviewers?|assessors?|investigators?|allocat\w*|study personnel)\b") &&
                   !Regex.IsMatch(text,@"(?i)\b(?:light|bright|sun|glare|eye|vision|temporar\w*|injur\w*|flash|accident|damage)\b"))
                    foreach(Match m in Regex.Matches(text,@"(?i)\b(?:was|were|is|are|remained) (not )?blinded\b(?! (?:to|by|in|from)\b)"))
                        terms[m.Value]=m.Groups[1].Success?"未采用盲法":"采用了盲法";
                if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:blind(?:ed|ing)|group (?:allocation|assignment)|placebo|patients?|participants?|clinical trial|statistical(?:ly)?)\b")) {
                    foreach(Match role in Regex.Matches(text,@"(?i)(?<=,\s)(?:but )?not (?:the |(?<owner>their|our|his|her|my|your) )?(?<role>patients|participants|assessors|reviewers|investigators|physicians|nurses|researchers|relatives|families|parents|siblings|caregivers|carers|partners|family members|doctors|clinicians|surgeons)(?=,)")) {
                        string noun=role.Groups["role"].Value.ToLowerInvariant();
                        string label=noun=="patients"?"患者":noun=="participants"?"受试者":noun=="assessors"?"评估者":
                            noun=="reviewers"?"评审者":noun=="physicians" || noun=="doctors"?"医生":noun=="nurses"?"护士":
                            noun=="relatives"?"亲属":noun=="families" || noun=="family members"?"家属":noun=="parents"?"父母":
                            noun=="siblings"?"兄弟姐妹":noun=="caregivers" || noun=="carers"?"照护者":noun=="partners"?"伴侣":
                            noun=="clinicians"?"临床医生":noun=="surgeons"?"外科医生":"研究人员";
                        string owner=role.Groups["owner"].Value.ToLowerInvariant();
                        string possessive=owner==""?"":owner=="my"?"我的":owner=="our"?"我们的":owner=="your"?"你的":"其";
                        terms[role.Value]="而非"+possessive+label;
                    }
                }
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:the |sample |arithmetic )mean(?=\s+(?:was|is|of|value|±|=))"))
                    terms[m.Value]="平均值";
                if(Regex.IsMatch(text,@"(?i)\b(?:trials?|treatment|participants?|patients?|placebo)\b") &&
                    Regex.IsMatch(text,@"(?i)\b(?:blinding|blind(?:ed)?|allocation|randomi[sz]\w*|statistically|knew|aware)\b") &&
                    !Regex.IsMatch(text,@"(?i)\b(?:students?|class|school|homework|schedule|duties|jobs?)\b"))
                    foreach(Match m in Regex.Matches(text,@"(?i)\b(?:the )?assignments?\b")) terms[m.Value]="分组情况";
            }
            if(text.IndexOf("interval",StringComparison.OrdinalIgnoreCase)<0 && text.IndexOf("CI",StringComparison.Ordinal)<0) return;
            foreach(Match m in Regex.Matches(text,@"(?i)\binterval(?=\s+for\s+(?:the\s+)?(?:remaining\s+|other\s+)?(?:participants?|patients?|subjects?|groups?|subgroups?)[^.;]{0,32}\b(?:includ|exclud|cross|contain))"))
                terms[m.Value]="区间";
            foreach(Match m in intervals.Matches(text)) {
                if(terms.Keys.Any(k=>Occurs(m.Value,k) || Occurs(k,m.Value))) continue;
                string type=m.Groups["type"].Value.ToLowerInvariant();
                string label=type=="confidence interval"?"置信区间":type=="credible interval"?"可信区间":
                    type=="prediction interval"?"预测区间":type=="ci"?"CI":"区间";
                string verb=m.Groups["verb"].Value.ToLowerInvariant();
                bool negative=verb.Contains("not");
                string relation=verb.Contains("exclu")?(negative?"不排除":"不包含"):
                    verb.Contains("cross")?(negative?"未跨越":"跨越"):negative?"不包含":"包含";
                string value=m.Groups["value"].Value;
                if(value=="zero") value="零";
                else if(value=="one") value="一";
                terms[m.Value]=label+(m.Groups["still"].Success?"仍":"")+relation+value;
            }
        }
        static void ClinicalTerms(string text,Dictionary<string,string> terms,bool articleContext) {
            foreach(Match m in Regex.Matches(text,@"(?i)\b(?:the figure(?= (?:shows?|illustrates?|depicts?|includes?|presents?|displays?|contains?)\b)|(?<=in )the figure|agreement between (?:the )?(?:two )?(?:observers|raters|reviewers))\b")) {
                if(terms.ContainsKey(m.Value)) continue;
                string phrase=m.Value.ToLowerInvariant();
                if(phrase.StartsWith("agreement")) {
                    string who=phrase.EndsWith("observers")?"观察者":phrase.EndsWith("raters")?"评分者":"评审者";
                    terms[m.Value]=(phrase.Contains("two ")?"两名":"")+who+"之间的一致性";
                } else terms[m.Value]="该图";
            }
            // An association that might disappear on adjustment is
            // "apparent" in the tentative sense, not evidence of significance.
            // Do not change predicates such as "became apparent".
            if(Regex.IsMatch(text,@"(?i)\b(?:explain\w*|attribut\w*|bias|confound\w*|reflect\w*|adjust\w*|correction|artifacts?|chance|uncertain\w*)\b") &&
                (articleContext || TranslationStyle.Research.IsMatch(text) || clinical.IsMatch(text))) {
                foreach(Match m in Regex.Matches(text,@"(?i)\bapparent (?:benefits?|advantages?|effects?|associations?|differences?|improvements?|reductions?|increases?|correlations?)\b")) {
                    var noun=m.Value.Substring(m.Value.IndexOf(' ')+1).ToLowerInvariant().TrimEnd('s');
                    string word=noun=="benefit"?"获益":noun=="advantage"?"优势":noun=="effect"?"效应":noun=="association"?"关联":
                        noun=="difference"?"差异":noun=="improvement"?"改善":noun=="reduction"?"减少":noun=="increase"?"增加":"相关性";
                    terms[m.Value]="表面上的"+word;
                }
            }
            if(Regex.IsMatch(text,@"(?i)\b(?:withheld from|disclosed to|reported to|notified|informed|provided to|submitted to) (?:the |a )?(?:review |expert |adjudication )?panel\b") &&
                !Regex.IsMatch(text,@"(?i)\b(?:display|control|image|screen|button|solar|electrical|instrument) panels?\b"))
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:(?:review|expert|adjudication) )?panel\b"))
                    if(!terms.ContainsKey(m.Value)) terms[m.Value]=m.Value.IndexOf("review",StringComparison.OrdinalIgnoreCase)>=0?"评审组":"专家组";
            // Generic words such as "encounter" and "visit" have a
            // distinct sense in records of care. Keep ordinary meetings,
            // web visits, interest rates, etc. outside this context.
            bool care=Regex.IsMatch(text,@"(?i)\b(?:hospitali[sz](?:ed|ations?)|emergency department|inpatients?|outpatients?|medical records?|health care|patients?|medical claims?|healthcare|clinical|electronic health records?)\b");
            if(care && !Regex.IsMatch(text,@"(?i)\b(?:websites?|web pages?|browsers?|chance encounter|encounters? with|online traffic)\b")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:emergency department|urgent care|inpatient|outpatient|healthcare|medical|hospital|clinical|care|ambulatory)? ?(?:encounters?|visits?)\b")) {
                    string phrase=m.Value.TrimStart(),label=phrase.ToLowerInvariant();
                    if(terms.Keys.Any(k=>Occurs(k,phrase)||Occurs(phrase,k)) || Regex.IsMatch(text,@"(?i)\b(?:site|study|home|follow-up|baseline|family|routine) "+Regex.Escape(label)+@"\b")) continue;
                    string prefix=label.StartsWith("urgent")?"急症":label.StartsWith("emergency")?"急诊":label.StartsWith("outpatient")?"门诊":
                        label.StartsWith("inpatient")?"住院":label.StartsWith("hospital")?"医院":label.StartsWith("ambulatory")?"门诊":"";
                    // Exclude verb uses, including patients who encounter an obstacle.
                    if(Regex.IsMatch(label,@"^(?:encounters?|visits?)$") &&
                       !Regex.IsMatch(text.Substring(0,m.Index).TrimEnd(),@"(?:(?i:\b(?:their|our|any|previous|first|last|an?|all|index|eligible|recorded|the|of|during|per|each|total))|\d|\b[A-Z]{2,}(?:/[A-Z]{2,})?)$")) continue;
                    terms[phrase]=prefix+"就诊";
                }
            }
            if((!articleContext && !clinical.IsMatch(text)) || Regex.IsMatch(text,@"(?i)\b(?:concert|calendar|festival|tickets?|sports|social event|charity|upcoming|webinar|conference)\b")) return;
            foreach(Match item in Regex.Matches(text,@"(?i)\b(?:otherwise (?:similar|comparable) at baseline|both (?:outcomes|endpoints)|(?:were|was) followed for longer)\b")) {
                if(terms.Keys.Any(k=>Occurs(item.Value,k))) continue;
                string phrase=item.Value.ToLowerInvariant();
                terms[item.Value]=phrase.StartsWith("otherwise")?"其他基线特征相似":phrase=="both outcomes"?"两项结局":
                    phrase=="both endpoints"?"两项终点":"接受了更长时间的随访";
            }
            foreach(Match span in Regex.Matches(text,@"(?i)\b(differences?|similarities|similar|different|comparable) at baseline\b")) {
                if(terms.Keys.Any(k=>Occurs(span.Value,k))) continue;
                string head=span.Groups[1].Value.ToLowerInvariant();
                terms[span.Value]=head=="comparable"?"基线时具有可比性":head=="different"?"基线时不同":
                    head=="similar"?"基线时相似":head=="similarities"?"基线相似性":"基线差异";
            }
            if(!Regex.IsMatch(text,@"(?i)\b(?:court|jury|criminal|attorney|lawsuit|subscription|free trial|software|defendant)\b")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:trials?|placebo|superiority|non-?inferiority|equivalence|response rates?|clinical benefit|allocation concealment|blinding|double[- ]blind|open[- ]label|assessors?)\b")) {
                    if(terms.Keys.Any(k=>Occurs(k,m.Value) || Occurs(m.Value,k))) continue;
                    string word=m.Value.ToLowerInvariant().TrimEnd('s');
                    string value=word=="trial"?"试验":word=="placebo"?"安慰剂":word=="superiority"?"优效性":
                        word.StartsWith("non")?"非劣效性":word=="equivalence"?"等效性":word=="response rate"?"应答率":
                        word=="clinical benefit"?"临床获益":word=="allocation concealment"?"分配隐藏":word=="blinding"?"盲法":
                        word.StartsWith("double")?"双盲":word.StartsWith("open")?"开放标签":"评估者";
                    terms[m.Value]=value;
                }
            }
            // Rates without a named denominator in percentage comparisons. Preserve finance and named rates.
            if(text.Contains("%") && !Regex.IsMatch(text,@"(?i)\b(?:interest|mortgages?|bank|financial|exchange|currency|tax|discount|loan|bond|inflation)\b")) {
                foreach(Match rate in Regex.Matches(text,@"(?i)(?:(?<=\bthe )rates?|^rates?)\b(?= (?:was|were|is|are|of|fell|rose|dropped|declined|increased|decreased|remained|changed|improved)\b)"))
                    if(!terms.ContainsKey(rate.Value)) terms[rate.Value]="比例";
            }
            foreach(Match hit in Regex.Matches(text,@"(?i)\b(primary and secondary (?:outcomes?|endpoints?)|secondary and primary (?:outcomes?|endpoints?))\b")) {
                if(terms.Keys.Any(k=>Occurs(hit.Value,k) && !Regex.IsMatch(k,@"(?i)^(?:primary|secondary) (?:outcomes?|endpoints?)$"))) continue;
                string order=hit.Value.StartsWith("primary",StringComparison.OrdinalIgnoreCase)?"主要和次要":"次要和主要";
                terms[hit.Value]=order+(hit.Value.IndexOf("endpoint",StringComparison.OrdinalIgnoreCase)>=0?"终点":"结局");
            }
            foreach(Match hit in Regex.Matches(text,@"(?i)\b(events?|outcomes?|participants?|follow-up|exposure|subgroups?|at baseline|study visits?|endpoints?)\b")) {
                string word=hit.Value;
                if(terms.ContainsKey(word)) continue;
                switch(word.ToLowerInvariant().TrimEnd('s')) {
                    case "event":
                        if(!Regex.IsMatch(text,@"(?i)\b(adverse|cardiovascular)\s+events?\b")) terms[word]="事件";
                        break;
                    case "outcome": terms[word]="结局";break;
                    case "endpoint": terms[word]="终点";break;
                    case "study visit": terms[word]="研究访视";break;
                    case "participant": terms[word]="受试者";break;
                    case "follow-up": terms[word]="随访";break;
                    case "at baseline": terms[word]="在基线时";break;
                    case "exposure": terms[word]="暴露";break;
                    case "subgroup": terms[word]="亚组";break;
                }
            }
        }
        static readonly Regex pharmaContext=new Regex(@"(?i)\b(?:patients?|sponsors?|pharma(?:ceuticals?)?|treatments?|trials?|therap\w+|drugs?|placebo|antibod\w+|approved|approval|prescribed|efficacy|medications?|mg|doses?|label|safety|oncology|cancer|tumou?r|receptors?|cells?)\b");
        static void QuickTerms(string text,Dictionary<string,string> terms,Lite db,bool reverse) {
            if(quick==null) {
                quick=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
                foreach(var row in db.Query("SELECT word,gloss,original FROM dict WHERE src='quick'")) {
                    if(row[1].Contains("；")) continue;
                    if(row[2].EndsWith(" · 商品名")) row[1]=row[1].Split('（')[0];
                    if(row[2].EndsWith(" · 产品") || row[2].EndsWith(" · 成分")) row[1]=row[0];
                    quick[Clean(row[0])]=row;
                }
                // Exact multi-part labels only. Do not split phosphate qualifiers or
                // company names at punctuation and then match their shorter parent.
                var phrases=quick.Where(p=>Regex.IsMatch(p.Key,@"[(),&./\[\]]") &&
                    (p.Value[2].EndsWith(" · 制剂名") || p.Value[2].EndsWith(" · 项目译名") || p.Value[2].EndsWith(" · 关联成分") || p.Value[2].EndsWith(" · 药企")))
                    .Select(p=>p.Key).OrderByDescending(x=>x.Length).Select(x=>Regex.Escape(x).Replace(@",\ ",@",\s*").Replace(@"\ ",@"\s+")).ToArray();
                compoundNames=phrases.Length==0?null:new Regex(@"(?<![\w-])(?:"+String.Join("|",phrases)+@")(?![\w-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            }
            if(reverse) {
                // Only unambiguous noun phrases that do not depend on English number agreement.
                if(compoundNamesZh==null) compoundNamesZh=DiagnosticNames(quick.Values);
                if(reverseQuick==null) reverseQuick=quick.Values
                    .Where(r=>r[1].Length>=4 && Regex.IsMatch(r[1],@"(?:偏倚|混杂|亲和力|微环境|生存期|基因表达|蛋白质表达|回归|信号转导|信号通路|应答率|免疫应答|结局|毒性|活性|特异性|敏感性|耐药性|药代动力学|药效学|血小板活化|血小板聚集|血小板计数|血栓形成|淋巴结转移|淋巴结受累|身体活动不足|木薯淀粉)$") &&
                        !abbreviation.IsMatch(r[0]) && r[0].Contains(" "))
                    .GroupBy(r=>r[1]).Where(g=>g.Count()==1).Select(g=>g.First()).OrderByDescending(r=>r[1].Length).ToArray();
                foreach(var r in reverseQuick) {
                    if(terms.Count>=16) break;
                    if(text.Contains(r[1]) && !Shadowed(text,terms.Keys,r[1])) terms.Add(r[1],r[0]);
                }
                return;
            }
            bool pharma=pharmaContext.IsMatch(text);
            foreach(Match m in Regex.Matches(text,@"(?i)\b(?:Johnson & Johnson|Merck & Co\.?|Amgen Inc\.?)(?!\w)")) {
                string key=m.Value.TrimEnd('.');
                string[] pair;
                if((quick.TryGetValue(key,out pair) || quick.TryGetValue(key+".",out pair)) && !terms.ContainsKey(key)) terms[key]=pair[1];
            }
            if(compoundNames!=null && text.IndexOfAny("(),&./[]".ToCharArray())>=0) {
                foreach(Match m in compoundNames.Matches(text)) {
                    if(terms.Count>=32) break;
                    string[] row;
                    string key=Clean(m.Value);
                    if(!quick.TryGetValue(key,out row) && !quick.TryGetValue(Regex.Replace(key,@",\s*",", "),out row)) continue;
                    if(!terms.Keys.Any(x=>Occurs(m.Value,x) || Occurs(x,m.Value))) terms[m.Value]=row[1];
                }
            }
            var composite=terms.Keys.Where(x=>x.IndexOfAny("(),&/[]".ToCharArray())>=0).ToArray();
            var words=wordToken.Matches(text).Cast<Match>().ToArray();
            for(int i=0;i<words.Length && terms.Count<32;i++) {
                int end=i;
                while(end+1<words.Length && end<i+6 && words[end+1].Index==words[end].Index+words[end].Length+1 &&
                    text[words[end+1].Index-1]==' ') end++;
                for(int j=end;j>=i;j--) {
                    string original=text.Substring(words[i].Index,words[j].Index+words[j].Length-words[i].Index);
                    if(terms.ContainsKey(original) || composite.Any(x=>x.Length>original.Length && Occurs(x,original))) {i=j;break;}
                    string key=original.Replace('‑','-').Replace('‐','-').Replace('–','-').Replace('⁺','+');
                    string[] row;
                    if(!quick.TryGetValue(key,out row) && !quick.TryGetValue(Singular(key),out row)
                        && !(key.Contains("-") && quick.TryGetValue(Singular(key.Replace('-',' ')),out row))) continue;
                    // The noun phrase can be followed by another head,
                    // e.g. "prevalence of smoking cessation attempts".
                    if((row[0]=="prevalence of smoking" || row[0]=="prevalence of current smoking") &&
                        !ContextTerms.EndsBehaviour(text,words[j].Index+words[j].Length)) continue;
                    // The statistical term "censoring" is distinct from
                    // moderation of media, books or political speech.
                    if(row[0]=="censoring" && (!TranslationStyle.Research.IsMatch(text) &&
                        !Regex.IsMatch(text,@"(?i)\b(?:time[- ]to[- ]event|survival|hazard|estimat\w+|covariates?|data|informative|independent|truncation)\b") ||
                        Regex.IsMatch(text,@"(?i)\b(?:tweets?|speech|politic\w+|films?|news|books?|comments?|posts?|press|criticism|media|opinions?)\b"))) continue;
                    if(row[0]=="reference product" && !pharma && !TranslationStyle.Research.IsMatch(text) &&
                        !Regex.IsMatch(text,@"(?i)\b(?:biosimilars?|regulatory|comparability|bioequivalence|generic|medicin\w+)\b")) continue;
                    bool medicine=row[2].StartsWith("Drugs@FDA") || row[2].StartsWith("QuickGloss");
                    if(medicine) {
                        if(!key.Equals(row[0],StringComparison.OrdinalIgnoreCase)) continue;
                        if(row[2].EndsWith(" · 产品") || row[2].EndsWith(" · 成分")) {
                            if(!pharma || original.Length<5) continue;
                            if(!terms.Keys.Any(x=>Occurs(original,x))) terms[original]=original;
                            i=j;break;
                        }
                        if(row[2].EndsWith(" · 药企") && !pharma && Regex.IsMatch(original,@"(?i)^(?:Bayer|Roche|Abbott|Takeda|MSD|BMS|UCB|CSPC|Lilly|Baxter|Lundbeck|Sandoz|Terumo|Otsuka|King|Legend|Ferring|Janssen|Aventis|Baiyunshan|Kite|Changchun|Lupin|Hengrui|Yuhan|Sartorius|Apotex|Watson)$")) continue;
                    }
                    if(abbreviation.IsMatch(row[0]) && row[0]!=original && row[0]+"s"!=original) continue;
                    if(row[0].Length<=3 && row[0]!=original) continue;
                    // This temporary collection contains only this dictionary.
                    // Resolve priority and any nested user terms at the merge.
                    terms.Add(original,medicine && row[2].EndsWith(" · 商品名")?row[1]+"（"+original+"）":row[1]);i=j;break;
                }
            }
        }
        // A lookup can precede background dictionary preparation. Never use
        // revision zero as a stand-in for an existing but unopened dictionary.
        // Once published, reading this stamp does not wait for pack extraction.
        static long generation=-1;
        internal static long Generation {
            get {
                long value=Interlocked.Read(ref generation);
                if(value>=0) return value;
                lock(gate) {
                    if(user==null && !File.Exists(Path.Combine(Catalog.Data,"Terms.db"))) return 0;
                    try {
                        var store=User;
                        return Interlocked.Read(ref generation);
                    } catch(Exception) {
                        // A failed read must not reuse the empty vocabulary's cache.
                        return -1;
                    }
                }
            }
        }
        static long NextRevision() {
            long now=DateTime.UtcNow.Ticks,last=Interlocked.Read(ref generation);
            return last>=now && last<long.MaxValue?last+1:now;
        }
        static Lite User {
            get {
                if(user==null) {
                    var db=new Lite(Path.Combine(Catalog.Data,"Terms.db"));
                    try {
                        db.Query("CREATE TABLE IF NOT EXISTS terms(doc TEXT,word TEXT,gloss TEXT,PRIMARY KEY(doc,word))");
                        db.Query("CREATE INDEX IF NOT EXISTS byword ON terms(word COLLATE NOCASE)");
                        db.Query("CREATE INDEX IF NOT EXISTS bygloss ON terms(gloss)");
                        db.Query("CREATE TABLE IF NOT EXISTS stars(word TEXT PRIMARY KEY,gloss TEXT)");
                        db.Query("CREATE TABLE IF NOT EXISTS revision(id INTEGER PRIMARY KEY,stamp TEXT)");
                        // Keep the old rows intact for rollback. Only the shared
                        // dictionary is consulted after this one-time merge.
                        if(db.Query("SELECT 1 FROM revision WHERE id=2").Count==0) {
                            db.Query("BEGIN IMMEDIATE");
                            if(db.Query("SELECT 1 FROM revision WHERE id=2").Count==0) {
                                // An existing user translation wins. Among older
                                // article translations, prefer the last saved row.
                                db.Query("INSERT OR IGNORE INTO terms(doc,word,gloss) SELECT '',word,gloss FROM terms WHERE doc<>'' ORDER BY rowid DESC");
                                var stamp=DateTime.UtcNow.Ticks.ToString();
                                if(db.Query("SELECT changes()")[0][0]!="0") db.Query("INSERT OR REPLACE INTO revision VALUES(1,?)",stamp);
                                db.Query("INSERT INTO revision VALUES(2,?)",stamp);
                            }
                            db.Query("COMMIT");
                        }
                        var last=db.Query("SELECT stamp FROM revision WHERE id=1").FirstOrDefault();
                        long revision=0;
                        if(last!=null) long.TryParse(last[0],out revision);
                        user=db;
                        Interlocked.Exchange(ref generation,Math.Max(0,revision));
                    } catch {db.Dispose();throw;} // Closing rolls back an incomplete merge.
                }
                return user;
            }
        }
        internal static void Star(string text,string translation) {
            lock(gate) User.Query("INSERT OR REPLACE INTO stars VALUES(?,?)",text,translation);
        }
        internal static List<string[]> Stars() {lock(gate) return User.Query("SELECT word,gloss FROM stars ORDER BY rowid DESC");}
        internal static List<string[]> Entries() {lock(gate) return User.Query("SELECT word,gloss FROM terms WHERE doc='' ORDER BY word");}
        internal static bool HasEntries() {lock(gate) return User.Query("SELECT 1 FROM terms WHERE doc='' LIMIT 1").Count!=0;}
        // The sharing checkbox covers matches in the exported source only.
        // Keep article boundaries separate and never scan the translations.
        internal static List<string[]> SharedTerms(IEnumerable<string> paragraphs,System.Threading.CancellationToken token) {
            string text=String.Join("\n",paragraphs);
            var matches=new List<string[]>();
            foreach(var pair in Entries()) {
                token.ThrowIfCancellationRequested();
                string term=pair[0];
                bool exact=abbreviation.IsMatch(term) || term.Length<=3;
                if(text.IndexOf(term,exact?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase)<0) continue;
                if(!Regex.IsMatch(text,@"(?<![a-zA-Z0-9])"+Regex.Escape(term)+@"(?![a-zA-Z0-9])",
                    exact?RegexOptions.None:RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) continue;
                matches.Add(pair);
                if(matches.Count>5000) throw new Problem("文中匹配的用户词条超过 5,000 条，请取消附带词条后导出。");
            }
            return matches.Count==0?null:matches;
        }
        internal static void Change(IEnumerable<string[]> entries,bool overwrite=true) {
            lock(gate) {
                User.Query("BEGIN IMMEDIATE");
                try {
                    foreach(var item in entries) {
                        string key=Clean(item[0]);
                        if(key.Length==0 || key.Length>200 || item[1].Length>2000) throw new Problem("词条或释义长度异常。");
                        if(item[1]=="") User.Query("DELETE FROM terms WHERE doc='' AND word=?",key);
                        else User.Query("INSERT OR "+(overwrite?"REPLACE":"IGNORE")+" INTO terms VALUES('',?,?)",key,item[1].Trim());
                    }
                    long stamp=NextRevision();
                    User.Query("INSERT OR REPLACE INTO revision VALUES(1,?)",stamp.ToString());
                    User.Query("COMMIT");
                    Interlocked.Exchange(ref generation,stamp);
                    hot.Clear();
                } catch {User.Query("ROLLBACK");throw;}
            }
        }
        internal static void Close() {
            lock(gate) {
                ResetIndex();
                foreach(var db in sources.Values) db.Dispose();sources.Clear();quick=null;reverseQuick=null;compoundNamesZh=null;
                if(user!=null) user.Dispose();
                user=null;hot.Clear();Interlocked.Exchange(ref generation,-1);
            }
        }
        // Scanned or reflowed text may retain a literal "- " within a word.
        // Keep this separate from the PDF reader's physical line handling:
        // here there is no geometric proof that a line ended at the hyphen.
        static readonly Regex splitWord=new Regex(
            @"(?<![\p{L}\d_./:@‐‑\-])(?<first>[A-Za-z][a-z]{1,39})[-‐]\s{1,4}(?<last>[a-z]{2,40})(?![\p{L}\d_/@‐‑\-]|\.\w)");
        static readonly Regex conjunction=new Regex(@"^(?:and|or|nor|but|versus|vs|to|through|until|than)$");
        // Some dictionaries index only the closed form of a legitimate
        // compound. Require a standalone right word before treating an
        // editorial prefix or a combining anatomical root as a boundary.
        static readonly Regex splitPrefix=new Regex(
            @"^(?:pre|post|anti|non|intra|inter|extra|self|semi|multi|cross|quasi|ultra|counter|pseudo|co|over|under|sub|super|supra|infra|"+
            @"cranio|cerebro|cardio|maxillo|dento|gastro|hepato|neuro|osteo|broncho|pulmono|thoraco|reno|oculo|vasculo)$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string JoinWrappedWords(Options o,string text) {
            if(!o.ReadingText || o.Explain || (text.IndexOf('-')<0 && text.IndexOf('‐')<0) ||
                !splitWord.IsMatch(text) || ReadingLanguage.Reference(text)) return text;
            lock(gate) {
                try {
                    // Preserve user entries written exactly as extracted,
                    // including a gap or punctuation inside a longer term.
                    if(!o.Local.Disabled.Contains("user") && HasEntries() &&
                        User.Query("SELECT 1 FROM terms WHERE doc='' AND (instr(word,'- ')>0 OR instr(word,'‐ ')>0) AND instr(lower(?),lower(word))>0 LIMIT 1",text).Count!=0)
                        return text;
                    int tested=0;
                    return splitWord.Replace(text,m=>{
                        if(++tested>80) return m.Value;
                        string a=m.Groups["first"].Value,b=m.Groups["last"].Value;
                        if(a.Length+b.Length<6 || conjunction.IsMatch(b)) return m.Value;
                        string plain=a+b,dashed=a+"-"+b;
                        var kept=Lookup(o,dashed,false);
                        if(kept.Any(t=>t[1]=="user")) return dashed;
                        var joined=Lookup(o,plain,false);
                        if(joined.Any(t=>t[1]=="user")) return plain;
                        // A genuine compound, including a spelling that has
                        // two senses, keeps its hyphen. Never guess a new word.
                        if(kept.Count!=0) return dashed;
                        if((b.Length>=4 && splitPrefix.IsMatch(a) && Lookup(o,b,false).Any(t=>Regex.IsMatch(t[2],@"^(?:n|adj|a|v|vi|vt)\."))) ||
                            (a.Length>=3 && ReadingLanguage.CompoundEnding.IsMatch(b) && Lookup(o,a,false).Count>0)) return dashed;
                        return joined.Count==0?m.Value:plain;
                    });
                } catch(Problem) {return text;}
            }
        }
        // A title typeset entirely in capitals is not a list of acronyms.
        // Fold only English words confirmed by the enabled base dictionary.
        // Exclude identifiers in compounds and short biological symbols.
        static readonly Regex titleWords=new Regex(@"(?<![\w/‐‑–\-])[A-Z]{1,36}(?![\w/‐‑–\-])");
        static readonly Regex functionWord=new Regex(@"^(?:A|AN|AND|AS|AT|BY|FOR|IN|IS|OF|ON|OR|THE|TO|VIA)$");
        internal static string ReadingTitle(Options o,string source) {
            if(!o.ReadingText || o.Explain || source.Length<15 || source.Length>240 || o.Local.Disabled.Contains("base") ||
                Regex.IsMatch(source,@"[a-z\u3400-\u9fff@]")) return source;
            var words=titleWords.Matches(source).Cast<Match>().Select(m=>m.Value).Distinct().ToArray();
            if(words.Length<3 || !words.Any(w=>w.Length>=5)) return source;
            var forms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var word in words) {
                forms[word]=word;
                var compound=Regex.Match(word,@"^([A-Z]{5,})(AND|FOR|WITH)$");
                if(compound.Success) forms[word]=compound.Groups[1].Value;
            }
            var keys=words.Concat(forms.Values).Distinct().ToArray();
            var common=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock(gate) {
                try {
                    var db=Source("base");
                    if(db==null) return source;
                    foreach(var row in db.Query("SELECT word,gloss,lemma FROM dict WHERE word IN ("+String.Join(",",keys.Select(_=>"?"))+")",keys)) {
                        known.Add(row[0]);
                        if(Regex.IsMatch(row[1],@"^(?:n|adj|a|adv|v|vi|vt|prep|conj|pron)\.") ||
                            Regex.IsMatch(row[2]??"", @"^[a-z]{4,}$") && Regex.IsMatch(row[0],@"(?:ed|ing|es)$"))
                            common.Add(row[0]);
                    }
                } catch(Problem) {return source;}
            }
            var expanded=new Dictionary<string,string>();
            foreach(string w in words)
                if(!known.Contains(w) && forms[w]!=w && common.Contains(forms[w]))
                    expanded[w]=w.Insert(forms[w].Length," ");
            string context=expanded.Count==0?source:titleWords.Replace(source,m=>expanded.ContainsKey(m.Value)?expanded[m.Value]:m.Value);
            bool mechanical=ReadingLanguage.Mechanical(context);
            int wordsFound=0;
            var lower=new Dictionary<string,string>();
            foreach(string w in words) {
                if(functionWord.IsMatch(w)) {lower[w]=w.ToLowerInvariant();continue;}
                if(w.Length<4 && (!mechanical || !Regex.IsMatch(w,@"^(?:ARM|BAR|TAB|ROD|PIN|RIM|CAP|LEG|BOX|HUB|NUT|LID|JAW|RIB|LUG|TIP|PAD|END)$"))) continue;
                if(common.Contains(w)) lower[w]=w.ToLowerInvariant();
                else if(expanded.ContainsKey(w)) lower[w]=expanded[w].ToLowerInvariant();
                else continue;
                wordsFound++;
            }
            if(wordsFound<2 || lower.Count<3 || lower.Count*2<words.Length) return source;
            return titleWords.Replace(source,m=>lower.ContainsKey(m.Value)?lower[m.Value]:m.Value);
        }
        static string Clean(string w) {return Regex.Replace(Regex.Replace(w.Trim(),@"[‐‑‒–—−﹣－]","-"),@"\s+"," ");}
        static readonly Dictionary<string,EntryCard> hot=new Dictionary<string,EntryCard>();
        static string CardKey(string input) {
            if(input.Length>180 || input.Contains("\n")) return null;
            string key=Clean(input);
            if(key.Length==0 || Regex.IsMatch(key,@"[。？！?！;；]\s*$") || (key.Length>12 && Regex.IsMatch(key,@"[.]$") && key.IndexOf(' ')>=0 && !Regex.IsMatch(key,@"(?i)\b(?:inc|co|ltd|corp|al|jr|sr)\.$"))) return null;
            return key;
        }
        internal static Task<EntryCard> FindAsync(Options o,string input,CancellationToken stop) {
            // Full sentences can proceed without queueing an empty dictionary search.
            string key=CardKey(input);
            return key==null?Task.FromResult<EntryCard>(null):Task.Run(()=>FindCard(o,key),stop);
        }
        internal static EntryCard Find(Options o,string input) {
            string key=CardKey(input);
            return key==null?null:FindCard(o,key);
        }
        static EntryCard FindCard(Options o,string key) {
            bool reverse=Regex.IsMatch(key,@"[\u3400-\u9fff]");
            if((reverse && o.Direction==1) || (!reverse && o.Direction==2)) return null;
            lock(gate) {
                try {
                    var store=User;
                    string id=o.Local.Fingerprint()+"\n"+key;
                    EntryCard current;
                    if(hot.TryGetValue(id,out current)) return current;
                    var list=Lookup(o,key,reverse);
                    if(!reverse && !list.Any(x=>x[1]=="user")) {
                        bool exactBio=list.Any(x=>x[1]!="base" && x[1]!="extra");
                        string form=(key.Length>=6 || list.Count!=0) && Regex.IsMatch(key,@"^[A-Z]{5,}$") &&
                            !list.Any(x=>x[0]==key)?key.ToLowerInvariant():key;
                        foreach(var candidate in Lemmas(form,list.Select(t=>t[4])).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()) {
                            var origin=Lookup(o,candidate,false);
                            if(exactBio) origin.RemoveAll(x=>x[1]!="user");
                            else if(list.Count>0) origin.RemoveAll(x=>x[1]=="base" || x[1]=="extra");
                            if(origin.Count==0) continue;
                            list.AddRange(origin);break;
                        }
                    }
                    if(hot.Count>=1024) hot.Clear();
                    if(list.Count==0) return hot[id]=null;
                    // An English-only fallback is supplementary. A product with translated ingredients
                    // participates in the user's order, even if the general dictionary also knows its name.
                    list=list.OrderBy(x=>{
                        if(x[5].EndsWith(" · 成分") || x[5].EndsWith(" · 产品") &&
                            !Regex.IsMatch(x[2],@"活性成分为.*[\u3400-\u9fff]")) return 99;
                        return x[1]=="user"?-1:Array.IndexOf(o.Local.Order,x[1]);
                    }).ToList();
                    // A corrupted legacy transliteration must not displace an
                    // exact company label. Preserve ordinary priority preferences.
                    if(list.Any(r=>r[5].EndsWith(" · 药企"))) list.RemoveAll(r=>
                        (r[1]=="base" || r[1]=="extra") && Regex.IsMatch(r[2],@"[？?�]"));
                    var lead=list[0][1];
                    bool commonFirst=lead=="base" || lead=="extra" || o.Local.GeneralFirst && lead!="user";
                    var result=new EntryCard{Word=key,GeneralFirst=commonFirst};
                    if(!reverse && !commonFirst && lead=="quick" && list[0][5].EndsWith(" · 通用名") &&
                        String.Equals(key,list[0][0],StringComparison.OrdinalIgnoreCase)) result.ExactGeneric=list[0][2];
                    if(lead=="user" || (!reverse && String.Equals(key,list[0][0],StringComparison.OrdinalIgnoreCase))) {
                        result.CustomTerm=lead=="user";
                        if(result.CustomTerm) result.ReadingTerm=list[0][2];
                        else if(!commonFirst && lead=="quick" && !list[0][5].EndsWith(" · 产品") &&
                            !list[0][5].EndsWith(" · 成分") && !list[0][2].Contains("\n")) {
                            // The word card still presents every sense. For an
                            // exact curated label, use the lead sense in prose.
                            string head=list[0][2].Split('；',';')[0].Trim();
                            if(head.Length>0) result.ReadingTerm=list[0][5].EndsWith(" · 商品名")?head.Split('（')[0]:head;
                        }
                    }
                    var bio=new List<string>();var general=new List<string>();
                    var terms=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var x in list) {
                        bool common=x[1]=="base" || x[1]=="extra";
                        if(x[5].EndsWith(" · 成分") && bio.Count>0) continue;
                        if(x[3].Length>0 && result.Phone=="") result.Phone=x[3];
                        string gloss=x[2].Replace("\\n","\n");
                        if(result.Pos=="" && common) result.Pos=Regex.Match(gloss,@"^(?:[a-z]{1,5}\.)+").Value;
                        result.Sources+=Label(x[1])+"  ·  "+gloss+(x[5]==""?"":"  ("+x[5]+")")+"\n";
                        foreach(string raw in Regex.Split(gloss,@"[;；\n]")) {
                            string item=Regex.Replace(raw.Trim(),@"^([a-z]{1,5}\.\s*|\[网络\]\s*)+","").Trim();
                            if(item.Length!=0 && terms.Add(item)) (common?general:bio).Add(item);
                        }
                    }
                    Gloss(result,key,bio,general,list.Any(x=>x[1]=="base" || x[1]=="extra"),!reverse && !o.Local.Disabled.Contains("quick") && !File.Exists(Catalog.Items["quick"].Disabled));
                    return hot[id]=result.Primary==""?null:result;
                } catch(Problem) {return null;}
            }
        }
        // Resolve forms by indexed lookup on the lemma, retaining the exact
        // source spelling as the glossary key. Generate candidates only when
        // the shared user dictionary contains entries.
        static IEnumerable<string[]> UserForms(Options o,string text) {
            var variants=new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var tokens=wordToken.Matches(text).Cast<Match>().ToArray();
            // Use ECDICT's indexed base forms for personal vocabulary in a
            // paragraph too. One query covers the distinct visible tokens.
            // Keep the suffix rules available if this pack is off or absent.
            var parents=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
            if(!o.Local.Disabled.Contains("base")) {
                var keys=tokens.Select(m=>m.Value).Where(w=>w.Length>=3 && !abbreviation.IsMatch(w))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(384).ToArray();
                if(keys.Length!=0) try {
                    var baseDb=Source("base");
                    if(baseDb!=null) {
                        string q="SELECT word,lemma FROM dict WHERE word IN ("+
                            String.Join(",",keys.Select(w=>"?"))+") AND length(lemma)>=3 AND word!=lemma";
                        foreach(var item in baseDb.Query(q,keys)) {
                            List<string> forms;
                            if(!parents.TryGetValue(item[0],out forms)) parents[item[0]]=forms=new List<string>();
                            forms.Add(item[1]);
                        }
                    }
                } catch(Problem) {}
            }
            for(int n=0;n<tokens.Length && variants.Count<760;n++) {
                var token=tokens[n];
                if(token.Length<3 || abbreviation.IsMatch(token.Value)) continue;
                List<string> baseForms;
                parents.TryGetValue(token.Value,out baseForms);
                var forms=Lemmas(token.Value,baseForms).Distinct().Where(w=>w.Length>=3).ToArray();
                if(forms.Length==0) continue;
                for(int j=n;j>=0 && j>=n-5 && variants.Count<760;j--) {
                    if(j<n && (tokens[j+1].Index!=tokens[j].Index+tokens[j].Length+1 || text[tokens[j+1].Index-1]!=' ')) break;
                    var prefix=text.Substring(tokens[j].Index,token.Index-tokens[j].Index);
                    foreach(string form in forms) {
                        string key=prefix+form;
                        HashSet<string> found;
                        if(!variants.TryGetValue(key,out found)) variants[key]=found=new HashSet<string>();
                        found.Add(prefix+token.Value);
                    }
                }
            }
            if(variants.Count==0) yield break;
            var rows=User.Query("SELECT word,gloss FROM terms WHERE doc='' AND word COLLATE NOCASE IN ("+
                String.Join(",",variants.Select(v=>"?"))+") ORDER BY length(word) DESC LIMIT 60",variants.Keys.ToArray());
            foreach(var row in rows) {
                HashSet<string> chosen;
                if(abbreviation.IsMatch(row[0]) || !variants.TryGetValue(row[0],out chosen)) continue;
                foreach(var surface in chosen) yield return new[]{surface,row[1]};
            }
        }
        static void Overrides(string text,IEnumerable<string[]> records,Dictionary<string,string> terms) {
            foreach(var row in records) {
                bool sensitive=abbreviation.IsMatch(row[0]) || row[0].Length<=3;
                foreach(Match hit in Regex.Matches(text,@"(?<![a-zA-Z0-9])"+Regex.Escape(row[0])+@"(?![a-zA-Z0-9])",sensitive?RegexOptions.None:RegexOptions.IgnoreCase))
                    if(!terms.ContainsKey(hit.Value) && !Shadowed(text,terms.Keys,hit.Value)) terms[hit.Value]=row[1];
            }
        }
        internal static IEnumerable<KeyValuePair<string,string>> Terms(Options o,string text,int direction,ISet<string> personal=null) {
            bool reverse=direction==2;
            var terms=new Dictionary<string,string>();
            lock(gate) {
                var chunks=new HashSet<string>(StringComparer.Ordinal);
                if(!reverse && text.IndexOf(' ')>=0) {
                    var tokens=Regex.Matches(text,@"[A-Za-z][A-Za-z0-9α-ω\-]*").Cast<Match>().ToArray();
                    for(int i=0;i<tokens.Length && chunks.Count<120;i++) {
                        for(int j=i+1;j<tokens.Length && j<=i+3;j++) {
                            if(tokens[j].Index!=tokens[j-1].Index+tokens[j-1].Length+1 || text[tokens[j].Index-1]!=' ') break;
                            chunks.Add(text.Substring(tokens[i].Index,tokens[j].Index+tokens[j].Length-tokens[i].Index));
                        }
                    }
                }
                foreach(string src in o.Local.Order.OrderBy(x=>x=="user"?0:1)) {
                    if(terms.Count>=32) break;
                    if(o.Local.Disabled.Contains(src) || src=="base" || src=="extra") continue;
                    if(src=="user") {
                        if(!HasEntries()) continue;
                        var exact=User.Query("SELECT word,gloss FROM terms WHERE doc='' AND instr(lower(?),lower(word))>0 ORDER BY length(word) DESC LIMIT 30",text);
                        Overrides(text,reverse?exact.AsEnumerable():exact.Concat(UserForms(o,text)).OrderByDescending(t=>t[0].Length),terms);
                        if(reverse) {
                            // Only a unique, short Chinese gloss can be safely reversed.
                            var records=User.Query("SELECT gloss,min(word) FROM terms WHERE doc='' AND length(gloss) BETWEEN 2 AND 64 AND instr(?,gloss)>0 GROUP BY gloss HAVING count(*)=1 ORDER BY length(gloss) DESC LIMIT 24",text);
                            Overrides(text,records.Where(r=>Regex.IsMatch(r[0],@"^[\u3400-\u9fffA-Za-z0-9  -]+$") && Regex.IsMatch(r[1],"[A-Za-z]")),terms);
                        }
                        if(personal!=null) foreach(string term in terms.Keys) personal.Add(term);
                        continue;
                    }
                    if(src=="quick") {
                        var builtin=Source("quick");
                        if(builtin==null) continue;
                        var preferred=new Dictionary<string,string>();
                        if(direction==1 && !o.Local.GeneralFirst) {
                            StatisticalTerms(text,preferred,o.Local.Active=="mozilla");
                            StatisticalValues.EnglishTerms(text,preferred,o.Local.Active=="mozilla");
                            if(o.ReadingText || o.Biomedical || TranslationStyle.Research.IsMatch(text)) ReadingLanguage.AddPhrases(text,preferred);
                        }
                        if(reverse && !o.Local.GeneralFirst) StatisticalValues.ChineseTerms(text,preferred,o.Local.Active=="mozilla");
                        if(!o.Local.GeneralFirst) ContextTerms.Add(text,preferred,reverse,o.Local.Active=="mozilla");
                        var common=new Dictionary<string,string>();
                        QuickTerms(text,common,builtin,reverse);
                        if(!reverse && !o.Local.GeneralFirst) StatisticalValues.Readmission(text,preferred);
                        if(!reverse && !o.Local.GeneralFirst) ClinicalTerms(text,common,o.Biomedical);
                        // Prefer the longest expression within this pack, while
                        // preserving every overriding entry from an earlier pack.
                        foreach(var candidate in preferred.Concat(common).OrderByDescending(t=>t.Key.Length)) {
                            var key=candidate.Key;
                            if(terms.Count>=32) break;
                            if(Shadowed(text,terms.Keys,key)) continue;
                            terms.Add(key,candidate.Value);
                        }
                        continue;
                    }
                    if(chunks.Count==0) continue;
                    try {
                        var db=Source(src);
                        if(db==null) continue;
                        string sql="SELECT word,gloss FROM dict WHERE word IN ("+String.Join(",",chunks.Select(x=>"?"))+
                            ") GROUP BY word HAVING count(*)=1 ORDER BY length(word) DESC LIMIT 16";
                        foreach(var t in db.Query(sql,chunks.ToArray())) {
                            // A stand-alone dictionary gloss has no sentence context.
                            if(ContextTerms.Ambiguous(t[0])) continue;
                            var correction=Correction(src,t[0],t[1]);
                            if(correction!=null) t[1]=correction[4];
                            if(!o.Local.OriginalTerms) t[1]=PreferredGloss(src,t[0],t[1]);
                            if(t[1].Length>40 || Regex.IsMatch(t[1],@"[;；/、]")) continue;
                            foreach(string key in chunks.Where(c=>String.Equals(c,t[0],StringComparison.OrdinalIgnoreCase)))
                                if(Occurs(text,key) && !Shadowed(text,terms.Keys,key)) terms.Add(key,t[1]);
                        }
                    } catch(Problem) {}
                }
                if(reverse) return terms;
                if(!o.Local.Disabled.Contains("quick") && quick!=null && Regex.IsMatch(text,@"\d")) {
                    var mean=Regex.Match(text,@"(?i)\b(?:the |sample |arithmetic )mean(?=\s+(?:was|is|of|value|±|=))");
                    if(mean.Success && !Shadowed(text,terms.Keys,mean.Value)) terms.Add(mean.Value,"平均值");
                }
            }
            return terms;
        }
        // Phrase priority is local to the occurrence. "Adjusted odds ratio"
        // must not suppress a separate, unqualified "odds ratio" elsewhere.
        // Earlier short user terms still win inside every larger expression.
        internal static bool Shadowed(string text,IEnumerable<string> selected,string key) {
            List<string> parents=null;
            foreach(string prior in selected) {
                if(Occurs(key,prior)) return true;
                if(!Occurs(prior,key)) continue;
                if(parents==null) parents=new List<string>();
                parents.Add(prior);
            }
            if(parents==null) return false;
            if(text.IndexOf(key,StringComparison.Ordinal)==text.LastIndexOf(key,StringComparison.Ordinal)) return true;
            var pattern=String.Join("|",parents.OrderByDescending(p=>p.Length).Select(Regex.Escape));
            return !Regex.Matches(text,@"(?<![A-Za-z0-9])(?:"+pattern+"|"+Regex.Escape(key)+@")(?![A-Za-z0-9])")
                .Cast<Match>().Any(m=>m.Value==key);
        }
        static bool Occurs(string s,string term) {return s.IndexOf(term,StringComparison.Ordinal)>=0 && Regex.IsMatch(s,@"(?<![a-zA-Z0-9])"+Regex.Escape(term)+@"(?![a-zA-Z0-9])");}
    }
}
