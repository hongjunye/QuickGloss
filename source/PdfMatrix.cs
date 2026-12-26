using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Page=UglyToad.PdfPig.Content.Page;
using Letter=UglyToad.PdfPig.Content.Letter;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        // Inset tables with left aligned groups use a short rule under
        // each group and an unbroken rule below all child columns.
        // Require matching column starts and a nonempty child in each
        // slot. With any ambiguity leave the ordinary header intact.
        static int InsetHeader(List<Rect> paths,Rect area,List<List<Line>> bands,
            List<double> cuts,PdfTable grid) {
            int count=cuts.Count-1;
            if(count<3 || bands.Count<4) return 0;
            var rules=paths.Where(r=>r.Height<=.002 && r.Width>.028 && r.Left>=area.Left-.003 &&
                r.Right<=area.Right+.003 && r.Top>=area.Top+.013 && r.Top<area.Top+.084).ToList();
            // The last small segment may be missing directly below
            // a blank or vertically spanning header cell.
            var close=rules.GroupBy(r=>Math.Round(r.Top,4)).Where(g=>
                g.Count()>=Math.Max(1,count-1) && g.Min(r=>r.Left)<area.Left+.024 && g.Max(r=>r.Right)>area.Right-.024)
                .OrderBy(g=>g.Key).FirstOrDefault(g=>{
                    double right=area.Left;
                    foreach(var piece in g.OrderBy(r=>r.Left)) {
                        if(piece.Left>right+.034) return false;
                        right=Math.Max(right,piece.Right);
                    }
                    return true;
                });
            if(close==null) return 0;
            var sub=rules.Where(r=>r.Top<close.Key-.004).OrderBy(r=>r.Left).ToList();
            if(sub.Count>count/2) return 0;
            int end=bands.FindIndex(b=>b[0].Box.Top>close.Key-.001);
            if(end<2 || end>8 || end+2>=bands.Count) return 0;
            var head=bands.Take(end).SelectMany(b=>b).ToList();
            if(sub.Count==0 && head.Any(l=>!l.Bold)) return 0;
            var slots=new List<PdfTable.Cell>();
            var taken=new HashSet<Line>();
            var used=new HashSet<int>();
            Func<Line,int> col=l=>cuts.FindLastIndex(x=>x<=l.Box.Left+.006);
            Func<List<Line>,string> combine=parts=>{
                var text=new StringBuilder();
                foreach(var l in parts.OrderBy(l=>l.Y)) AppendLine(text,l.Text);
                return text.ToString();
            };
            foreach(var line in sub) {
                var ids=Enumerable.Range(0,count).Where(i=>cuts[i]+.012>=line.Left-.008 &&
                    cuts[i]+.012<=line.Right-.005).ToList();
                if(ids.Count<2 || ids.Any(used.Contains)) return 0;
                var parts=head.Where(l=>ids.Contains(col(l))).ToList();
                var top=parts.Where(l=>l.Box.Bottom<line.Top+.002).ToList();
                if(top.Count==0 || top.Any(l=>col(l)!=ids[0] || l.Box.Right>line.Right+.012)) return 0;
                slots.Add(new PdfTable.Cell{Row=0,Column=ids[0],Across=ids.Count,Text=combine(top)});
                taken.UnionWith(top);
                foreach(int c in ids) {
                    var labels=parts.Where(l=>col(l)==c && l.Box.Top>line.Top-.002 && !taken.Contains(l)).ToList();
                    if(labels.Count==0 || labels.Any(l=>l.Box.Right>cuts[c+1]+.02)) return 0;
                    slots.Add(new PdfTable.Cell{Row=1,Column=c,Text=combine(labels)});
                    taken.UnionWith(labels);
                    used.Add(c);
                }
            }
            for(int i=0;i<count;i++) if(!used.Contains(i)) {
                var parts=head.Where(l=>col(l)==i).ToList();
                if(parts.Count==0 || parts.Any(l=>l.Box.Right>cuts[i+1]+.025)) return 0;
                slots.Add(new PdfTable.Cell{Row=0,Column=i,Down=sub.Count==0?1:2,Text=combine(parts)});
                taken.UnionWith(parts);
            }
            if(taken.Count!=head.Count) return 0;
            grid.HeaderDepth=grid.Rows=sub.Count==0?1:2;
            grid.Cells.AddRange(slots.OrderBy(c=>c.Row).ThenBy(c=>c.Column));
            return end;
        }
        // Some publishers draw each rule as a row of short touching
        // segments or put a light stroke over a shaded background. Only
        // reconstruct a grid between matching rules, with independently
        // repeated measurements. Ambiguous layouts keep their text layer.
        // Some PDFs draw only the column headings as consecutive short
        // rules. This is a stronger signal than text indentation, which
        // often represents groups of observations, not another column.
        static void HeaderSegments(List<Rect> paths,List<Rect> rules,List<Line> lines,Line[] titles,
            int page,double width,double height) {
            if(paths.Count>1800 || lines.Count>1500 || rules==null || rules.Count<3) return;
            var separators=paths.Where(b=>b.Height<=.003 && b.Width>.024 && b.Width<.80 &&
                b.Top>.045 && b.Top<.91).OrderBy(b=>b.Top).ToList();
            // A fully ruled grid repeats column segments down the
            // body. Its internal rules cannot serve as a closing edge.
            // Let the existing grid reader see the complete table.
            if(separators.Count<2 || separators.Count>180 ||
                rules.Count(b=>b.Width>.60)>15 ||
                separators.GroupBy(b=>Math.Round(b.Left,3)).Any(set=>
                    set.GroupBy(b=>Math.Round(b.Right,3)).Any(repeats=>repeats.Count()>5))) return;
            foreach(var bottom in rules.Where(b=>b.Width>.60 && b.Top>.12).ToList()) {
                var prior=rules.Where(b=>Math.Abs(b.Left-bottom.Left)<.004 && Math.Abs(b.Right-bottom.Right)<.004 &&
                    b.Top<bottom.Top-.006).OrderByDescending(b=>b.Top).Take(2).ToList();
                if(prior.Count!=2) continue;
                double top=prior[1].Top,head=prior[0].Top;
                if(head-top<.009 || head-top>.068 || bottom.Top-head<.05) continue;
                if(paths.Any(b=>b.Width<=.002 && b.Height>.012 && b.Left>bottom.Left+.01 &&
                    b.Left<bottom.Right-.01 && b.Top<bottom.Top-.005 && b.Bottom>head+.005)) continue;
                if(rules.Any(r=>r.Top>bottom.Top+.003 && r.Top<bottom.Top+.033 &&
                    Math.Abs(r.Left-bottom.Left)<.004 && Math.Abs(r.Right-bottom.Right)<.004)) continue;
                var marks=separators.Where(b=>Math.Abs(b.Top-head)<.0013 && b.Width<bottom.Width-.02 &&
                    b.Left>=bottom.Left-.002 && b.Right<=bottom.Right+.002).OrderBy(b=>b.Left).ToList();
                if(marks.Count<2 || marks.Count>14 || Math.Abs(marks[0].Left-bottom.Left)>.002 ||
                    Math.Abs(marks.Last().Right-bottom.Right)>.002 ||
                    marks.Skip(1).Where((m,i)=>Math.Abs(m.Left-marks[i].Right)>.002).Any()) continue;
                var title=titles.Where(l=>l.Figure==null && l.Box.Bottom<top+.002 &&
                    Math.Abs(l.Box.Left-bottom.Left)<.014 && l.Box.Bottom>top-.082 && lines.Contains(l))
                    .OrderByDescending(l=>l.Box.Bottom).FirstOrDefault();
                bool bare=title==null;
                if(bare && lines.Any(l=>l.Box.Top<top && l.Box.Bottom>top-.092 &&
                    (tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text)))) continue;
                if(bare && (page<=1 || top>.14 || lines.Any(l=>l.Box.Bottom>top-.020 && l.Box.Bottom<top &&
                    l.Box.Right>bottom.Left && l.Box.Left<bottom.Right && (l.Text.Length>=25 || l.Figure!=null)))) continue;
                var caption=new List<Line>();
                if(!bare) {
                    caption.Add(title);
                    caption.AddRange(lines.Where(l=>l!=title && l.Y>title.Y+.5*title.Size && l.Box.Bottom<top+.001)
                        .OrderBy(l=>l.Y));
                    if(caption.Count>6 || top-caption.Last().Box.Bottom>.021 ||
                        caption.Any(l=>l.Figure!=null || Math.Abs(l.Box.Left-bottom.Left)>.015 ||
                            Math.Abs(l.Size-title.Size)>.12*title.Size) ||
                        caption.Skip(1).Where((l,j)=>l.Y-caption[j].Y>l.Size*1.53).Any()) continue;
                }
                var all=lines.Where(l=>l.Box.Top+l.Box.Height*.5>top && l.Box.Top+l.Box.Height*.5<bottom.Top)
                    .OrderBy(l=>l.Y).ToList();
                if(all.Count<8 || all.Count>900 || all.Any(l=>l.Figure!=null || l.Box.Left<bottom.Left-.003 ||
                    l.Box.Right>bottom.Right+.003 || l.Text.Length>118 || tableStart.IsMatch(l.Text) ||
                    captionStart.IsMatch(l.Text) || l.Box.Bottom>bottom.Top+.002)) continue;
                var header=all.Where(l=>l.Box.Top+l.Box.Height*.5<head).ToList();
                int n=marks.Count;
                if(header.Count<n || header.Count>n*4 || header[0].Box.Top<top-.002 ||
                    bottom.Top-all.Max(l=>l.Box.Bottom)>.023) continue;
                var grid=new PdfTable {Widths=marks.Select(b=>b.Width/bottom.Width).ToArray(),HeaderDepth=1};
                if(!BandCells(header,marks,grid,true)) continue;
                var groups=new List<List<Line>>();
                foreach(var line in all.Skip(header.Count)) {
                    if(groups.Count==0 || line.Y-groups.Last()[0].Y>Math.Max(line.Size,groups.Last()[0].Size)*.65)
                        groups.Add(new List<Line>());
                    groups.Last().Add(line);
                }
                if(groups.Count<3 || groups.Count>120 || groups.Count*n>950 ||
                    groups.Count(g=>g.Count>=2 && g.Any(MeasureCell))<Math.Max(3,groups.Count*.34)) continue;
                var rows=new List<List<Line>>();
                foreach(var group in groups) {
                    // A wrapped cell has tighter leading. Keep isolated
                    // section headings separate from the next reading.
                    if(rows.Count>0 && group.Count==1 && group[0].Y-rows.Last().Last().Y<group[0].Size*1.39 &&
                        !MeasureCell(group[0]) && !group[0].Bold && !rows.Last().Any(l=>l.Bold) &&
                        rows.Last().Any(l=>Math.Abs(l.Left-group[0].Left)<l.Size*.4))
                        rows.Last().Add(group[0]);
                    else rows.Add(group);
                }
                var columns=Subcolumns(rows,marks,grid);
                if(columns.Count*rows.Count>1050 || !rows.All(g=>BandCells(g,columns,grid,false))) continue;
                var area=new Rect(bottom.Left,top,bottom.Width,bottom.Top-top);
                grid.ReachesFoot=bottom.Top>=.825 && !lines.Any(l=>l.Box.Top>bottom.Top &&
                    l.Box.Top<.927 && (l.Figure!=null || Prose(l) && l.Text.Length>34));
                grid.RepeatsAtTop=bare;
                if(bare) {
                    title=new Line {Box=area,Text="",Size=header[0].Size,Y=top*height,Left=area.Left*width,Right=area.Right*width};
                    caption.Add(title);
                    lines.Insert(lines.IndexOf(all[0]),title);
                }
                CompleteTable(grid,caption,all,area,title,lines,width,height,bare);
            }
        }
        // A single rule may cover two estimates under one heading.
        // Split only when both numbers have independent, stable starts
        // and leave a clear physical gap on several separate rows.
        static List<Rect> Subcolumns(List<List<Line>> groups,List<Rect> headings,PdfTable table) {
            var result=new List<Rect>();
            int k=0;
            foreach(var heading in headings) {
                var candidates=new List<double>();
                int occupied=0;
                foreach(var row in groups) {
                    var values=row.Where(l=>l.Box.Left>=heading.Left-.002 && l.Box.Right<=heading.Right+.002 &&
                        Regex.IsMatch(l.Text,@"^[−–+<>=-]?\s*[.\d]*\d")).OrderBy(l=>l.Left).ToList();
                    if(values.Count>0) occupied++;
                    if(values.Count==2 && values[1].Box.Left-values[0].Box.Right>.012 &&
                        values[1].Box.Left>heading.Left+.29*heading.Width &&
                        values[1].Box.Left<heading.Left+.74*heading.Width)
                        candidates.Add(values[1].Box.Left);
                }
                int span=1;
                if(result.Count>0 && candidates.Count>=Math.Max(3,occupied*.62) &&
                    candidates.Max()-candidates.Min()<Math.Min(.021,heading.Width*.13)) {
                    double split=candidates.Min()-.005;
                    result.Add(new Rect(heading.Left,heading.Top,split-heading.Left,heading.Height));
                    result.Add(new Rect(split,heading.Top,heading.Right-split,heading.Height));
                    span=2;
                } else result.Add(heading);
                var cell=table.Cells[k++];
                cell.Column=result.Count-span;
                cell.Across=span;
            }
            double width=headings.Sum(b=>b.Width);
            table.Widths=result.Select(b=>b.Width/width).ToArray();
            return result;
        }
        static bool BandCells(List<Line> lines,List<Rect> marks,PdfTable grid,bool head) {
            var cells=new List<Line>[marks.Count];
            foreach(var line in lines) {
                double center=(line.Box.Left+line.Box.Right)*.5;
                int index=marks.FindIndex(b=>b.Left<=center && b.Right>=center);
                if(index<0 || line.Box.Left<marks[index].Left-.003 || line.Box.Right>marks[index].Right+.003) return false;
                if(cells[index]==null) cells[index]=new List<Line>();
                cells[index].Add(line);
            }
            if(head && cells.Any(c=>c==null)) return false;
            bool group=!head && cells[0]!=null && cells.Skip(1).All(c=>c==null);
            for(int i=0;i<cells.Length;i++) {
                var text=new StringBuilder();
                if(cells[i]!=null) {
                    Line last=null;
                    foreach(var l in cells[i].OrderBy(a=>a.Y).ThenBy(a=>a.Left)) {
                        if(!head && cells[i].Count==2 && last!=null && Math.Abs(l.Y-last.Y)<.7*l.Size &&
                            (Regex.IsMatch(last.Text,@"^[a-z*†‡]$") ||
                                Regex.IsMatch(last.Text,@"^[±~§¶#]$") && l.Text.Count(Char.IsLetter)>2 &&
                                last.Left>=l.Right-.4 && !l.Text.Any(Char.IsDigit)) && last.Size<l.Size*.92 &&
                            last.Left>=l.Left-.2 && last.Left<=l.Right+.3) {
                            // The superscript is a footnote. Never push it
                            // in between digits in a measured value.
                            text.Clear();text.Append(l.Text).Append(' ').Append(last.Text);
                        } else AppendLine(text,l.Text);
                        last=l;
                    }
                }
                grid.Cells.Add(new PdfTable.Cell{Row=grid.Rows,Column=i,Text=text.ToString(),Across=group?marks.Count:1});
                if(group) break;
            }
            grid.Rows++;
            return true;
        }
        static List<Rect> ThinRules(List<Rect> shapes) {
            var rules=new List<Rect>();
            var active=Rect.Empty;
            foreach(var next in shapes.Where(r=>r.Height<=.003 && r.Width>=.02 && r.Top>=.035 && r.Top<.952)
                .OrderBy(r=>Math.Round(r.Top,4)).ThenBy(r=>r.Left)) {
                if(!active.IsEmpty && Math.Abs(active.Top-next.Top)<.0012 &&
                    active.Left<=next.Left+.002 && next.Left<active.Right+.012) active.Union(next);
                else {
                    if(!active.IsEmpty && active.Width>.24) rules.Add(active);
                    active=next;
                }
            }
            if(!active.IsEmpty && active.Width>.24) rules.Add(active);
            return rules;
        }
        static readonly Regex amountCell=new Regex(@"^\s*[\(\[]?\s*[<>=+±−≈≤≥-]?\s*[\d.]*\d");
        static bool MeasureCell(Line l) {
            return amountCell.IsMatch(l.Text) && !Regex.IsMatch(l.Text,@"[a-zA-Z]{3,}");
        }
        static int Amounts(List<Line> row) {return row.Count(MeasureCell);}
        // A short horizontal rule connecting several statistical
        // columns separates their shared heading from their subheads.
        // Require a complete row of subheads. Header text is consumed
        // once and its reading order is independent of vertical centring.
        static bool PrintedHeader(List<Rect> rules,List<double> stops,List<double> columns,
            List<List<Line>> groups,PdfTable grid,bool ruled=false) {
            int count=columns.Count-1;
            if(stops.Count<3 || stops[1]-stops[0]>.085 || count<4) return false;
            var markers=rules.Where(r=>r.Top>stops[0]+.008 && r.Top<stops[1]-.008 &&
                r.Left>=columns[0]-.004 && r.Right<=columns.Last()+.004 &&
                r.Width<columns.Last()-columns[0]-.012).ToList();
            if(markers.Count!=1) return false;
            var line=markers[0];
            var head=groups.TakeWhile(g=>g.All(l=>l.Box.Top+l.Box.Height*.5<stops[1])).ToList();
            if(head.Count<2 || head.Count>9 || head.Count>=groups.Count-1 ||
                head.Any(g=>g.Count(l=>MeasureCell(l) && !(ruled && l.Bold) && !Regex.IsMatch(l.Text,
                    @"(?i)^(?:\(?\s*(?:9[059]|80)\s*%\s*(?:CI|CrI|PI)\s*\)?|[0-9]{1,2}\s*(?:h|d|wk|mo|yr))$"))>1)) return false;
            int from=columns.FindIndex(c=>Math.Abs(c-line.Left)<.027);
            int after=columns.FindIndex(c=>Math.Abs(c-line.Right)<.027);
            if(from<0 || after-from<2) return false;
            var flat=head.SelectMany(g=>g).OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            Func<Line,double> mid=l=>l.Box.Left+l.Box.Width*.5;
            var upper=flat.Where(l=>mid(l)>line.Left && mid(l)<line.Right &&
                l.Box.Bottom<=line.Top+.002).OrderBy(mid).ToList();
            if(ruled && upper.Count>1) {
                var titles=new List<Line>();
                foreach(var part in upper) {
                    var existing=titles.FirstOrDefault(l=>Math.Abs(mid(l)-mid(part))<.008);
                    if(existing==null) {
                        titles.Add(new Line{Box=part.Box,Text=part.Text,Y=part.Y,Size=part.Size});
                    } else {
                        if(Math.Abs(existing.Y-part.Y)<part.Size*.56 || Math.Abs(existing.Y-part.Y)>part.Size*1.8) return false;
                        var joined=new StringBuilder(existing.Y<part.Y?existing.Text:part.Text);
                        AppendLine(joined,existing.Y<part.Y?part.Text:existing.Text);
                        existing.Text=joined.ToString();
                        existing.Box.Union(part.Box);
                    }
                }
                upper=titles;
            }
            if(upper.Count==0 || upper.Count>4 || upper.Count*2>after-from ||
                upper.Any(l=>l.Box.Left<line.Left-.005 || l.Box.Right>line.Right+.005)) return false;
            var spans=new List<PdfTable.Cell>();
            var children=new List<PdfTable.Cell>();
            for(int i=0;i<count;i++) {
                bool sub=i>=from && i<after;
                var cell=flat.Where(l=>!(mid(l)>line.Left && mid(l)<line.Right && l.Box.Bottom<=line.Top+.002) && mid(l)>=columns[i] && mid(l)<columns[i+1])
                    .OrderBy(l=>l.Y).ToArray();
                if(cell.Length==0 || cell.Length>4 || cell.Any(l=>l.Box.Left<columns[i]-.019 ||
                    l.Box.Right>columns[i+1]+.019 || sub && l.Box.Top<line.Top-.003) ||
                    cell.Skip(1).Where((l,j)=>l.Y-cell[j].Y<l.Size*.60).Any()) return false;
                var value=new StringBuilder();
                foreach(var part in cell) AppendLine(value,part.Text);
                var slot=new PdfTable.Cell{Row=sub?1:0,Column=i,Down=sub?1:2,Text=value.ToString()};
                if(sub) children.Add(slot);else spans.Add(slot);
            }
            int current=from;
            for(int j=0;j<upper.Count;j++) {
                int next=after;
                if(j+1<upper.Count) {
                    double halfway=(mid(upper[j])+mid(upper[j+1]))*.5;
                    next=columns.FindIndex(v=>Math.Abs(v-halfway)<.022);
                }
                if(next-current<2 || Math.Abs(mid(upper[j])-(columns[current]+columns[next])*.5)>.026)
                    return false;
                spans.Add(new PdfTable.Cell{Row=0,Column=current,Across=next-current,Text=upper[j].Text});
                current=next;
            }
            grid.Cells.AddRange(spans.OrderBy(c=>c.Column));
            grid.Cells.AddRange(children);
            grid.Rows-=head.Count-2;
            grid.HeaderDepth=2;
            groups.RemoveRange(0,head.Count);
            return true;
        }
        // A rule above and below every record is stronger evidence than
        // baselines. In particular a vertically centred test statistic may
        // be on neither of the lines containing a neighbouring n and %.
        static bool BandedGrid(List<Rect> rules,Line title,List<Line> lines,double width,double height) {
            if(rules==null || rules.Count<6 || rules.Count>900 || lines.Count>2300 ||
                title.Box.Top>.78 || title.Figure!=null) return false;
            var first=rules.FirstOrDefault(r=>r.Top>title.Box.Bottom-.002 && r.Top<title.Box.Bottom+.072 &&
                r.Width>.46 && r.Left<title.Box.Left+.015 && r.Right>title.Box.Right-.012);
            if(first.Width<=0) return false;
            double left=first.Left,right=first.Right;
            var stops=rules.Where(r=>r.Top>=first.Top && r.Top<.938 &&
                Math.Abs(r.Left-left)<.003 && Math.Abs(r.Right-right)<.003).Select(r=>r.Top).ToList();
            if(stops.Count<6 || stops.Count>92 || stops.Last()-first.Top<.09 ||
                stops.Skip(1).Where((y,i)=>y-stops[i]<.008 || y-stops[i]>.094).Any()) return false;
            Func<Line,double> cx=l=>l.Box.Left+l.Box.Width*.5;
            Func<Line,double> cy=l=>l.Box.Top+l.Box.Height*.5;
            var all=lines.Where(l=>l!=title && cy(l)>title.Box.Bottom-.001 && cy(l)<stops.Last() &&
                l.Box.Left<right-.002 && l.Box.Right>left+.002).OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(all.Count<14 || all.Count>1050 || all.Any(l=>l.Figure!=null || l.Box.Left<left-.006 ||
                l.Box.Right>right+.006 || l.Text.Length>126 || tableStart.IsMatch(l.Text) ||
                captionStart.IsMatch(l.Text))) return false;
            var caption=new List<Line>{title};
            foreach(var line in all.TakeWhile(l=>cy(l)<first.Top)) {
                if(Math.Abs(line.Box.Left-title.Box.Left)>.017 || line.Y-caption.Last().Y<line.Size*.65 ||
                    line.Y-caption.Last().Y>line.Size*1.9 || Math.Abs(line.Size-title.Size)>title.Size*.25) return false;
                caption.Add(line);
            }
            var body=all.Skip(caption.Count-1).ToList();
            var bands=Enumerable.Range(0,stops.Count-1).Select(i=>new List<Line>()).ToList();
            foreach(var l in body) {
                int i=stops.FindLastIndex(y=>y<=cy(l));
                if(i<0 || i>=bands.Count || l.Box.Top<stops[i]-.003 || l.Box.Bottom>stops[i+1]+.003) return false;
                bands[i].Add(l);
            }
            if(bands.Any(b=>b.Count==0)) return false;
            // Require every non-heading band to confirm the same centres.
            // Reject ambiguous singleton numbers and ragged or spanning rows.
            var rows=bands.Skip(1).Where(b=>b.Count>1).ToList();
            if(rows.Count<4 || rows.Count*2<bands.Count || rows.Count(b=>Amounts(b)>=2)<3) return false;
            var axes=new List<double>();
            foreach(double x in rows[0].Select(cx).OrderBy(x=>x))
                if(axes.Count==0 || x-axes.Last()>.009) axes.Add(x);
            int count=axes.Count;
            if(count<3 || count>18 || count*bands.Count>950 ||
                axes.Skip(1).Where((x,c)=>x-axes[c]<.029).Any()) return false;
            var starts=Enumerable.Repeat(right,count).ToArray();
            var ends=Enumerable.Repeat(left,count).ToArray();
            var grid=new PdfTable();
            var records=new List<PdfTable.Cell>();
            int at=0;
            foreach(var b in bands.Skip(1)) {
                if(b.Count==1) {
                    if(MeasureCell(b[0]) || Math.Abs(cx(b[0])-(left+right)*.5)>.016) return false;
                    records.Add(new PdfTable.Cell{Row=at,Column=0,Across=count,Text=b[0].Text});
                } else {
                    var cells=axes.Select(x=>new StringBuilder()).ToArray();
                    var prior=new double[count];
                    foreach(var l in b) {
                        int c=axes.FindIndex(x=>Math.Abs(cx(l)-x)<.010);
                        if(c<0 || cells[c].Length!=0 && l.Y-prior[c]<l.Size*.58) return false;
                        starts[c]=Math.Min(starts[c],l.Box.Left);
                        ends[c]=Math.Max(ends[c],l.Box.Right);
                        AppendLine(cells[c],l.Text);
                        prior[c]=l.Y;
                    }
                    if(cells.Any(v=>v.Length==0)) return false;
                    for(int c=0;c<count;c++) records.Add(new PdfTable.Cell{Row=at,Column=c,Text=cells[c].ToString()});
                }
                at++;
            }
            var cuts=new List<double>{left};
            for(int i=1;i<count;i++) {
                if(starts[i]-ends[i-1]<.002) return false;
                cuts.Add((ends[i-1]+starts[i])*.5);
            }
            cuts.Add(right);
            grid.Widths=cuts.Skip(1).Select((v,i)=>(v-cuts[i])/first.Width).ToArray();
            var heads=ByBaseline(bands[0]);
            if(heads.Count==1 && heads[0].Count==count) {
                for(int c=0;c<count;c++) {
                    if(Math.Abs(cx(heads[0][c])-axes[c])>.011) return false;
                    grid.Cells.Add(new PdfTable.Cell{Row=0,Column=c,Text=heads[0][c].Text});
                }
                grid.HeaderDepth=1;
            } else {
                var grouped=new List<List<Line>>(heads) {bands[1],bands[2]};
                grid.Rows=grouped.Count;
                if(!PrintedHeader(rules,stops,cuts,grouped,grid,true) || grouped.Count!=2) return false;
            }
            grid.Rows=grid.HeaderDepth+at;
            foreach(var cell in records) {cell.Row+=grid.HeaderDepth;grid.Cells.Add(cell);}
            var area=new Rect(left,first.Top,first.Width,stops.Last()-first.Top);
            CompleteTable(grid,caption,body,area,title,lines,width,height,false);
            return true;
        }
        static bool StrokeGrid(IReadOnlyList<Letter> letters,List<Rect> rules,Line title,List<Line> lines,double width,double height) {
            if(rules.Count<2 || title.Box.Top>.83 || title.Box.Left>.71 ||
                !Regex.IsMatch(title.Text.Substring(tableStart.Match(title.Text).Length),
                    @"^(?:\s*[.：:|｜–—]|\s+[(A-Z0-9]|$)")) return false;
            double end=lines.Where(l=>l!=title && l.Box.Top>title.Box.Bottom+.03 &&
                Math.Abs(l.Box.Left-title.Box.Left)<.04 && (l.Figure!=null ||
                tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text))).Select(l=>l.Box.Top-.003).DefaultIfEmpty(.94).Min();
            var near=rules.Where(r=>r.Top>=title.Box.Bottom-.002 && r.Top<end &&
                (Math.Abs(r.Left-title.Box.Left)<.04 || (r.Width>.60 && title.Box.Left-r.Left>.025 &&
                (title.Box.Left-r.Left)<r.Width*.42 && Math.Abs((r.Left+r.Right)*.5-.5)<.10)) &&
                r.Right>title.Box.Right-.03).ToList();
            if(near.Count<2 || near[0].Top-title.Box.Bottom>.107) return false;
            var first=near[0];
            double left=first.Left,right=first.Right;
            var stops=near.Where(r=>Math.Abs(r.Left-left)<.006 && Math.Abs(r.Right-right)<.006).Select(r=>r.Top).ToList();
            // A publication footer can have the same width as the table.
            if(stops.Count>=4 && stops.Last()>.90 && stops.Last()-stops[stops.Count-2]>.16)
                stops.RemoveAt(stops.Count-1);
            if(stops.Count<2 || stops.Count>95 || stops.Last()-first.Top<.053) return false;
            var all=lines.Where(l=>l!=title && l.Box.Top>title.Box.Bottom-.002 &&
                l.Box.Top+l.Box.Height*.5<stops.Last() && l.Box.Left<right-.004 && l.Box.Right>left+.004)
                .OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(all.Count<9 || all.Count>850 || all.Any(l=>l.Figure!=null || l.Box.Left<left-.012 ||
                l.Box.Right>right+.012 || captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text))) return false;
            var bands=new List<List<Line>>();
            foreach(var l in all) {
                if(bands.Count==0 || l.Y-bands.Last()[0].Y>Math.Max(1.8,l.Size*.34)) bands.Add(new List<Line>());
                bands.Last().Add(l);
            }
            foreach(var band in bands) band.Sort((a,b)=>a.Left.CompareTo(b.Left));
            var caption=new List<Line>{title};
            while(bands.Count>0 && bands[0].Count==1) {
                var l=bands[0][0];
                if(l.Box.Bottom>first.Top+.002 || Math.Abs(l.Box.Left-title.Box.Left)>.025 ||
                    l.Size<title.Size*.78 || l.Size>title.Size*1.25 || l.Box.Top-caption.Last().Box.Bottom>.017) break;
                caption.Add(l);bands.RemoveAt(0);
            }
            if(bands.Count<4 || bands.Count>150 || bands[0][0].Box.Top-caption.Last().Box.Bottom>.037) return false;
            var body=bands.SelectMany(b=>b).ToList();
            if(body.Any(l=>l.Text.Length>87 || l.Box.Width>(right-left)*.59) ||
                stops.Last()-body.Max(l=>l.Box.Bottom)>.027 || body.Max(l=>l.Box.Bottom)>stops.Last()+.004) return false;
            // A raised letter can give its host word a separate
            // baseline in an otherwise aligned row. Combine only a
            // compact mark over or touching the same cell. Preserve
            // the source list until a complete grid is accepted.
            for(int i=bands.Count-2;i>=0;i--) {
                var band=bands[i];
                var lower=bands[i+1];
                for(int j=band.Count-1;j>=0;j--) {
                    var mark=band[j];
                    if(!Regex.IsMatch(mark.Text,@"^[a-z*†‡]{1,2}$")) continue;
                    var host=lower.FirstOrDefault(l=>(l.Size>mark.Size*1.09 || l.Size>=mark.Size*.93 &&
                        Regex.IsMatch(mark.Text,@"^[*†‡]+$")) && l.Y-mark.Y>l.Size*.10 &&
                        l.Y-mark.Y<l.Size*.58 && mark.Left>l.Left &&
                        mark.Left-l.Right<l.Size*.35 && mark.Right-l.Right<l.Size*1.55);
                    if(host==null || lower.Any(l=>l!=host && l.Box.IntersectsWith(mark.Box))) continue;
                    int place=host.Text.Length;
                    if(mark.Left-host.Right< -host.Size*.15) {
                        if(mark.Right>host.Right || !host.Text.Contains(" ")) continue;
                        // Find the exact source prefix under the raised
                        // letter. A proportional estimate moves footnotes
                        // to a different word in variable-width fonts.
                        if(letters==null || letters.Count>24000) continue;
                        string priorText=String.Concat(letters.Where(g=>
                            Math.Abs(height-g.StartBaseLine.Y-host.Y)<Math.Max(.45,host.Size*.09) &&
                            g.StartBaseLine.X>=host.Left-.08 && g.EndBaseLine.X<=mark.Left+.18 &&
                            !String.IsNullOrWhiteSpace(g.Value)).OrderBy(g=>g.StartBaseLine.X).Select(g=>g.Value));
                        if(priorText.Length==0 || !host.Text.Replace(" ","").StartsWith(priorText,StringComparison.Ordinal)) continue;
                        place=0;
                        for(int seen=0;place<host.Text.Length && seen<priorText.Length;place++)
                            if(host.Text[place]!=' ') seen++;
                        if(place==0 || place>=host.Text.Length || " ,;:(".IndexOf(host.Text[place])<0) continue;
                    }
                    band[j]=new Line{Left=host.Left,Right=Math.Max(host.Right,mark.Right),
                        Size=host.Size,Y=mark.Y,Bold=host.Bold,Box=Rect.Union(mark.Box,host.Box),
                        Text=host.Text.Insert(place,mark.Text)};
                    lower.Remove(host);
                }
                if(lower.Count>0 && band.Count>=2 && i==0 &&
                    lower.Max(l=>l.Y)-band.Min(l=>l.Y)<=band.Max(l=>l.Size)*.48 &&
                    lower.All(l=>band.All(a=>l.Box.Left>a.Box.Right+.001 || a.Box.Left>l.Box.Right+.001))) {
                    band.AddRange(lower);lower.Clear();
                }
                if(lower.Count==0) bands.RemoveAt(i+1);
                band.Sort((a,b)=>a.Left.CompareTo(b.Left));
            }
            // Footnote marks drawn on a separate baseline still belong
            // to the preceding cell. Only alter the temporary bands;
            // an abandoned grid leaves no edits on the page.
            foreach(var b in bands) for(int i=b.Count-1;i>=1;i--) {
                var note=b[i]; var number=b[i-1];
                if(!Regex.IsMatch(note.Text,@"^[*†‡]{1,4}$") || !amountCell.IsMatch(number.Text) ||
                    note.Box.Left-number.Box.Right>.007 || note.Box.Left<number.Box.Right-.007) continue;
                b[i-1]=new Line{Left=number.Left,Right=note.Right,Y=number.Y,Size=number.Size,
                    Box=Rect.Union(number.Box,note.Box),Text=number.Text+note.Text};
                b.RemoveAt(i);
            }
            var dense=bands.Where(b=>Amounts(b)>=2 && b.Count>=3).ToList();
            if(dense.Count<3 || dense.Count*5<bands.Count) return false;
            var gaps=new List<Tuple<double,double>>();
            foreach(var row in dense)
                for(int i=1;i<row.Count;i++) {
                    double start=row[i-1].Box.Right,finish=row[i].Box.Left;
                    if(finish-start<.003) return false;
                    gaps.Add(Tuple.Create(start,finish));
                }
            // A column boundary has to fit into several independently
            // observed gaps. Never split a measured value at a boundary.
            var columns=new List<double>{left};
            while(gaps.Count>0) {
                double stop=gaps.Min(r=>r.Item2);
                var cluster=gaps.Where(r=>r.Item1<stop-.002).ToList();
                if(cluster.Count==0 || columns.Count>=15) return false;
                if(cluster.Count<2) {
                    // At a continuation only one subgroup might have a
                    // printed parent. In the first gap allow the repeated
                    // header to serve as independent alignment evidence.
                    if(columns.Count!=1 || !IsContinuation(title.Text) || dense.Count<5 ||
                        bands[0].Count<4 || bands[0].Take(2).Any(MeasureCell) ||
                        bands[0][0].Box.Right>stop-.015 || bands[0][1].Box.Left<cluster[0].Item1+.015 ||
                        bands[0][0].Box.Left-left>.046 ||
                        dense.Count(row=>row[0].Box.Left>cluster[0].Item1 && row.Count>=5)<3) return false;
                    cluster.Add(Tuple.Create(bands[0][0].Box.Right,bands[0][1].Box.Left));
                    stop=Math.Min(stop,bands[0][1].Box.Left);
                }
                double col=(cluster.Max(r=>r.Item1)+stop)*.5;
                if(col<columns.Last()+.019 || col>right-.018) return false;
                columns.Add(col);
                gaps.RemoveAll(r=>r.Item1<stop-.002);
            }
            columns.Add(right);
            int count=columns.Count-1;
            foreach(var row in dense) {
                if(row.Any(l=>MeasureCell(l) && columns.Any(x=>x>l.Box.Left+.004 && x<l.Box.Right-.004))) return false;
            }
            var groups=new List<List<Line>>();
            bool values=false;
            foreach(var b in bands) {
                int numeric=b.Count(l=>MeasureCell(l) && !l.Bold);
                if(groups.Count>0) {
                    var prior=groups.Last();
                    double high=prior.Max(l=>l.Box.Bottom),low=b.Min(l=>l.Box.Top);
                    if(low-high>.036 || b[0].Y-prior.Max(l=>l.Y)>24) return false;
                    if(low-high<.010 && !stops.Any(y=>y>=high-.002 && y<=low+.002) &&
                        ((!values && numeric==0 && Amounts(b)<2 && Amounts(prior)<2 && b.Count>=2 && b.Count<=prior.Count &&
                            b.All(l=>prior.Any(p=>Math.Abs(l.Box.Left-p.Box.Left)<.009 ||
                                Math.Abs(l.Box.Left+l.Box.Right-p.Box.Left-p.Box.Right)<.012))) ||
                        (b.Count==1 && b[0].Box.Right<columns[1]+.009 && prior.Any(l=>l.Box.Left<columns[1]) &&
                    (Amounts(prior)<2 || Math.Abs(prior[0].Left-b[0].Left)<b[0].Size*.7 && (prior[0].Text.Length>14 || prior[0].Box.Width>(columns[1]-columns[0])*.63)) &&
                            ((!values && b[0].Bold) || values && !b[0].Bold && Char.IsLower(b[0].Text[0]))) ||
                        (b.Count>=2 && Amounts(prior)>=2 && b.Count(l=>Regex.IsMatch(l.Text,@"^\s*[(\[±]"))>=Math.Max(2,b.Count-1)))) {
                        prior.AddRange(b);
                        continue;
                    }
                }
                groups.Add(new List<Line>(b));
                if(numeric>=2) values=true;
            }
            if(count<3 || groups.Count<4 || groups.Count>90 || count*groups.Count>480) return false;
            var grid=new PdfTable{Rows=groups.Count,Widths=columns.Skip(1).Select((c,i)=>(c-columns[i])/(right-left)).ToArray()};
            int skip=PrintedHeader(rules,stops,columns,groups,grid)?2:0;
            for(int i=skip;i<grid.Rows;i++) {
                var rr=groups[i-skip];
                var cells=Enumerable.Range(0,count).Select(c=>new StringBuilder()).ToArray();
                var spans=Enumerable.Repeat(1,count).ToArray();
                var used=new HashSet<int>();
                bool span=rr.Count==1 && Amounts(rr)==0 && rr[0].Box.Left<columns[1];
                foreach(var l in rr) {
                    int col=span?0:columns.FindLastIndex(c=>c<=l.Box.Left+l.Box.Width*.5);
                    if(col<0 || col>=count) return false;
                    int until=span?count:col+1;
                    if(!span && (!MeasureCell(l) || l.Bold)) {
                        double center=l.Box.Left+l.Box.Width*.5;
                        int middle=columns.FindIndex(x=>Math.Abs(x-center)<.012);
                        // A group heading centred over the gap between two
                        // numeric columns belongs to both, never just one.
                        if(middle>0 && middle<count && rr.Count<=count &&
                            rr.All(p=>p==l || p.Box.Right<=columns[middle-1]+.009 ||
                            p.Box.Left>=columns[middle+1]-.009 || Math.Abs(l.Y-p.Y)>l.Size*.65)) {
                            col=middle-1;until=middle+1;
                        }
                    }
                    if(!span && (l.Box.Left<columns[col]-.014 || l.Box.Right>columns[until]+.014)) {
                        if(MeasureCell(l) && !l.Bold) return false;
                        col=Math.Min(col,columns.FindLastIndex(c=>c<=l.Box.Left+.004));
                        until=Math.Max(until,columns.FindIndex(c=>c>=l.Box.Right-.004));
                    }
                    if(col<0 || until>count || used.Contains(col) || until<=col) return false;
                    for(int j=col+1;j<until;j++) {
                        if(cells[j].Length>0) return false;
                        used.Add(j);
                    }
                    spans[col]=Math.Max(spans[col],until-col);
                    AppendLine(cells[col],l.Text);
                }
                for(int c=0;c<count;c+=spans[c]) grid.Cells.Add(new PdfTable.Cell{
                    Row=i,Column=c,Across=spans[c],Text=cells[c].ToString()});
            }
            grid.PairedHeadings();
            double top=Math.Min(first.Top,body.Min(l=>l.Box.Top)-.002);
            var area=new Rect(left,top,right-left,stops.Last()-top);
            CompleteTable(grid,caption,body,area,title,lines,width,height,false);
            return true;
        }
        // Some ruled tables encode every horizontal rule as a chain
        // of one segment per column. Demand repeated coincident cuts
        // before treating those segments as cell boundaries.
        static bool SegmentedGrid(Page page,List<Rect> shapes,Line title,List<Line> lines,double width,double height) {
            if(shapes.Count<12 || shapes.Count>4200 || title.Box.Top>.85 ||
                page.Letters.Count>35000 || lines.Count>2400) return false;
            var bars=shapes.Where(r=>r.Height<.002 && r.Width>.022 && r.Top>title.Box.Bottom-.001 &&
                r.Top<.948 && r.Left>title.Box.Left-.033).OrderBy(r=>r.Top).ToList();
            var horizontal=new List<List<Rect>>();
            foreach(var bar in bars) {
                if(horizontal.Count==0 || bar.Top-horizontal.Last()[0].Top>.0015) horizontal.Add(new List<Rect>());
                horizontal.Last().Add(bar);
            }
            var fences=new List<List<Rect>>();
            foreach(var row in horizontal) {
                if(fences.Count==0 && row[0].Top>title.Box.Bottom+.045) break;
                var sorted=row.OrderBy(r=>r.Left).ToList();
                if(row.Count<2 || row.Count>14 || Math.Abs(sorted[0].Left-title.Box.Left)>.018 ||
                    sorted.Last().Right<title.Box.Right-.02 || sorted.Last().Right-sorted[0].Left<.27 ||
                    sorted.Skip(1).Where((r,k)=>Math.Abs(r.Left-sorted[k].Right)>.0025).Any()) {
                    if(fences.Count>0) break;
                    continue;
                }
                if(fences.Count>0 && (sorted.Count!=fences[0].Count || sorted.Where((r,k)=>
                    Math.Abs(fences[0][k].Left-r.Left)>.003 || Math.Abs(fences[0][k].Right-r.Right)>.003).Any())) break;
                fences.Add(sorted);
            }
            double lastRule=fences.Count>0?fences.Last()[0].Top:0;
            if(fences.Count>=6) {
                var bottomRow=lines.Where(l=>l.Box.Top>=fences[fences.Count-2][0].Top-.001 &&
                    l.Box.Bottom<=fences.Last()[0].Top+.001 && l.Box.Left>=fences[0][0].Left-.002 &&
                    l.Box.Right<=fences[0].Last().Right+.002).ToList();
                if(bottomRow.Count==1 && bottomRow[0].Size<title.Size*.95 &&
                    bottomRow[0].Box.Left<fences[0][1].Left &&
                    Regex.IsMatch(bottomRow[0].Text,@"^(?:[\p{Lu}]{2,}[\s,:=]|[*†‡]|[Aa]bbreviations?:)"))
                    fences.RemoveAt(fences.Count-1);
            }
            if(fences.Count<5 || fences.Count>81 || fences[0].Count*(fences.Count-1)>480) return false;
            var first=fences[0];double top=first[0].Top,bottom=fences.Last()[0].Top;
            double left=first.First().Left,right=first.Last().Right;
            // Avoid taking a short initial piece of a larger table.
            if(bars.Any(r=>r.Top>lastRule+.002 && r.Top<lastRule+.03 && Math.Abs(r.Left-left)<.012 &&
                Math.Abs(r.Right-right)>.008)) return false;
            if(lines.Any(l=>l.Box.Top>=lastRule && l.Box.Top<lastRule+.019 &&
                l.Box.Left>=first[1].Left-.002 && l.Box.Left<right-.01 && l.Figure==null)) return false;
            var rects=new List<Rect>();
            for(int i=1;i<fences.Count;i++) {
                double from=fences[i-1][0].Top,to=fences[i][0].Top;
                if(to-from<.009 || to-from>.16) return false;
                foreach(var col in first) rects.Add(new Rect(col.Left,from,col.Width,to-from));
            }
            // A word break exactly at a printed rule can be narrower
            // than the paragraph splitter. Re-read just those glyphs.
            // If any character would change, leave the page untouched.
            var edges=first.Skip(1).Select(r=>r.Left).ToArray();
            var original=lines.Where(l=>l!=title && l.Box.Top>=top-.002 && l.Box.Bottom<=bottom+.002 &&
                l.Box.Left>=left-.005 && l.Box.Right<=right+.005 &&
                edges.Any(x=>x>l.Box.Left+.002 && x<l.Box.Right-.002)).ToList();
            if(original.Count>32) return false;
            var trial=original.Count==0?lines:new List<Line>(lines);
            foreach(var line in original) {
                var parts=SplitAtRule(page.Letters,line,edges,width,height);
                if(parts==null) return false;
                int pos=trial.IndexOf(line);
                trial.RemoveAt(pos);
                trial.InsertRange(pos,parts);
            }
            if(!PaintedGrid(rects,title,trial,width,height)) return false;
            if(trial!=lines) {lines.Clear();lines.AddRange(trial);}
            return true;
        }

        // A faint or missing rule sometimes turns every value in a
        // column into one cell. Compare two layouts only when they
        // consumed the exact same source lines. Preserve multiline
        // observations that share one label (e.g. mean, median, range).
        // Some tables have a stub and a subgroup to the left of the
        // numeric columns. Prefer independent positions only when joining
        // the two label fragments reproduces every original data row,
        // including order and all printed values.
        static bool SplitLabels(PdfTable prior,PdfTable next) {
            int n=prior.Widths.Length;
            int offset=next.Rows-prior.Rows;
            if(n<3 || next.Widths.Length!=n+1 || offset<0 || offset>3 || prior.Rows<6 ||
                prior.Cells.Count!=prior.Rows*n || next.Cells.Count!=next.Rows*(n+1)) return false;
            int labeled=0,blank=0;
            for(int i=1;i<prior.Rows;i++) {
                int a=i*n,b=(i+offset)*(n+1);
                // All comparison cells must use the same physical row.
                if(prior.Cells[a].Row!=i || next.Cells[b].Row!=i+offset ||
                    String.IsNullOrWhiteSpace(next.Cells[b+1].Text) || amountCell.IsMatch(next.Cells[b+1].Text)) return false;
                var label=(next.Cells[b].Text+" "+next.Cells[b+1].Text).Trim();
                if(prior.Cells[a].Text!=label) return false;
                if(next.Cells[b].Text.Length==0) blank++;else labeled++;
                int numbers=0;
                for(int j=1;j<n;j++) {
                    var value=prior.Cells[a+j].Text;
                    if(value!=next.Cells[b+j+1].Text) return false;
                    if(amountCell.IsMatch(value)) numbers++;
                }
                if(numbers<2) return false;
            }
            return labeled>=2 && blank>=2;
        }
        static bool MoreMeasurements(PdfTable prior,PdfTable next) {
            Func<PdfTable,int> amounts=g=>g.Cells.Count(c=>Regex.IsMatch(c.Text,@"\d") &&
                !Regex.IsMatch(c.Text,@"[A-Za-z]{3}"));
            int n=amounts(next);
            if(next.Widths.Length<prior.Widths.Length || n<8) return false;
            if(SplitLabels(prior,next)) return true;
            if(next.Cells.Count(c=>c.Column==0 && c.Text.Length>0)*2<next.Rows &&
                !(next.Widths.Length>=5 && next.Cells.Count(c=>c.Column==1 && c.Text.Length>0)>.82*next.Rows &&
                next.Cells.Count(c=>c.Text.Length>0)>.64*next.Rows*next.Widths.Length &&
                n>=next.Rows*3)) return false;
            int previous=amounts(prior);
            if(n<previous+4 || n<previous*1.22) return false;
            return next.Cells.Count(c=>c.Text.Length>0)>prior.Cells.Count(c=>c.Text.Length>0)*1.12;
        }
        void CompareMeasurements(PageInk ink,IReadOnlyList<Letter> letters,List<Rect> strokes,Line title,List<Line> lines,double width,double height) {
            if(strokes==null || strokes.Count<2) {DetectTable(ink,title,lines,width,height);return;}
            var label=new Line{Text=title.Text,Left=title.Left,Right=title.Right,Y=title.Y,Size=title.Size,Box=title.Box,Bold=title.Bold};
            var alternative=new List<Line>(lines);
            alternative[alternative.IndexOf(title)]=label;
            if(!StrokeGrid(letters,strokes,label,alternative,width,height)) {DetectTable(ink,title,lines,width,height);return;}
            DetectTable(ink,title,lines,width,height);
            if(title.Figure!=null) {
                if(!title.Figure.IsTable || !MoreMeasurements(title.Figure.Table,label.Figure.Table)) return;
                var taken=new HashSet<Line>(lines.Where(l=>l!=title));
                var kept=new HashSet<Line>(alternative.Where(l=>l!=label));
                if(!taken.SetEquals(kept)) {
                    // A title band may end immediately before the column
                    // labels. Never take a line of prose or drop any old
                    // cell to bring those headings inside the grid.
                    var heads=label.Figure.Table.Cells.Where(c=>c.Row==0 && c.Text.Length>0).ToList();
                    var extra=taken.Except(kept).OrderBy(l=>l.Left).ToList();
                    if(!kept.IsSubsetOf(taken) || heads.Count!=extra.Count || extra.Count<3 ||
                        extra.Any(l=>l.Figure!=null || l.Text.Length>50 ||
                            Math.Abs(l.Y-extra[0].Y)>l.Size*.48 ||
                            l.Box.Top<title.Box.Top || l.Box.Bottom>title.Figure.Crop.Top+.003) ||
                        !extra.Select(l=>l.Text).SequenceEqual(heads.Select(c=>c.Text))) return;
                }
            }
            title.Text=label.Text;title.Figure=label.Figure;
            title.Box=label.Box;title.Left=label.Left;title.Right=label.Right;
            alternative[alternative.IndexOf(label)]=title;
            lines.Clear();lines.AddRange(alternative);
        }
        // Scientific tables are frequently painted with overlapping
        // background bands (and no vertical rules at all). A band edge is
        // not a column. Infer columns only from repeated independent rows.
        static bool MeasuredRows(List<Rect> shapes,List<Rect> rules,Line title,List<Line> lines,double width,double height) {
            if(rules.Count<2 || title.Box.Top>.78 || shapes.Count>3500 || lines.Count>2300) return false;
            var first=rules.FirstOrDefault(r=>r.Top>title.Box.Top-.014 && r.Top<title.Box.Bottom+.075 &&
                r.Width>.42 && Math.Abs(r.Left-title.Box.Left)<.028 && r.Right>title.Box.Right-.012);
            if(first.Width<=0) return false;
            double left=first.Left,right=first.Right;
            var stops=rules.Where(r=>r.Top>=first.Top && Math.Abs(r.Left-left)<.006 && Math.Abs(r.Right-right)<.006)
                .OrderBy(r=>r.Top).ToList();
            if(stops.Count<2 || stops[1].Top-stops[0].Top>.115 || stops[1].Top-stops[0].Top<.009) return false;
            double head=stops[1].Top,bottom=stops.Count>2?stops[2].Top:0;
            // On a page break a shaded row may end without a
            // closing rule. Require the fills to tile all the way.
            var fills=shapes.Where(b=>b.Top>=head-.002 && b.Left>=left-.002 && b.Right<=right+.002 &&
                b.Width>.02 && b.Height>=.008 && b.Height<=.125).OrderBy(b=>b.Top).ToList();
            if(bottom==0) {
                if(fills.Count<10) return false;
                bottom=head;
                foreach(var b in fills) {
                    if(b.Top>bottom+.0025 || b.Bottom>.935) break;
                    bottom=Math.Max(bottom,b.Bottom);
                }
                if(bottom<.79) return false;
            }
            if(bottom-head<.075 || bottom>.944) return false;
            var all=lines.Where(l=>l!=title && l.Box.Top>=title.Box.Bottom-.001 &&
                l.Box.Top+l.Box.Height*.5<bottom && l.Box.Right>left+.001 && l.Box.Left<right-.001)
                .OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(all.Count<16 || all.Count>890 || all.Any(l=>l.Figure!=null || l.Box.Left<left-.009 ||
                l.Box.Right>right+.009 || l.Box.Bottom>bottom+.003 || tableStart.IsMatch(l.Text) ||
                captionStart.IsMatch(l.Text)) || all.Max(l=>l.Box.Bottom)<bottom-.025) return false;
            var caption=new List<Line>{title};
            var header=all.Where(l=>l.Box.Top+l.Box.Height*.5<head).ToList();
            while(header.Count!=0) {
                var l=header[0];
                if(l.Box.Left<title.Box.Left-.004 || l.Box.Left>title.Box.Left+.006 ||
                    l.Size<title.Size*.9 || l.Size>title.Size*1.1 ||
                    l.Y-caption.Last().Y>title.Size*1.65 || l.Box.Bottom>head-.008 ||
                    header.Count(h=>Math.Abs(l.Y-h.Y)<l.Size*.5)>1 ||
                    l.Box.Top>=first.Top && (l.Text.Length<14 || title.Box.Top>first.Top+.018)) break;
                caption.Add(l);header.RemoveAt(0);
            }
            if(header.Count<2 || header.Count>125 || header.Min(l=>l.Box.Top)<first.Top-.002) return false;
            var body=all.Except(caption).Except(header).OrderBy(l=>l.Y).ToList();
            if(body.Count<12 || body.Any(l=>l.Text.Length>105 || l.Box.Width>first.Width*.67) ||
                body.Min(l=>l.Box.Top)>head+.026) return false;
            var bands=ByBaseline(body);
            if(bands.Count<4 || bands.Count>125) return false;
            var dense=bands.Where(b=>b.Count>=3 && Amounts(b)>=2).ToList();
            if(dense.Count<3 || dense.Count*3<bands.Count) return false;
            int n=dense.Max(b=>b.Count);
            var sample=dense.Where(b=>b.Count==n).ToList();
            if(n<3 || n>22 || ((sample.Count<3 || sample.Count*4<dense.Count) &&
                !(sample.Count>=2 && dense.Count>=6 && dense.All(b=>b.Count>=n-1)))) return false;
            var cuts=new List<double>{left};
            // Some groups have a single vertically centred label in
            // the first column, independent of all numeric baselines.
            double dataLeft=sample.Min(b=>b[0].Box.Left);
            var labels=body.Where(l=>l.Box.Right<=dataLeft-.002).ToList();
            bool stub=dataLeft>left+.05 && labels.Count>=2 &&
                dense.All(b=>b[0].Box.Left>=dataLeft-.004);
            if(stub) cuts.Add((labels.Max(l=>l.Box.Right)+dataLeft)*.5);
            for(int i=1;i<n;i++) {
                double a=sample.Max(b=>b[i-1].Box.Right),b0=sample.Min(b=>b[i].Box.Left);
                if(b0-a<.001) return false;
                cuts.Add((a+b0)*.5);
            }
            cuts.Add(right);
            int count=cuts.Count-1;
            if(count>22 || cuts.Skip(1).Where((c,i)=>c-cuts[i]<.015).Any()) return false;
            Func<Line,int> col=l=>cuts.FindLastIndex(v=>v<=l.Box.Left+l.Box.Width*.5);
            foreach(var b in dense) {
                if(b.Select(col).Distinct().Count()!=b.Count ||
                    b.Any(l=>col(l)<0 || col(l)>=count || l.Box.Left<cuts[col(l)]-.005 ||
                        l.Box.Right>cuts[col(l)+1]+.005)) return false;
            }
            var records=new List<List<Line>>();
            var loose=new List<Line>();
            foreach(var row in bands) {
                if(stub) {
                    loose.AddRange(row.Where(l=>col(l)==0));
                    row.RemoveAll(l=>col(l)==0);
                    if(row.Count==0) continue;
                }
                if(row.Count==1 && col(row[0])==0 && records.Count>0 &&
                    records.Last().Any(l=>col(l)==0) && !row[0].Bold &&
                    row[0].Y-records.Last().Max(l=>l.Y)<row[0].Size*1.36 &&
                    (Char.IsLower(row[0].Text[0]) || row[0].Text[0]=='(')) {
                    records.Last().Add(row[0]);continue;
                }
                records.Add(row);
            }
            if(records.Count<3 || records.Count>90 || (records.Count+5)*count>900) return false;
            var table=new PdfTable{Widths=cuts.Skip(1).Select((x,i)=>(x-cuts[i])/first.Width).ToArray()};
            if(!MatrixHeader(header,cuts,table)) return false;
            int start=table.Rows;
            table.Rows+=records.Count;
            int[] down=new int[records.Count];
            if(stub) {
                var groups=new List<List<Line>>();
                foreach(var l in loose.OrderBy(l=>l.Y)) {
                    if(groups.Count==0 || l.Y-groups.Last().Last().Y>l.Size*1.52)
                        groups.Add(new List<Line>());
                    groups.Last().Add(l);
                }
                if(groups.Count<2 || records.Count%groups.Count!=0) return false;
                int span=records.Count/groups.Count;
                if(span<1 || span>12) return false;
                for(int i=0;i<groups.Count;i++) {
                    var group=groups[i];int at=i*span;
                    double center=(records[at][0].Y+records[at+span-1][0].Y)/2;
                    if(Math.Abs(group.Average(l=>l.Y)-center)>group[0].Size*.78) return false;
                    records[at].InsertRange(0,group);
                    down[at]=span;
                }
            }
            for(int r=0;r<records.Count;r++) {
                var line=records[r];
                if(line.Count==1 && col(line[0])==0 && !stub && !MeasureCell(line[0])) {
                    table.Cells.Add(new PdfTable.Cell{Row=start+r,Column=0,Across=count,Text=line[0].Text});
                    continue;
                }
                if(line.Count<2 && !(line.Count==1 && col(line[0])==0) ||
                    line.Any(l=>col(l)<0 || col(l)>=count || l.Box.Left<cuts[col(l)]-.006 ||
                    l.Box.Right>cuts[col(l)+1]+.006)) return false;
                for(int c=0;c<count;c++) {
                    if(c==0 && stub && down[r]==0) continue;
                    var cell=line.Where(l=>col(l)==c).OrderBy(l=>l.Y).ToList();
                    if(cell.Count>1 && (c>0 || cell.Skip(1).Where((l,j)=>l.Y-cell[j].Y<l.Size*.6).Any())) return false;
                    var text=new StringBuilder();
                    foreach(var l in cell) AppendLine(text,l.Text);
                    table.Cells.Add(new PdfTable.Cell{Row=start+r,Column=c,Text=text.ToString(),Down=c==0&&stub?down[r]:1});
                }
            }
            var area=new Rect(left,Math.Max(first.Top,caption.Last().Box.Bottom),first.Width,
                bottom-Math.Max(first.Top,caption.Last().Box.Bottom));
            CompleteTable(table,caption,all.Except(caption).ToList(),area,title,lines,width,height,false);
            return true;
        }
        static List<List<Line>> ByBaseline(IEnumerable<Line> lines) {
            var bands=new List<List<Line>>();
            foreach(var l in lines.OrderBy(l=>l.Y)) {
                if(bands.Count==0 || l.Y-bands.Last()[0].Y>Math.Max(1.8,l.Size*.40)) bands.Add(new List<Line>());
                bands.Last().Add(l);
            }
            foreach(var band in bands) band.Sort((a,b)=>a.Left.CompareTo(b.Left));
            return bands;
        }
        static bool MatrixHeader(List<Line> header,List<double> cuts,PdfTable table) {
            int n=cuts.Count-1;
            Func<Line,double> mid=l=>(l.Box.Left+l.Box.Right)*.5;
            Func<Line,int> slot=l=>cuts.FindLastIndex(x=>x<=mid(l));
            var groups=new List<List<List<Line>>>();
            // Align wrapped labels against the bottom line of each
            // column header; never infer a value from its contents.
            var bands=ByBaseline(header);
            bands.Reverse();
            foreach(var band in bands) {
                if(groups.Count!=0) {
                    var previous=groups[0];
                    var same=new List<List<Line>>();
                    foreach(var l in band) {
                        var before=previous.Where(p=>Math.Abs(mid(l)-mid(p[0]))<.014 ||
                            Math.Abs(l.Box.Left-p[0].Box.Left)<.007).ToList();
                        if(before.Count!=1 || before[0][0].Y-l.Y>l.Size*1.63) break;
                        same.Add(before[0]);
                    }
                    if(same.Count==band.Count && same.Distinct().Count()==same.Count &&
                        (band.Count==previous.Count || band.Where((l,i)=>l.Y+1.41*l.Size>=same[i][0].Y).Any())) {
                        for(int i=0;i<band.Count;i++) same[i].Insert(0,band[i]);
                        continue;
                    }
                }
                groups.Insert(0,band.Select(l=>new List<Line>{l}).ToList());
            }
            if(groups.Count>5 || groups.Last().Count<n-2 || groups.Any(g=>g.Count>n+3)) return false;
            table.HeaderDepth=table.Rows=groups.Count;
            var occupied=new PdfTable.Cell[groups.Count,n];
            for(int r=0;r<groups.Count;r++) {
                var row=groups[r];
                bool last=r==groups.Count-1;
                int offset=n-row.Count;
                bool align=last && offset>=0 && offset<=2 && (offset==0 ||
                    row[0].Min(l=>l.Box.Left)>=cuts[offset]-.013);
                int gap=n-2*row.Count;
                bool pairHeaders=!last && row.Count>=2 && gap>=0 && gap<=2 &&
                    row[0].Min(l=>l.Box.Left)>=cuts[gap]-.028 &&
                    groups[r+1].Count>=row.Count*2;
                int begin=0;
                for(int j=0;j<row.Count;j++) {
                    var cell=row[j];
                    int c=align?offset+j:pairHeaders?gap+2*j:slot(cell[0]);
                    int across=pairHeaders?2:1;
                    int tail=last?0:n-groups[r+1].Count;
                    if(!last && !pairHeaders && row.Count==tail+1 && tail>0 && n-tail>=3 &&
                        row[tail][0].Box.Left>=cuts[tail]-.014 && row[tail][0].Box.Left<cuts[tail]+.052) {
                        c=j;across=j==tail?n-c:1;
                    } else if(!last && !pairHeaders && c>=0 && c<n) {
                        var right=j+1<row.Count?slot(row[j+1][0]):n;
                        var first=cell[0];
                        if(Math.Abs(first.Box.Left-cuts[c])<.022 && right>c+1 &&
                            (cell.Count==1 && first.Box.Width>.05 || j==row.Count-1 && row.Count<=3)) across=right-c;
                        if(j==row.Count-1 && n-c>2 && row.Count<=3 && c>=2)
                            across=n-c;
                    }
                    if(!last && !pairHeaders && row.Count>=3 && (n-1)%row.Count==0 &&
                        (n-1)/row.Count>=2 && row[0].Min(l=>l.Box.Left)>=cuts[1]-.016 &&
                        groups[r+1].Count>=row.Count*2) {
                        across=(n-1)/row.Count;c=1+j*across;
                    } else if(!last && !pairHeaders && groups[r+1].Count>=row.Count+2 &&
                        (n-1)%groups[r+1].Count==0 && row.Count>=2 && row.Count<groups[r+1].Count) {
                        int parts=groups[r+1].Count;
                        int unit=(n-1)/parts;
                        if(j==0 && slot(cell[0])==0) {c=0;across=1;}
                        else {
                            double gapScore=.022;
                            int lower=Math.Max(0,(begin-1)/unit);
                            for(int a=lower;a<parts;a++) for(int k=a+1;k<=parts;k++) {
                                int lo=1+a*unit,hi=1+k*unit;
                                double gapCenter=Math.Abs((cuts[lo]+cuts[hi])*.5-mid(cell[0]));
                                if(lo>=begin && gapCenter<gapScore &&
                                    (j+1<row.Count?hi<=slot(row[j+1][0]):hi==n)) {
                                    c=lo;across=hi-lo;gapScore=gapCenter;
                                }
                            }
                        }
                    }
                    if(c<0 || c>=n || c+across>n || cell.Any(l=>l.Box.Left<cuts[c]-.022 ||
                        l.Box.Right>cuts[c+across]+.022)) return false;
                    if(c<begin) {
                        // Short note markers beside a label.
                        var host=occupied[r,c];
                        if(host==null || cell.Count!=1 || !Regex.IsMatch(cell[0].Text,@"^[*†‡a-z]{1,3}$")) return false;
                        host.Text+=cell[0].Text;continue;
                    }
                    var value=new StringBuilder();
                    foreach(var line in cell) AppendLine(value,line.Text);
                    var label=new PdfTable.Cell{Row=r,Column=c,Text=value.ToString(),Across=across};
                    for(int k=0;k<across;k++) occupied[r,c+k]=label;
                    begin=c+across;
                }
            }
            for(int c=0;c<n;c++) {
                var first=occupied[0,c];
                if(first!=null && first.Column==c && first.Across==1 && groups.Count>1 &&
                    Enumerable.Range(1,groups.Count-1).All(i=>occupied[i,c]==null)) {
                    first.Down=groups.Count;
                    for(int i=1;i<groups.Count;i++) occupied[i,c]=first;
                }
            }
            for(int r=0;r<groups.Count;r++) for(int c=0;c<n;c++) {
                var cell=occupied[r,c];
                if(cell==null) cell=new PdfTable.Cell{Row=r,Column=c,Text=""};
                if(cell.Column==c && cell.Row==r) table.Cells.Add(cell);
            }
            return true;
        }
    }
}
