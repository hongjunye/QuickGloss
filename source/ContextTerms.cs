using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // A unique phrase in a specialist dictionary can still be ambiguous
    // in a sentence. Preserve the card and user overrides. A conflicting
    // sense in the same request is a reason to omit the shared hint.
    internal static class ContextTerms {
        static readonly Regex rank=new Regex(@"\b(?<ord>first|second|third)[ -]order\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex commerce=new Regex(@"\b(?:\d+(?:\.\d+)?% off|shop(?:s|ped|ping)?|buy|customers?|checkout|store|[a-z]+store|coupon|promo(?:tion)?|discounts?|deliver(?:y|ies|ed)?|ship(?:s|ped|ping)?|payments?|pay(?:ing)? for|paid for|refunds?|sav(?:e|ings)|purchase[ds]?|receipts?|carts?|online|ordering|ordered|returns?|returned|stock|orders? (?:arrived|arrives|value|confirmation)|place[ds]? (?:a |an |your |our |my |his |her |their )?(?:first|second|third) order)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex maths=new Regex(@"\b(?:polynomials?|differential|equations?|approximations?|derivatives?|coefficients?|Taylor|expansion|Markov|quadratic|linear|algorithm|[a-z]+-order terms?|order term|transfer function)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex taxa=new Regex(@"\b(?:taxonom\w*|taxa|phylum|genera|species|genus|class|classification)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex legal=new Regex(@"\b(?:judge|court|lawsuit|ruling|judicial|tribunal|injunction|magistrate)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string Clause(string text,Match match) {
            int left=match.Index,right=match.Index+match.Length;
            while(left>0 && match.Index-left<170 && ".!?;\n".IndexOf(text[left-1])<0) left--;
            while(right<text.Length && right-match.Index<180 && ".!?;\n".IndexOf(text[right])<0) right++;
            return text.Substring(left,right-left);
        }
        internal static bool Ambiguous(string phrase) {
            return phrase.EndsWith(" order",StringComparison.OrdinalIgnoreCase) && rank.IsMatch(phrase);
        }
        static void Orders(string text,Dictionary<string,string> terms,bool native) {
            if(text.IndexOf("order",StringComparison.OrdinalIgnoreCase)<0) return;
            var kinds=new Dictionary<string,string>();
            foreach(Match match in rank.Matches(text)) {
                string clause=Clause(text,match);
                string ord=match.Groups["ord"].Value.ToLowerInvariant();
                string number=ord=="first"?"一":ord=="second"?"二":"三";
                string nth="第"+number;
                string value=null;
                string tail=text.Substring(match.Index+match.Length);
                bool shop=commerce.IsMatch(clause),math=maths.IsMatch(clause),taxon=taxa.IsMatch(clause),law=legal.IsMatch(clause);
                var religious=Regex.Match(tail,@"(?i)^ of (?:monks|friars|nuns)\b");
                var business=Regex.Match(tail,@"(?i)^ of business\b");
                if(religious.Success) {
                    string name=Regex.IsMatch(religious.Value,@"(?i)nuns$")?"修女":"修士";
                    terms[match.Value+religious.Value]=nth+"个"+name+"修会";
                } else if(business.Success) {
                    terms[match.Value+business.Value]=nth+"项议程";
                } else if((shop?1:0)+(math?1:0)+(taxon?1:0)+(law?1:0)<=1) {
                    if(shop) {
                        value=nth+"笔订单";
                        var saving=Regex.Match(text.Substring(0,match.Index),@"(?i)\b(?<join>and )?(?:get|take|enjoy|receive) (?<rate>\d{1,2}(?:\.\d+)?)% off (?:your|the) $");
                        if(native && saving.Success) terms[saving.Value+match.Value]=(saving.Groups["join"].Success?"，":"")+value+"可减免"+saving.Groups["rate"].Value+"%";
                        var amount=Regex.Match(tail,@"(?i)^ of (?<currency>[$£€]) *(?<n>\d[\d,]*(?:\.\d+)?) or more\b");
                        if(amount.Success) {
                            string c=amount.Groups["currency"].Value;
                            terms[match.Value+amount.Value]=value+"满"+amount.Groups["n"].Value+(c=="$"?"美元":c=="£"?"英镑":"欧元");
                        }
                        if(!match.Value.Contains("-")) {
                            string prefix=text.Substring(0,match.Index);
                            var placing=Regex.Match(prefix,@"(?i)\b(?:before|after) placing (?:their|my|our|her|his|your|the) $");
                            if(native && placing.Success && !amount.Success)
                                terms[placing.Value+match.Value]="在下"+value+(placing.Value.StartsWith("before",StringComparison.OrdinalIgnoreCase)?"之前":"之后");
                            var placed=Regex.Match(prefix,@"(?i)\bplaced (?:their|my|our|her|his|your) $");
                            if(placed.Success && !amount.Success)
                                terms[placed.Value+match.Value]="下了"+value;
                        }
                    }
                    else if(law) value=nth+"份裁定";
                    else if(math) {
                        value=number+"阶";
                        foreach(Match phrase in Regex.Matches(clause,@"(?i)\b(?:real roots?|near zero)\b")) {
                            if(Regex.Matches(text,@"(?i)\b"+Regex.Escape(phrase.Value)+@"\b").Count!=1) continue;
                            terms[phrase.Value]=phrase.Value.StartsWith("near",StringComparison.OrdinalIgnoreCase)?"在零附近":"实根";
                        }
                        if(Regex.IsMatch(clause,@"(?i)\b(?:equation|approximation|polynomial)s?\b"))
                            foreach(Match concept in Regex.Matches(clause,@"(?i)\b(?:(?:constant )?solutions?|errors?)\b")) {
                                if(Regex.Matches(text,@"(?i)\b"+Regex.Escape(concept.Value)+@"\b").Count!=1 ||
                                   Regex.IsMatch(clause,@"(?i)\b(?:saline|aqueous|human|software|error message|clerical)\b")) continue;
                                string sense=concept.Value.ToLowerInvariant();
                                terms[concept.Value]=sense.StartsWith("constant")?"常数解":sense.StartsWith("error")?"误差":"解";
                            }
                        var word=Regex.Match(tail,@"(?i)^ (?<word>polynomial|approximation|derivative|term|linear equation)\b");
                        if(word.Success) {
                            string type=word.Groups["word"].Value.ToLowerInvariant();
                            terms[match.Value+word.Value]=type=="polynomial"?number+"次多项式":value+
                                (type=="approximation"?"近似":type=="derivative"?"导数":type=="term"?"项":"线性方程");
                        }
                    } else if(taxon && Regex.IsMatch(clause,@"(?i)\b(?:taxonom\w*|taxa|phylum|genus|genera|species|families|family)\b")) {
                        value=nth+"个目";
                        foreach(Match term in Regex.Matches(clause,@"(?i)\b(?:taxonomic orders|class|families|family)\b")) {
                            if(Regex.Matches(text,@"(?i)\b"+Regex.Escape(term.Value)+@"\b").Count!=1) continue;
                            string v=term.Value.ToLowerInvariant();
                            if(v=="class" && !Regex.IsMatch(clause,@"(?i)\b(?:contain|include|comprise)s?\b")) continue;
                            terms[term.Value]=v=="class"?"纲":v=="taxonomic orders"?"分类目":"科";
                        }
                    } else if(Regex.IsMatch(tail,@"(?i)^ (?:was|is) to \w+")) value=nth+"道命令";
                }
                string previous;
                if(kinds.TryGetValue(match.Value,out previous) && previous!=value) value=null;
                kinds[match.Value]=value;
            }
            foreach(var pair in kinds) if(pair.Value!=null) terms[pair.Key]=pair.Value;
        }
        static readonly Regex centers=new Regex(@"\b(?:(?<kind>study|clinical|enrolling|recruiting|participating|medical|trial) )?cent(?:er|re)s?\b(?!\s+of\b)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static void Centers(string text,Dictionary<string,string> terms) {
            if(text.IndexOf("cent",StringComparison.OrdinalIgnoreCase)<0) return;
            foreach(Match m in centers.Matches(text)) {
                string context=Clause(text,m);
                string kind=m.Groups["kind"].Value.ToLowerInvariant();
                if(kind=="study" && Regex.IsMatch(context,@"(?i)\b(?:classroom|tutoring|tuition|students|curriculum|school|exams?|homework)\b") &&
                   !Regex.IsMatch(context,@"(?i)\b(?:trial|participant|patient|treatment)s?\b")) continue;
                if(kind=="") {
                    if(Regex.IsMatch(context,@"(?i)\b(?:as|at|the) cent(?:er|re) (?:scor(?:e[ds]|ing)|made \w+ assists?|was replaced)\b") &&
                       Regex.IsMatch(context,@"(?i)\b(?:half[ -]time|final period|assists?|quarter|players?|points?|goals?)\b") &&
                       Regex.Matches(text,@"(?i)\bcent(?:er|re)s?\b").Count==1) {terms[m.Value]="中锋";continue;}
                    var centered=Regex.Match(text.Substring(m.Index),@"(?i)^cent(?:er|re) the (?<item>title|heading|image|photo|photograph|text|picture)\b");
                    if(centered.Success) {
                        string item=centered.Groups["item"].Value.ToLowerInvariant();
                        string obj=item=="text"?"文本":item=="title"||item=="heading"?"标题":item.StartsWith("photo")?"照片":"图像";
                        var before=Regex.Match(text.Substring(0,m.Index),@"(?i)\b(?:before|after) you $");
                        if(before.Success) terms[before.Value+centered.Value]="在将"+obj+"居中"+(before.Value.StartsWith("before",StringComparison.OrdinalIgnoreCase)?"前":"后");
                        else terms[centered.Value]="将"+obj+"居中";
                        continue;
                    }
                    if(!Regex.IsMatch(context,@"(?i)\b(?:stratifi(?:cation|ed)|follow[- ]up|adjust(?:ed|ing|ment)?|fixed effects?|random effects?|controlled for)\b") ||
                       !Regex.IsMatch(context,@"(?i)\b(?:age|sex|confidence interval|trials?|follow[- ]up|survival|withdrawals|patients?|participants?|analysis|baseline|regression|fixed effects?|random effects?|treatment)\b") ||
                       Regex.IsMatch(context,@"(?i)\b(?:midfield|player|geometric|distribution|gravity|mass|city|coordinates?)\b") ||
                       Regex.Matches(text,@"(?i)\bcent(?:er|re)s?\b").Count!=1) continue;
                }
                string label=kind=="clinical"?"临床中心":kind=="medical"?"医疗中心":kind=="recruiting"||kind=="enrolling"?"招募中心":
                    kind=="participating"?"参与中心":kind=="trial"?"试验中心":"研究中心";
                if(!Regex.IsMatch(context,@"(?i)\b(?:bank|cash|payment|balance|atm|currency|deposits?|funds?|accounts?|alcohol|drug withdrawal)\b") &&
                   (kind=="participating" || kind=="clinical" || kind=="study" || Regex.IsMatch(context,@"(?i)\b(?:trial|patient|participant)s?\b")))
                    foreach(Match exit in Regex.Matches(context,@"(?i)\bnumber of withdrawals\b(?! per\b)"))
                        if(Regex.Matches(text,@"(?i)\bnumber of withdrawals\b").Count==1) terms[exit.Value]="退出人数";
                foreach(Match period in Regex.Matches(context,@"(?i)\b(?<stat>mean|median|average) follow[- ]up(?: (?:time|duration))?\b"))
                    terms[period.Value]=(period.Groups["stat"].Value.Equals("median",StringComparison.OrdinalIgnoreCase)?"中位":"平均")+"随访时间";
                string prefix=text.Substring(0,m.Index);
                var prep=Regex.Match(prefix,@"(?i)\badjust(?:ment|ing) for (?:the )?$");
                bool one=Regex.IsMatch(text.Substring(m.Index+m.Length),@"^(?:[.;]|$)");
                var strata=Regex.Match(prefix,@"(?i)\b(?:was|were|is|are) stratified by $");
                var nth=Regex.Match(prefix,@"(?i)\b(?:first|second|third|fourth|fifth|sixth) $");
                if(nth.Success) {
                    string position=nth.Value.Trim().ToLowerInvariant();
                    int index=Array.IndexOf(new[]{"first","second","third","fourth","fifth","sixth"},position);
                    terms[nth.Value+m.Value]="第"+"一二三四五六"[index]+"个"+label;
                } else if(strata.Success && !Regex.IsMatch(text.Substring(m.Index+m.Length),@"(?i)^(?:,| (?:and|or)\b)"))
                    terms[strata.Value+m.Value]="按"+label+"分层";
                else if(prep.Success && one)
                    terms[prep.Value+m.Value]=prep.Value.StartsWith("adjusting",StringComparison.OrdinalIgnoreCase)?"校正"+label:"对"+label+"的校正";
                else terms[m.Value]=label;
                foreach(Match effect in Regex.Matches(context,@"(?i)\b(?:fixed|random) effects?\b"))
                    terms[effect.Value]=effect.Value.StartsWith("fixed",StringComparison.OrdinalIgnoreCase)?"固定效应":"随机效应";
            }
        }
        const string person=@"(?:patients?|people|participants?|volunteers?|adults?|children|infants?|boys?|girls?|men|women|residents?|students?|visitors?|drivers?|employees?|respondents?|voters?|individuals?)";
        const string bound=@"(?:(?:(?:no|not) )?(?:older|younger) than)";
        const string ageNum=@"(?:\d{1,2}|1[01]\d)(?:\.\d+)?";
        static readonly Regex ages=new Regex(@"\b(?<who>"+person+@")(?<predicate> (?:who )?(?:are|were|was|is))? "+
            @"(?:(?<limit>"+bound+@") (?<years>"+ageNum+@")(?: (?<unit>years?|months?|weeks?|days?)(?: old| of age)?)?|"+
            @"aged (?<years>"+ageNum+@")(?: (?<unit>years?|months?|weeks?|days?))? or (?<side>older|younger))\b"+
            @"(?![.,]\d|[-–—]| *[%％]|\s+(?:days?|weeks?|months?|hours?|decades?|than|percent|times|hrs?|wk|mo|d|ms|seconds?|minutes?)\b)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex entryAge=new Regex(@"\b(?:(?<stage>baseline) )?(?<stat>mean|median|average) age(?: at (?<when>baseline|enrolment|enrollment|entry|diagnosis))?\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string Person(string who) {
            switch(who.ToLowerInvariant().TrimEnd('s')) {
                case "adult":return "成年人";
                case "patient":return "患者";
                case "participant":return "受试者";
                case "volunteer":return "志愿者";
                case "children":return "儿童";
                case "infant":return "婴儿";
                case "boy":return "男孩";
                case "girl":return "女孩";
                case "men":return "男性";
                case "women":return "女性";
                case "resident":return "居民";
                case "student":return "学生";
                case "visitor":return "访客";
                case "driver":return "驾驶者";
                case "employee":return "雇员";
                case "respondent":return "受访者";
                case "voter":return "选民";
                default:return "人群";
            }
        }
        static string Sense(Match m) {
            string test=m.Groups["limit"].Value.ToLowerInvariant();
            if(test=="") return m.Groups["side"].Value.Equals("older",StringComparison.OrdinalIgnoreCase)?"至少为":"不超过";
            bool upper=test.Contains("younger");
            if(test.StartsWith("no",StringComparison.Ordinal)) return upper?"至少为":"不超过";
            return upper?"小于":"大于";
        }
        static void Age(string text,Dictionary<string,string> terms) {
            if(text.IndexOf("age",StringComparison.OrdinalIgnoreCase)>=0)
                foreach(Match m in entryAge.Matches(text)) {
                    string stage=m.Groups["when"].Value.ToLowerInvariant();
                    if(stage=="" && !m.Groups["stage"].Success) continue;
                    if(stage!="" && stage!="baseline" && stage!="diagnosis" &&
                       Regex.IsMatch(Clause(text,m),@"(?i)\b(?:school|college|tuition|campus|airport|border|immigrants?|visas?)\b")) continue;
                    string point=stage==""||stage=="baseline"?"基线":stage=="diagnosis"?"确诊时":"入组时";
                    string stat=m.Groups["stat"].Value.Equals("median",StringComparison.OrdinalIgnoreCase)?"中位":"平均";
                    string measurement=point+stat+"年龄";
                    string tail=text.Substring(m.Index+m.Length);
                    var value=Regex.Match(tail,@"(?i)^(?: was| is| of| *[:=]) *(?<age>"+ageNum+@") years?\b(?![-\w]| (?:after|before|since|earlier|prior|younger|older|lower|higher|less|more|apart|above|below|longer|shorter|greater|different|later|between)\b)");
                    if(value.Success) terms[m.Value+value.Value]=measurement+"为 "+value.Groups["age"].Value+" 岁";
                    else terms[m.Value]=measurement;
                }
            if(text.IndexOf("older",StringComparison.OrdinalIgnoreCase)<0 && text.IndexOf("younger",StringComparison.OrdinalIgnoreCase)<0) return;
            foreach(Match file in Regex.Matches(text,@"(?i)\b(?<noun>files?|records?|backups?|logs?|documents?) older than (?<n>\d+(?:\.\d+)?) years?\b")) {
                string name=file.Groups["noun"].Value.ToLowerInvariant().TrimEnd('s');
                string label=name=="record"?"记录":name=="file"?"档案":name=="backup"?"备份":name=="log"?"日志":"文档";
                var owner=Regex.Match(text.Substring(0,file.Index),@"(?i)\b(?<name>"+person+@") with $");
                if(owner.Success) terms[owner.Value+file.Value]=label+"年限超过"+file.Groups["n"].Value+"年的"+Person(owner.Groups["name"].Value);
                else terms[file.Value]="年限超过"+file.Groups["n"].Value+"年的"+label;
            }
            foreach(Match m in ages.Matches(text)) {
                string subject=m.Groups["who"].Value;
                string label=Person(subject);
                string unit=m.Groups["unit"].Value.ToLowerInvariant().TrimEnd('s');
                string measure=unit=="month"?"个月":unit=="week"?"周":unit=="day"?"天":"岁";
                string age="年龄"+Sense(m)+m.Groups["years"].Value+measure;
                string verb=m.Groups["predicate"].Value.Trim();
                bool pre=verb=="" || verb.StartsWith("who ",StringComparison.OrdinalIgnoreCase);
                string key=m.Value;
                var none=Regex.Match(text.Substring(0,m.Index),@"(?i)\bnone of the $");
                if(none.Success && !pre) {
                    terms[none.Value+key]="没有"+label+age;continue;
                }
                var enrolled=Regex.Match(text.Substring(m.Index+m.Length),@"(?i)^ at enrol(?:l)?ment\b");
                if(enrolled.Success && Regex.IsMatch(Clause(text,m),@"(?i)\b(?:patients?|participants?|cohorts?|trials?|questionnaires?|clinical|stud(?:y|ies))\b") &&
                   !Regex.IsMatch(Clause(text,m),@"(?i)\b(?:students?|school|college|pupils?|class|tuition|campus)\b")) {
                    key+=enrolled.Value;
                    age="入组时"+age;
                }
                terms[key]=pre?age+"的"+label:label+age;
            }
        }
        // Normalise only an explicit equivalent, and only for the comparison.
        // A missing year, an inverted boundary, a second negation and a numeric
        // disagreement must still trigger the normal review path.
        internal static string ComparableSource(string text,string result,out bool suspect) {
            suspect=false;
            if(text.Contains("折") && (result.Contains("%") || result.Contains("％")))
                text=offerText.Replace(text,m=>m.Groups["rate"].Success?Discount(m):m.Value);
            if(text.IndexOf("older",StringComparison.OrdinalIgnoreCase)<0 && text.IndexOf("younger",StringComparison.OrdinalIgnoreCase)<0) return text;
            var matches=ages.Matches(text);
            if(matches.Count!=1) return text;
            var part=matches[0];
            string unit=part.Groups["unit"].Value.ToLowerInvariant().TrimEnd('s');
            string measure=unit=="month"?"个月":unit=="week"?"周":unit=="day"?"天":"岁";
            if(Regex.Matches(result,@"\d\s*"+measure).Count!=1) return text;
            string value=part.Groups["years"].Value;
            string number=@"(?<![\d.])"+Regex.Escape(value)+@"\s*"+measure;
            if(!Regex.IsMatch(result,number)) return text;
            string meaning=Sense(part);
            string correct=meaning=="至少为"?"至少(?:为)?|不低于|不少于|大于等于|达到|满":
                meaning=="不超过"?"不超过|至多(?:为)?|不大于|小于等于":
                meaning=="大于"?"大于|超过|高于":"小于|未满|低于|不到|不满";
            bool ok=Regex.IsMatch(result,@"(?<![不未没非])(?:"+correct+@")\s*"+number) ||
                meaning=="至少为" && Regex.IsMatch(result,number+@"(?:或|及)以上") ||
                meaning=="不超过" && Regex.IsMatch(result,number+@"(?:或|及)以下");
            if(!ok) {
                suspect=Regex.IsMatch(result,@"(?:超过|[低高大小]于|至[多少]|[未不]满)\s*"+number+"|"+number+@"(?:或|及)?以[上下]");
                return text;
            }
            string test=part.Value;
            if(!part.Groups["unit"].Success)
                test=test.Insert(part.Groups["years"].Index+value.Length-part.Index," years");
            test=Regex.Replace(test,@"(?i)\b(?:no|not) (?:older|younger) than\b","age limit");
            return text.Substring(0,part.Index)+test+text.Substring(part.Index+part.Length);
        }
        const string customer=@"(?:新(?:用户|客户|顾客|会员))?";
        const string first=@"(?:首单|首次下单|第一笔订单)";
        const string deal=@"(?:即|就)?可?(?:打|享受?)(?<rate>[一二三四五六七八九])折(?:优惠|折扣)?";
        static readonly Regex offerText=new Regex(@"(?<new>"+customer+")"+first+@"(?:(?<free>免运费|包邮)|"+deal+@")");
        static string Discount(Match m) {
            return (90-10*"一二三四五六七八九".IndexOf(m.Groups["rate"].Value[0]))+"%";
        }
        static void Shopping(string text,Dictionary<string,string> terms) {
            if(!Regex.IsMatch(text,@"首单|下单|购物|立省|优惠|订单")) return;
            // Keep the offer together. A Chinese 折 is the fraction paid.
            // Only a single, explicit digit and an unambiguous retail context
            // qualify. Never change a bare percentage or a range.
            foreach(Match match in offerText.Matches(text)) {
                if(match.Index!=0 && " \r\n，,。！？；：:".IndexOf(text[match.Index-1])<0) continue;
                string audience=match.Groups["new"].Value;
                string subject=audience==""?"":audience=="新会员"?"new members ":audience=="新用户"?"new users ":"new customers ";
                string offer=match.Groups["free"].Success?"free shipping":
                    Discount(match)+" off";
                string line=subject+"get "+offer+(match.Groups["free"].Success?" on":"")+(subject==""?" your first order":" their first order");
                terms[match.Value]=match.Index==0?Char.ToUpperInvariant(line[0])+line.Substring(1):line;
            }
            foreach(Match stack in Regex.Matches(text,@"(?:不可|不能|无法|不得)与其[他它](?:优惠|折扣)(?:叠加|同时使用|同时享受)"))
                terms[stack.Value]="this offer cannot be combined with other discounts";
            foreach(Match order in Regex.Matches(text,@"(?<when>现在|今日|今天|本周|本月|立即)?下单[，, ]*(?:即?可)?(?<save>立省|节省|(?:最多|最高)可?节?省|立即省|省下)(?=\s*[¥￥$]?\s*\d)")) {
                string when=order.Groups["when"].Value;
                string time=when==""?"":when=="本周"?" this week":when=="本月"?" this month":when=="今日"||when=="今天"?" today":" now";
                string extra=order.Groups["save"].Value.StartsWith("最",StringComparison.Ordinal)?" up to":"";
                string value=(order.Index==0?"Order":"order")+time+" and save"+extra;
                var amount=Regex.Match(text.Substring(order.Index+order.Length),@"^(?<n>[0-9]{1,6}(?:\.\d{1,2})?) *元");
                if(amount.Success) terms[order.Value+amount.Value]=value+" "+amount.Groups["n"].Value+" yuan";
                else terms[order.Value]=value;
            }
            foreach(Match word in Regex.Matches(text,@"(?:结账时)?立省(?=\s*[¥￥$]?\s*\d)"))
                terms[word.Value]=word.Value=="立省"?"save":"save at checkout";
        }
        // A slot such as [QG0] removes the clue that the subject is a
        // person or a hospital unit. Include a closely bound classifier or
        // referral phrase in the same slot when the dictionary is explicit.
        const string shortCount=@"one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|[0-9]{1,5}";
        static readonly string[] smallCounts={"one","two","three","four","five","six","seven","eight","nine","ten","eleven","twelve"};
        static readonly string[] writtenCounts={"一","两","三","四","五","六","七","八","九","十","十一","十二"};
        static string CountLabel(string amount) {
            int i=Array.IndexOf(smallCounts,amount.ToLowerInvariant());
            return i<0?amount:writtenCounts[i];
        }
        static readonly Regex practitioner=new Regex(
            @"(?<![A-Za-z0-9_.,/\-])(?=(?<bound>(?<det>an?|each|another|"+shortCount+@") (?<role>(?:[a-z]+ ){0,3}?(?:[a-z]+(?:iatrician|ist)|physician|[a-z]*surgeon|dentist)s?)\b))",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex hospitalUnit=new Regex(@"\bdepartments?\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex fromUnit=new Regex(
            @"\b(?:(?<origin>reports?|referrals?|results?|records?|requests?|samples?|specimens?) from (?:the )?|(?<both>both) |(?<![0-9.,/\-])(?<amount>"+shortCount+@") )\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string DepartmentName(string text,Match head,out string label,out int start) {
            // Locate the longest actual title on either side of "department".
            // Match the preposition separately so it cannot absorb the title.
            start=head.Index;
            label=head.Value;
            foreach(bool right in new[]{true,false}) {
                string words=right?
                    Regex.Match(text.Substring(head.Index+head.Length),@"(?i)^ of [a-z]+(?: [a-z]+){0,3}\b").Value:
                    Regex.Match(text.Substring(0,head.Index),@"(?i)\b(?:[a-z]+ ){1,4}\z").Value;
                label=right?head.Value+words:words+head.Value;
                while(label.Contains(" ")) {
                    string value=Lexicon.Specialty(label);
                    if(value!=null && value.EndsWith("科",StringComparison.Ordinal)) {
                        if(!right) start-=label.Length-head.Length;
                        return value;
                    }
                    label=right?label.Substring(0,label.LastIndexOf(' ')):label.Substring(label.IndexOf(' ')+1);
                }
            }
            return null;
        }
        static void ClinicalSlots(string text,Dictionary<string,string> terms) {
            bool place=Regex.IsMatch(text,@"(?i)\b(?:waiting room|admission|discharge)\b");
            var signals=place?new List<int>():null;
            foreach(Match m in practitioner.Matches(text)) {
                string title=m.Groups["role"].Value;
                string role=Lexicon.Specialty(title.EndsWith("s",StringComparison.OrdinalIgnoreCase)?title.Substring(0,title.Length-1):title);
                if(role==null || !Regex.IsMatch(role,@"(?:医生|专家|医师|牙医|药师)$")) continue;
                if(place) signals.Add(m.Index);
                string det=m.Groups["det"].Value.ToLowerInvariant();
                if(Regex.IsMatch(det,@"^(?:each|another|an?|one)$") && title.EndsWith("s",StringComparison.OrdinalIgnoreCase)) continue;
                string people=det=="each"?"每位":det=="another"?"另一名":det=="a" || det=="an"?"一名":CountLabel(det)+"名";
                terms[m.Groups["bound"].Value]=people+role;
            }
            if(text.IndexOf("department",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(Match m in hospitalUnit.Matches(text)) {
                    string label;
                    int start;
                    string unit=DepartmentName(text,m,out label,out start);
                    if(unit==null) continue;
                    if(place) signals.Add(m.Index);
                    var origin=fromUnit.Match(text.Substring(0,start));
                    if(!origin.Success) continue;
                    if(origin.Groups["both"].Success && label.EndsWith("departments",StringComparison.OrdinalIgnoreCase) &&
                       Regex.IsMatch(text.Substring(start+label.Length),@"^\s*(?:[.,;!?]|$)"))
                        terms[origin.Value+label]="两个"+unit;
                    else if(origin.Groups["amount"].Success && label.EndsWith("departments",StringComparison.OrdinalIgnoreCase))
                        terms[origin.Value+label]=CountLabel(origin.Groups["amount"].Value)+"个"+unit;
                    else if(origin.Groups["origin"].Success) {
                        string item=origin.Groups["origin"].Value.TrimEnd('s','S').ToLowerInvariant();
                        string noun=item=="report"?"报告":item=="result"?"结果":item=="referral"?"转诊":
                            item=="record"?"记录":item=="request"?"请求":item=="sample"?"样本":"标本";
                        terms[origin.Value+label]="来自"+unit+"的"+noun;
                    }
                }
            }
            if(!place) return;
            foreach(Match m in Regex.Matches(text,@"(?i)\b(?:the waiting room|waiting room|(?:at|on|upon) (?:admission|discharge))\b")) {
                string clause=Clause(text,m);
                bool inHospital=false;
                foreach(int p in signals) {
                    int a=Math.Min(p,m.Index),b=Math.Max(p,m.Index);
                    if(b-a<170 && !Regex.IsMatch(text.Substring(a,b-a),@"[.!?;\n]")) {inHospital=true;break;}
                }
                if((!inHospital && !Regex.IsMatch(clause,@"(?i)\b(?:patients?|hospitals?|inpatients?|outpatients?|nurses?|wards?|clinics?|physicians?|clinicians?|admitted|readmitted)\b")) ||
                   Regex.IsMatch(clause,@"(?i)\b(?:trains?|stations?|airports?|terminals?|flights?|platforms?|students?|schools?|colleges?|enrolment|scholarships?|military|army|charges?|batteries)\b")) continue;
                string name=m.Value.ToLowerInvariant();
                if(Regex.Matches(text,@"(?i)\b"+Regex.Escape(m.Value)+@"\b").Count==1)
                    terms[m.Value]=name.EndsWith("room")?"候诊室":name.EndsWith("admission")?"入院时":"出院时";
            }
        }
        // A prevalence may count people who do something. The head noun,
        // not the presence of a health term elsewhere, determines this use.
        // Reject modifiers of a disease ("alcohol use disorder") and shared
        // hints when more than one prevalence occurs in the request.
        const string habits=@"(?:(?:regular|frequent|daily|weekly|recent|current|ever|past[- ]month|occasional|habitual|heavy|excessive)\s+){0,2}"+
            @"(?:(?:(?:fast[-‐‑– ]?food|ultra[- ]processed foods?|sugar[- ]sweetened beverages?|soft drinks?|energy drinks?|coffee|tea|alcohol|fruit(?: and vegetables?)?|vegetables?|dietary supplements?|tobacco|cigarettes?|e[- ]?cigarettes?|cannabis|contraceptives?|antibiotics?|medications?|smartphones?|internet|social media|seat[- ]?belts?|helmets?|masks?|condoms?)\s+(?:consumption|intake|use|usage))|"+
            @"(?:cigarette |tobacco |e[- ]?cigarette )?smoking|vaping|binge drinking|physical (?:in)?activity|sedentary behaviou?r|exercise|breakfast skipping|skipping breakfast|breastfeeding)";
        const string habitEnd=@"(?=$|[,.;:!?()，。：；！？]|\s+(?:among|in|across|within|by|at|from|during|between|over|before|after|rose|fell|was|is|has|had|increased|decreased|varied|declined|will|did|may|can|remained|compared)\b)";
        static readonly Regex prevalence=new Regex(@"\bprevalence\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex habitAfter=new Regex(@"^\s+(?:of|and\s+(?:(?:risk\s+)?factors\s+(?:associated with|for)|(?:determinants|predictors|correlates|patterns|trends)\s+of))\s+"+
            habits+habitEnd,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex habitBefore=new Regex(@"\b"+habits+@"\s+$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex habitTail=new Regex("^"+habitEnd,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static bool EndsBehaviour(string text,int offset) {
            return habitTail.IsMatch(text.Substring(offset,Math.Min(text.Length-offset,48)));
        }
        static void BehaviourPrevalence(string text,Dictionary<string,string> terms) {
            if(text.IndexOf("prevalence",StringComparison.OrdinalIgnoreCase)<0) return;
            Match m=prevalence.Match(text);
            if(!m.Success || m.NextMatch().Success) return;
            int end=m.Index+m.Length;
            // A fixed indicator can cover the entire phrase. Preserve LBW
            // only if the source itself uses it. Do not expand abbreviations
            // in unrelated fields (IPV can also name a vaccine).
            string left=text.Substring(Math.Max(0,m.Index-120),Math.Min(m.Index,120));
            string right=text.Substring(end,Math.Min(text.Length-end,168));
            var low=Regex.Match(right,@"(?i)^(?:\s+rate)?\s+(?:of|for)\s+(?:(?<short>LBW)|low[- ]birth[- ]weight)"+habitEnd);
            if(low.Success && (!low.Groups["short"].Success || Regex.IsMatch(text,@"(?i)\b(?:birth|newborns?|neonates?|infants?|babies|neonatal)\b"))) {
                terms[m.Value+low.Value]="低出生体重率"+(low.Groups["short"].Success?"（"+low.Groups["short"].Value+"）":"");
                return;
            }
            var feature=Regex.Match(left,@"(?i)\bfeature\s+$");
            if(feature.Success && Regex.IsMatch(text,@"(?i)\b(?:datasets?|data sets?|attributes?|records?|demographic|samples?|predictors?)\b")) {
                terms[feature.Value+m.Value]="特征出现比例";
                return;
            }
            bool harm=Regex.IsMatch(text,@"(?i)\b(?:partner[- ]?cohabiting|abuse|violence|married|help[- ]seeking|justification|victims?|survivors?)\b") &&
                !Regex.IsMatch(text,@"(?i)\b(?:polio\w*|vaccin\w*|immuniz\w*|immunis\w*)\b");
            if((Regex.IsMatch(left,@"(?i)\b(?:(?:intimate partner|physical|domestic|sexual|interpersonal) violence|harassment|bullying|neglect|emotional abuse)\s+$") && EndsBehaviour(text,end)) ||
                (harm && Regex.IsMatch(left,@"\b(?:IPV|DV)\s+$") && EndsBehaviour(text,end)) ||
                Regex.IsMatch(right,@"(?i)^\s+(?:of|in)(?:\s+(?:women[’']s|men[’']s|reported|self[- ]reported|lifetime|past[- ]year|recent|repeated|childhood)){0,3}\s+(?:experience of |experiencing )?(?:physical |domestic |sexual |emotional |psychological |verbal |workplace |school |online |intimate partner )?(?:violence|abuse|bullying|harassment|physical DV)"+habitEnd) ||
                Regex.IsMatch(right,@"(?i)^\s+of\s+(?:participants|patients|students|adults|children|respondents|women|men|people|workers)\s+(?:who|reporting|using|living)\b")) {
                terms[m.Value]="比例";
                return;
            }
            if(habitAfter.IsMatch(text.Substring(end,Math.Min(text.Length-end,192))) ||
               (EndsBehaviour(text,end) && habitBefore.IsMatch(text.Substring(Math.Max(0,m.Index-112),Math.Min(m.Index,112)))))
                terms[m.Value]="比例";
        }
        internal static void Add(string text,Dictionary<string,string> terms,bool reverse,bool native) {
            if(reverse) {
                if(native) Shopping(text,terms);
                return;
            }
            if(native) ClinicalSlots(text,terms);
            BehaviourPrevalence(text,terms);
            // Keep a printed staging abbreviation and any adjacent
            // edition digits together. Do not assign a meaning to a
            // detached digit or superscript citation.
            if(text.IndexOf("tum",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(Match part in Regex.Matches(text,
                    @"\b(?i:tumou?r(?:[-‐‑]|,?\s+)node(?:[-‐‑]|,?\s+)metastasis)\s*\(TNM\)(?<num>\d{1,2})?(?![A-Za-z0-9])")) {
                    terms[part.Value]="原发肿瘤、区域淋巴结及远处转移（TNM）"+part.Groups["num"].Value;
                }
                if(Regex.IsMatch(text,@"(?i)\b(?:colorectal|colon|rectal)\s+(?:cancers?|carcinomas?|adenocarcinomas?|tumou?rs?)\b")) {
                    foreach(Match part in Regex.Matches(text,@"(?i)\btumou?r deposits?\b"))
                        terms[part.Value]="淋巴结外肿瘤结节";
                }
            }
            // A setting never implies the nature of harassment. Use the
            // explicit modifier and leave other qualifiers in context.
            if(text.IndexOf("harassment",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(Match part in Regex.Matches(text,@"(?i)\b(?:(?:workplace|online|sexual|verbal) )?harassment\b")) {
                    var key=part.Value.ToLowerInvariant();
                    terms[part.Value]=key=="workplace harassment"?"职场骚扰":
                        key=="sexual harassment"?"性骚扰":key=="online harassment"?"网络骚扰":
                        key=="verbal harassment"?"言语骚扰":"骚扰";
                }
            }
            Orders(text,terms,native);
            Centers(text,terms);
            Age(text,terms);
        }
    }

    internal static partial class Lexicon {
        // Called only while collecting preferred QuickGloss terms under
        // the lexicon lock. Initialize once through the same dictionary path
        // used by the ordinary longest-match pass on the first lookup.
        internal static string Specialty(string key) {
            if(quick==null) {
                var source=Source("quick");
                if(source==null) return null;
                QuickTerms("",new Dictionary<string,string>(),source,false);
            }
            string[] row;
            if(quick.TryGetValue(key,out row) || key.EndsWith("departments",StringComparison.OrdinalIgnoreCase) &&
                quick.TryGetValue(key.Substring(0,key.Length-1),out row)) return row[1];
            return null;
        }
    }
}
