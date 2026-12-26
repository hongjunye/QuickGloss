using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // Comparing an unordered bag of measurements cannot detect e.g.
    // a mean and a median that traded values. Only use an explicit, local
    // label/value link, never infer a role from the order of a table.
    internal static class StatisticalValues {
        // Keep modifiers attached to the quantity. Bare "risk ratio" and
        // "hazard ratio" can both be translated as 风险比, so do not guess
        // the reverse translation of the ambiguous Chinese phrase.
        internal static void ChineseTerms(string text,Dictionary<string,string> terms,bool fixedSlots) {
            // In Chinese the two interval names can be used loosely. Only
            // force a Bayesian reading in a Bayesian context or an explicit
            // contrast. A bare 可信区间 need not imply a posterior distribution.
            if(Regex.IsMatch(text,"后验|先验|贝叶斯|貝葉斯|可信区间|置信区间|四分位|极差")) {
                bool bayes=Regex.IsMatch(text,@"(?i)后验|先验|贝叶斯|貝葉斯|Bayes(?:ian)?|(?<![a-z])CrI(?![a-z])") ||
                    text.Contains("可信区间") && text.Contains("置信区间");
                foreach(Match m in Regex.Matches(text,@"(?:后验|先验)(?:均值|平均值|中位数|方差|概率|密度|标准差|分布)|(?:最高后验密度|贝叶斯)?可信区间|置信区间|极差(?=为|是|约为|[=：:])")) {
                    string name=m.Value;
                    if(name=="极差") {
                        if(Regex.IsMatch(text,"标准差|中位|分位|最[大小]值|样本|方差|均值")) terms[name]="range";
                    } else if(name.EndsWith("可信区间")) {
                        if(bayes) terms[name]=name.StartsWith("最高")?"highest posterior density interval":
                            name.StartsWith("贝叶斯")?"Bayesian credible interval":"credible interval";
                    } else if(name=="置信区间") {
                        if(bayes || text.Contains("预测区间")) terms[name]="confidence interval";
                    } else {
                        string statistic=name.Substring(2);
                        terms[name]=(name.StartsWith("后验")?"posterior ":"prior ")+
                            (statistic=="概率"?"probability":statistic=="中位数"?"median":statistic=="方差"?"variance":
                             statistic=="标准差"?"standard deviation":statistic=="分布"?"distribution":
                             statistic=="密度"?"density":"mean");
                    }
                }
            }
            // Preserve an explicit disambiguator, including the abbreviation
            // that follows it. A bare 风险比 has no reliable English inverse.
            if(text.Contains("风险比") || text.Contains("危险比")) {
                foreach(Match m in Regex.Matches(text,@"瞬时(?:风险比|危险比)|(?:风险比|危险比)(?=\s*[（(]\s*(?<short>HR|RR)\s*[）)])")) {
                    if(!m.Value.StartsWith("瞬时") && text.IndexOf(m.Value,StringComparison.Ordinal)!=text.LastIndexOf(m.Value,StringComparison.Ordinal)) continue;
                    terms[m.Value]=m.Groups["short"].Value=="RR"?"risk ratio":"hazard ratio";
                }
                if(!terms.ContainsKey("风险比") && !text.Contains("瞬时风险比") &&
                   !Regex.IsMatch(text,@"相对风险|风险比率|(?<![A-Za-z])RR(?![A-Za-z])") &&
                   Regex.IsMatch(text,@"(?i)Cox\s*(?:比例风险|回归|模型)|比例风险模型"))
                    foreach(Match m in Regex.Matches(text,@"风险比(?=\s*(?:为|是|约|[=：:]))")) terms[m.Value]="hazard ratio";
            }
            if(text.Contains("混杂") && Regex.IsMatch(text,@"偏倚|暴露|病例|队列|变量|因果|关联|校正|调整后|回归|基线|组间|观察性研究")) {
                foreach(Match m in Regex.Matches(text,@"(?:残余|未测量的?|潜在的?)?混杂(?:因素|变量)?(?!物|样本|在|着|和|了)")) {
                    string word=m.Value;
                    string qualifier=word.StartsWith("残余")?"residual ":word.StartsWith("未测")?"unmeasured ":
                        word.StartsWith("潜在")?"potential ":"";
                    terms[word]=qualifier+(word.EndsWith("因素")?"confounding factor":word.EndsWith("变量")?"confounding variable":"confounding");
                }
            }
            if(FollowUp(text)) {
                foreach(Match m in personTime.Matches(text)) {
                    string n=m.Groups["n"].Value;
                    string time=TimeUnit(m.Groups["u"].Value)+(n=="1"?"":"s");
                    terms[m.Value]=(m.Groups["per"].Success?"per ":m.Groups["below"].Success?"less than ":"")+n+" person-"+time;
                }
            }
            if(!Regex.IsMatch(text,"比值比|比数比|优势比|四分位|标准误|预测区间|样本方差|风险差|等效")) return;
            foreach(Match m in Regex.Matches(text,
                @"(?<mod>合并的?|(?:未|经)(?:校正|调整)的?|(?:校正|调整)[前后]的?)?"+
                @"(?<value>比值比|比数比|优势比|四分位(?:距|间距|数间距)|(?:(?:均值|平均值|均数)的?)?标准误差?|预测区间|样本方差|风险差(?!异|距|别))")) {
                string label=m.Groups["value"].Value;
                string term=label.StartsWith("四分位")?"interquartile range":label=="预测区间"?"prediction interval":
                    label=="样本方差"?"sample variance":label=="风险差"?"risk difference":
                    label.StartsWith("标准")?"standard error":label.Contains("标准误")?"standard error of the mean":"odds ratio";
                string mod=m.Groups["mod"].Value;
                string prefix=mod==""?"":mod.Contains("合并")?"pooled ":
                    mod.Contains("未") || mod.Contains("前")?"unadjusted ":"adjusted ";
                terms[m.Value]=prefix+term;
                if(!fixedSlots || prefix!="unadjusted " && prefix!="adjusted ") continue;
                // A numeric predicate may elide the name on the other side
                // of an adjusted/unadjusted comparison. Ignore extra clauses.
                var contrast=Regex.Match(text.Substring(m.Index+m.Length),@"^\s*(?:为|是|=)\s*[−+-]?\d+(?:\.\d+)?\s*[，,；;]\s*(?:而|但)?(?<adj>(?:校正|调整)[前后])(?=(?:为|是|=)\s*[−+-]?\d)");
                if(contrast.Success) {
                    string other=contrast.Groups["adj"].Value;
                    string opposite=other.EndsWith("前")?"unadjusted ":"adjusted ";
                    if(opposite!=prefix && text.IndexOf(other,StringComparison.Ordinal)==text.LastIndexOf(other,StringComparison.Ordinal))
                        terms[other]="the "+opposite+term;
                }
            }
            if(fixedSlots && Regex.IsMatch(text,"显著|统计学|置信区间|检验|假设|等效性"))
                foreach(Match m in Regex.Matches(text,@"(?<=推断|认定|推论|说明|证明|表明|断定|推定|推导出)(?:两组|两者|两种疗法|两种治疗|两种方案|两种药物)等效(?!性|剂量|浓度|试验)")) {
                    string noun=m.Value.StartsWith("两组")?"groups":m.Value.StartsWith("两者")?"":m.Value.Contains("方案")?"regimens":
                        m.Value.Contains("药物")?"drugs":"treatments";
                    terms[m.Value]=noun==""?"their equivalence":"equivalence of the two "+noun;
                }
        }
        static readonly Regex personTime=new Regex(
            @"(?:(?<per>每\s*)|(?<below>(?<![看找得等查见触])(?:不到|少于|未满)\s*))?(?<![\d.,])(?<n>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)\s*人[-－·]?(?<u>年|月|日|天|周)"+
            @"(?=中|内|的|为|可|计|时|后|[。，：:；;、,（(）)！？%\s]|$)");
        static bool FollowUp(string text) {
            return text.Contains("人") && personTime.IsMatch(text) &&
                Regex.IsMatch(text,@"随访|观察期|队列|发生率|发病|每\s*\d|死亡率|观察时间|暴露时间");
        }
        static string TimeUnit(string unit) {
            return unit=="年"?"year":unit=="月"?"month":unit=="周"?"week":"day";
        }
        // Resolve the sense before sorting by length. A dictionary hit for
        // the full phrase can otherwise override the narrower context rule.
        internal static void Readmission(string text,Dictionary<string,string> terms) {
            if(text.IndexOf("readmission",StringComparison.OrdinalIgnoreCase)<0) return;
            if(!Regex.IsMatch(text,@"(?i)\b(?:schools?|universit(?:y|ies)|campus|students?|undergraduat\w*|academic|colleges?|tuition|semesters?|coursework|classrooms?|enrolments?|enrollments?)\b") ||
               Regex.IsMatch(text,@"(?i)\b(?:patients?|hospital\w*|discharge[ds]?|inpatient\w*|clinics?|clinical|surg\w*|mortality|(?:30|90)[ -]days?|medical cent(?:er|re)|emergency|ward|cardiac)\b")) return;
            foreach(Match m in Regex.Matches(text,@"(?i)\b(?:(?:applications?|requests?) for readmission|readmissions?(?: (?:rates?|applications?|requests?))?)\b")) {
                string word=m.Value.ToLowerInvariant();
                terms[m.Value]=word.Contains("application") || word.Contains("request")?"复学申请":word.Contains("rate")?"复学率":"复学";
            }
        }
        // Keep the model's ordinary translation unless it used the
        // everyday verb "return" for a named regression. Then provide
        // the complete statistical name only on a local retry.
        internal static readonly Regex RegressionName=new Regex(
            @"(?i)(?<![a-z])Cox\s*(?:比例风险(?:模型|回归(?:模型)?)|回归(?:模型)?)");
        internal static string RegressionTerm(string phrase) {
            return "Cox "+(phrase.Contains("比例风险")?"proportional hazards ":"")+
                (phrase.Contains("回归")?"regression":"")+
                (phrase.EndsWith("模型")?(phrase.Contains("回归")?" model":"model"):"");
        }
        internal static bool WrongRegression(string source,string answer) {
            return source.IndexOf("Cox",StringComparison.OrdinalIgnoreCase)>=0 &&
                Regex.IsMatch(answer,@"(?i)\bCox(?:['’]s)? (?:to |had |has |will |is |was )?return(?:s|ed|ing)?\b") &&
                RegressionName.IsMatch(source) && !Regex.IsMatch(source,@"返回|回到|回来|返程|退回|回归家庭");
        }
        // Guard the grammatical argument, not just "no" or "not".
        // A masked duration can make a second clause about an event appear
        // to negate the duration itself. Do not rewrite an uncertain result.
        internal static bool LostClinicalSubject(string source,string answer) {
            if(!source.Contains("人") || !FollowUp(source)) return false;
            if(source.Contains("队列") && Regex.IsMatch(answer,@"(?i)\bqueues?\b") &&
               !Regex.IsMatch(source,"排队|队列管理|队列系统|队列长度|排号|消息|算法|入队|出队")) return true;
            if(!source.Contains("事件") || !Regex.IsMatch(source,@"(?:未|无|没有|未曾)(?:曾|再|再度|再有|发现|报告|观察到|见到|记录到?|出现|发生|发现有|检测到|见|任何|新增|新的?|严重的?|临床|不良){0,6}事件")) return false;
            return !Regex.IsMatch(answer,@"(?i)\b(?:events?|incidents?|occurrences?|episodes?|cases?|reactions?)\b") ||
                   !Regex.IsMatch(answer,@"(?i)\b(?:no|not|never|without|none|nothing|zero|free|absence|absent|didn['’]t|weren['’]t|wasn['’]t|hasn['’]t|haven['’]t)\b");
        }
        // A count classifier attached to a reference value is suspect,
        // except where the source itself counts participants or cases.
        internal static bool CountedLimit(string source,string answer) {
            return Regex.IsMatch(answer,@"[01]\s*(?:个(?!月|年|星期|百分点)|名|例|位)") &&
                Regex.IsMatch(source,@"(?i)\b(?:confidence intervals?|credible intervals?|prediction intervals?|CIs?|CrIs?)\s+(?:still\s+)?(?:(?:did|does)\s+not\s+)?(?:exclude[ds]?|include[ds]?|contain(?:s|ed)?|cross(?:es|ed)?)\s+[01](?=\s*(?:$|[,;:?!]|\.(?!\d)|and\b|but\b|or\b|in (?:both|all|each|the) (?:sub)?groups?\b))") &&
                Regex.IsMatch(answer,@"(?:区间|范围|CI|CrI)[^。；，\n]{0,16}(?<![\d.])[01]\s*(?:个(?!月|年|星期|百分点)|名|例|位)");
        }
        internal static string LimitWording(string source,string answer) {
            // Remove only a dangling classifier after a matched single
            // reference value. Do not touch a month, percentage point,
            // patient count, decimal or a sentence with several intervals.
            if(!answer.Contains("个") || !CountedLimit(source,answer) ||
               Regex.IsMatch(source,@"(?i)\b(?:patients?|people|participants?|subjects?|events?|groups?|observations?|cases?|reports?|studies|individuals?)\b")) return answer;
            var boundName=Regex.Matches(source,@"(?i)\b(?:confidence intervals?|credible intervals?|prediction intervals?|CIs?|CrIs?)\b");
            if(boundName.Count!=1) return answer;
            var boundValue=Regex.Match(source.Substring(boundName[0].Index+boundName[0].Length),
                @"(?i)^\s+(?:still\s+)?(?:exclude[ds]?|include[ds]?|contain(?:s|ed)?)\s+([01])(?=\s*(?:$|[,;:?!]|\.(?!\d)|and\b|but\b|or\b|in (?:both|all|each|the) (?:sub)?groups?\b))");
            if(!boundValue.Success) return answer;
            var matches=Regex.Matches(answer,@"(?:区间|(?<![A-Za-z])CI|(?<![A-Za-z])CrI)\s*(?:在(?:[两二三四五六七八九十\d]+个?|各|所有)(?:亚组|子组|组)中)?(?:均|都)?(?:仍然?)?(?:排除|不?包含|不?包括)(?:了)?\s*(?<n>[01])(?<tail>\s*个)(?=\s*(?:$|[，,；;。.!！?？]|但|而|且))");
            if(matches.Count!=1 || matches[0].Groups["n"].Value!=boundValue.Groups[1].Value) return answer;
            var tail=matches[0].Groups["tail"];
            return answer.Remove(tail.Index,tail.Length);
        }
        internal static string Review(string source,string answer) {
            if(WrongRegression(source,answer)) return "请核对统计回归方法的译名";
            if(LostClinicalSubject(source,answer)) return "请核对随访人群、事件和否定词的对应关系";
            if(CountedLimit(source,answer)) return "请核对区间界值，可能误译为数量";
            if(FollowUp(source)) {
                if(Regex.IsMatch(source,@"(?:不到|不足|少于|未满)\s*\d+(?:\.\d+)?\s*人[年周日天月]") &&
                   Regex.IsMatch(answer,@"(?i)\bnot\s+\d+(?:\.\d+)?\s+(?:patient|person)[\- ](?:years?|weeks?|months?|days?)\b"))
                    return "请核对随访量是否小于给出的界限";
                foreach(Match m in personTime.Matches(source)) {
                    if(!Regex.IsMatch(answer,@"(?i)\b(?:person|patient|participant)[\s\-‑–]+"+TimeUnit(m.Groups["u"].Value)+@"s?\b"))
                        return "请核对随访量中的人时单位";
                }
            }
            if(source.Contains("风险比") && (source.Contains("相对风险") || source.Contains("HR") || source.Contains("RR")) &&
               Regex.IsMatch(answer,@"(?i)\b(?:relative risks?|risk ratios?)\b") &&
               !Regex.IsMatch(answer,@"(?i)\b(?:hazard ratios?|HR)\b") &&
               (source.Contains("HR") || source.Contains("相对风险") &&
                Regex.Matches(source,@"\d+(?:\.\d+)?").Count>=2 && !Regex.IsMatch(source,@"风险比\s*[(（]\s*RR|风险比率|也称|又称|即相对风险")))
                return "请核对风险比的含义及 HR、RR 的对应关系";
            if(Regex.IsMatch(answer,@"股价|差价|跌点|涨停|个股|股票") &&
               Regex.IsMatch(source,@"(?i)\b(?:posterior|prior (?:variance|mean|distribution)|credible interval|confidence interval|rate difference|rate ratio|odds ratio)\b") &&
               !Regex.IsMatch(source,@"(?i)\b(?:markets?|funds?|stocks?|loans?|bank\w*|shares?|equities|prices?|bond\w*|trading|financ\w*|fees?|costs?|returns?)\b"))
                return "统计结果中出现价格用语，请核对";
            return null;
        }
        internal static void EnglishTerms(string text,Dictionary<string,string> terms,bool fixedSlots) {
            // Treat a quantity of liquid as one unit. Do not match "buffer
            // capacity", "buffer tank", "buffer zone" or a named solution.
            if(fixedSlots && text.IndexOf("buffer",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(Match m in Regex.Matches(text,
                    @"(?<![\w.,])(?<n>\d+(?:\.\d+)?)\s*(?<v>[nuµμmd]?[lL]|(?i:(?:micro|milli|nano|deci)?lit(?:er|re)s?))" +
                    @"(?i:\s+of\s+buffer)(?=\s*[,.;:!?\u201d\u2019""')\]]|\s+(?i:and|in|with|for|from|per|or|was|were)\b|\s*$)")) {
                    string v=m.Groups["v"].Value;
                    terms[m.Value]=m.Groups["n"].Value+" "+(v.Length>2?Language.VolumeSymbol(v):v)+"缓冲液";
                    foreach(Match word in Regex.Matches(text,@"(?i)\bvials?\b")) terms[word.Value]="小瓶";
                }
            }
            // Rate can also refer to interest, prices or speed. Require
            // evidence of incidence, follow-up or a population denominator.
            if(Regex.IsMatch(text,@"(?i)\b(?:person[- ](?:days?|months?|years?|time)|patients?|hospitali[sz]ations?|events?|admissions?|incidence|mortality|cohorts?|clinical|adjusted|confidence intervals?)\b") &&
               !Regex.IsMatch(text,@"(?i)\b(?:fees?|loans?|mortgage|interest|salar\w*|wages?|exchange|bonuses|bonds?|deposits?)\b")) {
                // Preserve the head noun of the measure. Splitting "event
                // rate difference" at "event rate" can turn it into a price.
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?<head>mortality|hospitali[sz]ation|event|recurrence|infection|readmission|response|incidence) rate (?<kind>ratios?|differences?)\b")) {
                    string head=m.Groups["head"].Value.ToLowerInvariant();
                    string word=head=="mortality"?"死亡率":head=="event"?"事件发生率":
                        head=="recurrence"?"复发率":head=="infection"?"感染率":head=="readmission"?"再入院率":
                        head=="incidence"?"发病率":head=="response"?"应答率":"住院率";
                    terms[m.Value]=m.Groups["kind"].Value.StartsWith("ratio",StringComparison.OrdinalIgnoreCase)?
                        (head=="incidence"?"发生率比":word+"比"):word+"差";
                }
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:absolute )?rate (?:ratios?|differences?)\b"))
                    terms[m.Value]=(m.Value.StartsWith("absolute",StringComparison.OrdinalIgnoreCase)?"绝对":"")+
                        (m.Value.IndexOf("ratio",StringComparison.OrdinalIgnoreCase)>=0?"率比":"率差");
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:per|for every)\s+((?:\d{1,3}(?:,\d{3})+|\d+))\s+person[ -](day|month|year)s?\b")) {
                    string unit=m.Groups[2].Value.ToLowerInvariant();
                    terms[m.Value]="每"+m.Groups[1].Value+(unit=="year"?"人年":unit=="month"?"人月":"人日");
                }
            }
            if(Regex.IsMatch(text,@"(?i)\b(?:patients?|trials?|clinics?|cohorts?|hospital\w*|therap\w+|outcomes?|treatment|hazard ratio|relative risk|odds ratio|mortality|follow[- ]up)\b") &&
               !Regex.IsMatch(text,@"(?i)\b(?:schools?|university|students?|visas?|immigration|college|tuition)\b")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\breadmissions?\b")) terms[m.Value]="再入院";
                foreach(Match m in Regex.Matches(text,@"(?i)\bmissed visits?\b"))
                    terms[m.Value]="未按约就诊"+(m.Value.EndsWith("s")?"次数":"");
            }
            if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:confidence interval|credible interval|odds ratio|hazard ratio|risk ratio|effect size|meta-analysis|variance|regression)\b")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?<name>pooled estimate|point estimate|coefficient|effect size) (?:is|was) (?<sign>positive|negative)(?=[,.;]|$)")) {
                    string noun=m.Groups["name"].Value.ToLowerInvariant();
                    terms[m.Value]=(noun=="pooled estimate"?"合并估计值":noun=="point estimate"?"点估计值":noun=="coefficient"?"系数":"效应量")+
                        (m.Groups["sign"].Value.Equals("positive",StringComparison.OrdinalIgnoreCase)?"为正":"为负");
                }
            }
            // Isolate the statistical sense of "benefit" from welfare and
            // financial discourse. A patient benefit has no monetary unit.
            if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:confidence interval|treatment|clinical|efficacy|therap\w+|placebo|harm)\b") &&
               !Regex.IsMatch(text,@"(?i)\b(?:insurance|payments?|social|disability|welfare|income|cost|employee|salary|unemployment)\b")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:an? )?(?:small|large|substantial|modest|meaningful|clinical) benefit\b")) {
                    string qualifier=m.Value.ToLowerInvariant().Split(' ').Reverse().Skip(1).First();
                    terms[m.Value]=qualifier=="small" || qualifier=="modest"?"小幅获益":
                        qualifier=="clinical"?"临床获益":qualifier=="meaningful"?"有意义的获益":"较大获益";
                }
            }
            if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:P[ -]?values?|multiple (?:comparisons|testing)|nominal significance|significance level)\b"))
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:after|before) correction\b"))
                    terms[m.Value]=m.Value.StartsWith("after",StringComparison.OrdinalIgnoreCase)?"校正后":"校正前";
            if(Regex.IsMatch(text,@"(?i)\b(?:median|mean|average)\b")) {
                if(Regex.IsMatch(text,@"(?i)\b(?:roads?|streets?|highways?|motorways?|lanes?|traffic|vehicles?|cars?|bus(?:es)?|trucks?|drivers?|intersections?|curbs?|bicycles?|bikes?|motorcycles?|pedestrians?)\b") &&
                   !Regex.IsMatch(text,@"(?i)\b(?:percentile|average|mean|distribution|quartile|ratio|sample|speed|age|time|duration|wait)\b"))
                    foreach(Match m in Regex.Matches(text,@"(?i)\bmedian(?: strip| divider)?(?=[,.;!?]|$| (?:at|on|near|between|into|while|during|before|after|and|was|is|to|until)\b)"))
                        terms[m.Value]="中央隔离带";
                if(Regex.IsMatch(text,@"\d") && !Regex.IsMatch(text,@"(?i)\bGreenwich\b|\b(?:GMT|UTC)\b"))
                    foreach(Match m in Regex.Matches(text,@"(?i)\b(?<center>mean|median|average) (?<measure>score|time|duration|weight|height|concentration|dose|income)\b")) {
                        string label=m.Groups["measure"].Value.ToLowerInvariant();
                        string word=label=="score"?"得分":label=="time"?"时间":label=="duration"?"时长":
                            label=="weight"?"重量":label=="height"?"高度":label=="concentration"?"浓度":
                            label=="dose"?"剂量":"收入";
                        if((label=="weight" || label=="height") &&
                           Regex.IsMatch(text,@"(?i)\b(?:age|patients?|volunteers?|children|participants?|adults?|BMI|body)\b"))
                            word=label=="weight"?"体重":"身高";
                        if(label=="time" && fixedSlots && text.Substring(m.Index+m.Length).StartsWith(" to ",StringComparison.OrdinalIgnoreCase))
                            continue; // preserve the complement as a single unit
                        terms[m.Value]=(String.Equals(m.Groups["center"].Value,"median",StringComparison.OrdinalIgnoreCase)?"中位":"平均")+word;
                    }
            }
            if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:statistic\w*|effects?|correlation|association|estimates?|regression|interactions?)\b") &&
               Regex.IsMatch(text,@"(?i)\b(?:statistically|(?:after|before|for) adjustment|adjusted|p[- ]values?)\b|\bP\s*[<=]")) {
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:remained|remains|was|is) significant\b"))
                    terms[m.Value]=m.Value.StartsWith("remain",StringComparison.OrdinalIgnoreCase)?"仍有统计学意义":"有统计学意义";
                foreach(Match m in Regex.Matches(text,@"(?i)\binteraction\b(?! with)")) terms[m.Value]="交互作用";
            }
            if(fixedSlots && Regex.IsMatch(text,@"(?i)\b(?:confidence|credible|prediction) interval\b"))
                foreach(Match m in Regex.Matches(text,@"(?i)\b(?:was|is|were|are) not available\b"))
                    terms[m.Value]="不可用";
            if(Regex.IsMatch(text,@"(?i)\bno evidence (?:of|for)\b"))
                foreach(Match m in Regex.Matches(text,@"(?i)\bstatistically significant difference\b"))
                    terms[m.Value]="统计学显著差异";
            // The grammatical subject may be separated from its predicate
            // by a parenthesized interval. Do not treat these null values
            // as participant counts when the predicate ends the clause.
            foreach(Match m in bound.Matches(text)) {
                var phrase=m.Groups["predicate"];
                string verb=m.Groups["verb"].Value.ToLowerInvariant();
                terms[phrase.Value]=(verb.StartsWith("exclud")?"不包含":verb.StartsWith("cross")?"跨越":"包含")+m.Groups["n"].Value;
            }
        }
        static readonly Regex bound=new Regex(
            @"(?i)\b(?:confidence interval|prediction interval|credible interval|CI|CrI)\s*"+
            @"(?:\([^()a-z]{2,54}\)|\[[^\[\]a-z]{2,54}\])\s*"+
            @"(?<predicate>(?<verb>exclud(?:es?|ed)|includ(?:es?|ed)|cross(?:es|ed)?|contain(?:s|ed)?)\s+(?<n>[01]))(?=\s*(?:[,;:!?]|\.(?!\d)|$))");
        static readonly string[] keys={"mean","median","sd","se","ci","pi","low","high","geo","arith","variance","iqr"};
        static readonly Regex labels=new Regex(
            @"(?<se>(?<![A-Za-z])(?:standard error(?: of (?:the )?mean)?|SE[M]?)(?![A-Za-z])|(?:均值|平均值|均数|平均数)的?标准误(?:差)?|标准误(?:差)?)"+
            @"|(?<sd>(?<![A-Za-z])(?:standard deviation|SD)(?![A-Za-z])|标准(?:偏)?差)"+
            @"|(?<geo>\bgeometric mean\b|几何(?:平均[数值]?|均[数值]))"+
            @"|(?<arith>\barithmetic mean\b|算术(?:平均[数值]?|均[数值]))"+
            @"|(?<median>\bmedian\b|中位(?:数|值)?|中值)"+
            @"|(?<mean>\b(?:mean|average)\b|均[值数]|平均[数值]?)"+
            @"|(?<ci>\bconfidence interval\b|(?<![A-Za-z])CI(?![A-Za-z])|置信区间|信赖区间)"+
            @"|(?<pi>\bprediction interval\b|预测区间)"+
            @"|(?<low>\blower (?:confidence )?(?:bound|limit)\b|下限|下界)"+
            @"|(?<high>\bupper (?:confidence )?(?:bound|limit)\b|上限|上界)"+
            @"|(?<variance>\bvariance\b|方差)"+
            @"|(?<iqr>\binterquartile range\b|(?<![A-Za-z])IQR(?![A-Za-z])|四分位(?:距|间距|数间距))",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex direct=new Regex(
            @"\G\s*(?:(?:age|score|time|duration|value|length|weight|height|survival|follow[- ]up|年龄|得分|评分|随访时间|生存期|时长|时间|体重|身高)\s*)?"+
            @"(?:(?:was|is|of|equals?|at|为|是|达|约为|约|等于)\s*)?"+
            @"[=：:,，(（]?\s*(?<v>[+−-]?(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?)"+
            @"(?![0-9]|[.,][0-9]|[eE][+-]?[0-9])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static Dictionary<string,decimal?> Bind(string text) {
            var map=new Dictionary<string,decimal?>();
            foreach(Match m in labels.Matches(text)) {
                string role=null;
                foreach(string k in keys) if(m.Groups[k].Success) {role=k;break;}
                if(role==null) continue;
                // Repetition is common across arms and subgroups. Discard
                // the entire ambiguous role, even when only one has a value.
                if(map.ContainsKey(role)) {map[role]=null;continue;}
                map[role]=null;
                var n=direct.Match(text,m.Index+m.Length);
                decimal value;
                if(n.Success && n.Length<70 &&
                   Decimal.TryParse(n.Groups["v"].Value.Replace('−','-').Replace(",",""),
                       NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value))
                    map[role]=value;
            }
            return map;
        }
        static readonly string[][] pairs={
            new[]{"mean","median"},new[]{"sd","se"},new[]{"ci","pi"},new[]{"low","high"},
            new[]{"geo","arith"},new[]{"variance","sd"},new[]{"median","iqr"}};
        // One member of every pair must be present. Avoid walking the
        // full bilingual expression on ordinary paragraphs and dates.
        static bool Candidate(string text) {
            string s=text.ToLowerInvariant();
            return s.Contains("median") || s.Contains("中位") || s.Contains("中值") ||
                   s.Contains("standard deviation") || s.Contains("sd") || s.Contains("标准差") || s.Contains("标准偏差") ||
                   s.Contains("prediction interval") || s.Contains("预测区间") ||
                   s.Contains("lower ") || s.Contains("下限") || s.Contains("下界") ||
                   s.Contains("geometric mean") || s.Contains("几何");
        }
        internal static bool ChangedInterval(string source,string target) {
            if(source.Contains("可信区间") && !source.Contains("置信区间") &&
                Regex.IsMatch(source,@"(?i)后验|先验|贝叶斯|貝葉斯|Bayes(?:ian)?|(?<![a-z])CrI(?![a-z])") && Regex.IsMatch(target,@"(?i)\bconfidence intervals?\b") &&
                !Regex.IsMatch(target,@"(?i)\b(?:credible|posterior) intervals?\b|\bCrI\b")) return true;
            if(!Regex.IsMatch(source,@"(?i)\bcredible intervals?\b") || Regex.IsMatch(source,@"(?i)\bconfidence intervals?\b")) return false;
            return target.Contains("置信区间") && !Regex.IsMatch(target,@"可信区间|后验区间|贝叶斯置信区间");
        }
        internal static bool Swapped(string source,string answer) {
            return MatchedPair(source,answer,true);
        }
        // Relax order only for a completely labelled pair, with the same
        // precision and either no units or the same unit twice. Leave time
        // series and repeated treatment groups to the ordered number audit.
        internal static bool Reordered(string source,string answer,string[] a,string[] b) {
            if(a.Length!=b.Length || a.Length!=2 && a.Length!=4) return false;
            if(a.Length==4 && (a[1]!=a[3] || b[1]!=b[3] || a[1]!=b[1] ||
                !Regex.IsMatch(a[1],"^(?:year|month|week|day|hour|minute|second|mg|kg|g|mL|L|cm|mm)$"))) return false;
            int second=a.Length/2;
            return a[0]==b[second] && a[second]==b[0] && a[0]!=a[second] && MatchedPair(source,answer,false);
        }
        static readonly Regex points=new Regex(@"(?<![A-Za-z0-9.−+-])(?<n>[−+-]?[0-9]+(?:\.[0-9]+)?)\s*(?:percentage points?\b|个百分点|个百分比点)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static void PointChange(ref string source,ref string answer) {
            // A single explicitly marked change can precede or follow the two
            // rates. Compare that change separately without reordering rates.
            if(!(source.Contains("个百分点") || source.IndexOf("percentage point",StringComparison.OrdinalIgnoreCase)>=0)) return;
            var a=points.Matches(source);var b=points.Matches(answer);
            if(a.Count!=1 || b.Count!=1 || a[0].Groups["n"].Value!=b[0].Groups["n"].Value ||
               Regex.Matches(source,"[%％]").Count!=2 || Regex.Matches(answer,"[%％]").Count!=2) return;
            source=source.Remove(a[0].Index,a[0].Length).Insert(a[0].Index," ");
            answer=answer.Remove(b[0].Index,b[0].Length).Insert(b[0].Index," ");
        }
        static bool MatchedPair(string source,string answer,bool swapped) {
            if(source.Length>12000 || answer.Length>24000 || !Regex.IsMatch(source,@"[0-9]") ||
               !Candidate(source)) return false;
            var original=Bind(source);
            if(original.Count<2) return false;
            Dictionary<string,decimal?> result=null;
            foreach(var pair in pairs) {
                decimal? a,b,c,d;
                if(!original.TryGetValue(pair[0],out a) || !original.TryGetValue(pair[1],out b) ||
                   !a.HasValue || !b.HasValue || a==b) continue;
                if(result==null) result=Bind(answer);
                if(result.TryGetValue(pair[0],out c) && result.TryGetValue(pair[1],out d) &&
                   (swapped?a==d && b==c:a==c && b==d)) return true;
            }
            return false;
        }
    }
}
