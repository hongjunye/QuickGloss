using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using UglyToad.PdfPig.Content;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        sealed class Baseline {
            internal double Y,Size;
            internal readonly List<Letter> Glyphs=new List<Letter>();
        }
        sealed class Line {
            internal double Left,Right,Y,Size;
            internal string Text;
            internal bool Bold,Cells,ColumnEnd,IsBand;
            internal ArticleFigure Figure;
            internal Rect Box;
            internal PdfRun Run;
            internal int Level;
        }
        static readonly Regex boldFace=new Regex("Bold|Black|Heavy|Demi",RegexOptions.IgnoreCase);
        static readonly Regex section=new Regex(@"^(?:[\d.]+\s*)?(?:ABSTRACT|SUMMARY|INTRODUCTION|BACKGROUND|METHODS|RESULTS|DISCUSSION|CONCLUSIONS?|REFERENCES|摘要|引言|研究背景|研究结果|方法|结果|讨论|结论|参考文献)$",RegexOptions.IgnoreCase);
        static readonly Regex endOfParagraph=new Regex(@"[.!?。！？：:；;][”’""）)\]\d⁰¹²³⁴⁵⁶⁷⁸⁹,–\-]*$");
        static readonly Regex pageNumber=new Regex(@"^(?:[-—–]\s*)?(?:page\s*|第\s*)?\d{1,6}(?:\s*(?:/|of)\s*\d+|\s*页)?(?:\s*[-—–])?$",RegexOptions.IgnoreCase);
        static readonly Regex imprint=new Regex(@"(?i)(?:©|creativecommons\.org|all rights reserved|open access article|published by |doi\.org/|^\d*\s*[\p{L} .&]+\s+\d{1,4},\s*\d+[-–]\d+.*\b(?:19|20)\d\d\b)");
        static readonly Regex articleStart=new Regex(@"^(?:ABSTRACT|SUMMARY|摘要)$",RegexOptions.IgnoreCase);
        static readonly Regex panelCaption=new Regex(@"^\([A-Z]\)\s+");

        // Figure-heavy pages may contain hundreds of separate axis ticks and
        // short legends. Keep their text together, without merging prose or captions.
        static List<Passage> GroupLabels(List<Passage> source) {
            if(source.Any(x=>x.HasFigure) || source.Count<32 || source.Count(r=>r.Source.Length<=32)<source.Count*.55) return source;
            var result=new List<Passage>();
            var group=new StringBuilder();
            Rect area=Rect.Empty;
            Action flush=()=>{
                if(group.Length==0) return;
                result.Add(new Passage(result.Count+1,group.ToString()){Bounds=area});
                group.Clear(); area=Rect.Empty;
            };
            foreach(var row in source) {
                if(row.Source.Length>45 || row.Byline!=null || !row.Continuation.IsEmpty || section.IsMatch(row.Source) ||
                    panelCaption.IsMatch(row.Source) || row.Bounds.IsEmpty) {
                    flush();
                    result.Add(new Passage(result.Count+1,row.Source,row.Heading){
                        Bounds=row.Bounds,Continuation=row.Continuation,Level=row.Level,Byline=row.Byline});
                    continue;
                }
                var union=Rect.Union(area,row.Bounds);
                if(group.Length>350 || union.Height>.22) flush();
                if(group.Length!=0) group.Append("  ·  ");
                group.Append(row.Source); area.Union(row.Bounds);
            }
            flush();
            return result;
        }

        // Build lines before detecting columns. A small raised reference belongs to the
        // following baseline, even when the PDF stores it in a separate text object.
        // A raised citation can sit on the same baseline as a table in
        // the other column. Keep its brackets, separators and digits
        // together. Never move a whole line to fix one small cluster.
        static readonly Regex raisedRun=new Regex(@"^(?:\(\d{1,4}(?:[,;–−-]\d{1,4})*\)|\[\d{1,4}(?:[,;–−-]\d{1,4})*\]|st|nd|rd|th)$");
        static void LiftReferences(List<Baseline> bands,int index) {
            var from=bands[index];
            if(from.Glyphs.Count<2 || from.Glyphs.Count>450) return;
            // Full-size body lines dominate most papers. Bail out
            // before sorting them just to look for a short ordinal.
            double largest=0;
            for(int j=index+1;j<bands.Count && j<=index+4;j++) {
                if(from.Y-bands[j].Y>9.9) break;
                largest=Math.Max(largest,bands[j].Size);
            }
            if(largest<=0 || !from.Glyphs.Any(g=>g.PointSize<=11 && g.PointSize*1.2<=largest &&
                (g.Value=="(" || g.Value=="[" || g.Value=="t" || g.Value=="d"))) return;
            var small=from.Glyphs.Where(g=>g.PointSize<=11 && !String.IsNullOrWhiteSpace(g.Value)).OrderBy(g=>g.StartBaseLine.X).ToList();
            for(int i=0;i<small.Count;) {
                int first=i++;
                double size=small[first].PointSize;
                while(i<small.Count && Math.Abs(small[i].PointSize-size)<size*.09 &&
                    small[i].StartBaseLine.X-small[i-1].EndBaseLine.X<size*.3) i++;
                if(i-first<2 || i-first>32 || size<3) continue;
                string open=small[first].Value;
                if(open!="(" && open!="[" && open!="s" && open!="t" && open!="n" && open!="r") continue;
                var part=small.GetRange(first,i-first);
                string token=String.Concat(part.Select(g=>g.Value));
                if(!raisedRun.IsMatch(token)) continue;
                double x=part[0].StartBaseLine.X,end=part[part.Count-1].EndBaseLine.X;
                for(int j=index+1;j<bands.Count && j<=index+4;j++) {
                    var line=bands[j];
                    double dy=from.Y-line.Y;
                    if(dy<size*.2 || dy>size*.9 || line.Size<size*1.2 || line.Glyphs.Count>1100) continue;
                    Letter left=null;
                    bool conflict=false;
                    foreach(var g in line.Glyphs) {
                        if(String.IsNullOrWhiteSpace(g.Value)) continue;
                        if(g.StartBaseLine.X>=end-size*.1) continue;
                        if(g.EndBaseLine.X>x+size*.1) {conflict=true;break;}
                        if(left==null || left.EndBaseLine.X<g.EndBaseLine.X) left=g;
                    }
                    if(conflict || left==null || left.PointSize<size*1.2 || left.PointSize>size*1.92 ||
                        x-left.EndBaseLine.X>size*.55 || dy>left.PointSize*.65 ||
                        (token.Length==2 && !left.Value.Any(Char.IsDigit))) continue;
                    foreach(var item in part) {from.Glyphs.Remove(item);line.Glyphs.Add(item);}
                    break;
                }
            }
        }
        static List<Baseline> Baselines(List<Letter> glyphs,CancellationToken token) {
            var bands=new List<Baseline>();
            Baseline current=null;
            foreach(var glyph in glyphs.OrderByDescending(c=>c.StartBaseLine.Y)) {
                double y=glyph.StartBaseLine.Y;
                if(current==null || current.Y-y>Math.Max(.6,glyph.PointSize*.09)) {
                    current=new Baseline{Y=y};
                    bands.Add(current);
                }
                current.Glyphs.Add(glyph);
                current.Size=Math.Max(current.Size,glyph.PointSize);
            }
            for(int i=0;i<bands.Count;i++) {
                token.ThrowIfCancellationRequested();
                var small=bands[i];
                if(small.Glyphs.Count==0 || small.Glyphs.Count>1400) continue;
                LiftReferences(bands,i);
                if(small.Glyphs.Count==0) continue;
                // A whole raised or lowered run can contain a slash and
                // letters. Move it only if every cluster meets an actual base
                // character on the same side and fits a gap in that line.
                if(small.Glyphs.Count<=36 && small.Glyphs.Any(g=>g.Value=="/") &&
                    small.Glyphs.All(g=>g.Value.Length==1 && (Char.IsLetterOrDigit(g.Value[0]) || "+/−- ".Contains(g.Value)))) {
                    for(int j=i+1;j<Math.Min(i+4,bands.Count);j++) {
                        var b=bands[j];
                        if(b.Size<small.Size*1.24 || b.Size>small.Size*1.85 || small.Y-b.Y>b.Size*.56 ||
                            small.Y-b.Y<b.Size*.14 || b.Glyphs.Count>900) continue;
                        var runs=small.Glyphs.Where(g=>!String.IsNullOrWhiteSpace(g.Value)).OrderBy(g=>g.StartBaseLine.X).ToList();
                        bool join=true;
                        for(int n=0;n<runs.Count;n++) {
                            var g=runs[n];
                            double mid=(g.StartBaseLine.X+g.EndBaseLine.X)*.5;
                            if(b.Glyphs.Any(t=>!String.IsNullOrWhiteSpace(t.Value) && t.StartBaseLine.X<mid-.15 && t.EndBaseLine.X>mid+.15)) {
                                join=false; break;
                            }
                            if(n>0 && g.StartBaseLine.X-runs[n-1].EndBaseLine.X<small.Size*.45) continue;
                            if(!b.Glyphs.Any(t=>!String.IsNullOrWhiteSpace(t.Value) && t.PointSize>small.Size*1.18 &&
                                Math.Abs(t.EndBaseLine.X-g.StartBaseLine.X)<small.Size*.42)) {join=false;break;}
                        }
                        if(join) {b.Glyphs.AddRange(small.Glyphs);small.Glyphs.Clear();break;}
                    }
                    if(small.Glyphs.Count==0) continue;
                }
                // A superscript in one column may share a baseline with ordinary
                // text in the other. Move only small glyphs into the local gap.
                var scripts=small.Glyphs.Where(g=>g.Value.Length==1 && "0123456789+-,−–".Contains(g.Value)).ToList();
                bool numericBand=small.Glyphs.Count<85 && small.Glyphs.All(g=>String.IsNullOrWhiteSpace(g.Value) ||
                    (g.Value.Length==1 && "0123456789+-,−–".Contains(g.Value)));
                if(scripts.Count>256) continue;
                bool smallLabels=small.Glyphs.Count<=40 && scripts.Count(g=>Char.IsDigit(g.Value[0]))>=4;
                foreach(var glyph in scripts) {
                    if(!numericBand && small.Glyphs.Count>12 && glyph.PointSize>small.Size*.88 &&
                        (!smallLabels || glyph.PointSize>7.5 || !Char.IsDigit(glyph.Value[0]))) continue;
                    bool separator=",−–".Contains(glyph.Value);
                    if(separator && !scripts.Any(g=>Char.IsDigit(g.Value[0]) &&
                        Math.Abs(g.StartBaseLine.X-glyph.StartBaseLine.X)<glyph.PointSize*1.6)) continue;
                    Baseline target=null;
                    double distance=Double.MaxValue;
                    for(int h=Math.Max(0,i-4);h<bands.Count && h<=i+4;h++) {
                        if(h==i) continue;
                        var b=bands[h];
                        double dy=glyph.StartBaseLine.Y-b.Y;
                        bool lowered=dy<0;
                        if(glyph.PointSize>=b.Size*.88 || Math.Abs(dy)<glyph.PointSize*.14 ||
                            dy>b.Size*.67 || dy< -b.Size*.39 || b.Glyphs.Count==0 || b.Glyphs.Count>1400) continue;
                        double x=glyph.StartBaseLine.X, r=glyph.EndBaseLine.X,mid=(x+r)*.5;
                        // A candidate must fit a gap in this column. Different
                        // column baselines can pass directly through a raised
                        // reference or a subscript in the opposite column.
                        bool crowded=false;
                        double nearest=Double.MaxValue;
                        foreach(var c in b.Glyphs) {
                            if(c.PointSize<glyph.PointSize*1.12 || String.IsNullOrWhiteSpace(c.Value)) continue;
                            if(c.StartBaseLine.X<mid-.16 && c.EndBaseLine.X>mid+.16) {crowded=true;break;}
                            double dx=Math.Min(Math.Abs(c.EndBaseLine.X-x),Math.Abs(c.StartBaseLine.X-r));
                            if(dx<nearest) nearest=dx;
                        }
                        if(crowded) continue;
                        if(nearest>b.Size*(lowered?.68:1.65)) {
                            // Keep the end of a long raised reference range
                            // with its beginning when no full-size glyph follows.
                            if(lowered || !numericBand || nearest>5*b.Size || !b.Glyphs.Any(c=>
                                Math.Abs(c.StartBaseLine.Y-glyph.StartBaseLine.Y)<.2 &&
                                Math.Abs(c.EndBaseLine.X-x)<glyph.PointSize*.38)) continue;
                        }
                        double score=nearest+Math.Abs(dy)*.46;
                        if(score<distance) {distance=score;target=b;}
                    }
                    if(target!=null) {small.Glyphs.Remove(glyph);target.Glyphs.Add(glyph);}
                }
                if(small.Glyphs.Count==0 || small.Glyphs.Count>12) continue;
                Baseline near=null;
                for(int j=i-1;j<=i+1;j+=2) {
                    if(j<0 || j>=bands.Count) continue;
                    var cand=bands[j];
                    if(cand.Size<small.Size*1.12 || cand.Glyphs.Count==0 ||
                        Math.Abs(small.Y-cand.Y)>cand.Size*.52) continue;
                    if(near==null || Math.Abs(small.Y-cand.Y)<Math.Abs(small.Y-near.Y)) near=cand;
                }
                if(near!=null && small.Glyphs.All(g=>near.Glyphs.Any(c=>Math.Abs(c.StartBaseLine.X-g.StartBaseLine.X)<near.Size*2.5))) {
                    near.Glyphs.AddRange(small.Glyphs); small.Glyphs.Clear();
                }
            }
            return bands;
        }
        // Reflowed text layers sometimes print the end of the left column
        // directly over the start of the right. Separate the two text streams
        // before sorting by X. Keep the original edges for hit testing.
        static bool OverlappingColumns(Baseline band,double w,double h,bool selectable,List<Line> lines) {
            if(band.Glyphs.Count<36) return false;
            var groups=band.Glyphs.Where(g=>!String.IsNullOrWhiteSpace(g.Value))
                .GroupBy(g=>Math.Round(g.PointSize,2)).Where(g=>g.Count()>=16).ToArray();
            if(groups.Length!=2 || Math.Abs(groups[0].Key-groups[1].Key)<.3) return false;
            var chunks=groups.Select(group=>band.Glyphs.Where(g=>Math.Round(g.PointSize,2)==group.Key)
                .OrderBy(g=>g.StartBaseLine.X).ToList()).OrderBy(block=>block[0].StartBaseLine.X).ToArray();
            if(chunks.Sum(block=>block.Count)!=band.Glyphs.Count) return false;
            var a=chunks[0];var b=chunks[1];
            double mid=b[0].StartBaseLine.X,over=a.Max(g=>g.EndBaseLine.X)-mid;
            if(mid<w*.38 || mid>w*.62 || over<1 || over>band.Size*4 ||
                a[0].StartBaseLine.X>mid-w*.17 || b.Last().EndBaseLine.X<mid+w*.17) return false;
            foreach(var block in chunks) for(int j=1;j<block.Count;j++)
                if(block[j].StartBaseLine.X-block[j-1].EndBaseLine.X>band.Size*1.25) return false;
            var first=MakeLine(a,w,h,band.Y,selectable);
            first.ColumnEnd=true;
            lines.Add(first);
            lines.Add(MakeLine(b,w,h,band.Y,selectable));
            return true;
        }
        static readonly Regex mathFont=new Regex(@"(?:^|\+)(?:AdvP4C4E74|TeX_CM_Maths_Symbols)$",RegexOptions.CultureInvariant);
        // Some embedded math faces supply their legacy encoding as
        // Unicode. Never expand these codes in ordinary text or indices.
        internal static string SymbolText(string value,string font) {
            if(value==null || value.Length!=1 || String.IsNullOrEmpty(font)) return value;
            switch(value[0]) {
                case 'þ':case '¼':case '½':case 'ð':case 'Þ':case 'j':
                    if(!mathFont.IsMatch(font)) return value;
                    return "+=[()|"["þ¼½ðÞj".IndexOf(value[0])].ToString();
                case '0':case '6':case 'f':case 'g':case '!':case '\u0001':case '\u0002':case '\u008a':
                    if(!font.EndsWith("AdvP4C4E74",StringComparison.Ordinal) || !mathFont.IsMatch(font)) return value;
                    return "′≠{}→±−]"["06fg!\u0001\u0002\u008a".IndexOf(value[0])].ToString();
                default:return value;
            }
        }
        // PDF text rendering mode 3 can contain OCR on a scanned
        // page. Keep that text. Exclude only an invisible alignment
        // zero touching the next printed digit in the very same face.
        static List<Letter> WithoutPadding(List<Letter> glyphs) {
            bool copied=false;
            for(int j=0;j+1<glyphs.Count;j++) {
                if((int)glyphs[j].RenderingMode!=3 || glyphs[j].Value!="0") continue;
                int k=j+1;
                while(k<glyphs.Count && (int)glyphs[k].RenderingMode==3 && glyphs[k].Value=="0") k++;
                if(k==glyphs.Count) break;
                var next=glyphs[k];
                if((int)next.RenderingMode<3 && next.Value.Length==1 && Char.IsDigit(next.Value[0])) {
                    int i=k;
                    while(i>j && glyphs[i-1].FontName==next.FontName &&
                        Math.Abs(glyphs[i-1].StartBaseLine.Y-next.StartBaseLine.Y)<.08 &&
                        Math.Abs(glyphs[i-1].PointSize-next.PointSize)<.08 &&
                        Math.Abs(glyphs[i-1].EndBaseLine.X-glyphs[i].StartBaseLine.X)<.12) i--;
                    if(i<k) {
                        if(!copied) {glyphs=new List<Letter>(glyphs);copied=true;}
                        glyphs.RemoveRange(i,k-i);
                        k=i;
                    }
                }
                j=k-1;
            }
            return glyphs;
        }
        static Line MakeLine(List<Letter> glyphs,double width,double height,double baseline,bool selectable) {
            glyphs=WithoutPadding(glyphs);
            var letters=glyphs.Where(g=>!String.IsNullOrWhiteSpace(g.Value)).ToList();
            if(letters.Count==0) return null;
            double size=letters.Select(g=>g.PointSize).OrderBy(v=>v).ElementAt(letters.Count/2);
            // In short labels the smaller script (e.g. D₅₀) may contain
            // more glyphs than its base. Anchor size to the actual baseline.
            if(letters.Count<=12) size=Math.Max(size,letters.Where(g=>Math.Abs(g.StartBaseLine.Y-baseline)<.5)
                .Select(g=>g.PointSize).DefaultIfEmpty(size).Max());
            size=Math.Max(size,1);
            double left=letters[0].StartBaseLine.X,right=letters.Max(g=>g.EndBaseLine.X);
            double top=letters.Max(g=>g.BoundingBox.Top), bottom=letters.Min(g=>g.BoundingBox.Bottom);
            // Some justified lines have no space glyphs at all. A tight
            // secondary group of wider gaps can still identify word breaks.
            double gapLimit=.16;
            if(letters.Count>=24 && letters.Count<700) {
                int tight=0,wide=0;
                for(int i=1;i<letters.Count;i++) {
                    var a=letters[i-1]; var b=letters[i];
                    if(a.PointSize<size*.9 || b.PointSize<size*.9) continue;
                    double gap=(b.StartBaseLine.X-a.EndBaseLine.X)/size;
                    if(Math.Abs(gap)<.052) tight++;
                    else if(gap>.109 && gap<=.16) wide++;
                }
                if(tight>letters.Count*.60 && wide>=3 && wide<letters.Count*.36) gapLimit=.109;
            }
            var text=new StringBuilder();
            var edges=selectable?new List<float>():null;
            Letter previous=null;
            Letter space=null;
            foreach(var g in glyphs) {
                if(String.IsNullOrWhiteSpace(g.Value)) {
                    // Per-word text objects may include trailing padding that lands
                    // under the first letter of the *next* word after X sorting.
                    if(previous!=null && (g.TextSequence==previous.TextSequence ||
                        g.StartBaseLine.X>=previous.EndBaseLine.X-size*.035)) space=g;
                    continue;
                }
                if(previous!=null) {
                    double gap=g.StartBaseLine.X-previous.EndBaseLine.X;
                    if(previous.Value==g.Value && Math.Abs(previous.StartBaseLine.X-g.StartBaseLine.X)<.12) continue;
                    if(gap>size*gapLimit || (space!=null && (gap>size*.035 ||
                        (space.TextSequence==previous.TextSequence && space.TextSequence==g.TextSequence)))) {
                        if(selectable) edges.Add((float)(previous.EndBaseLine.X/width));
                        text.Append(' ');
                    }
                }
                string value=SymbolText(g.Value,g.FontName);
                // Some embedded symbol fonts map a printed symbol to a
                // control code. Preserve its position, never guess the glyph.
                if(value.Length==1 && Char.IsControl(value[0])) value="\ufffd";
                else if(value.Length>1 && value.Any(Char.IsControl))
                    value=Regex.Replace(value,@"\p{Cc}","\ufffd");
                if(value.Length==1 && value[0]>='ﬀ' && value[0]<='ﬆ')
                    value=value.Normalize(NormalizationForm.FormKC);
                // Some subsetted Symbol fonts declare the Greek mu glyph as
                // ASCII m. Never reinterpret a normal Latin m or a plain mm.
                // Some subset fonts encode a ligature in the private-use
                // area. Only expand it in identifiable word stems and keep
                // the extra selection edges within the original glyph.
                if(value.Length==1 && letters.Count<=700 && value[0]>='\ue000' && value[0]<='\uf8ff') {
                    string leftPart=text.ToString();
                    int pos=letters.IndexOf(g);
                    string rightPart=String.Concat(letters.Skip(pos+1).Take(5).Select(a=>a.Value));
                    if(Regex.IsMatch(leftPart,@"(?i)\b(?:in)?su$") && rightPart.StartsWith("cient")) value="ffi";
                    else if(Regex.IsMatch(leftPart+"#"+rightPart,@"(?i)\b(?:di#er|[ea]#ect|e#ort|a#ord|sca#old|o#er|su#er)")) value="ff";
                }
                if(value=="m" && Regex.IsMatch(g.FontName??"", @"(?:^|\+)(?:AdvP697C|Symbol)\z", RegexOptions.IgnoreCase)) value="μ";
                if(g.PointSize<size*.87 && value.Length==1) {
                    int k="0123456789+-".IndexOf(value[0]);
                    double offset=g.StartBaseLine.Y-baseline;
                    if(k>=0 && offset>size*.16) value="⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻"[k].ToString();
                    else if(k>=0 && offset< -size*.085 && offset>= -size*.4) value="₀₁₂₃₄₅₆₇₈₉₊₋"[k].ToString();
                }
                if(selectable) for(int j=0;j<value.Length;j++)
                    edges.Add((float)((g.StartBaseLine.X+(g.EndBaseLine.X-g.StartBaseLine.X)*j/value.Length)/width));
                text.Append(value); previous=g; space=null;
            }
            var box=new Rect(new Point(left/width,1-top/height),new Point(right/width,1-bottom/height));
            if(selectable) edges.Add((float)(right/width));
            return new Line {
                Run=selectable?new PdfRun {Box=box,Text=text.ToString(),Edges=edges.ToArray()}:null,
                Left=left,Right=right,Y=height-baseline,Size=size,
                Bold=boldFace.IsMatch(letters[letters.Count/2].FontName??""),
                Text=cjkSpaces.Replace(text.ToString().Trim(),""),
                Box=box
            };
        }
        static bool Furniture(Line line,double height) {
            string text=line.Text;
            if(line.Y<height*.035 && Regex.IsMatch(text,@"(?i)^ID:\s*[\w.]+\s+[-–—]\s+\d{4}/\d+/\d+\s+[-–—]\s+page\s+\d+")) return true;
            if(line.Y<height*.035 && Regex.IsMatch(text,@"(?i)^machine translated by \S.{0,48}$")) return true;
            if(line.Y<height*.062 && line.Size<10.5 && line.Text.Length<145 &&
                Regex.IsMatch(text,@"^(?:[\p{L}’' -]{1,44}\s+et al\.?|PLOS\b.{0,42}|(?:https?://|www\.)\S+)$",RegexOptions.IgnoreCase)) return true;
            if(line.Y>height*.93 && (pageNumber.IsMatch(text) ||
                Regex.IsMatch(text,@"(?i)^(?:\(page number not for citation purposes\)|(?:\d+\s+)?(?:of|/)\s*\d+$|(?:https?://)?(?:[a-z-]+\.)+[a-z]{2,9}/|.*?\bvol\.?\s+\d+\s*\|)") ||
                Regex.IsMatch(text,@"(?i)www\.|doi:|\b(?:article|volume|issue)\s+\d+|^(?:January|February|March|April|May|June|July|August|September|October|November|December)\s+\d+,?\s+\d{4}"))) return true;
            if(Regex.IsMatch(text,@"(?i)^(?:https?://doi\.org/|doi:\s*)10\.\d+/\S+\.[gt]\d+$")) return true;
            if(line.Y<height*.15 && Regex.IsMatch(text,@"^(?:ll|OPEN ACCESS|Articles?|Research Article)$")) return true;
            if(line.Y>height*.89 && (text=="ll" || imprint.IsMatch(text))) return true;
            if((line.Y<height*.07 || line.Y>height*.94) && pageNumber.IsMatch(text)) return true;
            return false;
        }
        static List<Line> BuildLines(List<Letter> glyphs,double w,double h,CancellationToken token,bool selectable) {
            var lines=new List<Line>();
            foreach(var band in Baselines(glyphs,token)) {
                if(band.Glyphs.Count==0 || OverlappingColumns(band,w,h,selectable,lines)) continue;
                var run=new List<Letter>();
                bool tall=band.Size>=20 && band.Glyphs.Count(g=>g.PointSize<band.Size*.4)>10;
                double end=0;
                foreach(var g in band.Glyphs.OrderBy(c=>c.StartBaseLine.X)) {
                    if(!String.IsNullOrWhiteSpace(g.Value)) {
                        if(run.Count>0 && (g.StartBaseLine.X-end>Math.Max(4.5,(tall?g.PointSize:band.Size)*.85) ||
                            (g.Value=="■" && g.StartBaseLine.X>w*.34 && run[0].StartBaseLine.X<g.StartBaseLine.X-w*.22 &&
                            g.StartBaseLine.X-end>Math.Max(4.5,run[0].PointSize*.85)) ||
                        (tall && run[0].PointSize>g.PointSize*2.5 && run[0].Value.Length==1 &&
                                Char.IsUpper(run[0].Value[0]) && run[0].StartBaseLine.X<w*.26))) {
                            var part=MakeLine(run,w,h,band.Y,selectable);
                            if(part!=null) lines.Add(part);
                            run.Clear();
                        }
                        end=g.EndBaseLine.X;
                    }
                    if(run.Count>0 || !String.IsNullOrWhiteSpace(g.Value)) run.Add(g);
                }
                var last=MakeLine(run,w,h,band.Y,selectable);
                if(last!=null) lines.Add(last);
            }
            // A drop capital sits two or three baselines below the first
            // line and is sometimes interleaved with the opposite column.
            // Demand a matching indent on the following line as well.
            if(lines.Count<4000) foreach(var cap in lines.Where(l=>l.Size>=20 && l.Box.Width<.105 &&
                    l.Box.Height>.022 && l.Text.Length==1 && Char.IsUpper(l.Text[0])).Take(16).ToArray()) {
                var lead=lines.Where(l=>l!=cap && l.Size*2.4<cap.Size && l.Size*6>cap.Size &&
                    l.Text.Length>=12 && Char.IsLower(l.Text[0]) && Math.Abs(l.Box.Top-cap.Box.Top)<.008 &&
                    l.Left>=cap.Right-l.Size*.5 && l.Left<cap.Right+l.Size*.82 && l.Y<cap.Y-l.Size*.55)
                    .OrderBy(l=>Math.Abs(l.Box.Top-cap.Box.Top)).FirstOrDefault();
                if(lead==null || !lines.Any(l=>l!=cap && l!=lead && l.Text.Length>10 &&
                    Math.Abs(l.Left-lead.Left)<lead.Size*.32 && l.Y-lead.Y>lead.Size*.67 &&
                    l.Y-lead.Y<lead.Size*1.86 && Math.Abs(l.Size-lead.Size)<lead.Size*.25)) continue;
                lead.Text=cap.Text+lead.Text;
                // Retain the text indent when detecting the second line.
                lead.Box=new Rect(cap.Box.Left,lead.Box.Top,lead.Box.Right-cap.Box.Left,lead.Box.Height);
                if(lead.Run!=null) {
                    lead.Run.Text=lead.Text;
                    lead.Run.Box=lead.Box;
                    lead.Run.Edges=new[]{(float)cap.Box.Left}.Concat(lead.Run.Edges).ToArray();
                }
                lines.Remove(cap);
            }
            return lines;
        }
        // Verify a short running title against another page in this same file.
        // Compare only the outer bands. Allow odd/even headers to change sides.
        // No document-wide scan or cross-document cache is needed.
        readonly Dictionary<int,List<Line>> margins=new Dictionary<int,List<Line>>();
        static bool InMargin(Line l) {
            if(l.Box.Bottom>.079 && l.Box.Top<.935) return false;
            // Repeating short printer marks at the very outer bottom
            // corner. SameMargin still requires an independent page.
            if(l.Figure==null && l.Box.Top>.947 && l.Box.Width<.10 &&
               (l.Box.Left<.028 || l.Box.Right>.972) && l.Size<=25 &&
               Regex.IsMatch(l.Text,@"^(?=.{4,18}$)(?=.*\p{Lu})[\p{L}•·_-]+$")) return true;
            if(l.Text.Length>145 || l.Figure!=null || l.Size>13 || l.Text.Length==0) return false;
            if(section.IsMatch(l.Text) || captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text) ||
                bullet.IsMatch(l.Text) || Regex.IsMatch(l.Text,@"(?i)^(?:continued|supplementary|notes?|source|retract\w*|erratum|correction)\b")) return false;
            if(l.Text=="|") return true;
            if(l.Text.Length>=10 && l.Size<=9 &&
                (l.Box.Top>=.945 || l.Box.Bottom<.055) && l.Text.Count(Char.IsLetter)>=8 &&
                l.Text.Any(Char.IsLower) && l.Text.Any(Char.IsUpper) &&
                !Regex.IsMatch(l.Text,@"[%±=<>]")) return true;
            if(!Regex.IsMatch(l.Text,@"\p{L}.*\p{L}")) return false;
            // Repeated lab values and short column headings are also common
            // at a page boundary. Require publisher cues or an isolated title
            // in the outer band, not simply the same text on two pages.
            if(Regex.IsMatch(l.Text,@"(?i)(?:\bet al\.?(?:\s|,|$)|\bjournal\b|\bvol\.?\s*\d|\b(?:doi|issn)\b|10\.\d{4,}/|\b(?:19|20)\d{2}\b|https?://|www\.|\.(?:com|org)\b)")) return true;
            if(l.Box.Bottom>.071 && l.Box.Top<.945) return false;
            if(l.Box.Bottom<.059 && l.Box.Left<.16 && l.Size<=8.5 &&
                Regex.IsMatch(l.Text,@"^\p{Lu}\p{Ll}{4,15}$") &&
                !Regex.IsMatch(l.Text,@"^(?:Total|Results|Value|Control|Group|Sample|Median|Baseline|Placebo|Outcome|Treatment|Methods|Abstract|Introduction|Page)$")) return true;
            if(l.Text.Length<8 || l.Box.Width<.068 || l.Text.Count(Char.IsLetter)<5) return false;
            return !Regex.IsMatch(l.Text,@"[\d%±=<>]|(?i)\b(?:value|control|treatment|mean|median|range|group|intervention|variable|exposure|cases|patients|placebo|no\.|risk|difference|sample|baseline|outcome|effect|ratio|adjusted|dose|total)\b");
        }
        static bool SameMargin(Line a,Line b) {
            return Math.Abs(a.Box.Top-b.Box.Top)<.0048 && Math.Abs(a.Size-b.Size)<.75 &&
                String.Equals(a.Text,b.Text,StringComparison.OrdinalIgnoreCase);
        }
        void RemoveRunningHeads(Page page,List<Line> lines,CancellationToken stop) {
            if(Count<3 || lines.Count>4000) return;
            int index=page.Number;
            var candidates=lines.Where(l=>InMargin(l) && !Furniture(l,page.Height)).Take(32).ToList();
            if(candidates.Count==0) return;
            var seen=new HashSet<Line>();
            // Never open four pages just to paint the title page. After
            // that, at most two neighbours cover alternating left/right heads.
            int through=index==1?2:index==2?4:5;
            for(int i=2;i<=Math.Min(Count,through);i++) {
                stop.ThrowIfCancellationRequested();
                if(i==index) continue;
                List<Line> other;
                if(!margins.TryGetValue(i,out other)) {
                    try {
                        var p=pdf.GetPage(i);
                        if(p.Width<=0 || p.Height<=0 || p.Letters.Count>125000) continue;
                        var local=p.Letters.Where(c=>(c.StartBaseLine.Y>p.Height*.90 || c.StartBaseLine.Y<p.Height*.08) &&
                            Math.Abs(c.StartBaseLine.Y-c.EndBaseLine.Y)<.5 && c.StartBaseLine.X<=c.EndBaseLine.X+.1).Take(2200).ToList();
                        other=BuildLines(local,p.Width,p.Height,stop,false).Where(InMargin).Take(64).ToList();
                    } catch(OperationCanceledException) { throw; }
                    catch(Exception) { other=new List<Line>(); }
                    margins[i]=other;
                }
                foreach(var line in candidates) if(!seen.Contains(line) && other.Any(a=>SameMargin(a,line))) seen.Add(line);
                if(seen.Count==candidates.Count) break;
            }
            if(seen.Count>0) lines.RemoveAll(seen.Contains);
        }
        List<Passage> ReadHorizontal(Page page,CancellationToken token,List<PdfRun> layer,bool onlyLayer) {
            double w=page.Width,h=page.Height;
            if(w<=0 || h<=0) return null;
            var glyphs=page.Letters.ToList();
            // A vertical running title at the outer margin should neither
            // interleave single letters with the body nor trigger the fallback
            // for rotated pages. Keep actual landscape tables intact.
            if(glyphs.Count>180) {
                var margin=glyphs.Where(c=>(c.StartBaseLine.X>w*.945 || c.StartBaseLine.X<w*.035) &&
                    Math.Abs(c.EndBaseLine.X-c.StartBaseLine.X)<.1 && Math.Abs(c.EndBaseLine.Y-c.StartBaseLine.Y)>.5).ToList();
                if(margin.Count>=10 && margin.Count<glyphs.Count*.20) {
                    var decorative=new HashSet<Letter>(margin);
                    glyphs.RemoveAll(decorative.Contains);
                }
            }
            var angled=glyphs.Count(c=>Math.Abs(c.StartBaseLine.Y-c.EndBaseLine.Y)>.5 ||
                c.EndBaseLine.X<c.StartBaseLine.X-.1);
            List<Passage> rotated=null;
            if(angled>glyphs.Count*.22) {
                try {rotated=SidewaysTable(page,glyphs,token,layer);}
                catch(OperationCanceledException) {throw;}
                catch(Exception) {if(layer!=null) layer.Clear();token.ThrowIfCancellationRequested();}
                if(rotated!=null && angled>glyphs.Count*.78) return rotated;
            }
            if(angled>glyphs.Count*.03) {
                glyphs.RemoveAll(c=>Math.Abs(c.StartBaseLine.Y-c.EndBaseLine.Y)>.5 || c.EndBaseLine.X<c.StartBaseLine.X-.1);
                if(glyphs.Count<12) return null;
            }
            var sizes=glyphs.Where(c=>c.PointSize>0 && !String.IsNullOrWhiteSpace(c.Value)).Select(c=>c.PointSize).OrderBy(x=>x).ToList();
            if(sizes.Count==0) return null;
            double median=sizes[sizes.Count/2];
            var lines=BuildLines(glyphs,w,h,token,layer!=null);
            // Press marks, production timestamps outside the crop and
            // vertical zero-width printer codes can split an entire abstract.
            if(lines.Count>10 && lines.Count(l=>l.Box.Top>=0 && l.Box.Bottom<=1 && l.Box.Width>0)>=8)
                lines.RemoveAll(l=>l.Box.Bottom<0 || l.Box.Top>1 || l.Box.Right<0 || l.Box.Left>1 ||
                    (l.Box.Width<=.00001 && (l.Box.Right<.055 || l.Box.Left>.945) &&
                    l.Size<7 && l.Text.Length<6 && !l.Text.Any(Char.IsLetter)));
            var panels=TextPanels(page,lines,w,h,token);
            bool angledPage=angled>glyphs.Count*.03;
            if(layer!=null) {
                // Keep selectable text on the original, including bylines and page furniture.
                PageColumns(lines,panels,w,token,(left,right,split)=>{
                    layer.AddRange(left.Select(l=>l.Run));
                    layer.AddRange(right.Select(l=>l.Run));
                });
                // The original selection layer is complete. On ordinary
                // pages a cache miss need not detect grids, render plots or
                // probe adjacent tables again. Rotated layouts can still
                // fall back to a different word order below.
                if(onlyLayer && !angledPage) return new List<Passage>();
            }
            if(page.Number==1 && lines.Count<4000) {
                foreach(var label in lines.Where(l=>l.Text.StartsWith("Key Words",StringComparison.OrdinalIgnoreCase)).Take(3).ToArray()) {
                    var dots=lines.Where(l=>l.Text=="■" && Math.Abs(l.Y-label.Y)<label.Size*.42).ToList();
                    if(dots.Count>=2) lines.RemoveAll(dots.Contains);
                }
            }
            if(page.Number==1) {
                var cite=lines.FirstOrDefault(l=>l.Box.Top>.922 && l.Size<median*.88 &&
                    Regex.IsMatch(l.Text,@"(?i)^how to cite (?:this|the) (?:article|paper)\b"));
                if(cite!=null) lines.RemoveAll(l=>l.Box.Top>=cite.Box.Top-.001 &&
                    l.Box.Top<cite.Box.Top+.04 && Math.Abs(l.Size-cite.Size)<.5 &&
                    Math.Abs(l.Box.Left-cite.Box.Left)<.006);
            }
            // A widely tracked page number can look like two data
            // cells. Require an outer footer and the true page index.
            if(page.Number>=10) lines.RemoveAll(l=>l.Box.Top>.95 && l.Size<11 && l.Box.Width<.055 &&
                Regex.IsMatch(l.Text,@"^\d(?: +\d){1,3}$") && l.Text.Replace(" ","")==page.Number.ToString());
            bool framed=JournalFrame(lines);
            RemoveRunningHeads(page,lines,token);
            if(framed) {
                lines.RemoveAll(l=>l.Box.Bottom<.054 || l.Box.Top>.951);
            }
            if(page.Number==1) {TrimByline(lines);TrimTitlePage(lines,median);}
            double header=lines.Where(l=>l.Box.Bottom<.135 && Furniture(l,h)).Select(l=>l.Box.Bottom).DefaultIfEmpty(0).Max();
            var footers=lines.Where(l=>l.Box.Top>.94 && l.Box.Right>.68 &&
                Regex.IsMatch(l.Text,@"(?i)^(?:www\.)?[\w.-]+\.(?:org|net|com|edu|gov|cn)/?$")).Select(l=>l.Y).ToArray();
            lines.RemoveAll(l=>Furniture(l,h) || (l.Text.Length<=55 && footers.Any(y=>Math.Abs(y-l.Y)<h*.003)));
            bool plate=(framed || lines.Any(LegendStart)) && ReadPlate(page,lines,header,token);
            if(!plate || lines.Any(l=>l.Figure==null && tableStart.IsMatch(l.Text))) DetectPageObjects(page,lines,w,h,token);
            if(lines.Count(l=>Regex.IsMatch(l.Text,@"^[A-Z]$"))>=3)
                lines.RemoveAll(l=>Regex.IsMatch(l.Text,@"^[A-Z]$") && l.Bold);
            // On scholarly title pages only, leave the author/affiliation block on
            // the original when there is both a title and an explicit abstract.
            int start=lines.FindIndex(l=>articleStart.IsMatch(l.Text));
            if(page.Number==1 && start>1) {
                // Affiliation lines can be smaller than the median on a title
                // page with many annotations, even with no detectable heading.
                var contacts=lines.Take(start).Where(l=>l.Box.Bottom<.45 && l.Text.Contains("@")).ToList();
                if(contacts.Count>0) header=Math.Max(header,contacts.Max(l=>l.Box.Bottom)+.002);
            }
            if(start>1 && lines.Take(start).Any(l=>l.Text.Contains("@") || l.Text.Contains("doi.org/"))) {
                int title=lines.FindLastIndex(start-1,start,l=>l.Size>=median*1.35);
                if(title>=0) {
                    lines.RemoveRange(title+1,start-title-1);
                }
            }
            // A dense table, reference list or panel can dominate the
            // median type size. Repeated long regular lines at a larger
            // size still form body paragraphs, including their short tails.
            var bodySizes=new HashSet<int>(lines.Where(l=>l.Figure==null && !l.Bold && l.Size>median*1.25 &&
                l.Size<14 && l.Text.Length>=38 && Prose(l)).GroupBy(l=>(int)Math.Round(l.Size*4))
                .Where(g=>g.Count()>=4).Select(g=>g.Key));
            foreach(var l in lines) {
                if(l.Figure!=null) continue;
                if(!l.Bold && !section.IsMatch(l.Text) && bodySizes.Contains((int)Math.Round(l.Size*4))) continue;
                if(l.Size>median*1.45 && l.Text.Length<180) l.Level=1;
                else if(section.IsMatch(l.Text) || (l.Bold && l.Text.Length<130 && !(Prose(l) && l.Text.Length>68) && (l.Text.Length<2 || !Char.IsLower(l.Text[0])) &&
                    !endOfParagraph.IsMatch(l.Text))) l.Level=2;
                else if(l.Size>median*1.25 && l.Text.Length<110 && !(Prose(l) && l.Text.Length>68) && !endOfParagraph.IsMatch(l.Text)) l.Level=3;
            }
            if(lines.Count>15000) throw new Problem("本页文字行过多，请拆分后阅读。");
            if(!plate) DetectFigures(page,lines,w,h,token,angledPage,header);
            if(angledPage && rotated==null && !lines.Any(l=>l.Figure!=null || captionStart.IsMatch(l.Text))) return null;
            Line titleRun=null;
            string byline=page.Number==1 && !plate?Credits(lines,median,out titleRun):null;
            var rows=rotated??new List<Passage>();
            PageColumns(lines,panels,w,token,(left,right,split)=>{
                AddColumn(rows,left,false,split);
                AddColumn(rows,right,left.Count>0,w);
            });
            if(byline!=null) {
                var title=rows.FirstOrDefault(r=>r.Heading && r.Bounds.IntersectsWith(titleRun.Box));
                if(title!=null) title.Byline=byline;
            }
            return rows;
        }
        // On mirrored pages the gutter can be well to the left of centre.
        // Infer it from repeated aligned text starts, never from marginal notes
        // alone. Check the opposite column spans the same vertical region.
        static double LeftGutter(List<Line> lines,double width) {
            if(lines.Count<8 || lines.Count>4000) return 0;
            var right=lines.Where(l=>l.Left>=width*.34 && l.Left<width*.45 &&
                l.Right>width*.61 && l.Figure==null && Prose(l))
                .GroupBy(l=>(int)Math.Round(l.Left/width*200))
                .Where(g=>g.Count()>=4).OrderByDescending(g=>g.Count()).Take(3);
            foreach(var group in right) {
                double start=group.Min(l=>l.Left), top=group.Min(l=>l.Y), bottom=group.Max(l=>l.Y);
                int matches=0;
                foreach(var l in lines) {
                    if(l.Left>start-width*.20 || l.Right>start-2 || l.Right<start-width*.10 ||
                        l.Y<top-l.Size*2 || l.Y>bottom+l.Size*2 || l.Figure!=null || !Prose(l)) continue;
                    if(++matches>=4) return start-1;
                }
            }
            return 0;
        }
        // Detect publication details set in a narrow outside margin. The
        // selectable PDF layer is already built. Never remove a neighbouring
        // text column solely because it uses smaller type.
        static readonly Regex noteCue=new Regex(@"(?i)^(?:[*†‡]?\s*(?:for\s+)?correspond(?:ing author|ence)|cite this article\b|to cite\s*:|citation\b|academic editor\b|received\b|edited by\b|reviewed by\b|competing interest|peer review\b|first published\b|published online\b|article history\b|copyright\b|©|https?://doi\.org/|doi\s*:)|@\S+\.");
        static readonly Regex abstractHead=new Regex(@"(?i)^(?:abstract(?:\b|[:：])|summary$|摘要|(?:\S+\s+)?assessment$|(?:study )?objective[s]?:|background:|highlights?$|purpose:)");
        static readonly Regex metaHeader=new Regex(@"(?i)^(?:[|·]|(?:open\s+access|open|(?:original|regular|research|full[- ]length|journal|review|clinical|short)\s+(?:article|research|paper|report|communication)|brief (?:report|communication)|research and applications?|article|paper|original investigation|review|research|research letter|report)\.?|(?:https?://|doi\b|vol(?:\.|ume)|www\.|type |published |journal of |[\d]{4},? vol\.|[a-z. ]+(\s+\d+)[,:]).{0,125})$");
        // Author metadata is not an extra research paragraph. Keep it in
        // a collapsible block on the title, and in the original selection layer.
        // Never infer the end of the block from a fixed number of lines.
        static readonly Regex contributor=new Regex(@"(?:\p{Lu}[\p{L}'’.-]+(?:\s+(?:\p{Lu}\.?|[a-z]{1,3})){0,2}\s+\p{Lu}[\p{L}'’.-]+)[,\s\d*¹²³⁴⁵⁶⁷⁸⁹†⁰‡]");
        static readonly Regex creditLine=new Regex(@"(?i)^(?:\s*(?:[¹²³⁴⁵⁶⁷⁸⁹⁰\d\W])*)?(?:university|department|division|school|institute|faculty|hospital|laboratory|center|centre|college|research (?:center|institute)|[a-z]+ university|published as part of |cite this:|first published:|latest published:|read online|metrics\s*&|article recommendations|access$|supporting information|version \d+; peer review|v[0-9]+$)");
        static string Credits(List<Line> lines,double median,out Line first) {
            first=null;
            if(lines.Count<12 || lines.Count>1500) return null;
            var start=lines.Where(l=>l.Level==1 && l.Box.Top<.34 && l.Size>=14 && l.Size>=median*1.45 &&
                l.Box.Width>.28 && l.Text.Length>14 && !metaHeader.IsMatch(l.Text) &&
                !Regex.IsMatch(l.Text,@"(?i)^(?:corrected|correction|retraction|erratum|withdrawn)\b"))
                .OrderByDescending(l=>l.Size).ThenBy(l=>l.Box.Top).FirstOrDefault();
            if(start==null) return null;
            var title=lines.Where(l=>l.Level==1 && Math.Abs(l.Size-start.Size)<start.Size*.06 &&
                l.Box.Top<.445 && l.Box.Top>=start.Box.Top-.004).OrderBy(l=>l.Box.Top).ToList();
            double top=start.Box.Bottom;
            foreach(var part in title.Skip(1)) {
                if(part.Box.Top-top>.034 || part.Box.Top<top-.005 || part.Figure!=null) break;
                top=part.Box.Bottom;
            }
            var block=new List<Line>();
            var after=lines.Where(l=>l.Box.Top>=top-.003 && l.Box.Top<.66).OrderBy(l=>l.Y).ThenBy(l=>l.Left);
            bool credited=false, affiliation=false;
            // Don't hide a partial list when a page has many tiny, detached
            // alphabetic affiliation markers on independent baselines.
            if(after.Take(30).Count(l=>l.Size<7 && Regex.IsMatch(l.Text,@"^[a-z](?:[,∗*][a-z]?)?$"))>=6) return null;
            double edge=top;
            foreach(var l in after) {
                var text=l.Text.Trim();
                if(l.Box.Top-edge>.091 || l.Figure!=null || l.Size>=start.Size*.95 ||
                    articleStart.IsMatch(text) || abstractHead.IsMatch(text) || section.IsMatch(text) ||
                    tableStart.IsMatch(text) || captionStart.IsMatch(text) ||
                    Regex.IsMatch(text,@"(?i)^(?:key\s+(?:points?|words?|messages?)|summary|introduction|results?|methods?|materials?|objectives?|importance|findings|trial registration|conclusions?|study design|design|aims?|significance|what (?:is|this)|we |in this |the study |this study|highlights?)\b")) break;
                bool institution=creditLine.IsMatch(text) || (Regex.IsMatch(text,@"^[¹²³⁴⁵⁶⁷⁸⁹⁰\d]") &&
                    Regex.IsMatch(text,@"(?i)\b(?:university|hospital|department|institute|college|centre|center|school)\b"));
                int names=contributor.Matches(text+" ").Count;
                bool mark=Regex.IsMatch(text,@"[¹²³⁴⁵⁶⁷⁸⁹⁰†‡*]|,\s*(?:PhD|MD|MSc|MPH)\b|[,;]\s*[0-9]{1,2}\b");
                if(names>0 && (mark || names>=2 || text.Length<35)) credited=true;
                bool ending=block.Count>0 && (l.Size>block.Last().Size*1.10 || l.Box.Top-edge>.010);
                bool authorName=names>0 && text.Length<52 && !text.EndsWith(".") && !Regex.IsMatch(text,@"\b[a-z]{4,}\b");
                if(!institution && names<2 && !mark && !authorName && text.Length>20 &&
                    (!affiliation || ending || l.Size>=median) && !Regex.IsMatch(text,@"^[,;]") &&
                    !(affiliation && !ending && text.Contains(",") && text.Length<70 && !text.EndsWith("."))) break;
                if(!institution && !mark && names==0 && text.Length>24 && !affiliation) break;
                if(!institution && text.Length>32 && Regex.IsMatch(text,@"(?i)\b(?:is|are|was|were|has|have|can|may|could|would|showed|found|studied|determined|included|performed|reported|remains)\b")) break;
                if(institution && credited) affiliation=true;
                if(block.Count>96) return null;
                block.Add(l);edge=Math.Max(edge,l.Box.Bottom);
            }
            if(!credited || block.Count==0 || block.Sum(l=>l.Text.Length)>5200 ||
                !block.Any(l=>contributor.IsMatch(l.Text+" ") && (l.Text.Contains(",") || Regex.IsMatch(l.Text,@"[¹²³⁴⁵⁶⁷⁸⁹⁰]")))) return null;
            if(block.Count>1 && block.Last().Text.EndsWith(",") && !lines.Any(l=>l.Box.Top>=edge &&
                l.Box.Top<edge+.06 && abstractHead.IsMatch(l.Text))) return null;
            first=start;
            var value=new StringBuilder();
            var used=new HashSet<Line>(block);
            foreach(var item in block) {
                var clean=Regex.Replace(item.Text,@"[\ufffd\ue000-\uf8ff]","").Trim();
                if(clean.Length==0) continue;
                if(value.Length>0 && !Regex.IsMatch(clean,@"^[,;¹²³⁴⁵⁶⁷⁸⁹⁰]")) value.Append(' ');
                value.Append(clean);
            }
            lines.RemoveAll(used.Contains);
            return value.ToString();
        }

        static void TrimTitlePage(List<Line> lines,double median) {
            if(lines.Count<12 || lines.Count>1800) return;
            var titles=lines.Where(l=>l.Box.Top<.405 && l.Box.Width>.28 && l.Text.Length>=12 &&
                l.Size>=median*1.26 && l.Size>=12 && !metaHeader.IsMatch(l.Text)).ToList();
            if(titles.Count==0) return;
            var title=titles.OrderByDescending(l=>l.Size).First();
            if(!lines.Any(l=>l!=title && (noteCue.IsMatch(l.Text) || articleStart.IsMatch(l.Text) ||
               Regex.IsMatch(l.Text,@"(?i)\bdoi\b|©|^\b(?:open access|(?:original|research) (?:article|research)|issn)\b")))) return;
            // A right-hand note sits beside repeated, long left-hand lines.
            // Only take rows in the same vertical band as the outside note.
            var bodies=lines.Where(l=>l.Box.Width>.26 && l.Text.Length>=30 && l.Size>=6.8 && l.Box.Top<.95).ToList();
            var fromLeft=bodies.Where(l=>l.Box.Left>.21 && l.Box.Left<.43 && l.Box.Right>.49)
                .GroupBy(l=>Math.Round(l.Box.Left*80)).OrderByDescending(g=>g.Count()).FirstOrDefault();
            if(fromLeft!=null && fromLeft.Count()>=5) {
                double edge=fromLeft.Min(l=>l.Box.Left);
                // The last line of the first column can be just as narrow
                // as the received/accepted strip above it. Stop at the first
                // prose column that crosses this margin, even for short tails.
                double start=fromLeft.Min(l=>l.Box.Top);
                double bottom=bodies.Where(l=>l.Box.Top>start && l.Box.Left<edge-.06 &&
                    l.Box.Right>edge+.03 && Prose(l)).Select(l=>l.Box.Top).DefaultIfEmpty(1).Min();
                var side=lines.Where(l=>l.Box.Right<edge-.002 && l.Box.Width<.28 &&
                    l.Box.Top>.02 && l.Box.Top<bottom-.002 && (l.Size<title.Size*.8 ||
                    (l.Box.Top<.08 && l.Text.Length<30 && l.Box.Bottom<title.Box.Top))).ToList();
                if(side.Count>=5 && side.Any(l=>noteCue.IsMatch(l.Text)) &&
                    !side.Any(l=>Regex.IsMatch(l.Text,@"(?i)^(?:key points?|key messages|highlights?|abstract|results|methods|conclusions?|significance|plain language|what (?:is|this)|fig(?:ure)?\.?\s*\d|table\s*\d)\b"))) {
                    var notes=new HashSet<Line>(side);
                    lines.RemoveAll(notes.Contains);
                }
            }
            foreach(var cue in lines.Where(l=>l.Box.Left>.69 && l.Box.Width<.23 &&
                l.Box.Top<.73 && l.Size<=median*1.07 && noteCue.IsMatch(l.Text)).Take(4).ToArray()) {
                double edge=cue.Box.Left-.012;
                var prose=bodies.Where(l=>l.Box.Right<edge+.006 && l.Box.Right>edge-.085 &&
                    l.Box.Left<.32 && Math.Abs(l.Box.Top-cue.Box.Top)<.28).ToList();
                if(prose.Count<3) {
                    if(cue.Box.Top<.25 && edge>.68 && title.Box.Right<=edge+.004 &&
                        lines.Any(l=>l.Box.Left>=edge && l.Box.Top<.26 && Regex.IsMatch(l.Text,@"(?i)^(?:volume \d|doi:\s*10\.)")))
                        lines.RemoveAll(l=>l.Box.Left>=edge && l.Box.Top<.25 && l.Size<title.Size*.72 &&
                            l.Text.Length<58 && Math.Abs(l.Box.Top-cue.Box.Top)<.12);
                    continue;
                }
                double start=Math.Min(prose.Min(l=>l.Box.Top),cue.Box.Top)-.045;
                double end=Math.Max(prose.Max(l=>l.Box.Bottom),cue.Box.Bottom)+.035;
                var outside=lines.Where(l=>l.Box.Left>=edge && l.Box.Width<.23 &&
                    l.Box.Top>=start && l.Box.Bottom<=end && l.Size<median*1.16).ToList();
                if(outside.Count<3 || outside.Any(l=>Prose(l) && l.Text.Length>50)) continue;
                var notes=new HashSet<Line>(outside);
                lines.RemoveAll(notes.Contains);
            }
            double top=title.Box.Top;
            if(lines.Any(a=>a.Box.Bottom<=top && Regex.IsMatch(a.Text,@"(?i)^(?:research (?:article|paper)|review article|original (?:research|paper))$")))
                lines.RemoveAll(l=>l.Box.Bottom<=top+.006 && l.Box.Left>.52 && l.Box.Width<.39 &&
                Regex.IsMatch(l.Text,@"(?i)^(?:\d{4}[,;]\s*\d|vol\.|[a-z ]{4,24}$|https?://doi|doi:)") &&
                l.Figure==null && !l.IsBand);
            lines.RemoveAll(l=>l.Box.Top<.02 && l.Box.Width<.21 && Regex.IsMatch(l.Text,@"^#\s*\d+$"));
            lines.RemoveAll(l=>l!=title && l.Box.Bottom<=top+.005 && l.Size<title.Size*.97 &&
                l.Figure==null && !l.IsBand &&
                (metaHeader.IsMatch(l.Text) || l.Box.Top<.095 && l.Text.Length<78 &&
                Regex.IsMatch(l.Text,@"^[A-Za-zÀ-ž0-9 \-,.&|:'’\u2013]+\z") &&
                !Regex.IsMatch(l.Text,@"(?i)\b(?:correct(?:ed|ion)|erratum|retract\w*|expression of concern|updated|notice)\b")));
            if(title.Text.StartsWith("OPEN ",StringComparison.Ordinal) && title.Text.Length>15 &&
               Char.IsUpper(title.Text[5]) && lines.Any(l=>l!=title && l.Size>=title.Size*.94 &&
                l.Box.Left-title.Box.Left>.055 && l.Box.Top>=title.Box.Top && l.Box.Top<title.Box.Bottom+.055)) {
                title.Text=title.Text.Substring(5).TrimStart();
                title.Left=lines.Where(l=>l.Size>=title.Size*.94 && l.Box.Left>title.Box.Left &&
                    l.Box.Top>title.Box.Top && l.Box.Top<title.Box.Bottom+.055).Select(l=>l.Left).DefaultIfEmpty(title.Left).Min();
            }
            int sectionIndex=lines.FindIndex(l=>l.Box.Top>title.Box.Bottom && l.Box.Top<.78 && abstractHead.IsMatch(l.Text));
            if(sectionIndex<=0) return;
            int last=lines.FindLastIndex(sectionIndex-1,sectionIndex,l=>l.Size>=title.Size*.88 && l.Text.Length>=3);
            if(last<0 || last+1>=sectionIndex) return;
            var authors=lines.GetRange(last+1,sectionIndex-last-1);
            if(authors.Any(l=>section.IsMatch(l.Text) || l.Size>title.Size*.86 || l.IsBand || l.Figure!=null ||
                Regex.IsMatch(l.Text,@"(?i)^(?:fig(?:ure)?|table)\s*\d|^(?:highlights|plain language|significan(?:ce|t)|key (?:points|messages)|results|abstract)\b"))) return;
            if(authors.Any(l=>noteCue.IsMatch(l.Text) || Regex.IsMatch(l.Text,@"(?i)\b(?:university|hospital|college|institute|department|school|division|affiliations)\b")) ||
                authors.Count<9 && authors.Any(l=>l.Text.Contains(",") && Regex.IsMatch(l.Text,@"[¹²³⁴⁵⁶⁷⁸⁹]"))) {
                lines.RemoveRange(last+1,sectionIndex-last-1);
            }
        }
        // Full-width sidebars frequently repeat the two columns of the
        // article. Read both halves of a boxed paragraph before resuming
        // the body below it. Use the very same sections for hit testing.
        static List<Rect> TextPanels(Page page,List<Line> lines,double w,double h,CancellationToken token) {
            if(lines.Count<18 || lines.Count>1500) return null;
            List<Rect> frames=null;
            try {
                if(page.Paths.Count==0 || page.Paths.Count>700) return null;
                foreach(var path in page.Paths) {
                    if(path.IsClipping || (!path.IsFilled && !path.IsStroked)) continue;
                    token.ThrowIfCancellationRequested();
                    var bounds=path.GetBoundingRectangle();
                    if(!bounds.HasValue) continue;
                    var q=bounds.Value;
                    var box=new Rect(new Point(q.Left/w,1-q.Top/h),new Point(q.Right/w,1-q.Bottom/h));
                    if(box.Width<.56 || box.Width>.96 || box.Height<.10 || box.Height>.68 ||
                        box.Top<.016 || box.Bottom>.98 || box.Left<0 || box.Right>1) continue;
                    if(frames!=null && frames.Any(r=>r.IntersectsWith(box))) continue;
                    var inside=lines.Where(l=>l.Box.Top+l.Box.Height*.5>=box.Top &&
                        l.Box.Top+l.Box.Height*.5<box.Bottom).ToList();
                    if(inside.Count<12 || inside[0].Text.Length>120 ||
                        inside.Any(l=>l.Box.Left<box.Left-.006 || l.Box.Right>box.Right+.006 ||
                            l.Box.Top<box.Top-.005 || l.Box.Bottom>box.Bottom+.005 ||
                            tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text))) continue;
                    double mid=box.Left+box.Width*.5;
                    var text=inside.Where(l=>l.Text.Length>=26 && Prose(l)).ToList();
                    if(text.Count<inside.Count*.56 || text.Count(l=>l.Box.Right<mid+.018)<4 ||
                        text.Count(l=>l.Box.Left>mid-.018)<4 ||
                        text.Count(l=>l.Box.Left<mid-.035 && l.Box.Right>mid+.035)>1) continue;
                    if(frames==null) frames=new List<Rect>();
                    frames.Add(box);
                    if(frames.Count>=6) break;
                }
            } catch(OperationCanceledException) {throw;}
            catch(Exception) {return null;}
            if(frames!=null) frames.Sort((a,b)=>a.Top.CompareTo(b.Top));
            return frames;
        }
        static void PageColumns(List<Line> lines,List<Rect> panels,double width,CancellationToken token,
            Action<List<Line>,List<Line>,double> emit) {
            if(panels!=null) foreach(var panel in panels) {
                int first=lines.FindIndex(l=>l.Box.Top+l.Box.Height*.5>=panel.Top);
                if(first<0) break;
                int last=lines.FindIndex(first,l=>l.Box.Top+l.Box.Height*.5>=panel.Bottom);
                if(last<0) last=lines.Count;
                if(last-first<8) continue;
                var inner=lines.GetRange(first,last-first);
                if(inner.Any(l=>l.Figure!=null || !Artwork.Inside(panel,l.Box))) continue;
                if(first>0) Columns(lines.GetRange(0,first),width,token,emit);
                Columns(inner,width,token,emit);
                lines=lines.GetRange(last,lines.Count-last);
            }
            if(lines.Count!=0) Columns(lines,width,token,emit);
        }
        static void Columns(List<Line> lines,double width,CancellationToken token,Action<List<Line>,List<Line>,double> emit,bool allowSidebar=true) {
            // Estimate the gutter from repeated starts of the right column. A
            // full-width line ends the current two-column region, e.g. a caption.
            // Key points are real content. Separate this sidebar from the
            // abstract and retain both, even with a full-width byline above.
            var keys=lines.FirstOrDefault(l=>l.Box.Left<.26 && l.Box.Right<.30 &&
                Regex.IsMatch(l.Text,@"(?i)^(?:key (?:points?|messages)|highlights?)\s*[:：]?$"));
            if(allowSidebar && keys!=null) {
                var flow=lines.Where(l=>l.Box.Left>=.24 && l.Box.Left<.36 && l.Box.Width>.42 &&
                    l.Box.Top>keys.Box.Top-.024 && l.Box.Top<keys.Box.Top+.45 && Prose(l)).ToList();
                if(flow.Count>=5 && flow.Min(l=>l.Box.Top)<keys.Box.Top+.04) {
                    double gutter=flow.Min(l=>l.Left)-1,begin=Math.Min(keys.Box.Top,flow.Min(l=>l.Box.Top))-.004;
                    double end=flow.Max(a=>a.Box.Bottom);
                    var block=lines.Where(l=>l.Box.Top>=begin && l.Box.Right<gutter/width &&
                        l.Box.Top<=end && !l.IsBand && l.Figure==null).ToList();
                    if(block.Count>=4 && block.Any(l=>bullet.IsMatch(l.Text))) {
                        int at=lines.FindIndex(l=>l.Box.Top>=begin);
                        if(at>0) emit(lines.Take(at).ToList(),new List<Line>(),width);
                        // Keep the sidebar independent of both the abstract
                        // and any smaller columns that resume below it.
                        keys.Level=2;
                        foreach(var l in block) if(l!=keys) l.Level=0;
                        emit(block,new List<Line>(),gutter);
                        var remainder=lines.Skip(at).Except(block).ToList();
                        int lower=remainder.FindIndex(l=>l.Box.Top>end && l.Box.Left<.24 && l.Box.Right<.505);
                        if(lower<0) emit(remainder,new List<Line>(),width);
                        else {
                            var next=remainder[lower];
                            // Both halves of the same baseline belong
                            // to the lower block, in either paint order.
                            while(lower>0 && Math.Abs(remainder[lower-1].Y-next.Y)<next.Size*.45) lower--;
                            emit(remainder.Take(lower).ToList(),new List<Line>(),width);
                            Columns(remainder.Skip(lower).ToList(),width,token,emit,false);
                        }
                        return;
                    }
                }
            }
            var sidebar=lines.Where(l=>l.Left>=width*.315 && l.Left<width*.45 && l.Right>width*.64).ToList();
            bool narrowLeft=sidebar.Count>=5 && lines.Count(l=>l.Left<width*.22 && l.Right<width*.306)>=5 &&
                lines.Count(l=>l.Left<width*.25 && l.Right>width*.4)<3;
            var rightStarts=lines.Where(l=>l.Left>=width*(narrowLeft?.315:.45) && l.Left<=width*.63 && l.Right>width*.62)
                .Select(l=>l.Left).OrderBy(x=>x).ToList();
            bool columns=rightStarts.Count>=2 && lines.Count(l=>l.Left<width*.38 && l.Right<=rightStarts[0])>=2;
            double split=columns?rightStarts[rightStarts.Count/5]-1:width;
            double shifted=LeftGutter(lines,width);
            if(shifted>0) {columns=true;split=shifted;narrowLeft=false;}
            // A wide block with justified word gaps is one column, even
            // when a few words happen to begin in the middle of the page.
            if(columns && !narrowLeft && shifted==0 && rightStarts.Count<32 &&
                lines.Count(l=>l.Left<split-width*.1 && l.Right>split+width*.1 && Prose(l))>=6 &&
                !lines.Any(l=>l.Left>=split-2 && l.Left<split+width*.055 && Prose(l)) &&
                !lines.Any(l=>l.ColumnEnd)) {
                columns=false;split=width;
            }
            // A remaining indented, single text block may have occupied the
            // right side of a title page before the metadata strip was removed.
            if(columns && shifted==0 && !narrowLeft && !lines.Any(l=>l.Left<width*.285) &&
                lines.Count(l=>l.Box.Width>.47 && l.Text.Length>35)>=5) {columns=false;split=width;}
            var left=new List<Line>(); var right=new List<Line>();
            Action flush=()=>{
                if(left.Count==0 && right.Count==0) return;
                if(narrowLeft && split<width*.45 && right.Count>0 && left.All(l=>l.Right<=split+2)) {
                    emit(right,new List<Line>(),width);
                    if(left.Count>0) emit(left,new List<Line>(),split);
                } else emit(left,right,split);
                left.Clear(); right.Clear();
            };
            foreach(var l in lines) {
                token.ThrowIfCancellationRequested();
                if(l.IsBand) {flush();emit(new List<Line>{l},new List<Line>(),width);continue;}
                if(columns && !l.ColumnEnd && l.Left<split-2 && l.Right>split+2) {
                    if(right.Count>0) flush();
                    // Keep successive full-width lines in a single flow.
                    left.Add(l);
                } else if(columns && l.Left>=split-2) {
                    right.Add(l);
                } else left.Add(l);
            }
            flush();
        }
        static IEnumerable<Line> JoinRuns(List<Line> lines) {
            Line row=null;
            foreach(var part in lines) {
                if(row!=null && row.Figure==null && part.Figure==null && Math.Abs(part.Y-row.Y)<row.Size*.25 && part.Left>=row.Right-.5) {
                    bool cell=part.Left-row.Right>row.Size*1.35;
                    row.Text+=(cell?"   ·   ":" ")+part.Text;
                    row.Cells|=cell;
                    if(row.Cells) row.Level=0;
                    row.Right=part.Right;
                    row.Box.Union(part.Box);
                } else {
                    if(row!=null) yield return row;
                    row=part;
                }
            }
            if(row!=null) yield return row;
        }
        // Quoted interviews often end with a participant identifier
        // after the punctuation. The next quote can start a new column.
        static bool NewQuotation(string prior,string next) {
            return next.Length>1 && (next[0]=='“' || next[0]=='"' || next[0]=='「') &&
                Regex.IsMatch(prior.Substring(Math.Max(0,prior.Length-54)),
                    @"[”""」](?:\s*[\[(（][^()\]\r\n]{1,36}[\])）])?[.。]?$");
        }
        // Check typography and geometry before using this rule. A final
        // dot in a dotted initialism can precede the rest of a title.
        internal static bool TitleContinues(string prior,string next) {
            return !Regex.IsMatch(prior,@"[.?!。！？]$") ||
                (next.Length>0 && Char.IsLower(next[0]) && Regex.IsMatch(prior,@"\b(?:[A-Z]\.){2,}$"));
        }
        static void AddColumn(List<Passage> rows,List<Line> lines,bool second,double split) {
            if(lines.Count==0) return;
            var text=new StringBuilder();
            Rect box=Rect.Empty;
            Line first=null,prior=null;
            double right=lines.Max(l=>l.Right);
            double narrow=lines.Where(l=>l.Right<=split).Select(l=>l.Right).DefaultIfEmpty(right).Max();
            var spacing=new List<double>();
            for(int k=1;k<lines.Count;k++) {
                var a=lines[k-1];var b=lines[k];
                if(a.Level!=0 || b.Level!=0 || !Prose(a) || !Prose(b) || a.Figure!=null || b.Figure!=null ||
                    Math.Abs(a.Left-b.Left)>b.Size*.6 || Math.Abs(a.Size-b.Size)>b.Size*.14) continue;
                double ratio=(b.Y-a.Y)/b.Size;
                if(ratio>1 && ratio<2.35) spacing.Add(ratio);
            }
            spacing.Sort();
            double leading=spacing.Count<4?1.64:Math.Max(1.64,Math.Min(2.34,spacing[spacing.Count/2]*1.15));
            Action commit=()=>{
                if(text.Length==0) return;
                string source=text.ToString();
                var last=rows.LastOrDefault();
                if(second && last!=null && !last.HasFigure && !last.Heading && first.Level==0 && !first.Cells &&
                    last.Bounds.Bottom>first.Box.Top && last.Bounds.Right<=first.Box.Left+.02 &&
                    !endOfParagraph.IsMatch(last.Source) && !bullet.IsMatch(source) && !NewQuotation(last.Source,source) &&
                    (Char.IsLower(source[0]) || last.Source.EndsWith("-") || last.Source.Length>80)) {
                    var joined=new StringBuilder(last.Source);
                    AppendLine(joined,source);
                    rows[rows.Count-1]=new Passage(rows.Count,joined.ToString()) { Bounds=last.Bounds, Continuation=box };
                } else rows.Add(new Passage(rows.Count+1,source,first.Level>0){Level=first.Level,Bounds=box});
                second=false;
                text.Clear(); box=Rect.Empty;
            };
            var joinedLines=JoinRuns(lines).ToList();
            for(int j=0;j<joinedLines.Count;j++) {
                var line=joinedLines[j];
                if(!line.Cells || line.Figure!=null || line.IsBand || line.Text.Length<22 ||
                    line.Text.Length>180 || line.Box.Width<.23 || line.Level!=0) continue;
                var cells=line.Text.Split(new[]{"   ·   "},StringSplitOptions.None);
                if(cells.Length<3 || cells.Count(c=>Regex.IsMatch(c,@"[a-z]{2,}"))<2 ||
                    cells.Any(c=>c.Length>48) || Regex.IsMatch(line.Text,@"^[\p{N}±]")) continue;
                // A single widely justified line in a paragraph shares its
                // margins, leading and type size. Adjacent grid rows do not.
                bool prose=false;
                for(int k=j-1;k<=j+1;k+=2) {
                    if(k<0 || k>=joinedLines.Count) continue;
                    var near=joinedLines[k];
                    if(near.Cells || near.Level>0 || near.Figure!=null || !Prose(near) ||
                        Math.Abs(near.Size-line.Size)>line.Size*.07 || Math.Abs(near.Left-line.Left)>line.Size*2.7 ||
                        Math.Abs(near.Right-line.Right)>line.Size*.64 ||
                        Math.Abs(near.Y-line.Y)>line.Size*1.62 || Math.Abs(near.Y-line.Y)<line.Size*.8) continue;
                    prose=true;
                }
                if(prose) {line.Text=String.Join(" ",cells);line.Cells=false;}
            }
            foreach(var line in joinedLines) {
                if(line.Figure!=null) {
                    commit();
                    // A numbered legend can precede an unlabelled raster.
                    // Keep the crop unchanged, but associate its text with the
                    // image for translation, hover, export and the page index.
                    var last=rows.LastOrDefault();
                    var label=last==null?Match.Empty:captionStart.Match(last.Source);
                    if(label.Success && !last.Heading && !last.HasFigure && last.Continuation.IsEmpty &&
                        !last.Bounds.IsEmpty && String.IsNullOrEmpty(line.Text) &&
                        (line.Figure.Label??"").StartsWith("插图 ") &&
                        Regex.IsMatch(last.Source.Substring(label.Length),@"^\s*[.：:。|｜、—–]") &&
                        line.Box.Top>=last.Bounds.Bottom-.006 && line.Box.Top-last.Bounds.Bottom<.044 &&
                        line.Box.Left<last.Bounds.Right && line.Box.Right>last.Bounds.Left) {
                        line.Figure.Label=label.Groups["label"].Value;
                        rows[rows.Count-1]=new Passage(rows.Count,last.Source){Bounds=Rect.Union(last.Bounds,line.Box),Figure=line.Figure};
                    } else rows.Add(new Passage(rows.Count+1,line.Text){Bounds=line.Box,Figure=line.Figure});
                    prior=null; second=false;
                    continue;
                }
                double em=line.Size;
                bool newRow=false;
                if(prior!=null) {
                    double step=line.Y-prior.Y;
                    if(prior.Level==2 && line.Level==0 && prior.Bold && line.Bold && line.Text.Length<80 &&
                        Math.Abs(line.Size-prior.Size)<em*.09 && Math.Abs(line.Left-prior.Left)<em*.3 &&
                        step>em*.75 && step<em*1.6 && !endOfParagraph.IsMatch(prior.Text)) line.Level=2;
                    bool indent=line.Left-prior.Left>em*.64 && !bullet.IsMatch(prior.Text);
                    double edge=prior.Right<=split?narrow:right;
                    bool boundary=step<em*.45 || step>em*(line.Level==0?leading:1.64) || bullet.IsMatch(line.Text) || panelCaption.IsMatch(line.Text) ||
                        Math.Abs(prior.Size-em)>em*.2 || line.Level!=prior.Level ||
                        (prior.Cells!=line.Cells) ||
                        (line.Level>0 && (section.IsMatch(prior.Text) || section.IsMatch(line.Text))) ||
                        NewQuotation(prior.Text,line.Text) || (indent && !prior.Text.EndsWith("-")) ||
                        (endOfParagraph.IsMatch(prior.Text) && edge-prior.Right>em*3.5);
                    if(line.Level==1 && prior.Level==1 && !prior.Cells && !line.Cells &&
                        (Math.Abs(line.Left-prior.Left)<em*.42 || (line.Box.Top<.39 && prior.Box.Width>.48 &&
                        line.Box.Width>.38 && prior.Text.Length>30 && Math.Abs(line.Left-prior.Left)<em*3.4)) &&
                        Math.Abs(line.Size-prior.Size)<em*.08 &&
                        step>em*.76 && (step<em*1.56 || (step<em*2.1 && line.Box.Top<.395 &&
                        prior.Box.Width>.31 && prior.Text.Length>25 && !metaHeader.IsMatch(line.Text))) && !section.IsMatch(prior.Text) && !section.IsMatch(line.Text) &&
                        TitleContinues(prior.Text,line.Text)) boundary=false;
                    if(line.Cells && prior.Cells && step>0 && step<em*2.9 && text.Length<800) {
                        boundary=false; newRow=true;
                    }
                    if(boundary) commit();
                }
                if(text.Length==0) first=line;
                if(newRow) text.Append('\n').Append(line.Text);
                else AppendLine(text,line.Text);
                box.Union(line.Box);
                prior=line;
            }
            commit();
        }
    }
}
