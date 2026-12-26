using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace QuickGloss {
    // Treat base-ten scale names as notation, never as exchange rates.
    // Move the decimal point on digit strings to avoid floating point
    // rounding, including for negative and very large monetary figures.
    internal static class Magnitude {
        const string zh=@"(?:万亿|萬億|千亿|百亿|十亿|千万|百万|十万|亿|億|万|萬)";
        const string en=@"(?i:trillion|billion|million|thousand)(?![A-Za-z])";
        const string before=@"(?:US\$|HK\$|[$£€￥¥]|CNY|RMB|USD|EUR|JPY|GBP|HKD|人民币)";
        const string after=@"(?:人民币元|元人民币|人民币|港元|美元|美金|欧元|日元|英镑|元|(?i:U\.?S\.? dollars?|yuan|yen|euros?|pounds? sterling|pounds?|Hong Kong dollars?|dollars?|CNY|RMB|USD|EUR|JPY|GBP|HKD)(?![A-Za-z]))";
        const string lead=@"(?<![A-Za-z\d.])(?<sign>[−+\-])?(?:(?<pre>"+before+@")[ \t]*)?(?<count>"+Measurement.Digits+@")";
        const string tail=@"(?:[ \t]*(?<currency>"+after+@"))?";
        internal const string Chinese=@"(?<scaled>"+lead+@"[ \t]*(?<scale>"+zh+@")(?!分之|[一二三四五六七八九十百千万亿零〇\d])"+tail+")";
        internal const string EnglishScale=@"(?<scaleEnglish>"+lead+@"[ \t]*(?<scale>"+en+@")"+tail+")";
        static readonly Regex value=new Regex(lead+@"(?:[ \t]*(?<scale>"+zh+@"(?!分之|[一二三四五六七八九十百千万亿零〇\d])|"+en+@"))?"+tail);
        static readonly Regex hasScale=new Regex(@"\d[ \t]*(?:"+zh+"|"+en+")");
        static readonly Regex range=new Regex(@"(?i)\d\s*(?:[−\-~–—～至到]|to|and)\s*$");
        static readonly Dictionary<string,int> exponents=new Dictionary<string,int> {
            {"万",4},{"萬",4},{"十万",5},{"百万",6},{"千万",7},{"亿",8},{"億",8},{"十亿",9},{"百亿",10},{"千亿",11},
            {"万亿",12},{"萬億",12},{"thousand",3},{"million",6},{"billion",9},{"trillion",12}
        };
        internal static bool Present(string s) {return s!=null && hasScale.IsMatch(s);}
        // Treat currency as part of an amount, without guessing from the
        // source language or performing any conversion. The common single
        // character 元 also begins unrelated words like 元素 and 元件.
        internal const string Money=@"(?<cash>(?<![A-Za-z0-9.,])(?<sign>[−+\-])?(?:人民币[ \t]*)?"+
            @"(?<count>"+Measurement.Digits+@")[ \t]*(?<currency>人民币元|元人民币|美元|美金|港元|欧元|日元|英镑|元(?![一二三四五六七八九十0-9](?:次|阶)|件|素|数据|音|组|气|旦|年|帅|宇宙|语言|字符|函数|方程|多项式)))";
        static readonly Regex money=new Regex(Money,RegexOptions.CultureInvariant);
        static readonly Regex currencyWord=new Regex(@"(?i)\b(?:yuan|US dollars?|HKD|CNY|RMB|USD|JPY|EUR|GBP)\b");
        internal static bool ExplicitMoney(string text) {
            return text!=null && (text.IndexOf('元')>=0 || text.Contains("美金") || text.Contains("英镑")) && money.IsMatch(text);
        }
        internal static string MoneyInEnglish(Match m) {
            string unit=Currency(m),number=m.Groups["count"].Value;
            bool one=Regex.IsMatch(number,@"^1(?:\.0+)?$");
            string name=unit=="CNY"?"yuan":unit=="JPY"?"yen":unit=="USD"?"US dollar":
                unit=="HKD"?"Hong Kong dollar":unit=="EUR"?"euro":unit=="GBP"?"pound":null;
            if(name==null || number.Length>38) return m.Value;
            return m.Groups["sign"].Value+number+" "+name+(one || unit=="CNY" || unit=="JPY"?"":"s");
        }
        static string Currency(Match m) {
            string unit=m.Groups["currency"].Value;
            if(unit=="") unit=m.Groups["pre"].Value;
            switch(unit.ToLowerInvariant().Replace(".","")) {
                case "元":case "元人民币":case "人民币元":case "人民币":case "yuan":case "rmb":case "cny":case "￥":return "CNY";
                case "美金":case "美元":case "$":case "us$":case "usd":case "us dollar":case "us dollars":case "dollars":case "dollar":return "USD";
                case "hong kong dollar":case "hong kong dollars":case "港元":case "hk$":case "hkd":return "HKD";
                case "英镑":case "£":case "pound":case "pounds":case "pounds sterling":case "pound sterling":case "gbp":return "GBP";
                case "欧元":case "€":case "euro":case "euros":case "eur":return "EUR";
                case "日元":case "yen":case "jpy":return "JPY";
                default:return unit;
            }
        }
        static string Shift(string number,int places) {
            string n=number.Replace(",","");
            int ix=n.IndexOf('.');
            if(ix<0) ix=n.Length;
            n=n.Replace(".","");
            ix+=places;
            if(ix<0) {n=new String('0',-ix)+n;ix=0;}
            if(ix>n.Length) n=n.PadRight(ix,'0');
            string major=n.Substring(0,ix).TrimStart('0');
            string minor=n.Substring(ix).TrimEnd('0');
            return (major==""?"0":major)+(minor==""?"":"."+minor);
        }
        static string Expanded(Match m) {
            int places;
            exponents.TryGetValue(m.Groups["scale"].Value.ToLowerInvariant(),out places);
            return Shift(m.Groups["count"].Value,places);
        }
        // Mixed shorthand like "3 to 5 million" has a shared multiplier.
        // Keep that whole expression in the translation model's context.
        internal static bool Eligible(string text,Match m) {
            if(!m.Groups["scale"].Success || m.Groups["count"].Length>38 ||
                m.Index>0 && text[m.Index-1]==',' && m.Index>1 && Char.IsDigit(text[m.Index-2])) return false;
            var previous=text.Substring(Math.Max(0,m.Index-20),Math.Min(m.Index,20));
            return !range.IsMatch(previous+(m.Groups["sign"].Success?m.Groups["sign"].Value:""));
        }
        internal static string English(string text,Match m) {
            if(!Eligible(text,m)) return m.Value;
            string expanded=Expanded(m),unit=Currency(m);
            int n=expanded.Split('.')[0].Length;
            int divisor=n>=13?12:n>=10?9:n>=7?6:n>=4?3:0;
            string number=Shift(expanded,-divisor);
            string label=divisor==12?" trillion":divisor==9?" billion":divisor==6?" million":divisor==3?" thousand":"";
            string suffix=unit=="CNY"?" yuan":unit=="USD"?" US dollars":unit=="EUR"?" euros":unit=="GBP"?" pounds":
                unit=="JPY"?" yen":unit=="HKD"?" Hong Kong dollars":unit==""?"":" "+unit;
            return m.Groups["sign"].Value+number+label+suffix;
        }
        internal static string ToChinese(string text,Match m) {
            if(!Eligible(text,m)) return m.Value;
            string expanded=Expanded(m),unit=Currency(m);
            int n=expanded.Split('.')[0].Length;
            int places=n>=13?12:n>=9?8:n>=5?4:0;
            string label=places==12?"万亿":places==8?"亿":places==4?"万":"";
            string suffix=unit=="CNY"?"元":unit=="USD"?"美元":unit=="EUR"?"欧元":unit=="GBP"?"英镑":
                unit=="JPY"?"日元":unit=="HKD"?"港元":unit;
            if(m.Groups["pre"].Value=="$" && m.Groups["currency"].Value=="")
                return m.Groups["sign"].Value+"$"+Shift(expanded,-places)+label;
            return m.Groups["sign"].Value+Shift(expanded,-places)+label+suffix;
        }
        internal static IEnumerable<KeyValuePair<string,string>> Hints(string text,int direction) {
            if(!Present(text)) yield break;
            foreach(Match m in Regex.Matches(text,direction==2?Chinese:EnglishScale)) {
                if(!Eligible(text,m)) continue;
                string translated=direction==2?English(text,m):ToChinese(text,m);
                if(translated!=m.Value) yield return new KeyValuePair<string,string>(m.Value,translated);
            }
        }
        internal static string ExpandForModel(string text) {
            if(!Present(text)) return money.Replace(text,MoneyInEnglish);
            return value.Replace(text,m=>{
                if(!Eligible(text,m)) return m.Value;
                string pre=m.Groups["pre"].Value,post=m.Groups["currency"].Value;
                if(pre.Length>0 && Char.IsLetter(pre[pre.Length-1]) && pre!="人民币") pre+=" ";
                if(post.Length>0 && post[0]<128) post=" "+post;
                return m.Groups["sign"].Value+pre+Expanded(m)+post;
            });
        }
        static string Key(Match m) {
            string unit=Currency(m);
            return m.Groups["sign"].Value.Replace('−','-')+Expanded(m)+(unit==""?"":" "+unit);
        }
        static bool MatchAll(Match[] source,Match[] target) {
            var counts=target.Select(Key).ToList();
            foreach(var amount in source.Where(m=>m.Groups["scale"].Success))
                if(!counts.Remove(Key(amount))) return false;
            return true;
        }
        // This normalized representation is for review only. Leave the
        // original source and final translation visible without substitution.
        internal static bool Align(ref string a,ref string b) {
            bool ordinary=!Present(a) && !Present(b);
            if(ordinary && !ExplicitMoney(a) && !ExplicitMoney(b) && !currencyWord.IsMatch(a) && !currencyWord.IsMatch(b)) return true;
            var source=value.Matches(a).Cast<Match>().ToArray();
            var target=value.Matches(b).Cast<Match>().ToArray();
            if(ordinary) {
                // Equal numerals with a different currency are still a loss.
                // Never treat an unqualified pound weight as a currency cue.
                var left=source.Where(m=>Currency(m)!="").Select(Key).OrderBy(s=>s,StringComparer.Ordinal);
                var right=target.Where(m=>Currency(m)!="").Select(Key).OrderBy(s=>s,StringComparer.Ordinal);
                if(!left.SequenceEqual(right)) return false;
            }
            if(!MatchAll(source,target) || !MatchAll(target,source)) return false;
            a=value.Replace(a,m=>m.Groups["scale"].Success || Currency(m)!=""?Key(m):m.Value);
            b=value.Replace(b,m=>m.Groups["scale"].Success || Currency(m)!=""?Key(m):m.Value);
            return true;
        }
        internal static bool Matches(string source,string target) {
            return target!=null && Align(ref source,ref target);
        }
    }
}
