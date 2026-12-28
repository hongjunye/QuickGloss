using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // Both PDF and HTML use this path. Popup lookups keep all dictionary senses.
    internal static class ReadingLanguage {
        // Reject stray, unassigned planes at the very end of an answer.
        // Keep source characters, rare CJK, maths and supplementary letters.
        internal static string ReviewCloudFragment(string source,string answer) {
            if(String.IsNullOrEmpty(answer) || String.IsNullOrEmpty(source))return answer;
            string value=answer.TrimEnd();
            int end=value.Length;
            while(end>=2 && Char.IsSurrogatePair(value,end-2)) {
                int c=Char.ConvertToUtf32(value,end-2);
                if(c<0x40000 || c>=0xe0000 || source.Contains(value.Substring(end-2,2)))break;
                end-=2;
            }
            if(end!=value.Length)value=value.Substring(0,end).TrimEnd();
            if(value.EndsWith("#+#+",StringComparison.Ordinal) && !source.Contains("#+"))
                value=Regex.Replace(value,@"(?:#\+){3,}\z","").TrimEnd();
            if(!source.Contains("】【") && !source.Contains("][")) {
                if(value.EndsWith("】【",StringComparison.Ordinal))
                    value=value.Substring(0,value.Length-2).TrimEnd();
                else if(value.EndsWith("】【。",StringComparison.Ordinal) && value.Length>3)
                    value=value.Substring(0,value.Length-3).TrimEnd()+"。";
            }
            if(value.Length==answer.TrimEnd().Length)return answer;
            if(value.Length==0)throw new Problem("云端没有返回可用译文，请手动重试。");
            return value;
        }
        internal const string Version="article-25";
        static readonly Dictionary<string,string> section=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"Highlights","研究亮点"},{"Key points","要点"},{"Key findings","主要发现"},{"In brief","内容提要"},
            {"Summary","摘要"},{"Abstract","摘要"},{"Graphical abstract","图形摘要"},{"Visual abstract","图形摘要"},
            {"Plain language summary","通俗摘要"},{"Author summary","作者摘要"},{"Significance","研究意义"},
            {"Claims","权利要求"},{"Claim","权利要求"},{"Technical field","技术领域"},{"Field of the invention","发明领域"},
            {"Background art","背景技术"},{"Prior art","现有技术"},{"Detailed description","具体说明"},
            {"Summary of the invention","发明内容"},{"Description of the drawings","附图说明"},{"Embodiments","实施例"},
            {"Research note","研究简报"},{"Technical note","技术简报"},{"Technical report","技术报告"},{"Brief report","简报"},
            {"Short communication","短篇通讯"},{"Research article","研究论文"},{"Review article","综述"},{"Original article","原创研究"},
            {"Case report","病例报告"},{"Case series","病例系列研究"},{"Editorial","社论"},{"Commentary","评论"},
            {"Clinical trial","临床试验"},{"Original research","原创研究"},{"Clinical study","临床研究"},
            {"Introduction","引言"},{"Background","研究背景"},{"Rationale","研究依据"},{"Purpose","研究目的"},
            {"Objective","研究目的"},{"Objectives","研究目的"},{"Aims","研究目的"},{"Overview","概述"},
            {"Methods","方法"},{"Methodology","研究方法"},{"Materials and methods","材料与方法"},
            {"Methods and materials","材料与方法"},{"Patients and methods","患者与方法"},{"Study design","研究设计"},
            {"Study population","研究人群"},{"Participants","研究参与者"},{"Experimental procedures","实验步骤"},
            {"Statistical analysis","统计分析"},{"Statistical analyses","统计分析"},{"Data analysis","数据分析"},
            {"Outcomes","结局指标"},{"Endpoints","终点指标"},{"Safety","安全性"},{"Efficacy","有效性"},
            {"Primary outcome","主要结局指标"},{"Secondary outcomes","次要结局指标"},{"Findings","研究发现"},
            {"Results","结果"},{"Results and discussion","结果与讨论"},{"Discussion","讨论"},
            {"Conclusions","结论"},{"Conclusion","结论"},{"Interpretation","结果解读"},
            {"Limitations","局限性"},{"Limitations of the study","研究局限性"},{"Study limitations","研究局限性"},
            {"Concluding remarks","结语"},{"Future directions","未来研究方向"},{"Perspectives","展望"},
            {"STAR Methods","STAR 方法"},{"STAR★Methods","STAR 方法"},{"Key resources table","关键资源表"},
            {"Resource availability","资源可用性"},{"Method details","方法详述"},{"Lead contact","主要联系人"},
            {"Quantification and statistical analysis","定量与统计分析"},{"Experimental model and study participant details","实验模型与研究参与者详情"},
            {"Data availability","数据可用性"},{"Data availability statement","数据可用性声明"},
            {"Data and code availability","数据和代码可用性"},{"Code availability","代码可用性"},
            {"Acknowledgments","致谢"},{"Acknowledgements","致谢"},{"Author contributions","作者贡献"},
            {"Declaration of interests","利益声明"},{"Declaration of competing interest","利益冲突声明"},
            {"Conflict of interest","利益冲突"},{"Conflicts of interest","利益冲突"},{"Competing interests","利益冲突"},
            {"Funding","资金支持"},{"Ethics statement","伦理声明"},{"Supplementary materials","补充材料"},
            {"Supplemental information","补充信息"},{"Supplementary information","补充信息"},{"Appendix","附录"},
            {"References","参考文献"},{"Bibliography","参考文献"},{"Figures","插图"},{"Tables","表格"},
            {"Figure legends","图注"},{"Keywords","关键词"},{"Abbreviations","缩略语"},{"Contents","目录"},
            {"Table of contents","目录"},{"Related articles","相关文章"},{"Further reading","延伸阅读"}
        };
        static readonly Regex label=new Regex(@"^(?<no>(?:\d+(?:\.\d+)*\.?|[IVXL]+\.)\s+)?(?<title>[^:：\r\n]{1,85})(?<colon>[:：]?)$",RegexOptions.IgnoreCase);
        static readonly Regex figure=new Regex(@"^(?<kind>Fig(?:ure)?\.?|Table|Scheme|Supplementary Fig(?:ure)?\.?|Supplementary Table)\s*(?<n>S?\d{1,3}[a-z]?)(?:\s*[.。:：|｜]\s+|\s+[–—]\s+|(?:\s*[.。:：|｜–—])?$)",RegexOptions.IgnoreCase);
        static readonly Regex abbrev=new Regex(@"(?:\b(?:e\.g|i\.e|vs|no|figs?|eqs?|refs?|supp|dr|prof|mr|mrs|ms|st|approx|vol|pp|inc|co|dept|al)|\b[A-Z])\.$",RegexOptions.IgnoreCase);
        // A title followed by a running page number should be translated as
        // a title, without treating the number as a quantitative study result.
        static readonly Regex running=new Regex(@"^(?<title>[a-zA-Z][a-zA-Z &-]{3,72}?)(?<suffix>\s*[|/／｜·•]\s*\d{1,5}(?:\s*/\s*\d{1,5})?)$");
        internal static string RunningTitle(string text,out string suffix) {
            suffix="";
            var m=running.Match(text);
            if(!m.Success || !Regex.IsMatch(m.Groups["title"].Value,@"[a-zA-Z]{5}")) return text;
            suffix=m.Groups["suffix"].Value;
            string title=m.Groups["title"].Value;
            // Preserve short initialisms in upper-case page headers.
            return Regex.Replace(title,@"\b[A-Z]{4,}\b",w=>
                Regex.IsMatch(w.Value,@"^(?:DNA|RNA|MRNA|TRNA|SARS|COVID|AIDS|CRISPR|NEJM|JAMA|BMJ|ISBN|ISSN|PMID|WHO|FDA|CONSORT|PRISMA|ICD|ATCC)$")?
                w.Value:w.Value.Substring(0,1)+w.Value.Substring(1).ToLowerInvariant());
        }
        // Use these names only for pages identified as patents by the layout
        // reader. "Application" and "background" are ambiguous on other pages.
        static readonly Dictionary<string,string> patentHeadings=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"Related application","相关申请"},{"Related applications","相关申请"},
            {"Related patent applications","相关专利申请"},{"Claim of priority","优先权声明"},
            {"Cross-reference to related application","相关申请的交叉引用"},
            {"Cross-reference to related applications","相关申请的交叉引用"},
            {"Cross-references to related applications","相关申请的交叉引用"},
            {"Statement regarding federally sponsored research or development","关于联邦资助研究或开发的声明"},
            {"Federally sponsored research","联邦资助的研究"},{"Sequence listing","序列表"},
            {"Technical field","技术领域"},{"Field of the invention","技术领域"},
            {"Background","背景技术"},{"Background art","背景技术"},{"Background of the invention","背景技术"},
            {"Description of the related art","相关技术说明"},{"Description of the prior art","现有技术说明"},
            {"Summary","发明内容"},{"Summary of invention","发明内容"},
            {"Brief summary","发明概要"},{"Brief summary of the invention","发明概要"},
            {"Background and summary of the invention","背景技术及发明内容"},
            {"Objects of the invention","发明目的"},{"Object of the invention","发明目的"},
            {"Brief description of drawings","附图简要说明"},{"Brief description of the drawings","附图简要说明"},
            {"Detailed description","具体实施方式"},{"Detailed description of the invention","具体实施方式"},
            {"Description of the preferred embodiments","优选实施方式说明"},
            {"Description of the preferred embodiment","优选实施方式说明"},
            {"Detailed description of the preferred embodiment","优选实施方式的详细说明"},
            {"Detailed description of the preferred embodiments","优选实施方式的详细说明"},
            {"Examples","实施例"},{"Industrial applicability","工业实用性"},
            {"What is claimed is","权利要求如下"},{"I claim","我要求保护的内容如下"},{"We claim","我们要求保护的内容如下"}
        };
        internal static string PatentHeading(string text) {
            if(text.Length>100)return null;
            var m=label.Match(text);
            if(!m.Success)return null;
            string name=Regex.Replace(m.Groups["title"].Value.Trim(),@"\s+"," ");
            name=Regex.Replace(name,@"^cross[ ‐‑–](?=references?\b)","Cross-",RegexOptions.IgnoreCase);
            string result;
            if(!patentHeadings.TryGetValue(name,out result))return null;
            return m.Groups["no"].Value+result+(m.Groups["colon"].Length==0?"":"：");
        }
        internal static string Heading(string text) {
            if(text.Length>100) return null;
            var m=label.Match(text);
            string result;
            if(m.Success && section.TryGetValue(Regex.Replace(m.Groups["title"].Value.Trim(),@"\s+"," "),out result))
                return m.Groups["no"].Value+result+(m.Groups["colon"].Length>0?"：":"");
            return null;
        }
        internal static string CaptionLabel(string text) {
            var m=figure.Match(text);
            if(!m.Success || m.Length!=text.Length) return null;
            string kind=m.Groups["kind"].Value.ToLowerInvariant();
            return (kind.StartsWith("supplementary")?"补充":"")+(kind.Contains("table")?"表":kind=="scheme"?"示意图":"图")+" "+m.Groups["n"].Value;
        }
        internal static IEnumerable<string> Chunks(string source,int direction) {
            // Keep abbreviations, identifiers, decimals and references within a sentence.
            // A short sentence usually needs less context than a long list of unrelated claims.
            var cap=direction==2?Match.Empty:figure.Match(source);
            if(cap.Success && cap.Length<source.Length) {
                yield return cap.Value.TrimEnd();
                source=source.Substring(cap.Length);
            }
            int start=0;
            for(int i=0;i<source.Length;i++) {
                char c=source[i];
                if(c==')' && i-start>=75 && i+2<source.Length && source[i+1]==' ' && Char.IsUpper(source[i+2])) {
                    // A linked parenthetical reference can be the only
                    // boundary after extraction from a web page or PDF.
                    string part=source.Substring(start,i-start+1);
                    if(Regex.IsMatch(part,@"https?://[^\s)]+\)$")) {
                        yield return part.Trim();
                        start=i+1;
                        continue;
                    }
                }
                if("。！？!?.".IndexOf(c)<0 && c!='\n' && (i-start<400 || (c!=';' && c!='；'))) continue;
                if(c=='.') {
                    if(i+1<source.Length && !Char.IsWhiteSpace(source[i+1]) && "’”\"§†‡¶⁎*".IndexOf(source[i+1])<0) continue;
                    if(abbrev.IsMatch(source.Substring(Math.Max(start,i-14),Math.Min(i-start+1,15)))) continue;
                }
                int end=i+1;
                while(end<source.Length && "。！？!?.’”\"§†‡¶⁎*".IndexOf(source[end])>=0) end++;
                if(end<source.Length && c<128 && c!='\n' && !Char.IsWhiteSpace(source[end])) continue;
                // A punctuation mark inside a reference, parenthesis or quotation
                // does not close the surrounding clause.
                if(end<source.Length && c=='.' && Regex.IsMatch(source.Substring(start,end-start),@"(?:\([^)]*|\[[^\]]*)$")) continue;
                if(end<source.Length && i-start<12 && c!='\n') continue;
                var cut=source.Substring(start,end-start).Trim();
                if(cut.Length!=0) yield return cut;
                i=end-1;start=end;
            }
            string last=source.Substring(start).Trim();
            if(last.Length>0) yield return last;
        }
        internal static IEnumerable<string> LocalParts(string source,int direction,Tier tier) {
            if(tier==Tier.Fast) {
                foreach(string section in Chunks(source,direction)) yield return section;
                yield break;
            }
            var cap=direction==2?Match.Empty:figure.Match(source);
            if(cap.Success && cap.Length<source.Length) {
                yield return cap.Value.TrimEnd();
                source=source.Substring(cap.Length).Trim();
            }
            if(source.Length>0) yield return source;
        }
        // Group adjacent sentences for the generative model. Native inference
        // can batch separate sentences. Break unusually long sentences first
        // at a clause boundary, then at whitespace, never inside a surrogate.
        internal static IEnumerable<string> Bounded(string source,int direction,int limit,bool group) {
            if(source.Length<=limit && group) {yield return source;yield break;}
            string pending="";
            foreach(string sentence in Chunks(source,direction)) {
                string rest=sentence;
                string gap=direction==2?"":" ";
                if(group && pending.Length!=0 && (pending+gap+rest).Length<=limit) {pending+=gap+rest;continue;}
                if(pending.Length!=0) {yield return pending;pending="";}
                while(rest.Length>limit) {
                    int cut=0,space=0;
                    for(int i=limit-1;i>=limit/2;i--) {
                        char c=rest[i];
                        if("；，、：".Contains(c) || (";,:".Contains(c) && Char.IsWhiteSpace(rest[i+1]))) {
                            cut=i+1;break;
                        }
                        if(space==0 && Char.IsWhiteSpace(c)) space=i+1;
                    }
                    if(cut==0) cut=space==0?limit:space;
                    if(Char.IsHighSurrogate(rest[cut-1])) cut--;
                    string part=rest.Substring(0,cut).Trim();
                    if(part.Length!=0) yield return part;
                    rest=rest.Substring(cut).TrimStart();
                }
                if(group) pending=rest;
                else if(rest.Length>0) yield return rest;
            }
            if(pending.Length!=0) yield return pending;
        }
        static readonly Dictionary<string,string> preferred=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"humoral","体液性"},{"humoral response","体液免疫应答"},{"humoral immunity","体液免疫"},
            {"immune checkpoint blockade","免疫检查点阻断"},{"checkpoint inhibitor","检查点抑制剂"},{"checkpoint inhibitors","检查点抑制剂"},
            {"immune checkpoint","免疫检查点"},{"immune checkpoint inhibitors","免疫检查点抑制剂"},
            {"allocation concealment","分配隐藏"},{"group allocation","分组情况"},{"group assignment","分组情况"},
            {"blinded to","不知晓"},{"treatment assignment","治疗分组"},{"time to first event","至首次事件发生的时间"},
            {"time to the first event","至首次事件发生的时间"},{"event-free survival","无事件生存期"},
            {"absolute risk reduction","绝对风险降低"},{"relative risk reduction","相对风险降低"},
            {"C-reactive protein","C 反应蛋白"},{"fold change","变化倍数"},{"baseline characteristics","基线特征"},
            {"mismatch repair","错配修复"},{"DNA repair","DNA 修复"},{"DNA damage","DNA 损伤"},
            {"circadian rhythm","昼夜节律"},{"circadian rhythms","昼夜节律"},{"circadian","昼夜节律性"},
            {"tumor infiltration","肿瘤浸润"},{"tumour infiltration","肿瘤浸润"},{"lymphocyte infiltration","淋巴细胞浸润"},
            {"treatment allocation","治疗分组"},{"treatment groups","治疗组"},{"immune infiltration","免疫浸润"},
            {"tumor microenvironment","肿瘤微环境"},{"immune response","免疫应答"},{"objective response rate","客观缓解率"},
            {"overall response rate","总缓解率"},{"gene expression","基因表达"},{"protein expression","蛋白质表达"},
            {"selection bias","选择偏倚"},{"measurement error","测量误差"},{"loss to follow-up","失访"},
            {"double-blind","双盲"},{"single-blind","单盲"},{"assessor-blinded","评估者设盲"},
            {"platelet recovery","血小板恢复"},{"durable platelet recovery","血小板持续恢复"},{"durable response","持久应答"},{"sustained response","持续应答"},
            {"B cell depletion","B 细胞耗竭"},{"B-cell depletion","B 细胞耗竭"},
            {"T cell engager","T 细胞衔接器"},{"T cell engagers","T 细胞衔接器"},
            {"T-cell engager","T 细胞衔接器"},{"T-cell engagers","T 细胞衔接器"},
            {"cytokine release","细胞因子释放"},{"with attenuated cytokine release","同时细胞因子释放减弱"},{"attenuated cytokine release","细胞因子释放减弱"},
            {"reduced cytokine release","细胞因子释放减少"},{"cytokine release syndrome","细胞因子释放综合征"},
            {"in mice","在小鼠中"},{"in rats","在大鼠中"},{"per day","每天"},{"refractory ITP","难治性 ITP"},
            {"severe toxicity","严重毒性"},{"severe adverse events","严重不良事件"},
            {"serious adverse events","严重不良事件"},
            {"statistically significant","具有统计学显著性"},
            {"adverse events","不良事件"},{"treatment group","治疗组"},{"control group","对照组"},
            {"long-term follow-up","长期随访"},{"short-term follow-up","短期随访"},{"follow-up","随访"},{"confidence interval","置信区间"},{"overall survival","总生存期"},
            {"progression-free survival","无进展生存期"},{"primary endpoint","主要终点"}
        };
        static readonly Regex termPattern=new Regex(@"(?<![A-Za-z0-9])(?:"+String.Join("|",preferred.Keys.OrderByDescending(x=>x.Length).Select(Regex.Escape))+@")(?![A-Za-z0-9])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static readonly Regex CompoundEnding=new Regex(
            @"^(?:based|binding|specific|positive|negative|dependent|independent|related|associated|mediated|induced|controlled|treated|sensitive|resistant|driven|like|inducing|expressing|fold|free|type|level|term|line|layer|linked|chain|olds?|scale|sectional|dimensional|methods?)\b",
            RegexOptions.CultureInvariant);
        // Layout extractors sometimes split an equation, chart axis or
        // language label into tiny fragments. Punctuation beside a single
        // variable belongs to the formula, even when its other half is absent.
        static readonly Regex notation=new Regex(
            @"^(?:[A-Za-zΑ-Ωα-ω]{1,2}[_\-‐‑–]?[0-9₀-₉⁰¹²³⁴⁵⁶⁷⁸⁹]{1,8}[⁺⁻′″+\-]?|[A-Z]{2,8}[-\d]+\+?|[A-Z]{2}[-‐‑–][A-Z]{2}|"+
            @"[.,;:()\[\]\uFFFD]\s*[A-Za-zΑ-Ωα-ω]|[A-Za-zΑ-Ωα-ω]\s*[.,;:()\[\]\uFFFD])$");
        // A standalone publication number can be split by PDF word spacing.
        // Limit the match to the complete code. Keep the original typography,
        // and leave comparisons, adjacent titles, monetary amounts and years
        // in prose on the normal translation path.
        static readonly Regex publicationCode=new Regex(
            @"\A(?:(?:US|U\.S\.|WO|EP|CN|JP|KR|CA|AU|DE|FR|ES|GB|IN|IT|RU|SE|CH|NL|AT|BR|TW)"+
            @"(?:(?:19|20)[0-9]{2}[/／\-‐‑][0-9]{5,7}(?:[A-CU][0-9]?)?|"+
            @"(?:[0-9]{6,12}|[0-9]{1,3}(?:,[0-9]{3}){2})[A-CU][0-9]?)"+
            @"|PMCID[:：]?PMC[0-9]{3,10}|PMID[:：]?[0-9]{3,10}|ORCID[:：]?(?:[0-9]{4}-){3}[0-9]{3}[0-9X])\z");
        internal static bool PublicationCode(string text) {
            if(String.IsNullOrEmpty(text) || text.Length<7 || text.Length>52 ||
               text[0]<'A' || text[0]>'Z' || (text[1]!='.' && (text[1]<'A' || text[1]>'Z'))) return false;
            return publicationCode.IsMatch(Regex.Replace(text,@"[\t\p{Zs}]",""));
        }
        internal static bool Notation(string text) {
            return (text.Length<=24 && notation.IsMatch(text)) || PublicationCode(text);
        }
        // Restrict language names to an explicit linguistic head. National
        // borders, research teams and joint ventures are different senses.
        static readonly Dictionary<string,string> languages=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"English","英"},{"German","德"},{"French","法"},{"Spanish","西"},{"Portuguese","葡"},
            {"Italian","意"},{"Dutch","荷"},{"Russian","俄"},{"Polish","波"},{"Chinese","中"},
            {"Japanese","日"},{"Korean","韩"},{"Arabic","阿"},{"Swedish","瑞"},{"Vietnamese","越"}
        };
        static readonly string languageName=String.Join("|",languages.Keys);
        static readonly Regex languagePair=new Regex(@"\b("+languageName+@")\s*[-‐‑–—]\s*("+languageName+
            @")(?=\s+(?:(?:parallel|bilingual|machine|aligned|neural|sentence-aligned)\s+){0,2}"+
            @"(?:corpus|corpora|data[ -]?sets?|dictionar(?:y|ies)|glossar(?:y|ies)|translations?|interpreting|language pairs?|phrase books?|bitexts?)\b)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static IEnumerable<KeyValuePair<string,string>> LanguagePairs(string text) {
            if(!Regex.IsMatch(text,"[-‐‑–—]")) yield break;
            foreach(Match match in languagePair.Matches(text)) {
                string a=languages[match.Groups[1].Value],b=languages[match.Groups[2].Value];
                if(a!=b) yield return new KeyValuePair<string,string>(match.Value,a+b);
            }
        }
        internal static bool UsesPrompt(string id) {
            return id=="hy3" || id=="cloud";
        }
        // "Spring" can be a season, water source, action or component.
        // Combine it with a part name only when engineering context agrees.
        static readonly Dictionary<string,string> springs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"spring clip","弹簧夹"},{"spring clamp","弹簧夹"},{"spring washer","弹簧垫圈"},
            {"spring pin","弹性销"},{"spring contact","弹簧触点"},{"spring latch","弹簧锁扣"},
            {"compression spring","压缩弹簧"},{"torsion spring","扭转弹簧"},{"tension spring","拉伸弹簧"},
            {"extension spring","拉伸弹簧"},{"coil spring","螺旋弹簧"},{"leaf spring","板簧"},
            {"return spring","复位弹簧"},{"disc spring","碟形弹簧"},{"gas spring","气弹簧"}
        };
        static readonly Regex springParts=new Regex(@"\b(?<part>"+String.Join("|",springs.Keys.Select(Regex.Escape))+@")s?\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex hardware=new Regex(
            @"(?i)\b(?:assembl(?:y|ies)|brackets?|mount(?:ing|ed)?|shafts?|screws?|nuts?|bolts?|fasteners?|enclosures?|"
            +@"cantilever\w*|pistons?|spring[- ](?:clips?|washers?|clamps?|loaded)|clamping|latches|latch|detachable|bearings?)\b");
        internal static bool Mechanical(string text) {
            bool package=Regex.IsMatch(text,@"(?i)\bcontainers?\b") &&
                Regex.IsMatch(text,@"(?i)\b(?:lids?|covers?|closures?|seals?|gaskets?|valves?|caps?)\b");
            return (package || hardware.IsMatch(text)) &&
                !Regex.IsMatch(text,@"(?i)\b(?:software|docker|browsers?|forums?|blogs?|social media|comments?|films?|music|seasons?|video|conference|tenant\w*|rent\w*|apartments?|afford\w*|real estate|housing (?:prices?|markets?|polic\w*|costs?|projects?|stock|loans?|crisis|benefits?|authority|development)|legislat\w*)\b");
        }
        internal static void AddPhrases(string text,Dictionary<string,string> terms) {
            if(Regex.IsMatch(text,@"(?i)\b(?:housings?|posts?|engages?)\b") && Mechanical(text)) {
                foreach(Match part in Regex.Matches(text,@"(?i)\b(?:(inner|outer) )?housings?\b"))
                    terms[part.Value]=part.Groups[1].Value.Equals("inner",StringComparison.OrdinalIgnoreCase)?"内壳":"外壳";
                if(Regex.IsMatch(text,@"(?i)\b(?:bases?|mount\w*|frames?|fasteners?|shafts?|brackets?|attached|hinges?|flanges?)\b"))
                    foreach(Match part in Regex.Matches(text,@"(?i)\b(?:a|the|said|each|two|threaded|mounting|support)\s+(posts?)\b(?![-‐‑])"))
                        terms[part.Groups[1].Value]="立柱";
                foreach(Match action in Regex.Matches(text,
                    @"(?i)\bengages?(?: (?:the|an?|said))?(?= (?:inner |outer |locking |retaining )?(?:housings?|tabs?|shafts?|gears?|slots?|flanges?|notches|notch|pins?|racks?|brackets?|latches|latch)\b)"))
                    terms[action.Value]="接合";
            }
            if(text.IndexOf("spring",StringComparison.OrdinalIgnoreCase)>=0 &&
                Regex.IsMatch(text,@"(?i)\b(?:assembly|housing|base|mount\w*|brackets?|devices?|mechanism|engages?|shafts?|screws?|bolts?|nuts?|fasteners?|cantilever\w*|pivots?|pistons?|arms?|detachable|clamping|claims?|axial|deform\w*)\b") &&
                !Regex.IsMatch(text,@"(?i)\b(?:videos?|music|festival|films?|seasons?|footage|media|channels?|recorded|movies?|cameras?)\b"))
                foreach(Match part in springParts.Matches(text))
                    terms[part.Value]=springs[part.Groups["part"].Value];
            if(Regex.IsMatch(text,@"(?i)\b(?:measured|detected|concentrations?|samples?|levels?)\b") &&
                !Regex.IsMatch(text,@"(?i)\b(?:physics|ionized|discharge|plasma (?:cell|membrane|gas))") &&
                !terms.Keys.Any(k=>k.IndexOf("plasma",StringComparison.OrdinalIgnoreCase)>=0))
                foreach(Match m in Regex.Matches(text,@"(?i)\bplasma\b")) terms[m.Value]="血浆";
            // With a nearby image attachment, a figure or plot generally
            // denotes artwork. Exclude financial figures and narrative plots.
            if(text.Length<=400 && Regex.IsMatch(text,@"(?i)\.(?:png|jpe?g|tiff?|webp|svg|gif|bmp)\b") &&
               !Regex.IsMatch(text,@"(?i)\b(?:sales|revenue|budget|turnover|financial|income|cost|sum|dollar|total|profit|price|percentage|estimate|estimated|plotline|story|novel|film|movie|character|book|narrative|land|trial plot|field plot|figure out)\b|\bfigure\s+(?:of|was|is|stands at)\s*[$€¥£]?\d"))
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:the|this|that|a|an|see|view|download|attached|first|second|third|original|full|following)\s+(figure|plot|illustration)\b")) {
                    var noun=m.Groups[1].Value;
                    terms[noun]=noun.Equals("plot",StringComparison.OrdinalIgnoreCase)?"图表":
                        noun.Equals("illustration",StringComparison.OrdinalIgnoreCase)?"插图":"图";
                }
            // Mathematical senses need local syntactic evidence. The same
            // words can indicate a symptom, a method or an ordinary verb.
            if(text.IndexOf("sign",StringComparison.OrdinalIgnoreCase)>=0)
                foreach(Match m in Regex.Matches(text,@"(?i)\b(sign) of (?:(?:the |a )?(?:coefficient|slope|gradient|derivative|intercept|residual|determinant|eigenvalue)|[xyzα-ω]|QZ[A-Z])\b(?=[^.;?!]{0,38}\b(?:positive|negative|reversed?|changed?|flipped|opposite)\b)"))
                    terms[m.Groups[1].Value]="符号";
            if(text.IndexOf("means",StringComparison.OrdinalIgnoreCase)>=0 &&
               Regex.IsMatch(text,@"(?i)\b(?:tables?|rows?|columns?|figures?|plots?|graphs?|variance|deviations?|medians?|samples?|estimates?)\b") &&
               !Regex.IsMatch(text,@"(?i)\b(?:by (?:all |no )?means|means (?:of|to|that)|(?:this|it|which) means)\b"))
                foreach(Match m in Regex.Matches(text,@"(?i)\bmeans(?=\s+(?:are|were|have been)\s+(?:shown|tabulated|reported|calculated|estimated|compared|presented|listed|displayed|plotted)\b)"))
                    terms[m.Value]="均值";
            foreach(var pair in LanguagePairs(text)) terms[pair.Key]=pair.Value;
            foreach(Match m in termPattern.Matches(text)) {
                if(terms.Count>=16) break;
                if(!terms.Keys.Any(k=>k.IndexOf(m.Value,StringComparison.OrdinalIgnoreCase)>=0 ||
                    m.Value.IndexOf(k,StringComparison.OrdinalIgnoreCase)>=0)) terms[m.Value]=preferred[m.Value];
            }
        }
        static readonly Dictionary<string,string> clinicalLabels=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"group","组别"},{"groups","组别"},{"control","对照"},{"treatment","治疗"},{"response","应答"},{"outcome","结局"},{"outcomes","结局"},
            {"rate","比例"},{"patients","患者"},{"sample size","样本量"},{"baseline","基线"},{"follow-up","随访"},{"participants","受试者"},
            {"placebo","安慰剂"},{"median","中位数"},{"mean","均值"},{"intervention","干预"},{"safety","安全性"},{"efficacy","疗效"},
            {"events","事件"},{"adverse events","不良事件"},{"trial","试验"},{"dose","剂量"},{"confidence interval","置信区间"}
        };
        internal static string ClinicalLabel(string source) {
            string result;
            return source.Length<45 && clinicalLabels.TryGetValue(source.Trim(),out result)?result:null;
        }
        // Only standardize known variants when the matching source term and its
        // preferred translation were selected. Never replace arbitrary biomedical names.
        internal static string Standardize(Language p,string source,string answer) {
            if(p.Direction!=1 || String.IsNullOrEmpty(answer)) return answer;
            if(p.Terms.ContainsValue("T 细胞衔接器") && !Regex.IsMatch(source,@"(?i)\b(?:activator|linker|adapter|adaptor) proteins?\b|\bT[ -]cell activators?\b"))
                answer=Regex.Replace(answer,@"T\s*细胞(?:参与体|激活剂|接合器|连接蛋白|衔接剂|接合剂|衔接器)","T 细胞衔接器");
            if(p.Personal.Count==0 && p.Terms.ContainsValue("在基线时"))
                answer=Regex.Replace(answer,@"(?<!现)(?<!存)(?<!正)(?<!所)在在(?=基线时)","在");
            if(p.Terms.ContainsValue("具有统计学显著性")) answer=answer.Replace("不是具有统计学显著性","不具有统计学显著性");
            if(p.Terms.ContainsValue("对照组") && !Regex.IsMatch(source,@"(?i)\bcontrolled group\b"))
                answer=answer.Replace("控制组","对照组");
            if(p.Terms.ContainsValue("难治性 ITP"))
                answer=Regex.Replace(answer,@"(?:患难性|顽固性|难治性)\s*ITP","难治性 ITP");
            if(p.Terms.ContainsValue("血浆") && !Regex.IsMatch(source,@"(?i)\bblood\b"))
                answer=answer.Replace("等离子体","血浆").Replace("血液中","血浆中");
            if(p.Terms.ContainsValue("在小鼠中")) answer=Regex.Replace(answer,@"\b(?i:mice)\b","小鼠");
            if(p.Terms.ContainsValue("在大鼠中")) answer=Regex.Replace(answer,@"\b(?i:rats)\b","大鼠");
            if(p.Terms.ContainsValue("每天"))
                answer=Regex.Replace(answer,@"(\d+(?:\.\d+)?\s*(?:mg|g|mL|µg|毫克|微克|克|毫升))\s*(?:每天|日)(?=[。；，,.]|$)","$1/天");
            if(Regex.IsMatch(source,@"(?i)\b(?:\d+|one|two|three|four|five|six|seven|eight|nine|ten) patients?\b") && !Regex.IsMatch(source,@"(?i)\b(?:types?|kinds?|groups?)\b"))
                answer=Regex.Replace(answer,@"(?<=[一二两三四五六七八九十\d])种(?=(?:[A-Za-z0-9\u3400-\u9fff ]{0,15})患者)","例");
            if(Regex.IsMatch(source,@"(?i)\bwithout (?:severe|serious|significant|major) "))
                answer=Regex.Replace(answer,@"(?<=恢复|缓解|应答)没有(?=严重|明显|显著)","，未出现");
            if(p.Terms.ContainsValue("B 细胞耗竭") && Regex.IsMatch(source,@"(?i)\bcomplete B[ -]cell depletion\b"))
                answer=Regex.Replace(answer,@"完整的?\s*B\s*细胞耗竭","完全的 B 细胞耗竭");
            if(p.Terms.ContainsValue("在小鼠中") || p.Terms.ContainsValue("在大鼠中"))
                answer=Regex.Replace(answer,@"^([A-Za-z0-9-]+)\s*(诱导|导致|引起|促进|抑制)([^。！？\n]+?)\s*(在[小大]鼠中)([。.]?)$","$1 $4$2$3$5");
            if(p.Terms.ContainsValue("B 细胞耗竭") && Regex.IsMatch(source,@"(?i)\bfor B[ -]cell depletion[. ]*$"))
                answer=Regex.Replace(answer,@"(?<=[A-Za-z0-9])\s*的\s*B\s*细胞耗竭(?=[。.]?$)","，用于 B 细胞耗竭");
            if(p.Terms.ContainsValue("同时细胞因子释放减弱"))
                answer=Regex.Replace(answer,@"(?<=[\u3400-\u9fff])同时(?=细胞因子释放)","，同时");
            if(Regex.IsMatch(source,@"(?i)\b(?:more|further|additional) (?:studies|research)\b"))
                answer=Regex.Replace(answer,@"^(更多|后续|进一步的?)研究(可能|或许)?需要(?:进行)?([。.]?)$","$2还需要$1研究$3");
            // A change *from* X to Y is not a change *by* X. Only rephrase
            // when both endpoints and their original order are unambiguous.
            var range=Regex.Match(source,@"(?i)\bfrom\s+(\d+(?:\.\d+)?%)\s+to\s+(\d+(?:\.\d+)?%)");
            if(range.Success) {
                string first=Regex.Escape(range.Groups[1].Value),last=Regex.Escape(range.Groups[2].Value);
                answer=Regex.Replace(answer,@"(下降|降低|减少|上升|提高|增加)了?\s*("+first+@")\s*(?:到|至)\s*("+last+@")","从$2$1至$3");
            }
            return answer;
        }
        // Layout extraction often splits a reference across lines at a URL,
        // style run or formula. Keep standalone citation metadata and lists of
        // authors verbatim, but still translate prose that mentions a paper.
        static readonly Regex identifierLine=new Regex(
            @"(?ix)^\s*(?:\d{1,6}[.–-]\d{0,6}\.?\s+)?(?:available\s*:?\s*)?"+
            @"(?:(?:https?://|www\.|doi\s*:\s*|org/(?=10\.))[^\s。！？；，：]+|10\.\d{4,9}/[^\s。！？；，：]+|\*?\s*[\w.+%-]+@[\w.-]+\.[a-z]{2,15})"+
            @"(?:\s+(?:\d+[./-]\S*|[a-z]{1,8}\.[a-z0-9_.\-/]{2,70}|PM(?:C)?ID:?\s*[\d]+|\d+[,.]?|[a-z]{3,9}\d{1,2},?)){0,6}\s*$");
        static readonly Regex journalLine=new Regex(
            @"^\s*(?:[A-Z][\p{L}.&-]{0,20}\s+){1,12}(?:\(?\s*(?:19|20)\d\d\)?[;,:\s]+[\deE(]|[A-Za-z]{0,12}\d{1,4}\(\d{1,3}\)\s*:)[\deE,;: .()/–—-]{1,125}$");
        static readonly Regex authorList=new Regex(
            @"^\s*(?:\[?\d{1,4}[\].]?\s+)?(?:[\p{Lu}][\p{L}'’.-]{1,35},?\s+(?:[A-Z][-A-Z.]{0,7})\s*[,;]\s*){2,}(?:et al\.?|[\p{Lu}][\p{L}'’.-]+\s+[A-Z][-A-Z.]{0,6}\b)");
        // A PDF column can be delivered as one paragraph containing many
        // references. Decide on the column BEFORE sentence or style splitting.
        // Two prose citations alone, or a list of numbered findings, do not
        // establish a bibliography. Keep this separate from the short-line test.
        static class Bibliography {
            static readonly Regex layout=new Regex(@"</?b\d{1,6}>|\{v\d{1,6}\}");
            static readonly Regex entry=new Regex(
                @"(?<!\S)(?:\[(?<n>[0-9]{1,4})\]|(?<n>[0-9]{1,4})[.)])\s+"+
                @"(?:(?:\p{Lu}[\p{L}'’.-]{1,46},?\s+)(?:[A-Z]{1,5}(?=\s*[,.;:(])|[A-Z]\.)|(?:[A-Z]\.\s*){1,3}\p{Lu}[\p{L}'’-]{1,36})");
            static readonly Regex year=new Regex(@"(?<![\d./])(?:18|19|20)\d{2}[a-z]?(?!\d)");
            static readonly Regex identifier=new Regex(@"(?i)\b(?:10\.\d{4,9}\s*/|PM(?:C)?ID\s*:\s*\d|arxiv\s*:\s*\d)");
            static readonly Regex volume=new Regex(
                @"\b[1-9]\d{0,3}(?:\(\d{1,3}\))?[:;,]\s*(?:[eE]\d{3,10}|\d{1,7}\s*[-–—]\s*\d{1,7})");
            static readonly Regex end=new Regex(
                @"(?i)(?:10\.\d{4,9}\s*/\s*[-_./:()a-z0-9]{1,150}|PM(?:C)?ID:?\s*\d{4,12}|arxiv\s*:\s*[\d.]{5,15}|"+
                @"(?:[;,]\s*|\()(?:18|19|20)\d\d[a-z]?|[1-9]\d{0,3}(?:\(\d{1,3}\))?[:;,]\s*(?:[eE]\d{3,10}|\d{1,7}\s*[-–—]\s*\d{1,7}))[).,;:\s]*\z");
            // A column may end inside the final journal name or the start of
            // the volume field. Only accept this in a dense run with several
            // completed records and an independently recognized author line.
            static readonly Regex cutJournal=new Regex(
                @"[.?!]\s+(?!(?:Discussion|Summary|Introduction|Abstract|Methods|Results|Conclusions?|Acknowledgments|Appendix|Supplement|Notes?)\b)"+
                @"(?:[A-Z][\p{L}&-]{0,18}\s+){0,5}[A-Z][\p{L}&-]{2,18}\.?(?:\s+(?:18|19|20)\d{2};\s*\d{0,4})?\z");
            static readonly Regex doiLabel=new Regex(@"(?i)\bdoi\s*:");
            static readonly Regex ordinal=new Regex(@"(?<!\S)(?<n>[1-9]\d{0,2})\.\s+(?=\p{Lu})");
            static readonly Regex cutTitle=new Regex(
                @"(?i:\bet\s+al\.)\s+\p{Lu}[\p{L} ,:'’()-]{3,110}[,\p{L}-]\z");
            static bool ClippedTitle(string s) {
                if(s.Length<540 || !cutTitle.IsMatch(s))return false;
                var items=ordinal.Matches(s);
                if(items.Count<5 || items[0].Index!=0)return false;
                int prior=0,identified=0;
                for(int i=0;i<items.Count;i++) {
                    int number=Int32.Parse(items[i].Groups["n"].Value);
                    if(i!=0 && number!=prior+1)return false;
                    prior=number;
                    int pos=items[i].Index;
                    string record=s.Substring(pos,(i+1<items.Count?items[i+1].Index:s.Length)-pos);
                    var author=entry.Match(record);
                    bool named=author.Success && author.Index==0;
                    if(i+1==items.Count)
                        return named && record.Length<=380 && cutTitle.IsMatch(record) &&
                            identified>=4 && identified*4>=3*i;
                    if(record.Length>720 || !year.IsMatch(record))return false;
                    if(named && (identifier.IsMatch(record) || volume.IsMatch(record)))identified++;
                }
                return false;
            }
            static bool RecoveredNumber(string record,int step) {
                // Do not guess any lost titles. To bridge a missing ordinal
                // require a date AND an independent citation field per entry.
                return step>=2 && step<=3 && record.Length<=step*650 && end.IsMatch(record) &&
                    year.Matches(record).Count>=step &&
                    (volume.Matches(record).Count>=step || doiLabel.Matches(record).Count>=step);
            }
            internal static bool List(string text) {
                if(text.Length<85 || text.Length>65536 || (text.IndexOf('.')<0 && text.IndexOf(':')<0)) return false;
                string s=layout.Replace(text," ").Trim();
                bool complete=end.IsMatch(s);
                if(!complete && (s.Length<300 || !cutJournal.IsMatch(s))) return ClippedTitle(s);
                var titles=entry.Matches(s);
                if(!complete && titles.Count<4) return false;
                if(titles.Count>=2) {
                    // Permit a citation clipped at the top of a new column only
                    // when it ends in a bibliographic identifier or date.
                    if(titles[0].Index>0) {
                        var intro=s.Substring(0,titles[0].Index).Trim();
                        if(!Regex.IsMatch(intro,@"(?i)^(references|bibliography|参考文献)[:：]?$") &&
                           !(intro.Length<=240 && end.IsMatch(intro) &&
                             (identifier.IsMatch(intro) || volume.IsMatch(intro) || Regex.IsMatch(intro,@"[;,] (?:18|19|20)\d\d\.$"))))return false;
                    }
                    int prior=-1,metadata=0,tails=0;
                    string previous=null;
                    for(int i=0;i<titles.Count;i++) {
                        int index=Int32.Parse(titles[i].Groups["n"].Value);
                        if(i>0 && index!=prior+1 && (titles.Count<4 || !RecoveredNumber(previous,index-prior)))return false;
                        prior=index;
                        int pos=titles[i].Index;
                        string part=s.Substring(pos,(i+1<titles.Count?titles[i+1].Index:s.Length)-pos);
                        previous=part;
                        bool numbered=identifier.IsMatch(part) || volume.IsMatch(part);
                        if(!complete && i==titles.Count-1)
                            return tails>=3 && metadata>=3 && !numbered && part.Length<=420 && cutJournal.IsMatch(part);
                        if(!numbered && !year.IsMatch(part))return false;
                        if(numbered)metadata++;
                        if(end.IsMatch(part))tails++;
                    }
                    return tails>=2 && (metadata>=1 || titles.Count>=3);
                }
                // Unnumbered author-year lists and the end of a split column.
                // Require repeated volume/page data and independent identifiers.
                return volume.Matches(s).Count>=2 && identifier.Matches(s).Count>=2 &&
                    (Regex.IsMatch(s,@"^\p{Lu}[\p{L}'’.-]{1,46},?\s+[A-Z]\.?(?:[ ,.;]|$)") ||
                     (s.Length>140 && volume.Match(s).Index<100 && identifier.Match(s).Index<135));
            }
        }
        internal static bool Reference(string text) {
            return !String.IsNullOrEmpty(text) && (SingleReference(text) || Bibliography.List(text));
        }
        internal static bool SingleReference(string text) {
            if(text.Length>1100) return false;
            return identifierLine.IsMatch(text) || journalLine.IsMatch(text) || authorList.IsMatch(text) ||
                Regex.IsMatch(text,@"(?i)^(?:\d+[. ]+)?(?:PMID|PMC(?:ID)?|ISBN|ISSN)\s*:\s*[\d -]+\.?$") ||
                Regex.IsMatch(text,@"(?i)^(?:(?:arxiv preprint\s+)?arxiv\s*:\s*|CoRR,?\s*abs/)\d{4}\.\d{4,6}(?:v\d+)?(?:,?\s+(?:19|20)\d\d)?\.?$") ||
                Regex.IsMatch(text,@"^[\p{L} .&-]{2,110},\s*\d{1,4}(?:\(\d{1,3}\))?:\s*\d{1,6}[–—-]\d{1,6},\s*(?:19|20)\d\d\.?$") ||
                Regex.IsMatch(text,@"^[A-Z]{2,8},\s*(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]{0,6}\.?\s+(?:19|20)\d\d\.?$");
        }
        internal static bool WrongLanguage(string text,string answer,int direction) {
            if(text.Length<18 || String.IsNullOrWhiteSpace(answer)) return false;
            if(direction==1 && Regex.Matches(text,@"\b[a-zA-Z]{3,}\b").Count>=3)
                return !Regex.IsMatch(answer,@"[\u3400-\u9fff]");
            return direction==2 && Regex.Matches(text,@"[\u3400-\u9fff]").Count>5 && !Regex.IsMatch(answer,"[a-zA-Z]");
        }
        // Comparison only. Do not rewrite model input, output or cached text.
        // Numeric context is required. In particular, m is not a minute and
        // an attached s may identify a decade or a model number.
        static readonly Regex durationShort=new Regex(
            @"(?<![A-Za-z0-9_./])(?<v>[0-9]+(?:\.[0-9]+)?)(?<gap>[ \t\u00A0]*)(?<u>h(?:rs?)?|s(?:ecs?)?|mins?|wks?|yrs?|d)(?![a-zA-Z_0-9/]|[.][A-Za-z])");
        static readonly Regex durationContext=new Regex(
            @"\b(?:last(?:s|ed|ing)?|took|takes?|delay(?: of)?|every|within|after|before|for|over|under|in|duration(?: of)?|wait(?:ed)?|up to|about|approximately)\s*$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string ExpandTimes(string input,string other) {
            return durationShort.Replace(input,m=>{
                string v=m.Groups["v"].Value;
                string u=m.Groups["u"].Value;
                if(m.Groups["gap"].Length==0 && (u=="s" && v.EndsWith("0",StringComparison.Ordinal) || u=="d")) {
                    string expected=u=="s"?"秒":"天";
                    int start=Math.Max(0,m.Index-36);
                    bool duration=durationContext.IsMatch(input.Substring(start,m.Index-start)) &&
                        !Regex.IsMatch(v,@"^(?:18|19|20)\d0$");
                    if(!duration && !Regex.IsMatch(other,@"(?<![\d.])"+Regex.Escape(v)+@"\s*"+expected)) return m.Value;
                }
                switch(u[0]) {
                    case 'h':return v+" hour";
                    case 's':return v+" second";
                    case 'd':return v+" day";
                    case 'w':return v+" week";
                    case 'y':return v+" year";
                    default:return v+" minute";
                }
            });
        }
        const string MonthWord=@"(?<mo>Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\.?";
        static readonly Regex calendar=new Regex(
            @"(?<![A-Za-z0-9])(?:(?:[0-9]{1,2} +"+MonthWord+@"|"+MonthWord+@" +[0-9]{1,2})(?: *, *| +)[0-9]{4}(?![0-9a-z])|[0-9]{4} *年 *[0-9]{1,2} *月 *[0-9]{1,2} *日)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly string[] calendarMonths={"jan","feb","mar","apr","may","jun","jul","aug","sep","oct","nov","dec"};
        static string NormalizeDate(Match m) {
            int[] n=Regex.Matches(m.Value,"[0-9]+").Cast<Match>().Select(v=>Int32.Parse(v.Value)).ToArray();
            bool zh=!m.Groups["mo"].Success;
            int year=zh?n[0]:n[1],day=zh?n[2]:n[0];
            int month=zh?n[1]:Array.IndexOf(calendarMonths,m.Groups["mo"].Value.Substring(0,3).ToLowerInvariant())+1;
            if(year<1 || month<1 || month>12 || day<1 || day>DateTime.DaysInMonth(year,month)) return m.Value;
            return year+" "+month+" "+day;
        }
        static bool SameLabel(string text,string answer) {
            if(text.Length>28 || answer.Length>16) return false;
            string other=answer.Trim().TrimEnd('：',':');
            switch(text.Trim().TrimEnd(':')) {
                case "FIGURE":return other=="图";
                case "TABLE":return other=="表" || other=="表格";
                case "SCHEME":return other=="示意图";
                case "SUPPLEMENTARY MATERIAL":return other=="补充材料";
                case "OPEN ACCESS":return other=="开放获取";
                default:return false;
            }
        }
        static string CompareReview(string text,string answer) {
            if(SameLabel(text,answer)) return null;
            if((answer.Contains("彩票") || answer.Contains("彩在线") || answer.Contains("大小单双") || answer.Contains("博彩") || answer.Contains("赌场") ||
                answer.Contains("真人荷官") || answer.Contains("六合彩")) &&
               !Regex.IsMatch(text,@"(?i)\b(?:lotter(?:y|ies)|lotto|gambl\w*|gaming|betting|bookmakers?|casinos?|raffles?|sweepstakes?)\b|彩[票金]|博彩|赌"))
                return "译文中出现原文可能没有的博彩类词汇，请核对";
            if((answer.Contains("】【") || answer.Contains("【】")) && !text.Contains("【"))
                return "译文中出现异常括号，请核对是否缺字";
            if(Regex.IsMatch(answer,@"久久(?:精品|国产|综合)|(?:无码|免费|日韩|成人|精品)(?:国产|视频|无码|在线)|国产(?:无码|精品)|在线观看|在线免费") &&
               !Regex.IsMatch(text,@"(?i)\b(?:videos?|online|watch\w*|films?|cinema|adult|porn\w*|stream\w*|censor\w*|livestream\w*)\b|视频|在线|精品|电影|成人|观看"))
                return "译文中可能混入无关的推广词，请核对";
            if(NeitherNor(text) && Regex.IsMatch(answer,@"[\u3400-\u9fff]") &&
                !Regex.IsMatch(answer,@"[无無非未不没沒否免零勿别莫难難绝絕]|缺乏|排除|(?i)\bneither\b"))
                return "请核对 neither…nor 的两项否定是否都已译出";
            string a=text,b=answer;
            if(Regex.IsMatch(text,"[0-9]") || Regex.IsMatch(answer,"[0-9]")) {
                a=ExpandTimes(text,answer);
                b=ExpandTimes(answer,text);
                if(a.Contains("月") || b.Contains("月")) {
                    var dates=calendar.Matches(a);
                    if(dates.Count>0 && dates.Cast<Match>().Select(NormalizeDate)
                       .SequenceEqual(calendar.Matches(b).Cast<Match>().Select(NormalizeDate))) {
                        a=calendar.Replace(a,NormalizeDate);
                        b=calendar.Replace(b,NormalizeDate);
                    }
                }
            }
            return Language.Review(a,b);
        }
        // A fluent English sentence can still contain an untranslated
        // source phrase glued directly to an English word. Quoted examples,
        // mixed names and filenames are legitimate. Never guess a substitute.
        static readonly Regex joinedScripts=new Regex(
            @"(?<=[A-Za-z])[\u3400-\u9fff]{2,}|(?<![\u3400-\u9fff])[\u3400-\u9fff]{2,}(?=[A-Za-z])");
        internal static bool FusedChinese(string text,string answer) {
            if(!joinedScripts.IsMatch(answer) || Regex.Matches(answer,@"[A-Za-z]{2,}").Count<4 ||
               Regex.IsMatch(text,@"保留(?:原文|汉字|中文)|中英(?:混排|双语|对照)|不(?:要)?翻译"))return false;
            int inspected=0;
            foreach(Match hit in joinedScripts.Matches(answer)) {
                if(++inspected>16)break;
                int at=text.IndexOf(hit.Value,StringComparison.Ordinal);
                if(at<0)continue;
                int start=hit.Index,end=hit.Index+hit.Length;
                while(start>0 && !Char.IsWhiteSpace(answer[start-1]))start--;
                while(end<answer.Length && !Char.IsWhiteSpace(answer[end]))end++;
                if(Regex.IsMatch(answer.Substring(start,end-start),@"[\\/:@_]|[.][A-Za-z]{1,9}\b"))continue;
                if(at>0 && (text[at-1]<'\x80' && Char.IsLetter(text[at-1]) || "\"'“「『《".IndexOf(text[at-1])>=0))continue;
                int right=at+hit.Length;
                if(right<text.Length && (text[right]<'\x80' && Char.IsLetter(text[right]) || "\"'”」』》".IndexOf(text[right])>=0))continue;
                return true;
            }
            return false;
        }
        // An embedded question is often the object of a reporting verb.
        // Losing the reporting clause can turn a statement into a question.
        // Flag only that direction and leave the chosen wording untouched.
        internal static bool LostStatement(string source,string answer) {
            string result=answer.TrimEnd();
            if(result.Length==0 || "?？".IndexOf(result[result.Length-1])<0 ||
               source.IndexOfAny(new[]{'?','？'})>=0 || source.Length>3000)return false;
            string text=source.TrimEnd();
            if(text.Length<12 || ".。".IndexOf(text[text.Length-1])<0)return false;
            const string zh=@"(?:研究|解释|说明|讨论|介绍|分析|探讨|考察|评估|检验|描述|调查|阐述|报告|表明|指出|记录|揭示|决定|比较|估计|展示|预测|确定|发现|考证|澄清)";
            const string en=@"(?i:\b(?:explain|examin|investigat|describ|explor|assess|determin|discuss|evaluat|stud(?:y|ie)|test|demonstrat|predict|document|report|show|clarif(?:y|ie)|analy[zs])(?:s|d|e|ed|es|ing|n)?\b)";
            return Regex.IsMatch(text,zh+@"[^，。！？；\n]{0,18}(?:为什么|是否|如何|怎样|为何|何时|何处|哪里|哪一|哪些|谁能|什么|多少)") ||
                Regex.IsMatch(text,en+@"[^.;?!\n]{0,55}(?i:\b(?:why|when|how|whether|where|which|what|who)\b)");
        }
        // A short, independent safety indicator for dense comparisons.
        // Compare distinct written magnitudes, not their order. Shared
        // percent signs and repeated CI levels can be idiomatic. The full
        // review still checks signs, quantities, repetitions and order.
        static readonly Regex rateValue=new Regex(@"(?<!\d[.,·])(?<!\d)(?<n>[0-9]{1,6}(?:[.·][0-9]{1,8})?)[ \t\u00a0\u202f]*[%％]");
        static readonly Regex numericValue=new Regex(@"(?<![0-9])(?<n>[0-9]{1,12}(?:[.·][0-9]{1,12})?)(?![0-9])");
        static string RateKey(Match m) {
            string n=m.Groups["n"].Value.Replace('·','.');
            if(n.IndexOf('.')>=0) n=n.TrimEnd('0').TrimEnd('.');
            n=n.TrimStart('0');
            return n.Length==0 || n[0]=='.'?"0"+n:n;
        }
        internal static string MissingRates(string source,string output) {
            if(String.IsNullOrEmpty(output) || String.IsNullOrEmpty(source) || source.Length>32000 || output.Length>48000 ||
                (source.IndexOf('%')<0 && source.IndexOf('％')<0)) return null;
            var rates=rateValue.Matches(source).Cast<Match>().Take(65).ToList();
            if(rates.Count<2 || rates.Count>64 || Regex.IsMatch(output,@"百分之\s*[零〇一二两三四五六七八九十百]")) return null;
            var seen=new HashSet<string>(numericValue.Matches(output).Cast<Match>().Select(RateKey));
            var missing=new List<string>();
            foreach(var m in rates) {
                var key=RateKey(m);
                if(!seen.Add(key)) continue;
                missing.Add(m.Groups["n"].Value.Replace('·','.')+"%");
            }
            if(missing.Count==0) return null;
            return "译文中未匹配到 "+String.Join("、",missing.Take(4))+
                (missing.Count>4?" 等 "+missing.Count+" 个百分比":"")+"，请对照原文核对";
        }
        // Keep the actual output intact. A stray machine delimiter can
        // accompany dropped words. Make it visible even on short titles.
        static readonly Regex markupTail=new Regex(
            @"(?<token>(?:\b(?:BEGIN|END))?[:：](?:VCALENDAR|VEVENT|VJOURNAL|VTIMEZONE|VTODO|VFREEBUSY|VALARM|VCARD)|<\|(?:im_end|im_start|endoftext|end_of_text|end_of_turn|eot_id|start_header_id|end_header_id|assistant|user|system)\|>|</(?:assistant|translation|output|think|final|answer)>|\[/(?:INST|ANSWER|TRANSLATION)\])\s*\z", RegexOptions.CultureInvariant);
        internal static string UnexpectedMarkup(string source,string output) {
            if(String.IsNullOrEmpty(source) || String.IsNullOrEmpty(output)) return null;
            var end=output.Length>152?output.Substring(output.Length-152):output;
            var match=markupTail.Match(end);
            if(!match.Success) return null;
            var token=match.Groups["token"].Value;
            var test=token.Substring(Math.Max(token.LastIndexOf(':'),token.LastIndexOf('：'))+1);
            if(source.IndexOf(test,StringComparison.OrdinalIgnoreCase)>=0 ||
                Regex.IsMatch(source,@"(?i)\b(?:iCalendar|vCard|VCALENDAR|ICAL)\b|\.ics\b|日历格式")) return null;
            return "译文末尾出现原文没有的格式标记 "+token+"，请核对是否漏译";
        }
        // Report possible changes in what was measured. Never infer a
        // missing quantity or replace a duration with an age automatically.
        static readonly Regex compoundAges=new Regex(
            @"(?<![0-9.,])\b[0-9]{1,3}\s*[-‑‐–]\s*to\s+[0-9]{1,3}\s*[-‑‐–]\s*(?:year|month)\s*[-‑‐–]\s*old\s+"+
            @"(?:[\p{L}]{2,18}\s+){0,2}(?:children|child|infants?|preschoolers?|schoolchildren|adults?|youths?|adolescents?|patients?|participants?|pupils?|boys?|girls?|males?|females?|men|women|students?)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static bool AgeCompound(string text) {
            return text.IndexOf("old",StringComparison.OrdinalIgnoreCase)>=0 && compoundAges.IsMatch(text);
        }
        static readonly Regex ageBracket=new Regex(
            @"\b(?:participants?|respondents?|subjects?|patients?|individuals?|people|persons?|volunteers?|students?|pupils?|children|adults?|women|men|boys?|girls?|males?|females?|spouses?|residents?|infants?|adolescents?|youths?)\s*[（(]\s*"+
            @"(?:aged\s+)?(?:[<>≥≤]=?\s*|(?:at least|under|over)\s+|(?:[0-9]{1,2}|1[0-2][0-9])\s*(?:to|[-–—])\s*)(?<age>[0-9]{1,2}|1[0-2][0-9])\s+years?\s*[)）]",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex countedAt=new Regex(
            @"(?i:\b(?:number|count)\s+of)\s+(?<result>[A-Z][A-Z0-9]{1,9})\b[^.?!,;:\r\n]{0,64}?"+
            @"(?i:\bat\s+(?:(?:the|a)\s+)?(?:same|equal|fixed|constant)\s+(?:number|count)\s+of)\s+(?<fixed>[A-Z][A-Z0-9]{1,9})\b",
            RegexOptions.CultureInvariant);
        static readonly Regex countedAs=new Regex(
            @"(?<![A-Za-z0-9])(?<result>[A-Z][A-Z0-9]{1,9})\s*(?:的)?\s*(?:数量|数目|总数|个数|例数)\s*"+
            @"(?:(?:达到|等于|等同于|相当于|变为)|(?:与|和)(?=[^。，！？；\r\n]{1,52}(?:相同|相等|一致)))"+
            @"[^。，！？；\r\n]{0,44}?(?<![A-Za-z0-9])(?<fixed>[A-Z][A-Z0-9]{1,9})\s*(?:的)?\s*(?:数量|数目|总数|个数|例数)",
            RegexOptions.CultureInvariant);
        static readonly Regex zhYear=new Regex(@"(?<![0-9.])(?<age>[0-9]{1,2}|1[0-2][0-9])\s*(?<unit>年|周?岁)");
        static readonly Regex sourceMass=new Regex(
            @"\b(?:weigh(?:s|ed|ing)?|weight (?:was|of|is))\s+(?:about\s+|approximately\s+)?(?<value>\d+(?:\.\d+)?)(?:\s*(?:to|[-–—])\s*\d+(?:\.\d+)?)?\s*(?:tonnes?|tons?|[mk]?g|t|lbs?|kilograms?)\b(?!\s*(?:/|per\b))",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex forceInstead=new Regex(
            @"(?:压力|加压力|作用力|推力|拉力|压强)\s*(?:(?:约为|为|达(?:到了?)?|介于|是|为约|约|[:：=])\s*)?(?<value>\d+(?:\.\d+)?)(?:\s*(?:to|[-–—~～至到])\s*\d+(?:\.\d+)?)?\s*(?:吨|千克|公斤|毫克|克|磅|(?:tons?|tonnes?|[mk]?g|t|lbs?)(?![a-z]))(?!\s*[/每])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // A list of code systems can reuse labels across categories. Count
        // every occurrence, treating only dash and colon styles as equivalent.
        static readonly Regex codeLabel=new Regex(
            @"(?<![A-Za-z0-9])(?<name>[A-Z]{2,10})[-‐‑–](?<ver>\d{1,3})\s*[:：]",RegexOptions.CultureInvariant);
        // Parentheses often qualify which part of a specimen was measured.
        // A dropped aside can change an experiment even if the sentence reads
        // fluently. Prompt for the aside and warn when its value disappears.
        static readonly Regex asideValue=new Regex(
            @"\([^()\r\n]{0,66}?(?<![A-Za-z0-9.])(?<value>\d{1,9}(?:\.\d{1,6})?)\s*"+
            @"(?:[nμµmk]?m|[μµnmk]?g|[μµm]?L|[mk]?eV|[mk]?V|[kMG]?Hz)(?![A-Za-z0-9])[^()\r\n]{0,80}\)",
            RegexOptions.CultureInvariant);
        static readonly Regex literalNumber=new Regex(@"[0-9]+(?:\.[0-9]+)?");
        // Brief fragments beside a formula can lose their subject. Keep the
        // distinction between a wave property, a stage, and a statistic.
        static readonly Regex fieldPhase=new Regex(
            @"\bphase(?:s)?(?:\s+(?:angle|factor|difference|shift|averaging|modulation)\b|[ -]coherent\b)|"+
            @"\b(?:dipoles?|oscillations?|waveguides?|wavefronts?|interferometers?|amplitudes?)\b[^;!?\r\n]{0,56}\bphases?\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex fieldMode=new Regex(
            @"\b(?:modal\s+(?:amplitude|power|field|phase|expansion)s?|(?:optical|waveguide|propagation|vibration|guided)\s+modes?)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex fiberCore=new Regex(
            @"\b(?:core|cladding)[- ]fib(?:er|re)s?\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex partOfTotal=new Regex(
            @"(?<![\d.])(?<part>[1-9][0-9]{0,6})\s+out\s+of\s+(?<total>[1-9][0-9]{0,6})(?![\d.]|\s*%)",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        // A page or column can end just before the label of the
        // first group. The numbers in the next clause belong to it alone.
        static readonly Regex comparisonTail=new Regex(
            @"\A(?:(?:the )?(?:training|test|validation|control|intervention) (?:set|group|cohort), and [0-9]|"+
            @"(?:presented|appeared|classified) as [^.;,!?\r\n]{2,96}, and [0-9]+(?:\.[0-9]+)?% when )");
        static readonly Regex panelTail=new Regex(
            @"\A(?:with|than|in|among|of|for) [^.;!?\r\n]{1,68}\(Panel [A-Z], (?:Table|Fig(?:ure)?\.?) [0-9]{1,4}\)\.");
        static readonly Regex fractionRate=new Regex(
            @"\b[0-9]{1,9}/[0-9]{1,9}[, ]{1,2}\(?[0-9]{1,3}(?:\.[0-9]{1,5})?%");
        static readonly Regex timeContinuation=new Regex(
            @"\A(?:at|in|after|over|within|during)\s+(?:(?:a|an|the)\s+)?\d{1,4}[- ](?:day|week|month|year|hour)s?\b"+
            @"[^.;!?\r\n]{0,48}?\b(?:and|versus|vs\.?|to|or)\s+\d{1,3}(?:\.\d+)?\s*%",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        static readonly Regex numberSeries=new Regex(
            @"(?<![0-9.])\d{1,6}(?:,\s+\d{1,6}){2,10},?\s+(?:and|or)\s+\d{1,6}(?![0-9.])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex relativeSign=new Regex(
            @"\b(?:(?:opposite|different|same)\s+signs?|signs?\s+(?:are|is)\s+(?:the\s+)?(?:opposite|different|same))\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex yearlyCount=new Regex(
            @"\bannual\s+(?:number|count)s?\s+of\s+[^,;:!?.\r\n]{0,65}?\b(?:cases|people|deaths|births|events|patients|visits|admissions|observations)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static IEnumerable<string> CodeLabels(string text) {
            foreach(Match m in codeLabel.Matches(text))
                yield return m.Groups["name"].Value+"-"+m.Groups["ver"].Value;
        }
        // Preserve the relationship between a measurement and its subject.
        // Add a hint only when a matching construction is present.
        static readonly Regex continuedList=new Regex(
            @"\A(?:for|in|among|from|to|by)\s+[^.;!?\r\n]{4,156}\s+(?:and|or)\s+(?:from|in|by|to|for)\s+",RegexOptions.CultureInvariant);
        // Avoid applying medical terminology to readings from a detector,
        // or electrical terminology to a set of cognitive tests.
        static readonly Regex quantumResult=new Regex(@"\b(?:photons?|POVMs?|qubits?|quantum|wavefunctions?|spin states?)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex testSet=new Regex(@"\b(?:(?:neuropsychological|cognitive|neurocognitive|psychometric|diagnostic test|memory test) batter(?:y|ies)|batter(?:y|ies) (?:of (?:\w+ ){0,2}(?:tests|assessments)|for (?:the )?assessment of (?:cognitive|neuro\w+|memory|language|attention)))\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // In "X and Y-based methods", a short abbreviation is easily
        // swallowed by the longer modifier. Keep both parts observable.
        static readonly Regex linkedTerm=new Regex(
            @"\b(?<code>[A-Z]{3,8})\s+(?:and|or)\s+[a-zA-Z]{2,24}[-‐‑][a-zA-Z]{2,24}\b",
            RegexOptions.CultureInvariant);
        static readonly Regex digitCode=new Regex(@"\b[1-9]\d?[-‐‑]digit\s+[A-Z]{2,8}\b");
        static readonly Regex shortCode=new Regex(@"\A(?<code>[A-Z]{2,6})(?:[ \t]+[a-z]{3,24}){1,2}\z");
        // A department or specialty acronym attached to a role can
        // have unrelated expansions. Prefer its spelling if this passage
        // does not supply a definition.
        static readonly Regex roleCode=new Regex(
            @"\b(?!(?:THE|ALL|AND|FOR|NEW|OUR|NOT|ANY)\b)(?<name>[A-Z]{3,7})\s+(?:professionals?|psychologists?|therapists?|practitioners?|physicians?|nurses?|clinicians?|specialists?|supervisors?|employees?|researchers?|staff|providers?|settings?|services?)\b");
        static IEnumerable<string> RoleLabels(string text) {
            foreach(Match m in roleCode.Matches(text)) {
                string shortName=m.Groups["name"].Value;
                if(!text.Contains("("+shortName+")") && !text.Contains(shortName+" ("))yield return shortName;
            }
        }
        static readonly Regex unfinishedQualifier=new Regex(
            @"\b(?:especially|particularly|even|only) (?:when|if|where)\b[^.!?;\r\n]{2,96} (?:are|is|were|was|have|has|had|may|can|the|a|an)\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex skillRating=new Regex(
            @"\A(?:Okay|OK|okay) (?:[a-zA-Z-]{2,20} ){0,3}(?:skills?|abilities|ability|proficiency|performance|knowledge)\b");
        static readonly Regex scoreAcronym=new Regex(
            @"\b(?:[A-Z]{2,7} (?:scores?|subscales?|education|literacy|subdimensions?)|(?:mean|total|average|composite|overall) [A-Z]{2,7})\b");
        static readonly Regex loggedMeasure=new Regex(
            @"\blogged (?:average|mean|median|annual|monthly|weekly|income|wages?|salary|sales|revenue|prices?|earnings|employment|population|costs?)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex symbolSize=new Regex(
            @"\b(?:a |the )?(?:small|large|smaller|larger) [A-Z]\b(?!\s+(?:letter|character|font))");
        static readonly Regex magneticMedium=new Regex(
            @"\b(?:magneti[cz]\w*|magnetic|electromagnetic|ferromagnet\w*|magnetostatic|soft[- ]ferromagnetic|SFM|flux density|superconduct\w*)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static bool MagneticProperty(string text) {
            return text.IndexOf("permea",StringComparison.OrdinalIgnoreCase)>=0 &&
                Regex.IsMatch(text,@"(?i)\bpermea(?:- )?bi(?:- )?l(?:- )?i(?:- )?t(?:y|ies)\b") &&
                magneticMedium.IsMatch(text) &&
                !Regex.IsMatch(text,@"(?i)\b(?:membranes?|soil|perfusion|vessels?|vascular|porous|porosity|water|hydraulic|capillary)\b");
        }
        static readonly Regex elementFamily=new Regex(
            @"\b(?:N[ée]d[ée]lec|finite)\s+elements?\s+of\s+the\s+(?:first|second)\s+kind\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex fieldCloak=new Regex(
            @"\b(?:magnetic|electromagnetic|optical|acoustic|magnetostatic|thermal|metamaterials?|permeability|field|waves?|superconduct\w*)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex resultSince=new Regex(
            @"(?:[0-9][0-9.,]*\s*[%％]|stable|steady|increased|declined|decreased|risen|fallen)\s+since\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex bothNegated=new Regex(
            @"\bneither\b[^.;!?\r\n]{1,140}\bnor\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static bool NeitherNor(string text) {
            return text.IndexOf("neither",StringComparison.OrdinalIgnoreCase)>=0 && bothNegated.IsMatch(text);
        }
        static readonly Regex namedProcess=new Regex(
            @"\b[a-z]{4,} \((?<abbr>[A-Z]{2,9})\) (?:via|through|with|using|by) (?:a |an |the )?[a-z]{3,}\z");
        internal static string ConditionHint(string text) {
            string note="";
            if(text.IndexOf('(')>=0 && namedProcess.IsMatch(text))
                note+=" Keep the process name and its parenthesized abbreviation. The following description of the method is incomplete. Translate the process first.";
            if(NeitherNor(text))
                note+=" In each neither ... nor ... pair, explicitly negate both alternatives, including in short labels. Keep the negative sense of the whole phrase.";
            if(text.Length>24 && Char.IsLower(text[0]) && continuedList.IsMatch(text))
                note+=" The opening fragment continues the preceding clause. Keep its prepositions and each item with its own source or group.";
            if(AgeCompound(text))
                note+=" Translate each hyphenated age range in full. Use 至 between the ages, then 岁 for years or 个月大 for months.";
            if(text.IndexOf("year",StringComparison.OrdinalIgnoreCase)>=0 && ageBracket.IsMatch(text))
                note+=" The number of years in the age criterion for people is an age (岁), not a duration.";
            if(text.IndexOf("of",StringComparison.OrdinalIgnoreCase)>=0 && countedAt.IsMatch(text))
                note+=" When comparing counts at a fixed count of another quantity, hold the latter constant. Do not equate the quantities.";
            if(text.IndexOf('(')>=0 && asideValue.IsMatch(text))
                note+=" Translate parenthetical measurements in full. Keep each value and unit with the item it describes.";
            if(text.IndexOf("out",StringComparison.OrdinalIgnoreCase)>=0 && partOfTotal.IsMatch(text))
                note+=" A count out of a total must retain both numbers as digits, including the denominator.";
            if(text.IndexOf('%')>=0 && timeContinuation.IsMatch(text))
                note+=" The initial time window qualifies a preceding value. Leave that value implicit. Do not copy a later percentage into that window.";
            if(text.Length>18 && Char.IsLower(text[0])) {
                if(comparisonTail.IsMatch(text))
                    note+=" The opening fragment finishes a previous comparison. Keep its value implicit. The numbers after the comma apply to the following condition only. Never repeat them for both groups.";
                if(panelTail.IsMatch(text))
                    note+=" Retain the leading sentence fragment with its own panel letter and reference number. Start the next sentence separately.";
            }
            if(text.IndexOf('/')>=0 && text.IndexOf('%')>=0 && fractionRate.IsMatch(text))
                note+=" Keep each count/total and its original percentage together. Copy digits, denominators and decimal places exactly, without recalculation.";
            if(text.IndexOf("outcome",StringComparison.OrdinalIgnoreCase)>=0 && quantumResult.IsMatch(text))
                note+=" For physical measurements, translate outcome as 结果. Use 结局 only for health outcomes.";
            if(text.IndexOf("batter",StringComparison.OrdinalIgnoreCase)>=0 && testSet.IsMatch(text))
                note+=" A battery of tests means a set of tests (成套测验). Keep electrical uses distinct.";
            if(text.IndexOf("photon",StringComparison.OrdinalIgnoreCase)>=0 &&
               Regex.IsMatch(text,@"(?i)\b(?:two|three|four|multi)[-‐‑]photon (?:input |output |entangled )?states?\b"))
                note+=" In a compound photon-state term, a number modifying photon counts the photons within each state.";
            if(text.IndexOf("phase",StringComparison.OrdinalIgnoreCase)>=0 &&
               Regex.IsMatch(text,@"(?i)\bphase susceptibil(?:ity|ities)\b") &&
               Regex.IsMatch(text,@"(?i)\b(?:diurnal|cycle|amplitude|timing|harmonic|sinusoid\w*)\b"))
                note+=" For the timing of a cycle, phase susceptibility refers to sensitivity to its phase (相位敏感性), not its state of matter.";
            if(text.IndexOf("phase",StringComparison.OrdinalIgnoreCase)>=0 && fieldPhase.IsMatch(text))
                note+=" For waves and oscillations, phase means 相位. Preserve other senses where applicable.";
            if(text.IndexOf("mod",StringComparison.OrdinalIgnoreCase)>=0 && fieldMode.IsMatch(text))
                note+=" A mode of a wave or vibration is a 模式 or 模态, distinct from the statistical mode.";
            if(text.IndexOf("fib",StringComparison.OrdinalIgnoreCase)>=0 && fiberCore.IsMatch(text))
                note+=" Retain the fiber and its core or cladding, including a description starting after a hyphen.";
            if(text.IndexOf(',')>=0 && numberSeries.IsMatch(text))
                note+=" Retain every item of each numeric list and the correspondences between lists.";
            if(text.IndexOf("sign",StringComparison.OrdinalIgnoreCase)>=0 && relativeSign.IsMatch(text))
                note+=" When only the relation between signs is given, preserve the relation without assigning positive or negative values.";
            if(text.IndexOf("annual",StringComparison.OrdinalIgnoreCase)>=0 && yearlyCount.IsMatch(text))
                note+=" An annual number is a count per year (每年的数量). Keep it distinct from a duration or person-years.";
            if(text.IndexOf(':')>=0 && CodeLabels(text).Skip(2).Any())
                note+=" Retain every code list with its own category, including repeated labels, code versions, values and exclusions.";
            if(text.EndsWith("since",StringComparison.OrdinalIgnoreCase) && resultSince.IsMatch(text))
                note+=" The starting date follows. Keep the trend and all numerical values, even before the date.";
            if(MagneticProperty(text))
                note+=" For magnetic media use 磁导率 for permeability. Keep the relative and absolute values distinct.";
            if(text.IndexOf("kind",StringComparison.OrdinalIgnoreCase)>=0 && elementFamily.IsMatch(text))
                note+=" Keep the element family (第一类 or 第二类) distinct from its polynomial degree. Retain all citation numbers.";
            if(text.IndexOf("cloak",StringComparison.OrdinalIgnoreCase)>=0 && fieldCloak.IsMatch(text))
                note+=" In wave or field physics use 隐身 for cloaking. Distinguish shielding (屏蔽).";
            if(text.Length<=56 && shortCode.IsMatch(text))
                note+=" Keep the initial code verbatim. Do not infer a name from it.";
            if(text.Length<=48 && text.StartsWith("vs. ",StringComparison.OrdinalIgnoreCase))
                note+=" This label compares groups. Use neutral comparative language, preserving the group name.";
            if(text.IndexOf("digit",StringComparison.Ordinal)>=0 && digitCode.IsMatch(text))
                note+=" Keep the classification code and digit count with the coded category, even when it modifies a vector or a measure.";
            if(skillRating.IsMatch(text))
                note+=" Okay is a skill or performance rating (一般 or 尚可). Keep it distinct from good.";
            if(unfinishedQualifier.IsMatch(text))
                note+=" Translate the entire main statement first. Keep the unfinished condition after it without completing it. Preserve access to a service if mentioned.";
            if(RoleLabels(text).Any())
                note+=" Keep undefined acronyms for professional roles or services as written. Do not infer an organization or specialty.";
            if((text.Contains("small") || text.Contains("large")) && symbolSize.IsMatch(text) &&
               !Regex.IsMatch(text,@"(?i)\b(?:letter|character|font|case|alphabet)\b"))
                note+=" If a letter denotes a variable, small or large describes its value. Retain its case.";
            if(scoreAcronym.IsMatch(text))
                note+=" Preserve acronyms in scores, scales and education labels. Do not guess an expansion from a different field.";
            if(text.IndexOf("logged",StringComparison.OrdinalIgnoreCase)>=0 && loggedMeasure.IsMatch(text))
                note+=" For statistical transformations, logged measures are on a logarithmic scale (取对数). Distinguish recording a measurement.";
            if(linkedTerm.IsMatch(text))
                note+=" Preserve abbreviations next to compound modifiers verbatim. Keep both sides of each conjunction.";
            if(text.IndexOf("weigh",StringComparison.OrdinalIgnoreCase)>=0 && sourceMass.IsMatch(text))
                note+=" A stated mass is how much the object weighs, not its load capacity or pressure.";
            return note;
        }
        // Flag an unexpected run of letters in a third script. Respect
        // multilingual sources, including explicit language examples.
        static readonly Regex thirdScript=new Regex(
            @"[\u0400-\u052F]{3,}|[\u0620-\u065F]{3,}|[\u0900-\u0D7F]{2,}|[\u0E00-\u0EFF]{3,}|[\u1000-\u109F]{3,}");
        static readonly Regex languageExample=new Regex(
            @"\b(?:Cyrillic|Russian|Slavic|Ukrainian|Arabic|Persian|Hindi|Tamil|Thai|Lao|Burmese|Malayalam|Gujarati|Bengali|Sanskrit|Kannada|Telugu|Marathi|Devanagari|Punjabi|Gurmukhi|Nepali|Oriya|Odia)\b|[\u0400-\u052F\u0600-\u06FF\u0900-\u0EFF\u1000-\u109F]",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // Two measurements may share the same unit, as in "10 (15) mV".
        // An unchanged number elsewhere must not hide a dropped condition.
        // This is a local review signal only, never an automatic rewrite.
        static readonly Regex pairedMeasure=new Regex(
            @"(?<![A-Za-z0-9.])(?<main>\d{1,9}(?:\.\d{1,6})?)\s*[（(]\s*(?<alt>\d{1,9}(?:\.\d{1,6})?)\s*[）)]\s*[-‐‑–−]?\s*"+
            @"(?<unit>dB|[nμµmk]?m|[μµnmk]?g|[μµm]?L|[mk]?eV|[mk]?V|[kMG]?Hz)(?![A-Za-z0-9])",
            RegexOptions.CultureInvariant);
        static string PairKey(Match m) {
            return m.Groups["main"].Value+"|"+m.Groups["alt"].Value+"|"+m.Groups["unit"].Value.Replace('µ','μ');
        }
        static bool ChangedPair(string source,string answer) {
            var pairs=pairedMeasure.Matches(source);
            if(pairs.Count==0)return false;
            var target=pairedMeasure.Matches(answer);
            if(pairs.Count==target.Count) {
                var a=pairs.Cast<Match>().Select(PairKey).OrderBy(x=>x,StringComparer.Ordinal);
                var b=target.Cast<Match>().Select(PairKey).OrderBy(x=>x,StringComparer.Ordinal);
                return !a.SequenceEqual(b);
            }
            // The translation can expand a unit or spell the two readings
            // out separately. Still require all the measured values.
            var values=new HashSet<string>();
            foreach(Match p in pairs) {
                values.Add(p.Groups["main"].Value);
                values.Add(p.Groups["alt"].Value);
            }
            var remaining=literalNumber.Matches(answer).Cast<Match>().ToLookup(x=>x.Value);
            foreach(var g in literalNumber.Matches(source).Cast<Match>().GroupBy(x=>x.Value))
                if(values.Contains(g.Key) && g.Count()>remaining[g.Key].Count())return true;
            return false;
        }
        // Advisory only. Missing terms and unusually short questions
        // should not cause a second paid request or change the answer.
        static readonly Regex namedModel=new Regex(
            @"\b(?i:construct(?:s|ed|ing)?|build(?:s|ing)?|built|fit(?:s|ting|ted)?|train(?:s|ed|ing)?|appl(?:y|ies|ied|ying)) (?:a|an|the) ([A-Z]{3,7})(?![A-Za-z0-9_-])",
            RegexOptions.CultureInvariant);
        static readonly Regex questionOpening=new Regex(
            @"\A\s*[‘“""']?(?:What|When|Where|Which|Who|Why|How|Do|Does|Did|Are|Is|Can|Would|Could|Have|Has|Will)\b",
            RegexOptions.CultureInvariant);

        static string MissingContext(string text,string output) {
            if(text.Length<48 || !Regex.IsMatch(output,@"[\u3400-\u9fff]")) return null;
            if((long)output.Trim().Length*5<text.Length && questionOpening.IsMatch(text) &&
                !Regex.IsMatch(output,@"[?？]") && Regex.Matches(text,@"[A-Za-z]+").Cast<Match>().Skip(6).Any())
                return "问题的译文偏短，请核对是否漏掉了提问内容";
            foreach(Match m in namedModel.Matches(text)) {
                string name=m.Groups[1].Value;
                if(output.IndexOf(name,StringComparison.OrdinalIgnoreCase)<0)
                    return "请核对模型或方法的缩写是否漏译  ·  "+name;
            }
            return null;
        }

        internal static string ContextReview(string text,string output) {
            if(String.IsNullOrEmpty(text) || String.IsNullOrEmpty(output))return null;
            if(text.IndexOf('(')>=0) {
                if(ChangedPair(text,output))return "请核对括号内外成对的测量值和单位，译文可能遗漏或混用了条件";
                var process=namedProcess.Match(text);
                if(process.Success && output.IndexOf(process.Groups["abbr"].Value,StringComparison.OrdinalIgnoreCase)<0)
                    return "请核对方法名称和括号内的缩写是否漏译";
            }
            if(thirdScript.IsMatch(output) && !languageExample.IsMatch(text) &&
               Regex.IsMatch(output,@"[\u3400-\u9fff]") && Regex.IsMatch(text,@"[a-zA-Z]{2,}"))
                return "译文中出现原文没有的其他语种字符，请核对";
            if((output.Contains("小写") || output.Contains("大写")) && symbolSize.IsMatch(text) &&
               !Regex.IsMatch(text,@"(?i)\b(?:letter|character|font|case|alphabet)\b"))
                return "请核对变量的数值大小是否被误译成字母的大小写";
            if((output.Contains("渗透") || output.Contains("通透率")) && !output.Contains("磁导率") && MagneticProperty(text))
                return "请核对磁导率与渗透率的区别";
            if(text.IndexOf("cloaking",StringComparison.OrdinalIgnoreCase)>=0 && fieldCloak.IsMatch(text) &&
                output.Contains("屏蔽") && !Regex.IsMatch(output,@"(?i)隐形|隐身|斗篷|cloak"))
                return "请核对隐身与屏蔽的区别";
            if(text.Length<=56 && shortCode.IsMatch(text)) {
                string shortName=shortCode.Match(text).Groups["code"].Value;
                if(output.IndexOf(shortName,StringComparison.OrdinalIgnoreCase)<0)
                    return "请核对标签开头的缩写 "+shortName;
            }
            foreach(string role in RoleLabels(text))
                if(output.IndexOf(role,StringComparison.OrdinalIgnoreCase)<0)
                    return "请核对机构或服务领域的缩写 "+role;
            foreach(Match m in linkedTerm.Matches(text)) {
                var name=m.Groups["code"].Value;
                if(output.IndexOf(name,StringComparison.OrdinalIgnoreCase)<0)
                    return "请核对并列的术语，译文可能缺少缩写 "+name;
            }
            if(text.IndexOf(':')>=0 && CodeLabels(text).Skip(2).Any() &&
               !CodeLabels(text).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(CodeLabels(output).OrderBy(x=>x,StringComparer.Ordinal)))
                return "请核对各类别的编码及重复项，译文中的编码标签与原文数量不一致";
            if(text.IndexOf('(')>=0 && asideValue.IsMatch(text)) {
                var nums=new HashSet<string>(literalNumber.Matches(output).Cast<Match>().Select(m=>m.Value));
                foreach(Match m in asideValue.Matches(text))
                    if(!nums.Contains(m.Groups["value"].Value))
                        return "请核对括号中的测量值和单位，译文可能省略了条件";
            }
            if(text.IndexOf("out",StringComparison.OrdinalIgnoreCase)>=0 && partOfTotal.IsMatch(text)) {
                var numbers=new HashSet<string>(literalNumber.Matches(output).Cast<Match>().Select(m=>m.Value));
                foreach(Match m in partOfTotal.Matches(text))
                    if(!numbers.Contains(m.Groups["part"].Value) || !numbers.Contains(m.Groups["total"].Value))
                        return "请核对所占数量和总数，译文中可能缺少其中一项";
            }
            if(text.IndexOf('%')>=0 && timeContinuation.IsMatch(text) &&
                rateValue.Matches(output).Count>rateValue.Matches(text).Count)
                return "请核对各时间段的百分比，续句中可能多出一个数值";
            if((text.Contains("þ") || text.Contains("Þ")) &&
               Regex.IsMatch(text,@"[A-Za-z0-9][þÞ][A-Za-z0-9]"))
                return "原文疑似含无法正确提取的数学符号，请对照原始公式";
            if(output.Contains("众数") && fieldMode.IsMatch(text))
                return "请核对物理模式或模态是否误译为统计学的众数";
            if(output.Contains("阶段") && fieldPhase.IsMatch(text) &&
               !output.Contains("相位") && !output.Contains("位相"))
                return "请核对相位与阶段";
            if(text.IndexOf("fib",StringComparison.OrdinalIgnoreCase)>=0 && fiberCore.IsMatch(text) &&
               !output.Contains("纤") && !output.Contains("纖") && output.IndexOf("fib",StringComparison.OrdinalIgnoreCase)<0)
                return "请核对纤芯或包层所指的光纤";
            if(output.Contains("正") && output.Contains("负") &&
               text.IndexOf("sign",StringComparison.OrdinalIgnoreCase)>=0 && relativeSign.IsMatch(text) &&
               !Regex.IsMatch(text,@"(?i)\b(?:positive|negative)\b|[<>±+]") &&
               Regex.IsMatch(output,@"[为是呈]正[^。；！？]{0,64}[为是呈]负|[为是呈]负[^。；！？]{0,64}[为是呈]正"))
                return "请核对正负号的归属，原文可能只说明了两者的相对关系";
            if(output.Contains("年数") && text.IndexOf("annual",StringComparison.OrdinalIgnoreCase)>=0 &&
               yearlyCount.IsMatch(text) && Regex.IsMatch(output,@"(?:病例|患者|病人|死亡|入院|住院|事件|出生|就诊|观察)年数"))
                return "请核对每年的数量与累计年数";
            if(output.IndexOf("old",StringComparison.OrdinalIgnoreCase)>=0 && AgeCompound(text) &&
               Regex.IsMatch(output,@"(?i)[0-9]\s*[-‑‐–]\s*(?:year|month)\s*[-‑‐–]\s*old(?![a-z])"))
                return "请核对英文年龄范围是否完整译出";
            if(output.IndexOf('年')>=0 && text.IndexOf("year",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(Match age in ageBracket.Matches(text)) {
                    string number=age.Groups["age"].Value;
                    bool duration=false,ageUnit=false;
                    foreach(Match m in zhYear.Matches(output)) {
                        if(m.Groups["age"].Value!=number)continue;
                        if(m.Groups["unit"].Value=="年")duration=true;
                        else ageUnit=true;
                    }
                    if(duration && !ageUnit) return "请核对括号中的年龄条件与持续年限";
                }
            }
            if(output.IndexOf('数')>=0 && text.IndexOf("of",StringComparison.OrdinalIgnoreCase)>=0)
                foreach(Match condition in countedAt.Matches(text)) {
                    string target=condition.Groups["result"].Value,fixedName=condition.Groups["fixed"].Value;
                    if(target==fixedName)continue;
                    foreach(Match relation in countedAs.Matches(output))
                        if(relation.Groups["result"].Value==target && relation.Groups["fixed"].Value==fixedName)
                            return "请核对比较条件，固定 "+fixedName+" 的数量时，"+target+" 的数量可能不同";
                }
            if((output.IndexOf('压')>=0 || output.IndexOf('力')>=0) && text.IndexOf("weigh",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(Match a in sourceMass.Matches(text))
                    foreach(Match b in forceInstead.Matches(output))
                        if(a.Groups["value"].Value==b.Groups["value"].Value)
                            return "请核对重量是否误译成了力或压强";
            }
            return MissingContext(text,output);
        }
        internal static string ReviewPassage(string text,string answer) {
            if(String.IsNullOrWhiteSpace(answer) || (text.Length<101 && Heading(text)==answer) ||
                (text==answer && Reference(text))) return null;
            if(!ReadingFormat.EquationTokens(text).SequenceEqual(ReadingFormat.EquationTokens(answer)))
                return "请核对行内公式的编号和顺序";
            string tail=UnexpectedMarkup(text,answer);
            if(tail!=null) return tail;
            string flag=CompareReview(text,answer);
            if(flag!=null) return flag;
            // A few short kana or Hangul runs in the middle of Chinese
            // can be decoder artifacts. Do not rewrite multilingual text.
            if(Regex.IsMatch(answer,@"(?<=[\u3400-\u9fff])[\u3041-\u3096\u30a1-\u30fa\uac00-\ud7a3]{1,4}(?=[\u3400-\u9fff])") &&
               !Regex.IsMatch(text,@"(?i)[\u3040-\u30ff\uac00-\ud7a3]|\b(?:Japanese|Korean|Korea|Japan|Hangul|kana)\b|日语|日文|韩语|韩文"))
                return "译文中可能混入了其他语言的字符，请核对";
            int direction=Language.DirectionFor(0,text);
            if(WrongLanguage(text,answer,direction)) return "译文可能未切换语言，请核对";
            if(LostStatement(text,answer))return "原文中的陈述变成了疑问句，请核对主句是否漏译";
            if(direction==2 && FusedChinese(text,answer)) return "英文译文中有紧贴单词的中文片段，请核对是否漏译";
            if(direction==1) {
                if(answer.Contains("中位数") && !Regex.IsMatch(text,@"(?i)\b(?:medians?|mdn|IQR|P50|50th|quartiles?|percentiles?)\b|中位|中值"))
                    return "译文可能增加了原文没有的中位数，请核对";
                foreach(var pair in LanguagePairs(text))
                    if(!Regex.IsMatch(answer,pair.Value[0]+@".{0,10}"+pair.Value[1]) && !answer.Contains(pair.Key))
                        return "请核对语种及翻译方向  ·  "+pair.Key;
            }
            // An unrelated negative in a later sentence can mask a missing one.
            if(!Regex.IsMatch(text,@"(?i)\b(?:not|without|never|no|neither|may|might)\b|未|没有|可能")) return null;
            var original=Chunks(text,direction).ToArray();
            if(original.Length<2) return null;
            var translated=Chunks(answer,direction==1?2:1).ToArray();
            if(original.Length==translated.Length)
                for(int i=0;i<original.Length;i++) {
                    flag=CompareReview(original[i],translated[i]);
                    if(flag!=null) return flag;
                }
            return null;
        }
        internal static bool Retry(string text,string answer,int direction) {
            return WrongLanguage(text,answer,direction) || Language.Review(text,answer)!=null;
        }
    }
}
