using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using SegmentKey=System.Tuple<QuickGloss.Provider,string,string,int,QuickGloss.TranslationMode,string>;

namespace QuickGloss {
    internal static class ReaderLibraries {
        static readonly Dictionary<string,Assembly> cache=new Dictionary<string,Assembly>();
        internal static void Register() {
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs args) {
                string name=new AssemblyName(args.Name).Name;
                lock(cache) {
                    Assembly lib;
                    if(cache.TryGetValue(name,out lib)) return lib;
                    using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name+".dll")) {
                        if(s==null) return null;
                        using(var input=new BinaryReader(s)) lib=Assembly.Load(input.ReadBytes((int)s.Length));
                        return cache[name]=lib;
                    }
                }
            };
        }
    }

    // One in-memory index per open document. It only contains completed
    // requests. The reader clears it when credentials change or it is paused.
    internal sealed class PassageMemory {
        const int Limit=1024;
        readonly Dictionary<SegmentKey,string> results=new Dictionary<SegmentKey,string>();
        readonly Queue<SegmentKey> order=new Queue<SegmentKey>();
        internal static SegmentKey Key(Options o,string part) {
            return Tuple.Create(o.Service,o.BaseUrl,o.CacheId,o.Direction,o.DefaultMode,(o.TableCell?"cell|":o.ReaderHeading?"heading|":o.ReaderCaption?"caption|":o.ReadingText && !o.Cloud?"body|":"")+part);
        }
        internal string Get(Options o,string part) {return Get(Key(o,part));}
        internal string Get(SegmentKey key) {
            string value;
            return results.TryGetValue(key,out value)?value:null;
        }
        internal void Add(Options o,string part,string value) {Add(Key(o,part),value);}
        internal void Add(SegmentKey key,string value) {
            if(!results.ContainsKey(key)) {
                if(order.Count>=Limit) results.Remove(order.Dequeue());
                order.Enqueue(key);
            }
            results[key]=value;
        }
        internal void Clear() { order.Clear(); results.Clear(); }
    }

    // One displayed row is always one source paragraph, even when several API calls are needed.
    internal sealed partial class Passage : INotifyPropertyChanged {
        public string Number { get; private set; }
        string source;
        bool? research;
        public string Source {
            get {return source;}
            private set {source=value;research=null;review=null;rateNote=formatNote=meaningNote=null;ratePending=reviewPending=Done;}
        }
        // Neighbouring rows inspect overlapping windows of five passages.
        // Cache the signal, not the decision for any particular window.
        internal bool ResearchSignal {
            get {
                if(!research.HasValue) {
                    string text=Source??"";
                    research=TranslationStyle.Research.IsMatch(text.Length<=1400?text:text.Substring(0,1400));
                }
                return research.Value;
            }
        }
        public bool Heading { get; private set; }
        internal bool DisplayMath;
        internal int[] MathRuns;
#if QUICKGLOSS_TEST
        internal bool? TrialMaskMath;
#endif
        internal Passage TranslationCopy(int index) {
            return new Passage(index,Source,Heading){Figure=Figure,DisplayMath=DisplayMath,MathRuns=MathRuns};
        }
        public int Level { get; internal set; }
        public string Byline { get; internal set; }
        public ArticleFigure Figure { get; internal set; }
        public bool Translatable { get { return !String.IsNullOrWhiteSpace(Source); } }
        public string Output { get; private set; }
        public string Display { get { return Output??Source; } }
        // Table contents are opt-in. Captions can still be translated in context.
        internal bool InArticle { get { return Translatable && !HasTable; } }
        bool showOriginal;
        internal Dictionary<string,ArticleFigure> EquationArt;
        public bool HasInlineImages {get {return EquationArt!=null;}}
        internal bool FormulaImage {get {return !Translatable && HasFigure && Figure.InlineEquation;}}
        public bool HasFigure { get { return Figure!=null; } }
        public bool HasTable { get { return Figure!=null && Figure.IsTable; } }
        public bool WebTable {get {return HasTable && Figure.Crop.IsEmpty;}}
        public string TableTitle {
            get {return HasTable?(Figure.Table.Title.Length==0?"表格":(Running?Source:CaptionText).Split('\n')[0]):"";}
        }
        bool tableExpanded;
        public bool TableExpanded {
            get {return tableExpanded;}
            set {tableExpanded=value;}
        }
        public string TableAction {
            get {return Running?Output:(Done || Error!=null?CaptionAction:"翻译表格");}
        }
        public string TableHeader {
            get {return HasTable?(Figure.Table.HeadJoined?"首行已接入前表":Figure.Table.TailJoined?"末行已接续补全":Figure.Table.Continued?"续表文字":"表格文字")+"   ·   "+Figure.Table.Widths.Length+" 列":"";}
        }
        public string CaptionText { get { return Done && !showOriginal?Output:Source; } }
        internal bool ChineseCaption { get { return HasFigure && Language.DirectionFor(0,Source)==2; } }
        public string CaptionAction {
            get {
                if(Running) return "翻译中…";
                if(Error!=null) return "重试";
                if(Done && showOriginal) return "查看译文";
                if(Done) return ChineseCaption?"中文原文":"英文原文";
                return ChineseCaption?"译成英文":"译成中文";
            }
        }
        internal void RestoreOutput(string value) {
            Set(value,true);
            if(!HasTable) return;
            // Loading a stored translation must not silently expand a PDF
            // table or make its translated values the original HTML grid.
            showOriginal=true;
            tableExpanded=WebTable;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
        }
        internal void ToggleCaption() {
            if(!Done) return;
            showOriginal=!showOriginal;
            if(HasTable) tableExpanded=true;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
        }
        public bool Done { get; private set; }
        public bool Running { get; private set; }
        internal string MemoryKey;
        // Only the human-readable engine label is kept in the local favorite.
        internal string TranslatedBy;
        internal bool HadMarks;
        // Restoring a long article must not run a full bilingual audit for
        // every row on the dispatcher. A tip is valid for one answer only.
        string review;
        bool reviewPending;
        string rateNote,formatNote,meaningNote;
        bool ratePending;
        // This property is used by the small retranslation affordance.
        // Keep the full bilingual review lazy until the tooltip opens.
        [System.Web.Script.Serialization.ScriptIgnore]
        public bool NeedsReview {
            get {
                if(ratePending) {
                    rateNote=HasTable || DisplayMath?null:ReadingLanguage.MissingRates(Source,Output);
                    formatNote=HasTable || DisplayMath?null:ReadingLanguage.UnexpectedMarkup(Source,Output);
                    meaningNote=HasTable || DisplayMath?null:ReadingLanguage.ContextReview(Source,Output);
                    ratePending=false;
                }
                return rateNote!=null || formatNote!=null || meaningNote!=null;
            }
        }
        [System.Web.Script.Serialization.ScriptIgnore]
        public string ReviewActionName {
            get {
                if(!NeedsReview) return "本段切档重译";
                if(meaningNote!=null) return meaningNote+"，本段切档重译";
                return (formatNote==null?"百分比":rateNote==null?"译文格式":"百分比和译文格式")+"需核对，本段切档重译";
            }
        }
        public string ReviewTip {
            get {
                if(reviewPending) {
                    review=HasTable?CheckGridTranslation(Source,Output):
                        !InlineMath.Intact(Source,MathRuns,Output)?"请核对行内公式的内容和顺序":
                        DisplayMath && Source==Output?null:ReadingLanguage.ReviewPassage(Source,Output);
                    if(NeedsReview && rateNote!=null) review=rateNote+
                        (review!=null && !review.StartsWith("请核对数字和标记",StringComparison.Ordinal)?"\n"+review:"");
                    if(meaningNote!=null) review=meaningNote+(review==null?"":"\n"+review);
                    reviewPending=false;
                }
                return review;
            }
        }
        [System.Web.Script.Serialization.ScriptIgnore]
        public string RefreshHint {
            get {
                string caption=String.IsNullOrWhiteSpace(TranslatedBy)?"仅本段切档重译":TranslatedBy+"  ·  仅本段切档重译";
                var note=ReviewTip;
                return String.IsNullOrEmpty(note)?caption:caption+"\n"+note;
            }
        }
        public string Error { get; private set; }
        internal System.Windows.Rect Bounds=System.Windows.Rect.Empty;
        internal System.Windows.Rect Continuation=System.Windows.Rect.Empty;
        public event PropertyChangedEventHandler PropertyChanged;

        internal Passage(int index,string text,bool heading=false) {
            Number=index.ToString("00");
            Source=text;
            Heading=heading;
        }
        internal void Set(string result=null,bool done=false,string error=null) {
            ReconcileMarks(result,done);
            showOriginal=false;
            Output=result;
            Done=done;
            if(done && HasTable) tableExpanded=true;
            review=null;
            rateNote=formatNote=meaningNote=null;ratePending=reviewPending=done;
            Running=result!=null && !done;
            Error=error;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
        }
        internal static IEnumerable<string> Parts(string text) {
            int start=0;
            while(text.Length-start>TextRules.Limit) {
                int end=start+TextRules.Limit;
                int cut=end;
                for(;cut>start+TextRules.Limit/2;cut--) {
                    char ch=text[cut-1];
                    if("。！？\n".IndexOf(ch)>=0 || (".!?".IndexOf(ch)>=0 && Char.IsWhiteSpace(text[cut]))) break;
                }
                if(cut<=start+TextRules.Limit/2) {
                    for(cut=end;cut>start+TextRules.Limit/2;cut--)
                        if(Char.IsWhiteSpace(text[cut-1]) || "，；、".IndexOf(text[cut-1])>=0) break;
                    if(cut<=start+TextRules.Limit/2) cut=end;
                }
                if(Char.IsHighSurrogate(text[cut-1])) cut--;
                string part=text.Substring(start,cut-start).Trim();
                if(part.Length>0) yield return part;
                start=cut;
            }
            string last=text.Substring(start).Trim();
            if(last.Length>0) yield return last;
        }
        // Only pass through entire non-prose rows. In particular, never strip
        // numbers or citations from text that the translator needs to see.
        static readonly Regex Verbatim=new Regex(
            @"\A(?:[+\-−]?[0-9][0-9.,%+\-−–/ :]*|https?://[\x21-\x7e]+|(?:doi:\s*)?10\.[0-9]{4,9}/[\x21-\x7e]+)\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        // Local table labels are short noun phrases. Sending isolated symbols,
        // coefficient indices or significance markers to an LLM invites invented prose.
        static readonly Dictionary<string,string> tableTerms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"sample","样本"},{"sample size","样本量"},{"group","组别"},{"groups","组别"},{"age","年龄"},{"age (years)","年龄（岁）"},
            {"age groups","年龄组"},{"study","研究"},{"studies","研究"},{"study design","研究设计"},{"design","设计"},
            {"year","年份"},{"author","作者"},{"first author","第一作者"},{"references","参考文献"},{"reference","参考文献"},
            {"research type","研究类型"},{"review type","综述类型"},{"outcome","结局指标"},{"outcomes","结局指标"},
            {"dependent variable","因变量"},{"independent variable","自变量"},{"explanatory variable","解释变量"},
            {"control variables","控制变量"},{"fixed effects","固定效应"},{"random effects","随机效应"},
            {"linear","线性"},{"binomial","二项式"},{"trinomial","三项式"},{"observations","观测数"},
            {"coefficient","系数"},{"intercept","截距"},{"standard error","标准误"},{"standard deviation","标准差"},
            {"minimum","最小值"},{"maximum","最大值"},{"mean","均值"},{"median","中位数"},{"range","范围"},
            {"confidence interval","置信区间"},{"95% CI","95% 置信区间"},{"odds ratio","比值比"},{"risk ratio","相对风险"},{"hazard ratio","风险比"},
            {"p value","P 值"},{"p-value","P 值"},{"total","合计"},{"subgroup","亚组"},{"experimental group","实验组"},
            {"control group","对照组"},{"treatment group","治疗组"},{"intervention","干预措施"},{"interventions","干预措施"},
            {"number of studies","研究数量"},{"follow-up","随访"},{"region","地区"},{"country","国家"},{"location","地点"},
            {"female","女性"},{"male","男性"},{"men","男性"},{"women","女性"},
            {"sex","性别"},{"gender","性别"},{"setting","设置"},{"settings","设置"},
            {"less skewed","偏斜程度较低"},{"more skewed","偏斜程度较高"},{"most skewed","偏斜程度最高"},{"unknown","未知"},
            {"hyperparameter","超参数"},{"hyperparameters","超参数"},{"histopathology","组织病理学"},{"radiology","放射学"},
            {"dermatology","皮肤病学"},{"pretraining dataset","预训练数据集"},{"optimizer","优化器"},{"learning rate","学习率"},
            {"init. learning rate","初始学习率"},{"training steps","训练步数"},{"weight decay","权重衰减"},{"batch size","批大小"},
            {"output resolution","输出分辨率"},{"validation","验证"},{"test set","测试集"},{"training set","训练集"},
            {"labeled data","有标签数据"},{"unlabeled data","无标签数据"},{"learning schedule","学习率调度"},{"ResNet depth","ResNet 深度"},
            {"ResNet width","ResNet 宽度"},{"channel multipliers","通道数倍数"},{"attention resolutions","注意力层分辨率"},{"biome","生物群系"},{"biomes","生物群系"},{"mangroves","红树林"},{"tundra","苔原"},
            {"taiga","北方针叶林"},{"boreal forests and taiga","北方森林与泰加林"},{"montane grasslands and shrublands","山地草原与灌丛"},
            {"temperate coniferous forests","温带针叶林"},{"temperate broadleaf and mixed forests","温带阔叶林与混交林"},
            {"temperate grasslands, savannas and shrublands","温带草原、稀树草原与灌丛"},{"deserts and xeric shrublands","荒漠与旱生灌丛"},
            {"mediterranean forests, woodlands and scrub","地中海型森林、疏林与灌丛"},{"flooded grasslands and savannas","泛滥草原与稀树草原"},
            {"tropical and subtropical coniferous forests","热带与亚热带针叶林"},
            {"tropical and subtropical grasslands, savannas and shrublands","热带与亚热带草原、稀树草原与灌丛"},
            {"tropical and subtropical moist broadleaf forests","热带与亚热带湿润阔叶林"},
            {"tropical and subtropical dry broadleaf forests","热带与亚热带干旱阔叶林"},
            {"parameter","参数"},{"variable","变量"},{"variables","变量"},{"unit","单位"},{"units","单位"},
            {"method","方法"},{"methods","方法"},{"purpose","目的"},{"description","说明"},{"definition","定义"},
            {"data source","数据来源"},{"dataset","数据集"},{"category","类别"},{"model","模型"},{"period","时期"},
            {"line length","线路长度"},{"length of line in operation","运营线路长度"},{"operating mileage","运营里程"},
            {"saltmarsh","盐沼"},{"salt marsh","盐沼"},{"salt pan","盐滩"},{"salt pans","盐滩"},
            {"saline/brackish wetland","咸水或半咸水湿地"},{"wetland","湿地"},{"brackish water","半咸水"},
            {"freshwater","淡水"},{"river delta","河口三角洲"},{"rice paddies","稻田"},{"coastal wetland","滨海湿地"},
            {"bikesharing","共享单车"},{"bike-sharing","共享单车"},{"extreme weather","极端天气"},{"population density","人口密度"},
            {"phenomena of interest","关注的现象"},{"evaluation of outcomes","结局评估"},{"key findings","主要发现"},
            {"vulnerable groups","弱势群体"},{"vulnerable groups of individuals","弱势人群"},
            {"class name","类别名称"},{"class","类别"},{"global","全球"},{"global extents","全球范围"},
            {"global class area","该类别全球面积"},{"continental area","各洲面积"},{"area","面积"},{"total area","总面积"},
            {"land","陆地"},{"wetlands","湿地"},{"total wetlands","湿地合计"},{"total land","陆地合计"},
            {"total population","总人口"},{"population","人口"},{"all wetlands","全部湿地"},
            {"patients","患者"},{"participants","参与者"},{"wetland-to-land ratio","湿地与陆地面积之比"},
            {"percentage","百分比"},{"percent","百分比"},{"frequency","频数"},{"number","数量"},
            {"africa","非洲"},{"asia","亚洲"},{"europe","欧洲"},{"oceania","大洋洲"},{"north america","北美洲"},
            {"south america","南美洲"},{"central america","中美洲"},{"middle east","中东"},
            {"north and central america","北美洲和中美洲"},{"europe and middle east","欧洲和中东"},
            {"strategy","策略"},{"framework","框架"},{"criteria","标准"},{"index","指数"},{"analysis","分析"},
            {"as defined in the text","定义见正文"},{"as used in the review","本综述采用"}
        };
        static string CheckGridTranslation(string source,string result) {
            var originals=source.Split('\t','\n');
            var outputs=(result??"").Split('\t','\n');
            if(originals.Length!=outputs.Length) return "请对照原表核对列位置";
            for(int i=0;i<originals.Length;i++) {
                var s=originals[i].Trim();
                if(s.Length<14 || !Regex.IsMatch(s,@"[a-z]{3,}\s+[A-Za-z]{3,}")) continue;
                if(outputs[i].Trim().EndsWith(s,StringComparison.Ordinal))
                    return "部分文字保留了原文，可切回原表核对";
            }
            return null;
        }
        // Table totals, acronyms and unit-bearing headings often have a
        // local shortcut. Match user entries first, including inflected words.
        // Resolve each distinct label off the dispatcher, even in cloud mode.
        static Dictionary<string,string> PersonalCells(string[] parts,Options options,CancellationToken token) {
            var selected=new Dictionary<string,string>(StringComparer.Ordinal);
            if(options.Local.Disabled.Contains("user")) return selected;
            try {if(!Lexicon.HasEntries()) return selected;} catch(Problem) {return selected;}
            const string suffix=@"(?:\s*[:：]|\s*[,，]?\s*[%％‰]|\s*[\(（]\s*(?:10[⁰¹²³⁴⁵⁶⁷⁸⁹−⁻]+\s*)?(?:[%％‰]|[kcmµμn]?m[²³]?|[kµμn]?g|[mµμ]?L|[kM]?Pa|°C|mmHg|ha|ms|s|h|min|mM|μM)(?:/[a-zA-Z]+)?\s*[\)）])$";
            foreach(string text in parts.Select(s=>s.Trim()).Distinct(StringComparer.Ordinal)) {
                token.ThrowIfCancellationRequested();
                if(text.Length<2 || text.Length>200 || !Regex.IsMatch(text,@"\p{L}")) continue;
                string tail="";
                var entry=Lexicon.Find(options,text);
                if(entry==null || !entry.CustomTerm) {
                    var m=Regex.Match(text,suffix);
                    if(!m.Success || m.Index==0) continue;
                    tail=m.Value;entry=Lexicon.Find(options,text.Substring(0,m.Index));
                }
                if(entry==null || !entry.CustomTerm || String.IsNullOrWhiteSpace(entry.ReadingTerm)) continue;
                selected[text]=Regex.Replace(entry.ReadingTerm,@"[\r\n\t]+"," ").Trim()+tail;
            }
            return selected;
        }
        static string CellLiteral(string raw,Options o) {
            var s=raw.Trim();
            if(s.Length==0 || !Regex.IsMatch(s,@"\p{L}") || Regex.IsMatch(s,@"^[1lI0-9.]+[eE][~^°+−-][\d°′⁰¹²³⁴⁵⁶⁷⁸⁹]*$") ||
                Regex.IsMatch(s,@"^(?:[A-Za-z]|[A-Z][A-Z0-9._/+-]{1,15}|[a-zA-Z_][\w.]*\(\)|(?:n|p|P|N|I²|R²)\s*[<=>≤≥:]\s*[\d.,*%−+\- ]+)$") ||
                Regex.IsMatch(s,@"^[\d.,±×✕+\-−*/^⁰¹²³⁴⁵⁶⁷⁸⁹()%<=>≤≥\s]+\s*(?:mg|kg|µg|μg|ng|g|mL|ml|h|s|m|mm|cm|km|ms|°C|nm|μM|mM|%|min)(?:/[A-Za-z]+)?$"))
                return s;
            string mapped;
            if(!o.Cloud && o.Direction!=2) {
                if(tableTerms.TryGetValue(s.TrimEnd(':','：'),out mapped))
                    return mapped+(s.EndsWith(":") || s.EndsWith("：")?"：":"");
                if(s.Contains(",") && s.Length<120) {
                    var categories=s.Split(',').Select(t=>t.Trim()).ToArray();
                    if(categories.All(tableTerms.ContainsKey)) return String.Join("、",categories.Select(t=>tableTerms[t]));
                }
                // Translate a known heading with a study acronym or a
                // parenthesized unit without regenerating the identifier.
                var m=Regex.Match(s,@"^(?:(?:The |the )?([A-Z][A-Z0-9-]{1,16}) )?([a-zA-Z /-]+?)(?:\s*\(([^()]+)\))?([.]?)$");
                if(m.Success && tableTerms.TryGetValue(m.Groups[2].Value,out mapped)) {
                    string suffix=m.Groups[3].Value,note;
                    if(suffix.Length!=0) {
                        if(tableTerms.TryGetValue(suffix,out note)) suffix=note;
                        else if(!Regex.IsMatch(suffix,@"^[\d⁰¹²³⁴⁵⁶⁷⁸⁹.,/%°µμ·×±− +^-]*(?:[a-zA-Z]{1,4}[²³]?)?(?:/[a-zA-Z]{1,4})?$")) return null;
                    }
                    return (m.Groups[1].Success?m.Groups[1].Value+" ":"")+mapped+
                        (suffix.Length==0?"":"（"+suffix+"）")+(m.Groups[4].Value=="."?"。":"");
                }
            }
            return null;
        }
        static async Task<string> TranslateCell(string raw,TranslationClient api,Options options,
            CancellationToken token,PassageMemory memory) {
            // Keep unit expressions intact in composite headers. Translate
            // only the words outside them, retaining the original separators.
            const string units=@"(\(\s*(?:10[⁰¹²³⁴⁵⁶⁷⁸⁹−⁻]+\s*)?(?:[kcmµμn]?m[²³]?|[kµμnm]?g|[mµμ]?L|[kM]?Pa|°C|mmHg|ha)(?:/[a-zA-Z]+[²³]?)?\s*\))";
            // A standalone unit belongs to the column, even if the engine
            // omits it from its translation of the header.
            var tail=Regex.Match(raw,@"(?:[,，]\s*[%％‰]|\s*[(（]\s*[%％‰]\s*[)）])\s*$");
            if(tail.Success) raw=raw.Substring(0,tail.Index);
            var chunks=!options.Cloud && options.Direction!=2?Regex.Split(raw,units):new[]{raw};
            var result=new StringBuilder();
            for(int i=0;i<chunks.Length;i++) {
                string text=chunks[i];
                if(i%2!=0 || !Regex.IsMatch(text,@"\p{L}")) {result.Append(text);continue;}
                string prefix="",suffix="";
                if(chunks.Length>1) {
                    var pieces=Regex.Match(text,@"^([ |(\t%]*)(.*?)([ )|\t]*)$");
                    if(pieces.Success) {
                        prefix=pieces.Groups[1].Value;text=pieces.Groups[2].Value;suffix=pieces.Groups[3].Value;
                        if(prefix.Contains("%")) {
                            bool share=Regex.IsMatch(text,@"(?i)^(?:of|among)\s+");
                            if(share) text=Regex.Replace(text,@"(?i)^(?:of|among)\s+","");
                            prefix=prefix.Substring(0,prefix.IndexOf('%'))+(share?"占":"");
                            suffix="，%"+suffix;
                        }
                    }
                }
                string local=CellLiteral(text,options);
                if(local==null) {
                    var segment=new Passage(1,text);
                    await segment.Translate(api,options,token,memory);
                    local=CellResult(text,segment.Output);
                }
                result.Append(prefix).Append(local).Append(suffix);
            }
            return result.Append(tail.Value).ToString();
        }
        static string CellResult(string original,string translated) {
            var result=Regex.Replace(translated??"", @"[\t\r\n]+"," ").Trim();
            if(result.Length==0 || result.Length>Math.Max(25,original.Length*3) ||
                Regex.IsMatch(result,@"(?i)无法.{0,8}翻译|请提供.{0,8}原文|原文仅|只输出译文|作为.{0,8}模型|^translation:|^here is the translation")) return original;
            const string values=@"[+\-−]?\d+(?:[.,]\d+)*%?|[⁰¹²³⁴⁵⁶⁷⁸⁹]+|\*+|(?<![A-Za-z])[A-Z]{2,}\d*(?![A-Za-z])";
            Func<string,IEnumerable<string>> protectedParts=v=>Regex.Matches(v.Replace('−','-').Replace('％','%'),values)
                .Cast<Match>().Select(m=>m.Value).OrderBy(x=>x,StringComparer.Ordinal);
            return protectedParts(original).SequenceEqual(protectedParts(result))?result:original;
        }
        internal async Task Translate(TranslationClient api,Options options,CancellationToken token,PassageMemory memory=null) {
            string text=await TranslateOutput(api,options,token,memory);
            token.ThrowIfCancellationRequested();
            Set(text,true);
        }
        // A reader may need to stage the completed text for persistence before
        // notifying the UI. Partial text still streams to the active passage.
        internal async Task<string> TranslateOutput(TranslationClient api,Options options,CancellationToken token,PassageMemory memory) {
            token.ThrowIfCancellationRequested();
            TextRules.CheckSecrets(Source,options);
            if(HasTable) {
                // Preserve layout delimiters outside of the model. A translated
                // cell can never shift text into a neighbouring column.
                var result=new StringBuilder();
                var partsByCell=Regex.Split(Source,@"([\t\n])");
                var cellOptions=options.Select(options.Snapshot());cellOptions.TableCell=true;
                var personal=await Task.Run(()=>PersonalCells(partsByCell,cellOptions,token),token);
                int current=0,total=partsByCell.Count(s=>!String.IsNullOrWhiteSpace(s));
                foreach(string part in partsByCell) {
                    token.ThrowIfCancellationRequested();
                    if(String.IsNullOrWhiteSpace(part)) {result.Append(part);continue;}
                    string raw=part;
                    if(current==0 && Figure.Table.Title.Length!=0 && options.Direction!=2) {
                        var match=Regex.Match(raw,@"(?i)^((?:supplementary\s+)?(?:table|tab\.))\s*([A-Z]?\.?\d+[a-z]?)\b[.:\s|]*");
                        if(match.Success) {
                            string label=(match.Groups[1].Value.StartsWith("supp",StringComparison.OrdinalIgnoreCase)?"补充表 ":"表 ")+match.Groups[2].Value;
                            raw=raw.Substring(match.Length);
                            if(Figure.Table.Continued && Regex.IsMatch(raw,@"(?i)^\(?cont(?:inued|['’]d)?[.)]*$")) {
                                result.Append(label+"（续）");current++;continue;
                            }
                            result.Append(label+(raw.Length==0?"":"　"));
                        }
                    }
                    current++;
                    string local;
                    if(!personal.TryGetValue(raw.Trim(),out local)) local=CellLiteral(raw,cellOptions);
                    if(local!=null) {result.Append(local);continue;}
                    Set("正在翻译表格  "+current+" / "+total);
                    result.Append(await TranslateCell(raw,api,cellOptions,token,memory));
                }
                token.ThrowIfCancellationRequested();
                return result.ToString();
            }
            if(DisplayMath || Verbatim.IsMatch(Source.Trim())) return Source;
            string complete="";
            // Preserve mathematical context. The isolated A/B harness
            // can still compare the same passage with placeholder masking.
            bool protect=false;
#if QUICKGLOSS_TEST
            protect=TrialMaskMath??false;
#endif
            var math=protect && InlineMath.Valid(Source,MathRuns)?new InlineMath(Source,MathRuns):null;
            var parts=Parts(math==null?Source:math.Masked);
            options=options.Select(options.Snapshot());
            options.ReadingText=true;
            options.ReaderHeading=Heading;
            options.ReaderPassage=true;
            options.ReaderCaption=HasFigure || ReadingFormat.IsLabelled(Source);
            if(!options.Cloud) parts=parts.SelectMany(t=>ReadingLanguage.LocalParts(t,options.Direction,options.Local.Tier));
            foreach(string part in parts) {
                token.ThrowIfCancellationRequested();
                string prefix=complete;
                if(prefix.Length>0 && prefix[prefix.Length-1]<128)
                    prefix+=options.ReaderCaption && prefix==ReadingFormat.Label(Source)?"　":" ";
                // Reuse the original key if the user edits a term during a
                // slow request. A late reply must not seed the new revision.
                var key=memory==null?null:PassageMemory.Key(options,math==null?part:math.Expand(part));
                string cached=memory==null?null:memory.Get(key);
                if(cached!=null) { complete=prefix+cached; continue; }
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    timeout.CancelAfter(TimeSpan.FromSeconds(options.Cloud?90:300));
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    bool accepting=true;
                    var progress=new Progress<string>(s=>{
                        if(accepting && !token.IsCancellationRequested) Set(prefix+(math==null?s:math.Expand(s)));
                    });
                    try {
                        options.ReaderCorrectionTried=false;
                        string answer=await api.Translate(options,part,s=>{
                            if(watch.ElapsedMilliseconds<70) return;
                            watch.Restart();
                            ((IProgress<string>)progress).Report(s);
                        },timeout.Token);
                        timeout.Token.ThrowIfCancellationRequested();
                        accepting=false;
                        if(!options.Cloud && options.ReadingText && !options.ReaderCorrectionTried &&
                            !Heading && ReadingLanguage.UsesPrompt(options.Local.Active) &&
                            part.Length>=15 && ReadingLanguage.Heading(part)==null && ReadingLanguage.CaptionLabel(part)==null) {
                            int direction=Language.DirectionFor(options.Direction,part);
                            if(ReadingLanguage.Retry(part,answer,direction)) {
                                var retry=options.Select(options.Snapshot());
                                retry.ReaderRetry=true;
                                try {
                                    string next=await api.Translate(retry,part,delegate{},timeout.Token);
                                    if(!ReadingLanguage.Retry(part,next,direction)) answer=next;
                                } catch(Problem) { /* Keep the first version and its review flag. */ }
                                timeout.Token.ThrowIfCancellationRequested();
                            }
                        }
                        if(math!=null) answer=math.Expand(answer);
                    else if(MathRuns!=null) answer=InlineMath.Scripts(Source,MathRuns,part,answer);
                        if(memory!=null) memory.Add(key,answer);
                        complete=prefix+answer;
                        Set(complete);
                    } finally { accepting=false; }
                }
            }
            token.ThrowIfCancellationRequested();
            return complete;
        }
    }

    internal sealed partial class Reading {
        internal List<string[]> ImportedTerms;
        internal string Identity="";
        internal bool OldCache;
        internal readonly string Title;
        internal readonly PdfSource Pdf;
        internal Uri ArticleUrl;
        internal bool Shared;
        internal List<List<SavedParagraph>> SharedPdf;
        internal string MetaKeywords;
        internal Favorite Bookmark;
        internal IEnumerable<Passage> AllRows { get { return pages.Where(p=>p!=null).SelectMany(p=>p); } }
        internal readonly int Count;
        internal readonly PassageMemory Memory=new PassageMemory();
        readonly List<Passage>[] pages;
        readonly PdfHitCache hits=new PdfHitCache();
        internal Reading(string title,PdfSource pdf) {
            Title=title; Pdf=pdf;
            Count=pdf.Count;
            pages=new List<Passage>[Count];
        }
        internal Reading(string title,List<Passage> rows) {
            Title=title;
            // Keep ordinary articles continuous. Bound the live WPF tree on very large sites.
            // Keep attached images with their paragraph, including at
            // a page boundary and after reopening a shared/offline copy.
            const int limit=240;
            var groups=new List<List<Passage>>();
            for(int first=0;first<rows.Count;) {
                int end=Math.Min(first+limit,rows.Count);
                if(end<rows.Count && rows[end].FormulaImage) {
                    int anchor=end;
                    while(anchor>first && rows[anchor].FormulaImage && end-anchor<64) anchor--;
                    if(anchor>first && !rows[anchor].FormulaImage && rows[anchor].Translatable) end=anchor;
                }
                groups.Add(rows.GetRange(first,end-first));
                first=end;
            }
            pages=groups.ToArray();
            Count=pages.Length;
            for(int i=0;i<rows.Count;i++) {
                var row=rows[i];
                if(row.HasFigure || i+1==rows.Count || !rows[i+1].FormulaImage || row.Source.IndexOf('⟦')<0) continue;
                var images=new Dictionary<string,ArticleFigure>();
                for(int j=i+1;j<rows.Count && j<=i+64 && rows[j].FormulaImage;j++) {
                    var fig=rows[j].Figure;
                    if(TextMark.Locate(row.Source,fig.Label)<0 || images.ContainsKey(fig.Label)) {images.Clear();break;}
                    images.Add(fig.Label,fig);
                }
                if(images.Count>0) row.EquationArt=images;
            }
        }
        internal Task<List<Passage>> Page(int index,CancellationToken token,List<PdfRun> layer=null) {
            token.ThrowIfCancellationRequested();
            if(pages[index]!=null && layer==null) return Task.FromResult(pages[index]);
            return Task.Run(()=>{
                lock(pages) {
                    token.ThrowIfCancellationRequested();
                    // Hold a few recent layers for short scrolls. Rebuild
                    // on return to a page without replacing translated passages.
                    if(pages[index]==null) {
                        var positions=index==0 || layer!=null?new List<PdfRun>():null;
                        var extracted=Pdf.Extract(index,token,positions);
                        if(SharedPdf!=null && SharedPdf[index]!=null) {
                            var saved=SharedPdf[index];
                            for(int j=0;j<Math.Min(saved.Count,extracted.Count);j++) {
                                var row=extracted[j];
                                if(row.Source!=saved[j].Source) continue;
                                if(saved[j].Output!=null) row.RestoreOutput(saved[j].Output);
                                row.Marks=saved[j].Marks;
                            }
                            SharedPdf[index]=null;
                        }
                        pages[index]=extracted;
                        hits.Add(index,positions);
                        if(layer!=null) layer.AddRange(positions);
                    } else if(layer!=null && !hits.Visit(index,layer)) {
                        var positions=new List<PdfRun>();
                        Pdf.RebuildLayer(index,token,positions);
                        token.ThrowIfCancellationRequested();
                        hits.Add(index,positions);
                        layer.AddRange(positions);
                    }
                    return pages[index];
                }
            },token);
        }
        internal IEnumerable<Passage> Outline {
            get { return pages.SelectMany(p=>p).Where(r=>r.Heading || r.HasFigure && !r.FormulaImage); }
        }
        internal int PageOf(Passage row) { return Array.FindIndex(pages,p=>p.Contains(row)); }
        internal void Reset() {
            Memory.Clear();
            foreach(var page in pages) if(page!=null) foreach(var row in page) row.Set();
        }
        internal void Close() {
            Memory.Clear();
            if(Pdf!=null) Task.Run(()=>{lock(pages) {hits.Clear();Pdf.Dispose();}});
        }
    }

    internal static partial class WebSource {
        const int MaxBytes=6*1024*1024;
        static readonly HttpClient client=new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,
            AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate
        });
        internal static Uri Address(string input) {
            Uri uri;
            if(!Uri.TryCreate(input.Trim(),UriKind.Absolute,out uri) ||
                (uri.Scheme!=Uri.UriSchemeHttps && uri.Scheme!=Uri.UriSchemeHttp) ||
                uri.UserInfo.Length!=0 || String.IsNullOrEmpty(uri.Host))
                throw new Problem("请输入完整的 http:// 或 https:// 网页地址，不要包含账号和密码。");
            return uri;
        }
        // Website requests never share headers, cookies or credentials with the translation API.
        internal static async Task<Reading> Load(string input,CancellationToken token,HttpClient http=null) {
            Uri uri=Address(input);
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(35));
                var stop=deadline.Token;
                for(int n=0;n<7;n++) {
                    using(var request=new HttpRequestMessage(HttpMethod.Get,uri)) {
                        request.Headers.UserAgent.ParseAdd(Agent);
                        request.Headers.Accept.ParseAdd("text/html, application/xhtml+xml");
                        using(var res=await (http??client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false))
                        using(stop.Register(()=>res.Dispose())) {
                            int code=(int)res.StatusCode;
                            if(code>=300 && code<400 && res.Headers.Location!=null) {
                                Uri next=Address(new Uri(uri,res.Headers.Location).AbsoluteUri);
                                if(uri.Scheme=="https" && next.Scheme!="https") throw new Problem("网页重定向到了不安全的 HTTP 地址。");
                                uri=next;
                                continue;
                            }
                            if(code==403 || code==401) throw new WebAccess("网站拒绝直接读取（HTTP "+code+"）。");
                            if(!res.IsSuccessStatusCode) throw new Problem("网页返回 HTTP "+code+"，请检查地址和访问权限。");
                            var type=res.Content.Headers.ContentType;
                            if(type!=null && !String.Equals(type.MediaType,"text/html",StringComparison.OrdinalIgnoreCase) &&
                               !String.Equals(type.MediaType,"application/xhtml+xml",StringComparison.OrdinalIgnoreCase))
                                throw new Problem("该地址没有返回 HTML 网页。PDF 请下载后从本地打开。");
                            const string sizeError="网页过大，请选择小于 6 MB 的 HTML 页面。";
                            if(res.Content.Headers.ContentLength>MaxBytes) throw new Problem(sizeError);
                            using(var data=new MemoryStream())
                            using(var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false)) {
                                var buffer=new byte[16384];
                                int read;
                                while((read=await stream.ReadAsync(buffer,0,buffer.Length,stop).ConfigureAwait(false))>0) {
                                    if(data.Length+read>MaxBytes) throw new Problem(sizeError);
                                    data.Write(buffer,0,read);
                                }
                                stop.ThrowIfCancellationRequested();
                                string html=Decode(data.ToArray(),type==null?null:type.CharSet);
                                return Parse(html,uri,stop,Address(input));
                            }
                        }
                    }
                }
            }
            throw new Problem("网页重定向次数过多。");
        }
        internal static string Decode(byte[] data,string charset) {
            if(String.IsNullOrWhiteSpace(charset)) {
                var header=Encoding.ASCII.GetString(data,0,Math.Min(data.Length,8192));
                charset=Regex.Match(header,@"(?i)<meta\b[^>]*?\bcharset\s*=\s*['""]?\s*([\w.-]+)").Groups[1].Value;
            }
            Encoding enc=Encoding.UTF8;
            string label=charset.Trim(' ','\'','"').ToLowerInvariant();
            if(label=="gb2312" || label=="gbk") label="gb18030";
            if(label.Length>0) try { enc=Encoding.GetEncoding(label); } catch(ArgumentException) { }
            using(var input=new StreamReader(new MemoryStream(data),enc,true)) return input.ReadToEnd();
        }

        static readonly HashSet<string> skip=new HashSet<string>(
            "head script style noscript template svg canvas nav aside footer form select textarea button iframe object audio video dialog annotation annotation-xml".Split(' '));
        static readonly HashSet<string> blocks=new HashSet<string>(
            "address article blockquote caption dd details div dl dt figcaption figure h1 h2 h3 h4 h5 h6 header hr li main ol p pre section summary table tr ul".Split(' '));
        static readonly Regex hidden=new Regex(@"(?i)(?:display\s*:\s*none|visibility\s*:\s*hidden)");
        static string Clean(string text) { return Regex.Replace(WebUtility.HtmlDecode(text),@"\s+"," ").Trim(); }

    }
}
