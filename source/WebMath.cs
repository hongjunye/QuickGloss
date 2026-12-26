using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HtmlAgilityPack;

namespace QuickGloss {
    internal static partial class WebSource {
        // A plain text equivalent for presentation MathML. Keep operands
        // and grouping together. Never execute annotations or use an
        // alternative representation as another copy of the expression.
        static class MathText {
            static string Kind(HtmlNode node) {
                string tag=node.Name;
                return tag.StartsWith("mml:",StringComparison.Ordinal)?tag.Substring(4):tag;
            }
            static bool Skip(HtmlNode node) {
                string name=Kind(node);
                return name=="annotation" || name=="annotation-xml" || name=="mphantom" ||
                    name=="script" || name=="style" || name=="noscript" || ArticleParser.Invisible(node);
            }
            // Some JATS exports contain only the TeX source, wrapped
            // in a complete document with page margins and font sizes.
            // This bounded reader only produces text. Unsupported syntax
            // stays verbatim, without running macros or resolving files.
            sealed class Tex {
                readonly string source;
                int at;
                Tex(string value) {source=value;}
                static readonly Dictionary<string,string> symbols=new Dictionary<string,string>(StringComparer.Ordinal) {
                    {"alpha","α"},{"beta","β"},{"gamma","γ"},{"delta","δ"},{"epsilon","ϵ"},{"varepsilon","ε"},
                    {"zeta","ζ"},{"eta","η"},{"theta","θ"},{"vartheta","ϑ"},{"iota","ι"},{"kappa","κ"},
                    {"lambda","λ"},{"mu","μ"},{"nu","ν"},{"xi","ξ"},{"pi","π"},{"rho","ρ"},{"sigma","σ"},
                    {"tau","τ"},{"upsilon","υ"},{"phi","ϕ"},{"varphi","φ"},{"chi","χ"},{"psi","ψ"},{"omega","ω"},
                    {"Gamma","Γ"},{"Delta","Δ"},{"Theta","Θ"},{"Lambda","Λ"},{"Xi","Ξ"},{"Pi","Π"},
                    {"Sigma","Σ"},{"Upsilon","Υ"},{"Phi","Φ"},{"Psi","Ψ"},{"Omega","Ω"},
                    {"partial","∂"},{"int","∫"},{"sum","∑"},{"prod","∏"},{"infty","∞"},{"times","×"},
                    {"cdot","·"},{"bullet","•"},{"leq","≤"},{"le","≤"},{"geq","≥"},{"ge","≥"},{"pm","±"},
                    {"mp","∓"},{"approx","≈"},{"neq","≠"},{"ne","≠"},{"equiv","≡"},{"sim","∼"},
                    {"prime","′"},{"to","→"},{"rightarrow","→"},{"leftarrow","←"},{"propto","∝"},
                    {"nabla","∇"},{"ldots","…"},{"cdots","⋯"},{"langle","⟨"},{"rangle","⟩"},
                    {"sin","sin "},{"cos","cos "},{"exp","exp "},{"log","log "},{"ln","ln "},{"tan","tan "},
                    {"quad"," "},{"qquad"," "},{";"," "},{","," "},{"!",""},{":",""},{" "," "},
                    {"{","{"},{"}","}"},{"%","%"},{"&","&"},{"_","_"},{"|","‖"},{"\\"," ; "},
                    {"big",""},{"bigg",""},{"Big",""},{"Bigg",""},{"left",""},{"right",""},{"nonumber",""}
                };
                static string Strip(string s,string left,string right) {
                    return s.Length>left.Length+right.Length && s.StartsWith(left,StringComparison.Ordinal) &&
                        s.EndsWith(right,StringComparison.Ordinal)?s.Substring(left.Length,s.Length-left.Length-right.Length).Trim():s;
                }
                internal static string Display(string value) {
                    if(value.Length==0 || value.Length>16384) return null;
                    string s=Regex.Replace(WebUtility.HtmlDecode(value),@"\s+"," ").Trim();
                    if(s.StartsWith("[TeX:]",StringComparison.Ordinal)) s=s.Substring(6).Trim();
                    const string start=@"\begin{document}",end=@"\end{document}";
                    if(s.StartsWith(@"\documentclass",StringComparison.Ordinal) || s.StartsWith(start,StringComparison.Ordinal)) {
                        int here=s.IndexOf(start,StringComparison.Ordinal);
                        if(here<0 || !s.EndsWith(end,StringComparison.Ordinal)) return null;
                        s=s.Substring(here+start.Length,s.Length-here-start.Length-end.Length).Trim();
                    }
                    s=Strip(s,"$$","$$");s=Strip(s,"$","$");
                    s=Strip(s,@"\(",@"\)");s=Strip(s,@"\[",@"\]");
                    if(s.Length==0 || s.Length>4096) return null;
                    var reader=new Tex(Strip(s,@"\begin{aligned}",@"\end{aligned}"));
                    try {
                        string result=reader.Sequence(0,false);
                        if(reader.at==reader.source.Length && result.Length>0 && result.Length<=4096) return result;
                    } catch(FormatException) {}
                    return s;
                }
                void Space() {while(at<source.Length && source[at]==' ') at++;}
                string Sequence(int depth,bool nested) {
                    if(depth>32) throw new FormatException();
                    var text=new StringBuilder();
                    while(at<source.Length) {
                        if(source[at]=='}') {
                            if(!nested) throw new FormatException();
                            at++;return text.ToString().Trim();
                        }
                        if(source[at]=='&') {at++;continue;}
                        bool group=source[at]=='{';
                        string term=Atom(depth+1);
                        if(group && at<source.Length && (source[at]=='^' || source[at]=='_') &&
                            term.Length>1 && Regex.IsMatch(term,@"[+−=×/]|(?<=\w)-")) term=Base(term);
                        text.Append(term);
                        if(text.Length>4096) throw new FormatException();
                    }
                    if(nested) throw new FormatException();
                    return text.ToString().Trim();
                }
                string Argument(int depth) {
                    Space();
                    if(at==source.Length || source[at]=='}') throw new FormatException();
                    return Atom(depth+1);
                }
                string Atom(int depth) {
                    if(depth>32) throw new FormatException();
                    char ch=source[at++];
                    if(ch=='{') return Sequence(depth,true);
                    if(ch=='_' || ch=='^') {
                        string arg=Argument(depth);
                        if(String.IsNullOrWhiteSpace(arg)) throw new FormatException();
                        return ch=='^' && arg=="′"?arg:Offset(arg,ch=='^');
                    }
                    if(ch!='\\') {
                        if(ch=='%' || ch=='$' || ch=='#' || Char.IsSurrogate(ch)) throw new FormatException();
                        return ch.ToString();
                    }
                    if(at==source.Length) throw new FormatException();
                    int begin=at;
                    while(at<source.Length && ((source[at]>='a' && source[at]<='z') || (source[at]>='A' && source[at]<='Z'))) at++;
                    if(at==begin) at++;
                    string command=source.Substring(begin,at-begin);
                    Space();
                    string code;
                    if(symbols.TryGetValue(command,out code)) return code;
                    switch(command) {
                        case "mathit":case "mathbf":case "boldsymbol":case "mathrm":case "text":case "operatorname":
                            return Argument(depth);
                        case "it":case "rm":return "";
                        case "frac":case "dfrac":case "tfrac":
                            string a=Argument(depth),b=Argument(depth);
                            if(a.Length==0 || b.Length==0) throw new FormatException();
                            return "("+Base(a)+"/"+Base(b)+")";
                        case "sqrt":
                            if(at<source.Length && source[at]=='[') throw new FormatException();
                            return "√("+Argument(depth)+")";
                        case "hat":case "widehat":case "bar":case "tilde":case "vec":
                            string x=Argument(depth);
                            return Base(x)+(command=="tilde"?"\u0303":command=="bar"?"\u0305":command=="vec"?"\u20d7":"\u0302");
                        case "hspace":
                            if(!Regex.IsMatch(Argument(depth),@"^-?\d+(?:\.\d+)?(?:em|pt|cm|mm)$")) throw new FormatException();
                            return " ";
                        case "xrightarrow":
                            string over=Argument(depth);
                            return over.Length==0?"→":"overset("+over+", →)";
                        default:throw new FormatException();
                    }
                }
            }
            internal static HashSet<HtmlNode> Prepare(HtmlNode body,CancellationToken stop) {
                var prepared=new HashSet<HtmlNode>();
                foreach(var math in body.Descendants().Where(n=>n.Name=="math" || n.Name=="mml:math").ToArray()) {
                    stop.ThrowIfCancellationRequested();
                    if(Skip(math) || math.Ancestors().Any(n=>Kind(n)=="math")) continue;
                    // Keep original visible text on unsupported structures
                    // but suppress metadata, scripts and phantom alignment.
                    foreach(var node in math.Descendants().Where(m=>m.NodeType==HtmlNodeType.Element && Skip(m)).ToArray())
                        node.Remove();
                    int budget=2048;
                    var readable=Linear(math,0,ref budget);
                    if(String.IsNullOrWhiteSpace(readable) || readable.Length>4096) continue;
                    prepared.Add(math);
                    // MathJax renders a glyph tree beside its accessible
                    // MathML. Most glyphs are styled empty elements but
                    // some emit real Greek letters, duplicating operands.
                    var jax=math.Ancestors().Take(3).FirstOrDefault(n=>n.GetClasses().Contains("MathJax"));
                    if(jax!=null && jax.Descendants().Count(n=>Kind(n)=="math")==1) {
                        foreach(var visual in jax.ChildNodes.Where(n=>n.NodeType==HtmlNodeType.Element &&
                            (n.GetClasses().Contains("MJX-TEX") || n.GetClasses().Contains("MJX-MML")) &&
                            !math.Ancestors().Contains(n) && !n.Descendants("img").Any()).ToArray())
                            visual.Remove();
                    }
                    // JATS can expose the very same formula as an image,
                    // MathML and TeX. Keep unrelated images and prose.
                    var parent=math.ParentNode;
                    if(parent.GetClasses().Any(c=>c=="inline-formula" || c=="disp-formula") &&
                        parent.ChildNodes.Count(n=>Kind(n)=="math")==1) {
                        var alternate=parent.Elements("span").Where(n=>n.GetClasses().Contains("tex-math")).ToArray();
                        if(alternate.Length==1) alternate[0].Remove();
                        var pictures=parent.Elements("img").ToArray();
                        if(pictures.Length==1 && pictures[0].GetAttributeValue("alt","")==
                            pictures[0].GetAttributeValue("src","-")) pictures[0].Remove();
                    }
                    math.RemoveAllChildren();
                    math.AppendChild(math.OwnerDocument.CreateTextNode(WebUtility.HtmlEncode(readable)));
                }
                foreach(var node in body.Descendants("span").Where(n=>n.GetAttributeValue("class","").Contains("tex-math")).ToArray()) {
                    stop.ThrowIfCancellationRequested();
                    if(!node.GetClasses().Contains("tex-math") || Skip(node) ||
                        node.Ancestors().Any(n=>Kind(n)=="math") ||
                        node.ChildNodes.Any(n=>n.NodeType==HtmlNodeType.Element &&
                            !(n.Name=="span" && n.GetClasses().Contains("generated") &&
                              n.InnerText.Trim()=="[TeX:]" && !n.ChildNodes.Any(x=>x.NodeType==HtmlNodeType.Element)))) continue;
                    string formula=Tex.Display(node.InnerText);
                    if(String.IsNullOrWhiteSpace(formula)) continue;
                    node.RemoveAllChildren();
                    node.AppendChild(node.OwnerDocument.CreateTextNode(WebUtility.HtmlEncode(formula)));
                    prepared.Add(node);
                }
                return prepared;
            }
            static bool Grouped(string value) {
                if(value.Length<2 || value[0]!='(' || value[value.Length-1]!=')') return false;
                int level=0;
                for(int i=0;i<value.Length;i++) {
                    if(value[i]=='(') level++;
                    if(value[i]==')' && --level<=0) return i==value.Length-1;
                }
                return false;
            }
            static string Base(string value) {
                if(value.Length==1 || Regex.IsMatch(value,@"\A(?:\d+(?:\.\d+)?|[\p{L}][₀-₉₊₋]+)\z") ||
                    Grouped(value)) return value;
                return "("+value+")";
            }
            static string Attr(HtmlNode node,string name,string fallback) {
                string attr=WebUtility.HtmlDecode(node.GetAttributeValue(name,fallback));
                return attr.Length<=16 && !attr.Any(c=>Char.IsControl(c) || Char.IsLetterOrDigit(c))?attr:fallback;
            }
            static string Offset(string value,bool raised) {
                const string digits="0123456789+-−=";
                var chars=raised?"⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁻⁼":"₀₁₂₃₄₅₆₇₈₉₊₋₋₌";
                if(value.Length==0) return "";
                if(value.Length<=32 && value.All(c=>digits.Contains(c)))
                    return String.Concat(value.Select(c=>chars[digits.IndexOf(c)]));
                return (raised?"^":"_")+Base(value);
            }
            static string Linear(HtmlNode node,int depth,ref int budget) {
                if(depth>40 || --budget<0) return null;
                var kind=Kind(node);
                if(node.NodeType==HtmlNodeType.Text)
                    return Clean(((HtmlTextNode)node).Text).Replace("\u2062","·").Replace("\u2061","").Replace("\u2063",",");
                if(kind=="mspace") return " ";
                if(kind=="mtext" && !node.ChildNodes.Any(n=>n.NodeType==HtmlNodeType.Element))
                    return Regex.Replace(WebUtility.HtmlDecode(node.InnerText),@"\s+"," ");
                var parts=node.ChildNodes.Where(n=>n.NodeType==HtmlNodeType.Element ||
                    n.NodeType==HtmlNodeType.Text && !String.IsNullOrWhiteSpace(((HtmlTextNode)n).Text)).ToArray();
                // Empty operators can represent an invisible right fence,
                // e.g. after the rows of a piecewise expression.
                if(parts.Length==0 && (kind=="mo" || kind=="mrow" || kind=="mtd")) return "";
                if(parts.Length==0 || parts.Length>512) return null;
                if(kind=="semantics") return Linear(parts[0],depth+1,ref budget);
                if(kind=="maction") {
                    int index=node.GetAttributeValue("selection",1);
                    return Linear(parts[index>0 && index<=parts.Length?index-1:0],depth+1,ref budget);
                }
                var items=new string[parts.Length];
                int size=0;
                for(int i=0;i<parts.Length;i++) {
                    var part=Linear(parts[i],depth+1,ref budget);
                    if(part==null || (size+=part.Length)>4096) return null;
                    items[i]=part;
                }
                int count=items.Length;
                string first=items[0];
                switch(kind) {
                    case "msup":case "msub":case "munder":
                        return count==2?Base(first)+Offset(items[1],kind=="msup"):null;
                    case "msubsup":case "munderover":
                        return count==3?Base(first)+Offset(items[1],false)+Offset(items[2],true):null;
                    case "mover":
                        if(count!=2) return null;
                        if(first.Length==1 && Regex.IsMatch(items[1],"^[¯‾→^~]$"))
                            return first+"\u0305\u0305\u20d7\u0302\u0303"["¯‾→^~".IndexOf(items[1][0])];
                        return "overset("+items[1]+", "+first+")";
                    case "mfrac":
                        if(count!=2) return null;
                        if(Regex.IsMatch(node.GetAttributeValue("linethickness",""),@"^0(?:\.0+)?(?:px|pt|em)?$"))
                            return "stack("+first+", "+items[1]+")";
                        return "("+Base(first)+"/"+Base(items[1])+")";
                    case "msqrt":return "√("+String.Concat(items)+")";
                    case "mroot":return count==2?"root("+first+", "+items[1]+")":null;
                    case "mfenced":
                        string sep=Attr(node,"separators",",").Replace(" ","");
                        var text=new StringBuilder(Attr(node,"open","("));
                        for(int i=0;i<count;i++) {
                            if(i>0 && sep.Length>0) text.Append(sep[Math.Min(i-1,sep.Length-1)]);
                            text.Append(items[i]);
                        }
                        return text.Append(Attr(node,"close",")")).ToString();
                    case "mtr":case "mlabeledtr":return String.Join(", ",items);
                    case "mtable":return "["+String.Join(" ; ",items)+"]";
                    case "math":case "mstyle":case "mrow":case "mtd":
                    case "mi":case "mn":case "mo":case "ms":case "mtext":
                    case "mpadded":case "menclose":case "span":
                        return String.Concat(items);
                }
                return null;
            }
        }
    }

