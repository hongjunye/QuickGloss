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
            internal bool Bold,Cells;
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
            if(source.Count<32 || source.Count(r=>r.Source.Length<=32)<source.Count*.55) return source;
            var result=new List<Passage>();
            var group=new StringBuilder();
            Rect area=Rect.Empty;
            Action flush=()=>{
                if(group.Length==0) return;
                result.Add(new Passage(result.Count+1,group.ToString()){Bounds=area});
                group.Clear(); area=Rect.Empty;
            };
            foreach(var row in source) {
                if(row.Source.Length>45 || !row.Continuation.IsEmpty || section.IsMatch(row.Source) ||
                    panelCaption.IsMatch(row.Source) || row.Bounds.IsEmpty) {
                    flush();
                    result.Add(new Passage(result.Count+1,row.Source,row.Heading){
                        Bounds=row.Bounds,Continuation=row.Continuation,Level=row.Level});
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
                Baseline near=null;
                for(int j=i-1;j<=i+1;j+=2) {
                    if(j<0 || j>=bands.Count) continue;
                    var cand=bands[j];
                    if(cand.Size<small.Size*1.12 || cand.Glyphs.Count==0 ||
                        Math.Abs(small.Y-cand.Y)>cand.Size*.52) continue;
                    if(near==null || Math.Abs(small.Y-cand.Y)<Math.Abs(small.Y-near.Y)) near=cand;
                }
                if(near!=null) {near.Glyphs.AddRange(small.Glyphs); small.Glyphs.Clear();}
            }
            return bands;
        }
        static Line MakeLine(List<Letter> glyphs,double width,double height,double baseline,bool selectable) {
            var letters=glyphs.Where(g=>!String.IsNullOrWhiteSpace(g.Value)).ToList();
            if(letters.Count==0) return null;
            double size=letters.Select(g=>g.PointSize).OrderBy(v=>v).ElementAt(letters.Count/2);
            size=Math.Max(size,1);
            double left=letters[0].StartBaseLine.X,right=letters.Max(g=>g.EndBaseLine.X);
            double top=letters.Max(g=>g.BoundingBox.Top), bottom=letters.Min(g=>g.BoundingBox.Bottom);
            var text=new StringBuilder();
            var edges=selectable?new List<float>():null;
            Letter previous=null;
            bool space=false;
            foreach(var g in glyphs) {
                if(String.IsNullOrWhiteSpace(g.Value)) {space=true; continue;}
                if(previous!=null) {
                    double gap=g.StartBaseLine.X-previous.EndBaseLine.X;
                    if(previous.Value==g.Value && Math.Abs(previous.StartBaseLine.X-g.StartBaseLine.X)<.12) continue;
                    if(space || gap>size*.16) {
                        if(selectable) edges.Add((float)(previous.EndBaseLine.X/width));
                        text.Append(' ');
                    }
                }
                string value=g.Value;
                if(g.PointSize<size*.87 && g.StartBaseLine.Y-baseline>size*.16 && value.Length==1) {
                    int k="0123456789+-".IndexOf(value[0]);
                    if(k>=0) value="⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻"[k].ToString();
                }
                if(selectable) for(int j=0;j<value.Length;j++)
                    edges.Add((float)((g.StartBaseLine.X+(g.EndBaseLine.X-g.StartBaseLine.X)*j/value.Length)/width));
                text.Append(value); previous=g; space=false;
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
            if(line.Y<height*.15 && Regex.IsMatch(text,@"^(?:ll|OPEN ACCESS|Article|Research Article)$")) return true;
            if(line.Y>height*.89 && (text=="ll" || imprint.IsMatch(text))) return true;
            if((line.Y<height*.07 || line.Y>height*.94) && pageNumber.IsMatch(text)) return true;
            return false;
        }
        static List<Passage> ReadHorizontal(Page page,CancellationToken token,List<PdfRun> layer) {
            double w=page.Width,h=page.Height;
            if(w<=0 || h<=0) return null;
            var glyphs=page.Letters.ToList();
            if(glyphs.Count(c=>Math.Abs(c.StartBaseLine.Y-c.EndBaseLine.Y)>.5 ||
                c.EndBaseLine.X<c.StartBaseLine.X-.1)>glyphs.Count*.03) return null;
            var sizes=glyphs.Where(c=>c.PointSize>0 && !String.IsNullOrWhiteSpace(c.Value)).Select(c=>c.PointSize).OrderBy(x=>x).ToList();
            if(sizes.Count==0) return null;
            double median=sizes[sizes.Count/2];
            var lines=new List<Line>();
            foreach(var band in Baselines(glyphs,token)) {
                if(band.Glyphs.Count==0) continue;
                var run=new List<Letter>();
                double end=0;
                foreach(var g in band.Glyphs.OrderBy(c=>c.StartBaseLine.X)) {
                    if(!String.IsNullOrWhiteSpace(g.Value)) {
                        if(run.Count>0 && g.StartBaseLine.X-end>Math.Max(4.5,band.Size*.85)) {
                            var part=MakeLine(run,w,h,band.Y,layer!=null);
                            if(part!=null) lines.Add(part);
                            run.Clear();
                        }
                        end=g.EndBaseLine.X;
                    }
                    if(run.Count>0 || !String.IsNullOrWhiteSpace(g.Value)) run.Add(g);
                }
                var last=MakeLine(run,w,h,band.Y,layer!=null);
                if(last!=null) lines.Add(last);
            }
            if(layer!=null) {
                // Keep selectable text on the original, including bylines and page furniture.
                Columns(lines,w,token,(left,right,split)=>{
                    layer.AddRange(left.Select(l=>l.Run));
                    layer.AddRange(right.Select(l=>l.Run));
                });
            }
            lines.RemoveAll(l=>Furniture(l,h));
            if(lines.Count(l=>Regex.IsMatch(l.Text,@"^[A-Z]$"))>=3)
                lines.RemoveAll(l=>Regex.IsMatch(l.Text,@"^[A-Z]$") && l.Bold);
            // On scholarly title pages only, leave the author/affiliation block on
            // the original when there is both a title and an explicit abstract.
            int start=lines.FindIndex(l=>articleStart.IsMatch(l.Text));
            if(start>1 && lines.Take(start).Any(l=>l.Text.Contains("@") || l.Text.Contains("doi.org/"))) {
                int title=lines.FindLastIndex(start-1,start,l=>l.Size>=median*1.35);
                if(title>=0) lines.RemoveRange(title+1,start-title-1);
            }
            foreach(var l in lines) {
                if(l.Size>median*1.45 && l.Text.Length<180) l.Level=1;
                else if(section.IsMatch(l.Text) || (l.Bold && l.Text.Length<130 &&
                    !endOfParagraph.IsMatch(l.Text))) l.Level=2;
                else if(l.Size>median*1.25 && l.Text.Length<110 && !endOfParagraph.IsMatch(l.Text)) l.Level=3;
            }
            if(lines.Count>15000) throw new Problem("本页文字行过多，请拆分后阅读。");
            var rows=new List<Passage>();
            Columns(lines,w,token,(left,right,split)=>{
                AddColumn(rows,left,false,split);
                AddColumn(rows,right,left.Count>0,w);
            });
            return rows;
        }
        static void Columns(List<Line> lines,double width,CancellationToken token,Action<List<Line>,List<Line>,double> emit) {
            // Estimate the gutter from repeated starts of the right column. A
            // full-width line ends the current two-column region, e.g. a caption.
            var rightStarts=lines.Where(l=>l.Left>=width*.45 && l.Left<=width*.63 && l.Right>width*.62)
                .Select(l=>l.Left).OrderBy(x=>x).ToList();
            bool columns=rightStarts.Count>=2 && lines.Count(l=>l.Left<width*.38 && l.Right<=rightStarts[0])>=2;
            double split=columns?rightStarts[rightStarts.Count/5]-1:width;
            var left=new List<Line>(); var right=new List<Line>();
            Action flush=()=>{
                if(left.Count==0 && right.Count==0) return;
                emit(left,right,split);
                left.Clear(); right.Clear();
            };
            foreach(var l in lines) {
                token.ThrowIfCancellationRequested();
                if(columns && l.Left<split-2 && l.Right>split+2) {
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
                if(row!=null && Math.Abs(part.Y-row.Y)<row.Size*.25 && part.Left>=row.Right-.5) {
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
        static void AddColumn(List<Passage> rows,List<Line> lines,bool second,double split) {
            if(lines.Count==0) return;
            var text=new StringBuilder();
            Rect box=Rect.Empty;
            Line first=null,prior=null;
            double right=lines.Max(l=>l.Right);
            double narrow=lines.Where(l=>l.Right<=split).Select(l=>l.Right).DefaultIfEmpty(right).Max();
            Action commit=()=>{
                if(text.Length==0) return;
                string source=text.ToString();
                var last=rows.LastOrDefault();
                if(second && last!=null && !last.Heading && first.Level==0 && !first.Cells &&
                    last.Bounds.Bottom>first.Box.Top && last.Bounds.Right<=first.Box.Left+.02 &&
                    !endOfParagraph.IsMatch(last.Source) && !bullet.IsMatch(source) &&
                    (Char.IsLower(source[0]) || last.Source.EndsWith("-") || last.Source.Length>80)) {
                    var joined=new StringBuilder(last.Source);
                    AppendLine(joined,source);
                    rows[rows.Count-1]=new Passage(rows.Count,joined.ToString()) { Bounds=last.Bounds, Continuation=box };
                } else rows.Add(new Passage(rows.Count+1,source,first.Level>0){Level=first.Level,Bounds=box});
                second=false;
                text.Clear(); box=Rect.Empty;
            };
            foreach(var line in JoinRuns(lines)) {
                double em=line.Size;
                bool newRow=false;
                if(prior!=null) {
                    double step=line.Y-prior.Y;
                    bool indent=line.Left-prior.Left>em*.64 && !bullet.IsMatch(prior.Text);
                    double edge=prior.Right<=split?narrow:right;
                    bool boundary=step<em*.45 || step>em*1.64 || bullet.IsMatch(line.Text) || panelCaption.IsMatch(line.Text) ||
                        Math.Abs(prior.Size-em)>em*.2 || line.Level!=prior.Level ||
                        (prior.Cells!=line.Cells) ||
                        (line.Level>0 && (section.IsMatch(prior.Text) || section.IsMatch(line.Text))) ||
                        (indent && !prior.Text.EndsWith("-")) ||
                        (endOfParagraph.IsMatch(prior.Text) && edge-prior.Right>em*3.5);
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