    // Offsets always point into the visible source. The save format
    // contains only ranges, never arbitrary substitute strings.
    internal sealed class InlineMath {
        static readonly Regex code=new Regex(@"⟦Eq[1-9][0-9]{0,4}⟧");
        readonly Dictionary<string,string> values=new Dictionary<string,string>();
        internal readonly string Masked;
        internal static bool Valid(string text,int[] runs) {
            if(text==null || runs==null || runs.Length<2 || runs.Length>64 || runs.Length%2!=0) return false;
            int end=0;
            for(int i=0;i<runs.Length;i+=2) {
                int start=runs[i],size=runs[i+1];
                if(start<end || size<2 || size>4096 || start>text.Length-size ||
                    Char.IsLowSurrogate(text[start]) || Char.IsHighSurrogate(text[start+size-1])) return false;
                end=start+size;
            }
            return true;
        }
        internal InlineMath(string source,int[] runs) {
            var used=new HashSet<string>(ReadingFormat.EquationTokens(source));
            var text=new StringBuilder();
            int end=0,next=0;
            for(int i=0;i<runs.Length;i+=2) {
                string k;
                do { k="⟦Eq"+(++next)+"⟧"; } while(used.Contains(k));
                text.Append(source,end,runs[i]-end).Append(k);
                values.Add(k,source.Substring(runs[i],runs[i+1]));
                end=runs[i]+runs[i+1];
            }
            Masked=text.Append(source,end,source.Length-end).ToString();
        }
        internal string Expand(string response) {
            if(String.IsNullOrEmpty(response) || response.IndexOf('⟦')<0) return response;
            // Each slot can expand at most once, even for a damaged response.
            var expanded=new HashSet<string>();
            return code.Replace(response,m=>{
                string v;
                return values.TryGetValue(m.Value,out v) && expanded.Add(m.Value)?v:m.Value;
            });
        }
        // A decoder can duplicate a script operator before a group.
        // Accept only a unique, otherwise verbatim copy of a marked
        // expression from this part. Never infer missing digits or
        // alter doubled operators already present in the input.
        internal static string Scripts(string source,int[] runs,string part,string answer) {
            if(String.IsNullOrEmpty(answer) || (!answer.Contains("__(") && !answer.Contains("^^(")) ||
                !Valid(source,runs) || source.Contains("__(") || source.Contains("^^(")) return answer;
            for(int i=0;i<runs.Length;i+=2) {
                string original=source.Substring(runs[i],runs[i+1]);
                if(original.Length<5 || original.Length>512 || answer.Contains(original) ||
                    !part.Contains(original) || source.IndexOf(original,StringComparison.Ordinal)!=
                    source.LastIndexOf(original,StringComparison.Ordinal)) continue;
                int op=original.IndexOfAny(new[]{'_','^'});
                if(op<=0 || op+2>=original.Length || original[op+1]!='(' ||
                    original.IndexOf(')',op+2)<0) continue;
                string doubled=original.Insert(op,original[op].ToString());
                int pos=answer.IndexOf(doubled,StringComparison.Ordinal);
                if(pos<0 || pos!=answer.LastIndexOf(doubled,StringComparison.Ordinal)) continue;
                if(pos>0 && Char.IsLetterOrDigit(original[0]) && Char.IsLetterOrDigit(answer[pos-1]) &&
                    answer[pos-1]<'\u3400') continue;
                answer=answer.Remove(pos+op,1);
            }
            return answer;
        }
        internal static bool Intact(string source,int[] runs,string output) {
            if(!Valid(source,runs)) return true;
            int end=0;
            for(int i=0;i<runs.Length;i+=2) {
                string value=source.Substring(runs[i],runs[i+1]);
                int start=(output??"").IndexOf(value,end,StringComparison.Ordinal);
                if(start<0) return false;
                end=start+value.Length;
            }
            return true;
        }
    }
}
