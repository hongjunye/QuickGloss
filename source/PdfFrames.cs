using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Letter=UglyToad.PdfPig.Content.Letter;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        // Many publishers encode each table edge as a short painted
        // segment, omitting internal borders of merged cells. Require an
        // outer frame, a complete lower edge and a rectangular partition.
        // No image threshold, text content or page template is involved.
        static List<double> Rulers(IEnumerable<double> values) {
            var result=new List<double>();
            foreach(double v in values.OrderBy(n=>n)) {
                if(result.Count>0 && v-result.Last()<.0028) continue;
                result.Add(v);
            }
            return result;
        }
        static bool RuledBoxes(List<Rect> paths,Line title,List<Line> lines,double width,double height) {
            if(paths.Count<12 || paths.Count>3800 || lines.Count>2400) return false;
            var rails=paths.Where(b=>b.Width<=.003 && b.Height>.007).ToList();
            if(rails.Count<6) return false;
            var left=rails.Where(v=>v.Height>.075 && Math.Abs(v.Left-title.Box.Left)<.026 &&
                v.Top>title.Box.Top-.008 && v.Top<title.Box.Bottom+.058 && v.Bottom<.975)
                .OrderByDescending(v=>v.Height).FirstOrDefault();
            if(left.Height==0) return false;
            var right=rails.Where(v=>v.Left>left.Left+.27 && v.Left>title.Box.Right-.012 &&
                Math.Abs(v.Top-left.Top)<.002 && Math.Abs(v.Bottom-left.Bottom)<.002)
                .OrderByDescending(v=>v.Left).FirstOrDefault();
            if(right.Height==0) return false;
            double x0=left.Left,x1=right.Left,y1=left.Bottom;
            var bars=paths.Where(b=>b.Height<=.003 && b.Width>.013 && b.Left>=x0-.004 && b.Right<=x1+.004 &&
                b.Top>=left.Top-.002 && b.Top>=title.Box.Bottom-.002 && b.Top<y1+.002).ToList();
            if(bars.Count<6) return false;
            var ys=Rulers(bars.Select(r=>r.Top));
            if(ys.Count<5 || ys.Count>105 || ys[0]>title.Box.Bottom+.053 || Math.Abs(ys.Last()-y1)>.003) return false;
            double y0=ys[0];
            rails=rails.Where(v=>v.Top>=y0-.003 && v.Bottom<=y1+.003 &&
                v.Left>x0+.01 && v.Left<x1-.01).ToList();
            var xs=Rulers(new[]{x0,x1}.Concat(rails.Select(r=>r.Left)));
            int cols=xs.Count-1,rows=ys.Count-1;
            if(cols<2 || cols>24 || rows*cols>1100 ||
                xs.Skip(1).Where((x,i)=>x-xs[i]<.015).Any() ||
                ys.Skip(1).Where((y,i)=>y-ys[i]<.007).Any()) return false;
            var horizontal=new bool[rows+1,cols];
            var vertical=new bool[rows,cols+1];
            for(int i=0;i<=rows;i++) {
                foreach(var segment in bars.Where(b=>Math.Abs(b.Top-ys[i])<.0028))
                    for(int j=0;j<cols;j++) if(segment.Left<=xs[j]+.004 && segment.Right>=xs[j+1]-.004)
                        horizontal[i,j]=true;
                if((i==0 || i==rows) && Enumerable.Range(0,cols).Any(j=>!horizontal[i,j])) return false;
            }
            for(int j=0;j<=cols;j++) {
                if(j==0 || j==cols) {
                    for(int i=0;i<rows;i++) vertical[i,j]=true;
                    continue;
                }
                foreach(var segment in rails.Where(v=>Math.Abs(v.Left-xs[j])<.0028))
                    for(int i=0;i<rows;i++) if(segment.Top<=ys[i]+.004 && segment.Bottom>=ys[i+1]-.004)
                        vertical[i,j]=true;
                if(Enumerable.Range(0,rows).Count(i=>vertical[i,j])<rows*.45) return false;
            }
            var owner=new PdfTable.Cell[rows,cols];
            var grid=new PdfTable{Rows=rows,Widths=xs.Skip(1).Select((x,i)=>(x-xs[i])/(x1-x0)).ToArray()};
            for(int i=0;i<rows;i++) for(int j=0;j<cols;j++) {
                if(owner[i,j]!=null) continue;
                int r=i+1,c=j+1;
                while(!horizontal[r,j]) r++;
                while(!vertical[i,c]) c++;
                var cell=new PdfTable.Cell{Row=i,Column=j,Down=r-i,Across=c-j,Text=""};
                for(int a=i;a<r;a++) for(int b=j;b<c;b++) {
                    if(owner[a,b]!=null || horizontal[a,b]!=(a==i) || horizontal[a+1,b]!=(a==r-1) ||
                        vertical[a,b]!=(b==j) || vertical[a,b+1]!=(b==c-1)) return false;
                    owner[a,b]=cell;
                }
                grid.Cells.Add(cell);
            }
            var rect=new Rect(x0,y0,x1-x0,y1-y0);
            var caption=new List<Line>{title};
            foreach(var l in lines.Where(l=>l!=title && l.Box.Top>=title.Box.Bottom-.002 &&
                l.Box.Bottom<y0+.001 && l.Box.Left>=x0-.008 && l.Box.Right<=x1+.008).OrderBy(l=>l.Y)) {
                if(Math.Abs(title.Box.Left-l.Box.Left)>.015 || Math.Abs(l.Size-title.Size)>title.Size*.19 ||
                    l.Y-caption.Last().Y>title.Size*1.62 || l.Figure!=null) return false;
                caption.Add(l);
            }
            var body=lines.Where(l=>l!=title && Artwork.Inside(rect,l.Box)).OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(body.Count<9 || body.Count>2000 || body.Any(l=>l.Figure!=null || tableStart.IsMatch(l.Text) ||
                captionStart.IsMatch(l.Text) || caption.Contains(l))) return false;
            var values=new Dictionary<PdfTable.Cell,StringBuilder>();
            foreach(var l in body) {
                int i=ys.FindLastIndex(y=>y<=(l.Box.Top+l.Box.Bottom)*.5);
                int j=xs.FindLastIndex(x=>x<=(l.Box.Left+l.Box.Right)*.5);
                if(i<0 || i>=rows || j<0 || j>=cols) return false;
                var cell=owner[i,j];
                if(l.Box.Left<xs[cell.Column]-.005 || l.Box.Right>xs[cell.Column+cell.Across]+.005 ||
                    l.Box.Top<ys[cell.Row]-.004 || l.Box.Bottom>ys[cell.Row+cell.Down]+.004) return false;
                StringBuilder value;
                if(!values.TryGetValue(cell,out value)) values[cell]=value=new StringBuilder();
                AppendLine(value,l.Text);
            }
            // Highlighted gutters in a fully painted table may look like
            // extra ruled rows or columns. Defer to the painted layout
            // when a whole strip has no independent text anchor.
            if(values.Count<grid.Cells.Count*.31 || values.Keys.GroupBy(c=>c.Row).Count(g=>g.Count()>1)<3 ||
                values.Keys.Select(c=>c.Row).Distinct().Count()!=rows ||
                values.Keys.Select(c=>c.Column).Distinct().Count()!=cols) return false;
            foreach(var cell in values) cell.Key.Text=cell.Value.ToString();
            CompleteTable(grid,caption,body,rect,title,lines,width,height,false);
            return true;
        }
        // Presence/absence matrices consist mostly of white space. Retain
        // empty positions: the printed header may be a single line while
        // the observations below it are independent symbols.
        static bool SparseGrid(IReadOnlyList<Letter> letters,List<Rect> shapes,Line title,List<Line> lines,
            double w,double h) {
            if(shapes.Count>3600 || lines.Count>1900 || letters.Count>25000 ||
                lines.Count(l=>l.Text.Length==1 && "+−–×*-✓".Contains(l.Text))<18) return false;
            var bars=shapes.Where(b=>b.Height<.003 && b.Width>.39 &&
                Math.Abs(b.Left-title.Box.Left)<.036 && b.Top>=title.Box.Bottom+.012)
                .OrderBy(b=>b.Top).ToList();
            if(bars.Count<2 || bars[0].Top>title.Box.Bottom+.097) return false;
            var a=bars[0];
            var btm=bars.FirstOrDefault(r=>r.Top>a.Top+.11 && Math.Abs(r.Left-a.Left)<.004 &&
                Math.Abs(r.Right-a.Right)<.004);
            if(btm.Width==0) return false;
            var zone=new Rect(a.Left,a.Top,a.Width,btm.Top-a.Top);
            var body=lines.Where(l=>l!=title && Artwork.Inside(zone,l.Box)).OrderBy(l=>l.Y).ToList();
            if(body.Count<30 || body.Any(l=>l.Figure!=null || l.Box.Left<a.Left-.004 ||
                l.Box.Right>a.Right+.004 || tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text))) return false;
            double origin=body.Min(l=>l.Box.Left);
            var data=body.Where(l=>l.Box.Left>origin+.032).ToList();
            if(data.Count<22 || data.Any(l=>l.Text.Length>3) || data.Count(l=>l.Text.Length==1)<data.Count*.84) return false;
            var marks=new List<double>{origin};
            foreach(var l in data.OrderBy(l=>l.Left))
                if(l.Box.Left-marks.Last()>.007) marks.Add(l.Box.Left);
            int count=marks.Count;
            if(count<8 || count>24 || marks[1]<origin+.065 || marks.Last()>a.Right-.014 ||
                marks.Skip(1).Where((x,j)=>x-marks[j]<.016).Any()) return false;
            var starts=body.Where(l=>Math.Abs(l.Box.Left-origin)<.005).ToList();
            if(starts.Count<6 || starts.Count>80 || starts.Skip(1).Where((l,i)=>l.Y-starts[i].Y<l.Size*.85).Any() ||
                (starts.Count+2)*count>1800 || starts.Any(l=>l.Box.Right>marks[1]-.002)) return false;
            var cuts=new List<double>{a.Left};
            cuts.AddRange(marks.Skip(1).Select(m=>m-.005));cuts.Add(a.Right);
            Func<double,int> column=x=>cuts.FindLastIndex(z=>z<=x);
            if(Enumerable.Range(1,count-1).Any(c=>data.Count(l=>column(l.Box.Left)==c)<2)) return false;
            var header=lines.Where(l=>l!=title && l.Box.Top>=title.Box.Bottom-.002 && l.Box.Bottom<a.Top+.001 &&
                l.Box.Left>=a.Left-.004 && l.Box.Right<=a.Right+.004).OrderBy(l=>l.Y).ToList();
            var caption=new List<Line>{title};
            if(header.Any(l=>l.Figure!=null || captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text))) return false;
            while(header.Count>0 && Math.Abs(header[0].Box.Left-title.Box.Left)<.004 &&
                header[0].Y-caption.Last().Y<title.Size*1.55 && Math.Abs(header[0].Size-title.Size)<title.Size*.12 &&
                !header.Any(l=>l!=header[0] && Math.Abs(l.Y-header[0].Y)<l.Size*.45)) {
                caption.Add(header[0]);
                header.RemoveAt(0);
            }
            if(header.Count<2 || header.Count>count*4 || Math.Abs(header[0].Box.Left-origin)>.008 &&
                !header.Any(l=>Math.Abs(l.Y-header[0].Y)<l.Size*.35 && Math.Abs(l.Box.Left-origin)<.008)) return false;
            var spans=new int[count];
            for(int c=0;c<count;c++) spans[c]=1;
            var lower=new bool[count];
            double boundary=0;
            foreach(var rule in shapes.Where(r=>r.Height<.002 && r.Width>=.035 && r.Width<a.Width*.85 &&
                r.Top>header.Min(l=>l.Box.Top)+.004 && r.Top<a.Top-.005 && r.Left>=a.Left && r.Right<=a.Right)) {
                var ids=Enumerable.Range(0,count).Where(c=>marks[c]>=rule.Left-.004 && marks[c]<rule.Right-.005).ToList();
                if(ids.Count<2 || ids.Any(i=>lower[i]) || boundary!=0 && Math.Abs(boundary-rule.Top)>.003) return false;
                boundary=rule.Top;
                spans[ids[0]]=ids.Count;
                foreach(int i in ids) lower[i]=true;
            }
            int depth=boundary==0?1:2;
            var grid=new PdfTable{Rows=starts.Count+depth,HeaderDepth=depth,Widths=cuts.Skip(1).Select((x,i)=>(x-cuts[i])/a.Width).ToArray()};
            var labels=new PdfTable.Cell[depth,count];
            for(int c=0;c<count;c+=spans[c]) {
                var slot=new PdfTable.Cell{Row=0,Column=c,Across=spans[c],Down=lower[c]?1:depth};
                for(int j=c;j<c+spans[c];j++) labels[0,j]=slot;
                grid.Cells.Add(slot);
            }
            if(depth==2) for(int c=0;c<count;c++) if(lower[c]) {
                labels[1,c]=new PdfTable.Cell{Row=1,Column=c};
                grid.Cells.Add(labels[1,c]);
            }
            foreach(var line in header) {
                var glyphs=letters.Where(g=>g.StartBaseLine.X>=line.Left-.08 && g.EndBaseLine.X<=line.Right+.08 &&
                    Math.Abs(h-g.StartBaseLine.Y-line.Y)<Math.Max(.6,line.Size*.09) &&
                    !String.IsNullOrWhiteSpace(g.Value)).OrderBy(g=>g.StartBaseLine.X).ToList();
                var decoded=new StringBuilder();
                if(glyphs.Count==0 || glyphs.Any(g=>column(g.StartBaseLine.X/w)<0 || column(g.StartBaseLine.X/w)>=count))
                    return false;
                var runs=glyphs.GroupBy(g=>{
                    int c=column(g.StartBaseLine.X/w);
                    return labels[lower[c] && line.Box.Top>boundary-.001?1:0,c];
                });
                foreach(var run in runs) {
                    var part=MakeLine(run.ToList(),w,h,h-line.Y,false);
                    if(part==null || run.Key==null || part.Box.Right>cuts[run.Key.Column+run.Key.Across]+.005) return false;
                    var text=new StringBuilder(run.Key.Text);
                    AppendLine(text,part.Text);
                    run.Key.Text=text.ToString();
                    decoded.Append(part.Text);
                }
                if(decoded.ToString().Replace(" ","")!=line.Text.Replace(" ","")) return false;
            }
            if(grid.Cells.Any(c=>String.IsNullOrWhiteSpace(c.Text))) return false;
            var rows=starts.Select(l=>new string[count]).ToList();
            foreach(var l in body) {
                int i=starts.FindLastIndex(s=>s.Y<=l.Y+l.Size*.44);
                int c=column(l.Box.Left);
                if(i<0 || c<0 || c>=count || l.Box.Right>cuts[c+1]+.006) return false;
                if(c==0 && l!=starts[i] && l.Box.Left>origin+.005 && l.Y-starts[i].Y<l.Size*1.85) {
                    var name=new StringBuilder(rows[i][0]); AppendLine(name,l.Text); rows[i][0]=name.ToString();
                } else {
                    if(rows[i][c]!=null || Math.Abs(l.Y-starts[i].Y)>l.Size*.5) return false;
                    rows[i][c]=l.Text;
                }
            }
            if(rows.Count(row=>row.Count(v=>v!=null)>=3)<rows.Count*.38 || rows.Any(row=>row[0]==null)) return false;
            for(int i=0;i<rows.Count;i++) {
                int span=rows[i].Skip(1).Any(x=>x!=null)?1:count;
                for(int c=0;c<count;c+=span) grid.Cells.Add(new PdfTable.Cell{
                    Row=i+depth,Column=c,Across=span,Text=rows[i][c]??""});
            }
            var full=new Rect(a.Left,header.Min(l=>l.Box.Top),a.Width,btm.Top-header.Min(l=>l.Box.Top));
            CompleteTable(grid,caption,body.Concat(header).ToList(),full,title,lines,w,h,false);
            return true;
        }
        // The shaded strip at the top is the title, not the first
        // row. Select the matching edge beneath it, never the closing
        // rule of a different table immediately above this strip.
        static bool StripCaption(List<Rect> paths,Line title,List<Line> lines,double w,double h) {
            if(paths.Count>3600 || lines.Count>2100) return false;
            var strip=paths.Where(r=>r.Height>.012 && r.Height<.084 && r.Width>.31 &&
                title.Box.Left>=r.Left-.001 && title.Box.Left<r.Left+.033 &&
                r.Right>title.Box.Right-.002 && r.Top<=title.Box.Top+.001 && r.Bottom>=title.Box.Bottom-.001)
                .OrderBy(r=>r.Height).FirstOrDefault();
            if(strip.Width==0) return false;
            var bars=paths.Where(r=>r.Height<=.003 && Math.Abs(r.Left-strip.Left)<.005 &&
                r.Width>strip.Width*.963 && r.Width<strip.Width*1.06 &&
                r.Top>strip.Bottom+.009 && r.Top<.964).OrderBy(r=>r.Top).ToList();
            if(bars.Count<2 || bars[0].Top>strip.Bottom+.126) return false;
            var top=bars[0];
            var below=bars.Where(r=>r.Top>top.Top+.042).Take(6).ToList();
            if(below.Count==0) return false;
            var last=below[0];
            // Interior separators between row groups tend to be
            // thinner and can run just beyond the outside edge.
            if(below.Count>1 && last.Right>strip.Right+.009) {
                var close=below.FirstOrDefault(r=>Math.Abs(r.Right-strip.Right)<.005);
                if(close.Width==0) return false;
                last=close;
            }
            double bottom=last.Top+last.Height*.5;
            var rect=new Rect(strip.Left,strip.Bottom,strip.Width,bottom-strip.Bottom);
            var body=lines.Where(l=>l!=title && Artwork.Inside(rect,l.Box)).OrderBy(l=>l.Y).ToList();
            if(body.Count<8 || body.Count>1100 || body.Any(l=>l.Figure!=null || l.Box.Left<rect.Left-.006 ||
                l.Box.Right>rect.Right+.006 || tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text))) return false;
            var heads=body.Where(l=>l.Box.Top+l.Box.Height*.5<top.Top).ToList();
            var groups=ByBaseline(body.Except(heads));
            if(groups.Count<4 || groups.Count>90 || heads.Count<2 || heads.Count>80) return false;
            int n=groups.Max(g=>g.Count);
            var full=groups.Where(g=>g.Count==n).ToList();
            if(n<2 || n>18 || groups.Count*n>900 || full.Count<Math.Max(3,groups.Count*.66) ||
                groups.Any(g=>g.Count<2 || g.Count<n-2)) return false;
            var cuts=new List<double>{rect.Left};
            for(int i=1;i<n;i++) {
                double left=full.Max(g=>g[i-1].Box.Right),right=full.Min(g=>g[i].Box.Left);
                if(left>right-.002 || right-cuts.Last()<.016) return false;
                cuts.Add(Math.Max((left+right)*.5,right-.012));
            }
            cuts.Add(rect.Right);
            var grid=new PdfTable{Widths=cuts.Skip(1).Select((x,i)=>(x-cuts[i])/rect.Width).ToArray()};
            var rules=Rulers(paths.Where(r=>r.Height<.002 && r.Width>rect.Width*.80 &&
                Math.Abs(r.Left-rect.Left)<.008 && r.Top>rect.Top+.004 && r.Top<top.Top-.004)
                .Select(r=>r.Top).Concat(new[]{top.Top}));
            if(rules.Count==1 && heads.Count==n) {
                if(heads.Max(l=>l.Y)-heads.Min(l=>l.Y)>heads[0].Size*.6) return false;
                foreach(var l in heads.OrderBy(l=>l.Left)) {
                    int i=grid.Cells.Count;
                    if(l.Box.Left<cuts[i]-.005 || l.Box.Right>cuts[i+1]+.012) return false;
                    grid.Cells.Add(new PdfTable.Cell{Column=i,Row=0,Text=l.Text});
                }
                grid.Rows=1;
            } else if(rules.Count>1 && rules.Count<=4) {
                // A partial horizontal rule separates levels of a
                // stub heading while the rightmost heading spans them.
                foreach(var edge in rules) {
                    var band=heads.Where(l=>l.Box.Top+l.Box.Height*.5<edge).ToList();
                    if(band.Count<2 || band.Count>n*5) return false;
                    var labels=ByBaseline(band);
                    var parts=labels[0];
                    if(parts.Count<n-2 || parts.Count>n) return false;
                    int col=0;
                    foreach(var l in parts) {
                        int c=col==0?0:cuts.FindLastIndex(x=>x<=(l.Box.Left+l.Box.Right)*.5);
                        int j=parts.IndexOf(l);
                        var cell=new StringBuilder(l.Text);
                        int after=c+1;
                        if(j+1<parts.Count) {
                            var next=parts[j+1];
                            after=cuts.FindLastIndex(x=>x<=(next.Box.Left+next.Box.Right)*.5);
                        }
                        if(c<col || c<0 || c>=n || after<=c || after>n ||
                            l.Box.Left<cuts[c]-.007 || l.Box.Right>cuts[after]+.012) return false;
                        foreach(var other in band.Where(t=>!parts.Contains(t) &&
                            t.Box.Left>=cuts[c] && t.Box.Left<cuts[after])) {
                            if(other.Box.Right>cuts[after]+.01 || Math.Abs(other.Box.Left-l.Box.Left)>.013) return false;
                            AppendLine(cell,other.Text);
                        }
                        grid.Cells.Add(new PdfTable.Cell{Row=grid.Rows,Column=c,Across=after-c,Text=cell.ToString()});
                        col=after;
                    }
                    if(band.Any(l=>l.Box.Left<cuts[0] || l.Box.Left>=cuts[col])) return false;
                    for(;col<n;col++) grid.Cells.Add(new PdfTable.Cell{Row=grid.Rows,Column=col,Text=""});
                    grid.Rows++;
                    heads.RemoveAll(band.Contains);
                }
                if(heads.Count>0) return false;
            } else return false;
            grid.HeaderDepth=grid.Rows;
            foreach(var row in groups) {
                int c=0;
                foreach(var l in row) {
                    int at=cuts.FindLastIndex(x=>x<=(l.Box.Left+l.Box.Right)*.5);
                    if(at<c || at>=n || l.Box.Left<cuts[at]-.006 || l.Box.Right>cuts[at+1]+.004) return false;
                    for(;c<at;c++) grid.Cells.Add(new PdfTable.Cell{Column=c,Row=grid.Rows,Text=""});
                    grid.Cells.Add(new PdfTable.Cell{Column=c++,Row=grid.Rows,Text=l.Text});
                }
                for(;c<n;c++) grid.Cells.Add(new PdfTable.Cell{Column=c,Row=grid.Rows,Text=""});
                grid.Rows++;
            }
            var caption=lines.Where(l=>Artwork.Inside(strip,l.Box)).OrderBy(l=>l.Y).ToList();
            if(caption.Count==0 || caption[0]!=title || caption.Count>6 || caption.Any(l=>l.Figure!=null)) return false;
            CompleteTable(grid,caption,body,rect,title,lines,w,h,false);
            return true;
        }
        // Adjacent header fills can overlap slightly, while their
        // right edges line up with the data columns below. Reconstruct
        // two levels only if both completely tile the header and each
        // upper edge coincides with an edge of the child layer.
        static bool PaintedHeader(List<Rect> shapes,List<Rect> rules,Line title,List<Line> lines,
            double width,double height) {
            if(rules==null || rules.Count<2 || shapes.Count>4500 || lines.Count>2100) return false;
            var top=rules.Where(r=>r.Top>=title.Box.Bottom-.002 && r.Top<title.Box.Bottom+.044 &&
                Math.Abs(r.Left-title.Box.Left)<.015 && r.Right>=title.Box.Right-.008)
                .OrderBy(r=>r.Top).FirstOrDefault();
            if(top.Width<.30) return false;
            var edges=rules.Where(r=>r.Top>top.Top+.012 && Math.Abs(r.Left-top.Left)<.004 &&
                Math.Abs(r.Right-top.Right)<.005).OrderBy(r=>r.Top).ToList();
            if(edges.Count==0 || edges[0].Top-top.Top<.023 || edges[0].Top-top.Top>.105) return false;
            double head=edges[0].Top;
            double bottom=edges.Count>1?edges[1].Top:0;
            if(bottom==0) {
                var next=shapes.Where(r=>r.Height>.003 && r.Height<.013 &&
                    Math.Abs(r.Left-top.Left)<.004 && Math.Abs(r.Right-top.Right)<.004 && r.Top>.82)
                    .OrderBy(r=>r.Top).FirstOrDefault();
                if(next.Width==0) return false;
                bottom=next.Bottom;
            }
            if(bottom<head+.055 || bottom>.958) return false;
            var cells=shapes.Where(r=>r.Height>.007 && r.Width>.018 && r.Left>=top.Left-.003 &&
                r.Right<=top.Right+.003 && r.Top>=top.Top-.002 && r.Bottom<head+.002).ToList();
            if(cells.Count<5 || cells.Count>55) return false;
            var upper=cells.Where(r=>r.Top<top.Top+.002).OrderBy(r=>r.Right).ToList();
            var lower=cells.Where(r=>r.Bottom>head-.002).OrderBy(r=>r.Right).ToList();
            int n=lower.Count;
            if(upper.Count<2 || upper.Count>=n || n>22 || cells.Except(upper).Except(lower).Any()) return false;
            var cuts=new List<double>{top.Left};
            foreach(var rect in lower) {
                if(rect.Left>cuts.Last()+.003 || rect.Left<cuts.Last()-.05 ||
                    rect.Right<cuts.Last()+.015) return false;
                cuts.Add(rect.Right);
            }
            if(Math.Abs(cuts.Last()-top.Right)>.003) return false;
            var area=new Rect(top.Left,top.Top,top.Width,bottom-top.Top);
            var inside=lines.Where(l=>l!=title && Artwork.Inside(area,l.Box)).OrderBy(l=>l.Y).ToList();
            if(inside.Count<12 || inside.Count>1600 || inside.Any(l=>l.Figure!=null ||
                captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text) ||
                l.Box.Left<top.Left-.004 || l.Box.Right>top.Right+.004 || l.Box.Bottom>bottom+.003)) return false;
            var header=inside.Where(l=>(l.Box.Top+l.Box.Bottom)*.5<head).ToList();
            var table=new PdfTable{Rows=2,HeaderDepth=2,Widths=cuts.Skip(1).Select((x,i)=>(x-cuts[i])/top.Width).ToArray()};
            var sub=new List<PdfTable.Cell>();
            int column=0;
            foreach(var box in upper) {
                if(column>=n || box.Left<cuts[column]-.05 || box.Left>cuts[column]+.003) return false;
                int end=cuts.FindIndex(x=>Math.Abs(x-box.Right)<.003);
                if(end<=column || (end-column>1 && box.Bottom>=head-.004)) return false;
                table.Cells.Add(new PdfTable.Cell{Column=column,Row=0,Across=end-column,Down=end-column==1?2:1,Text=""});
                if(end-column>1) for(int j=column;j<end;j++) {
                    if(Math.Abs(lower[j].Top-box.Bottom)>.003) return false;
                    sub.Add(new PdfTable.Cell{Column=j,Row=1});
                }
                column=end;
            }
            if(column!=n) return false;
            foreach(var label in header) {
                double x=(label.Box.Left+label.Box.Right)*.5;
                int c=cuts.FindLastIndex(e=>e<=x);
                if(c<0 || c>=n) return false;
                var cell=table.Cells.First(q=>q.Column<=c && c<q.Column+q.Across);
                if(cell.Across>1 && label.Box.Top+label.Box.Height*.5>=lower[c].Top)
                    cell=sub.First(q=>q.Column==c);
                if(label.Box.Left<cuts[cell.Column]-.009 || label.Box.Right>cuts[cell.Column+cell.Across]+.01) return false;
                var text=new StringBuilder(cell.Text);
                AppendLine(text,label.Text);cell.Text=text.ToString();
            }
            if(sub.Any(c=>String.IsNullOrEmpty(c.Text)) || table.Cells.Any(c=>c.Across>1 && String.IsNullOrEmpty(c.Text)))
                return false;
            table.Cells.AddRange(sub);
            var groups=ByBaseline(inside.Except(header));
            if(groups.Count<3 || groups.Count>102 || n*groups.Count>1250 ||
                groups.Count(g=>g.Count>=Math.Min(n,3) && g.Any(l=>l.Text.Any(Char.IsDigit)))<3) return false;
            var records=new List<string[]>();
            Line tail=null;
            foreach(var group in groups) {
                var first=group[0];
                bool wraps=group.Count==1 && tail!=null && first.Y-tail.Y<first.Size*1.56 &&
                    first.Box.Left<cuts[1] && !String.IsNullOrEmpty(records.Last()[0]) && !first.Bold && first.Text.Length>0 &&
                    (Char.IsLower(first.Text[0]) || first.Text[0]=='(');
                if(wraps) {
                    var text=new StringBuilder(records.Last()[0]);
                    AppendLine(text,first.Text);
                    records.Last()[0]=text.ToString();
                } else {
                    var row=new string[n];
                    foreach(var l in group) {
                        int c=cuts.FindLastIndex(v=>v<=(l.Box.Left+l.Box.Right)*.5);
                        if(group.Count==1 && l.Box.Left<cuts[1] && l.Box.Right>cuts[1]) c=0;
                        if(c<0 || c>=n || row[c]!=null || l.Box.Left<cuts[c]-.009 ||
                            group.Count!=1 && l.Box.Right>cuts[c+1]+.011) return false;
                        row[c]=l.Text;
                    }
                    records.Add(row);
                }
                tail=first;
            }
            if(records.Count<3 || records.Count(r=>r.Count(s=>s!=null)>1)<records.Count*.5) return false;
            // A centred stub may be blank in following rows. Preserve
            // empty slots, never duplicate the label in their place.
            foreach(var row in records) {
                int step=row[0]!=null && row.Skip(1).All(s=>s==null)?n:1;
                for(int c=0;c<n;c+=step) table.Cells.Add(new PdfTable.Cell{
                    Row=table.Rows,Column=c,Text=row[c]??"",Across=step});
                table.Rows++;
            }
            var caption=new List<Line>{title};
            foreach(var l in lines.Where(l=>l!=title && l.Box.Top>=title.Box.Bottom-.001 &&
                l.Box.Bottom<=top.Top+.001 && l.Box.Left>=top.Left-.003 && l.Box.Right<=top.Right+.003)
                .OrderBy(l=>l.Y)) {
                if(l.Figure!=null || Math.Abs(l.Box.Left-title.Box.Left)>.01 ||
                    l.Y-caption.Last().Y>l.Size*1.68 || Math.Abs(title.Size-l.Size)>l.Size*.12) return false;
                caption.Add(l);
            }
            CompleteTable(table,caption,inside,area,title,lines,width,height,false);
            return true;
        }
        // Some PDF writers draw each horizontal line as one segment
        // per column, with a painted rectangle behind the headings.
        // Repeated physical boundaries are stronger evidence than the
        // whitespace between adjacent numbers. Require the header and
        // at least four body rows to confirm the same set of boundaries.
        static bool SegmentedRows(IReadOnlyList<Letter> letters,List<Rect> paths,Line title,List<Line> lines,double width,double height) {
            if(paths.Count<18 || paths.Count>3200 || lines.Count>1800) return false;
            var headers=paths.Where(b=>b.Width>.30 && b.Height>.013 && b.Height<.142 &&
                b.Top>=title.Box.Bottom-.003 && b.Top<title.Box.Bottom+.062 &&
                Math.Abs(b.Left-title.Box.Left)<.018 && b.Right>title.Box.Right-.009).Take(3).ToList();
            if(headers.Count!=1) return false;
            var head=headers[0];
            var bars=paths.Where(b=>b.Height<=.002 && b.Width>=.012 && b.Left>=head.Left-.003 &&
                b.Right<=head.Right+.003 && b.Top>=head.Top-.0015 && b.Top<=.955)
                .GroupBy(b=>Math.Round(b.Top,4)).OrderBy(g=>g.Key)
                .Select(g=>g.OrderBy(b=>b.Left).ToList()).ToList();
            if(bars.Count<6 || bars.Count>135) return false;
            var first=bars[0];
            int n=first.Count;
            if(n<3 || n>18 || first[0].Top>head.Top+.0015 ||
                Math.Abs(first[0].Left-head.Left)>.002 || Math.Abs(first.Last().Right-head.Right)>.002 ||
                first.Skip(1).Where((b,j)=>Math.Abs(first[j].Right-b.Left)>.002).Any()) return false;
            var cuts=first.Select(b=>b.Left).Concat(new[]{first.Last().Right}).ToArray();
            var dividers=new List<double>{head.Top};
            int depth=0;
            for(int i=1;i<bars.Count;i++) {
                var group=bars[i];
                double y=group[0].Top;
                int start=Array.FindIndex(cuts,v=>Math.Abs(v-group[0].Left)<.002);
                bool sub=y<head.Bottom-.002;
                if(start<0 || start+group.Count>n || (!sub && (start!=0 || group.Count!=n)) ||
                    group.Where((b,j)=>Math.Abs(b.Left-cuts[start+j])>.002 ||
                    Math.Abs(b.Right-cuts[start+j+1])>.002).Any()) break;
                if(y-dividers.Last()<.007 || y-dividers.Last()>.14) break;
                if(sub && (i>3 || start==0 && group.Count==n)) return false;
                if(!sub && depth==0) {
                    if(Math.Abs(y-head.Bottom)>.0015) return false;
                    depth=i;
                }
                dividers.Add(y);
            }
            if(depth==0 || dividers.Count<depth+5 || n*dividers.Count>1400) return false;
            double bottom=dividers.Last();
            var area=new Rect(head.Left,head.Top,head.Width,bottom-head.Top);
            var caption=new List<Line>{title};
            foreach(var l in lines.Where(l=>l!=title && l.Y>title.Y+title.Size*.5 &&
                l.Box.Bottom<=head.Top+.001 && l.Box.Left>=head.Left-.003 && l.Box.Right<=head.Right+.004)
                .OrderBy(l=>l.Y)) {
                if(l.Figure!=null || Math.Abs(l.Box.Left-title.Box.Left)>.014 || caption.Count>5 ||
                    l.Y-caption.Last().Y>l.Size*1.62 || Math.Abs(title.Size-l.Size)>l.Size*.16) return false;
                caption.Add(l);
            }
            if(head.Top-caption.Last().Box.Bottom>.022) return false;
            var inside=lines.Where(l=>l!=title && Artwork.Inside(area,l.Box)).OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(inside.Count<13 || inside.Count>1200 || inside.Any(l=>l.Figure!=null ||
                l.Box.Left<head.Left-.003 || l.Box.Right>head.Right+.004 || tableStart.IsMatch(l.Text) ||
                captionStart.IsMatch(l.Text))) return false;
            // A final block of footnotes can share the outer border.
            // Exclude it from the grid and leave the original lines in
            // place. A label spanning the full row is still part of it.
            var bands=dividers.Skip(1).Select(_=>new List<Line>()).ToArray();
            foreach(var l in inside) {
                var y=l.Box.Top+l.Box.Height*.5;
                int i=dividers.FindLastIndex(v=>v<=y);
                if(i<0 || i>=bands.Length || l.Box.Top<dividers[i]-.004 || l.Box.Bottom>dividers[i+1]+.004)
                    return false;
                bands[i].Add(l);
            }
            int count=bands.Length;
            var final=bands[count-1];
            if(final.Any(l=>l.Box.Width>head.Width*.54) && final.Count>1 &&
                (final.Any(l=>l.Text.Length>65) || final.All(l=>l.Box.Left<cuts[1]))) {
                inside.RemoveAll(final.Contains);
                count--;
                area.Height=dividers[count]-area.Top;
            }
            if(count<depth+4 || bands.Take(count).Any(row=>row.Count==0)) return false;
            var table=new PdfTable {HeaderDepth=depth,Widths=first.Select(r=>r.Width/(cuts[n]-cuts[0])).ToArray()};
            if(!SegmentLabels(bands,cuts,table)) return false;
            int measures=0,remaining=36;
            for(int i=depth;i<count;i++) {
                var row=bands[i];
                if(row.Any(l=>l.Box.Left>=cuts[1] && MeasureCell(l))) measures++;
                if(!SegmentData(letters,row,first,cuts,table,width,height,ref remaining)) return false;
            }
            if(measures<Math.Max(3,(count-depth)*.37)) return false;
            CompleteTable(table,caption,inside,area,title,lines,width,height,false);
            return true;
        }

        static bool SegmentLabels(List<Line>[] rows,double[] cuts,PdfTable table) {
            int n=cuts.Length-1;
            var occupied=new bool[n];
            for(int i=0;i<table.HeaderDepth;i++) {
                var labels=new List<Line>[n];
                foreach(var l in rows[i]) {
                    int c=Array.FindLastIndex(cuts,x=>x<=l.Box.Left+.002);
                    if(c<0 || c>=n || l.Box.Right>cuts[n]+.004) return false;
                    if(labels[c]==null) labels[c]=new List<Line>();
                    labels[c].Add(l);
                }
                for(int c=0;c<n;) {
                    var label=labels[c];
                    int end=c+1;
                    var value=new StringBuilder();
                    if(label!=null) {
                        // The last row of subheadings can stop a
                        // column short, e.g. just before a P value.
                        if(i+1<table.HeaderDepth || labels.Count(x=>x!=null)==1)
                            while(end<n && labels[end]==null) end++;
                        if(label.Any(l=>l.Box.Right>cuts[end]+.004)) return false;
                        foreach(var l in label) AppendLine(value,l.Text);
                        for(int j=c;j<end;j++) occupied[j]=true;
                    }
                    table.Cells.Add(new PdfTable.Cell{Row=i,Column=c,Across=end-c,Text=value.ToString()});
                    c=end;
                }
                table.Rows++;
            }
            return occupied.Skip(1).All(x=>x) &&
                table.Cells.Count(c=>c.Text.Length>0)>=n-1;
        }

        // Closely spaced entries can share a line. Only separate glyphs
        // at a verified column boundary if the original text is recovered.
        static List<Line> SplitAtRule(IReadOnlyList<Letter> letters,Line line,double[] edges,
                                      double width,double height) {
            if(line.Figure!=null || line.Text.Length<4 || letters.Count>35000) return null;
            var glyphs=letters.Where(g=>(Math.Abs(height-g.StartBaseLine.Y-line.Y)<Math.Max(.6,line.Size*.09) ||
                g.PointSize<line.Size*.9 && Math.Abs(height-g.StartBaseLine.Y-line.Y)<line.Size*.56) &&
                g.StartBaseLine.X>=line.Left-.08 && g.EndBaseLine.X<=line.Right+.08)
                .OrderBy(g=>g.StartBaseLine.X);
            var parts=new List<Line>();
            foreach(var group in glyphs.GroupBy(g=>edges.Count(x=>x*width<=(g.StartBaseLine.X+g.EndBaseLine.X)*.5))) {
                var part=MakeLine(group.ToList(),width,height,height-line.Y,false);
                if(part!=null) parts.Add(part);
            }
            if(parts.Count<2 || parts.Any(l=>edges.Any(x=>x>l.Box.Left+.001 && x<l.Box.Right-.001)) ||
                String.Concat(parts.Select(l=>l.Text)).Replace(" ","")!=line.Text.Replace(" ","")) return null;
            return parts;
        }

        static bool SegmentData(IReadOnlyList<Letter> letters,List<Line> row,List<Rect> columns,
                                double[] cuts,PdfTable table,double width,double height,ref int remaining) {
            int n=columns.Count;
            var edges=cuts.Skip(1).Take(n-1).ToArray();
            var pieces=new List<Line>();
            foreach(var line in row) {
                if(edges.Any(x=>x>line.Box.Left+.003 && x<line.Box.Right-.003)) {
                    if(--remaining<0) return false;
                    var split=SplitAtRule(letters,line,edges,width,height);
                    if(split!=null && split.Skip(1).All(MeasureCell)) {
                        pieces.AddRange(split);
                        continue;
                    }
                }
                pieces.Add(line);
            }
            // A group label can span the intermediate columns, with
            // just one statistic in the last column. Preserve that
            // value as a separate cell, never as part of the label.
            var stub=pieces.Where(l=>l.Box.Left<cuts[1] && l.Box.Left<cuts[0]+.043).ToList();
            var rest=pieces.Except(stub).ToList();
            if(stub.Count>0 && (rest.Count==0 || n>=4 && rest.Count==1 &&
                rest[0].Box.Left>=cuts[n-1]-.002 && MeasureCell(rest[0]) &&
                stub.Any(l=>l.Box.Right>cuts[1]+.002) && stub.All(l=>l.Box.Right<cuts[n-1]-.001))) {
                var label=new StringBuilder();
                foreach(var l in stub) AppendLine(label,l.Text);
                table.Cells.Add(new PdfTable.Cell{Row=table.Rows,Column=0,Across=n-rest.Count,Text=label.ToString()});
                if(rest.Count==1) table.Cells.Add(new PdfTable.Cell{Row=table.Rows,Column=n-1,Text=rest[0].Text});
                table.Rows++;
                return true;
            }
            return BandCells(pieces,columns,table,false);
        }

        // Three consistently segmented lines can encode the columns
        // even when the table has no vertical strokes. One border or
        // a decorative divider under a heading is insufficient.
        static bool ColumnRules(List<Rect> shapes,Line title,List<Line> lines,double w,double h) {
            if(shapes.Count<9 || shapes.Count>1700 || lines.Count>1700) return false;
            var bands=shapes.Where(r=>r.Height<.002 && r.Width>.015 && r.Top>title.Box.Bottom-.002 &&
                r.Top<.946 && r.Left>=title.Box.Left-.007).GroupBy(r=>Math.Round(r.Top,4))
                .OrderBy(group=>group.Key).Select(group=>group.OrderBy(r=>r.Left).ToList()).ToList();
            var first=bands.FirstOrDefault(b=>b.Count>=3 && b.Count<20 && Math.Abs(b[0].Left-title.Box.Left)<.005 &&
                b[0].Top<title.Box.Bottom+.032 && b.Last().Right-b[0].Left>.32 && b.Last().Right>title.Box.Right-.006 &&
                !b.Skip(1).Where((r,j)=>Math.Abs(b[j].Right-r.Left)>.002).Any());
            if(first==null) return false;
            int n=first.Count;
            var fences=bands.Where(b=>b[0].Top>first[0].Top+.008 && b.Count==n &&
                !b.Where((r,j)=>Math.Abs(r.Left-first[j].Left)>.002 || Math.Abs(r.Right-first[j].Right)>.002).Any())
                .Take(3).ToList();
            if(fences.Count!=2) return false;
            var cuts=first.Select(r=>r.Left).Concat(new[]{first.Last().Right}).ToArray();
            double top=first[0].Top,head=fences[0][0].Top,bottom=fences[1][0].Top;
            if(head-top>.076 || bottom-head<.070 || bottom-top>.9) return false;
            var area=new Rect(cuts[0],top,cuts[n]-cuts[0],bottom-top);
            var all=lines.Where(l=>l!=title && Artwork.Inside(area,l.Box)).OrderBy(l=>l.Y).ToList();
            if(all.Count<14 || all.Count>900 || all.Any(l=>l.Figure!=null || tableStart.IsMatch(l.Text) ||
                captionStart.IsMatch(l.Text) || l.Box.Left<cuts[0]-.003 || l.Box.Right>cuts[n]+.003 ||
                l.Box.Top<top-.003 || l.Box.Bottom>bottom+.003)) return false;
            var header=all.Where(l=>l.Box.Top+l.Box.Height*.5<head).ToList();
            if(header.Count<n-1 || header.Count>n*3 || !header.Any(l=>l.Bold)) return false;
            var sub=bands.Where(b=>b[0].Top>top+.006 && b[0].Top<head-.006).ToList();
            if(sub.Count>1) return false;
            int depth=sub.Count==0?1:2;
            var grid=new PdfTable{Rows=depth,HeaderDepth=depth,Widths=first.Select(r=>r.Width/area.Width).ToArray()};
            var parents=new List<PdfTable.Cell>();
            var children=new List<PdfTable.Cell>();
            int start=0;
            foreach(var bar in sub.SelectMany(s=>s)) {
                var cols=Enumerable.Range(0,n).Where(j=>bar.Contains((cuts[j]+cuts[j+1])*.5,bar.Top)).ToList();
                if(cols.Count<2 || cols[0]<start) return false;
                for(;start<cols[0];start++) parents.Add(new PdfTable.Cell{Row=0,Column=start,Down=2});
                parents.Add(new PdfTable.Cell{Row=0,Column=start,Across=cols.Count});
                foreach(int j in cols) children.Add(new PdfTable.Cell{Row=1,Column=j});
                start+=cols.Count;
            }
            for(;start<n;start++) parents.Add(new PdfTable.Cell{Row=0,Column=start,Down=depth});
            Func<Line,int> assign=l=>Array.FindLastIndex(cuts,x=>x<=(l.Box.Left+l.Box.Right)*.5);
            foreach(var l in header) {
                int c=assign(l);
                if(c<0 || c>=n) return false;
                var cell=parents.First(a=>a.Column<=c && a.Column+a.Across>c);
                if(cell.Across>1 && l.Box.Top+l.Box.Height*.5>=sub[0][0].Top) cell=children.First(a=>a.Column==c);
                if(l.Box.Left<cuts[cell.Column]-.007 || l.Box.Right>cuts[cell.Column+cell.Across]+.008) return false;
                var s=new StringBuilder(cell.Text);AppendLine(s,l.Text);cell.Text=s.ToString();
            }
            foreach(var cell in parents.Concat(children)) {
                if(String.IsNullOrEmpty(cell.Text) && cell.Column!=0) return false;
                cell.Text=cell.Text??"";grid.Cells.Add(cell);
            }
            var data=ByBaseline(all.Except(header));
            if(data.Count<4 || data.Count>108 || data.Count*n>1100 ||
                data.Count(row=>row.Count>=3 && Amounts(row)>=2)<Math.Max(3,data.Count*.36)) return false;
            var rows=new List<string[]>();
            Line tail=null;
            foreach(var group in data) {
                var next=new string[n];
                foreach(var l in group) {
                    int c=assign(l);
                    if(c<0 || c>=n || next[c]!=null || l.Box.Left<cuts[c]-.008 || l.Box.Right>cuts[c+1]+.008)
                        return false;
                    next[c]=l.Text;
                }
                if(tail!=null && group.Count<n && group[0].Y-tail.Y<group[0].Size*1.48 &&
                    (next[0]==null || group.Count==1 && rows.Last()[0]!=null &&
                        Regex.IsMatch(next[0],@"^[\p{Ll}(\[]"))) {
                    for(int j=0;j<n;j++) if(next[j]!=null) {
                        var s=new StringBuilder(rows.Last()[j]);
                        AppendLine(s,next[j]);rows.Last()[j]=s.ToString();
                    }
                } else rows.Add(next);
                tail=group[0];
            }
            if(rows.Count<4 || rows.Count(row=>row[0]!=null)<rows.Count*.65) return false;
            foreach(var row in rows) {
                int step=row[0]!=null && row.Skip(1).All(String.IsNullOrEmpty)?n:1;
                for(int j=0;j<n;j+=step) grid.Cells.Add(new PdfTable.Cell{Row=grid.Rows,
                    Column=j,Text=row[j]??"",Across=step});
                grid.Rows++;
            }
            var caption=new List<Line>{title};
            var rest=lines.Where(l=>l!=title && l.Box.Top>=title.Box.Top-.004 && l.Box.Bottom<top+.001 &&
                l.Box.Left>=cuts[0]-.001 && l.Box.Right<cuts[n]+.001).OrderBy(l=>l.Left).ToList();
            if(rest.Count>2 || rest.Any(l=>l.Figure!=null || Math.Abs(l.Y-title.Y)>title.Size*.40 ||
                !Regex.IsMatch(l.Text,@"(?i)^(?:\||\(continued\))$"))) return false;
            caption.AddRange(rest);
            CompleteTable(grid,caption,all,area,title,lines,w,h,false);
            return true;
        }
        // Detect pale group labels directly under a dark heading strip.
        // A continuous non-white band need not be the same header. Require
        // a full-width colour change and single left-anchored labels with
        // no measurements to their right.
        static int SectionBands(PageInk ink,int top,int end,List<int> cols,List<int> rows,
                                List<Line> body,List<Tuple<int,int>> stripes) {
            int min=Math.Max(9,(int)(ink.H*.009)),left=cols[0],right=cols.Last();
            if(!rows.Contains(end) || cols.Count<4 || end-top<2*min || end-top>ink.H*.12) return end;
            Func<int,int,int,bool> tone=(y,lo,hi)=>{
                int hits=0,total=0;
                for(int x=left+5;x<right-5;x+=7) {
                    int gray=ink.Gray[y*ink.W+x];
                    total++;
                    if(gray>lo && gray<hi) hits++;
                }
                return hits>total*.64;
            };
            if(!tone(top+4,52,166)) return end;
            int split=top+min;
            while(split<end-min && !tone(split,175,241)) split++;
            if(split>=end-min || !tone(split-6,52,166) ||
                Enumerable.Range(split,end-split).Count(y=>tone(y,175,241))<(end-split)*.77) return end;
            var section=body.Where(l=>ink.Y(l.Box.Top+l.Box.Height*.5)>=split &&
                ink.Y(l.Box.Top+l.Box.Height*.5)<end).OrderBy(l=>l.Y).ToList();
            if(section.Count<1 || section.Count>4 ||
                section.Any(l=>ink.Y(l.Box.Top)<split-2 || Math.Abs(ink.X(l.Box.Left)-left)>.028*ink.W ||
                    ink.X(l.Box.Right)>right-ink.W*.1 || !l.Text.Any(Char.IsLetter)) ||
                body.Count(l=>ink.Y(l.Box.Top+l.Box.Height*.5)<split)<cols.Count-2) return end;
            var cuts=new List<int>{split};
            for(int i=1;i<section.Count;i++) {
                var a=section[i-1];var b=section[i];
                if(b.Y-a.Y<1.46*b.Size || ink.Y(b.Box.Top)-ink.Y(a.Box.Bottom)<5) return end;
                cuts.Add(ink.Y((a.Box.Bottom+b.Box.Top)/2));
            }
            cuts.Add(end);
            if(cuts.Skip(1).Where((v,i)=>v-cuts[i]<min).Any()) return end;
            rows.RemoveAll(y=>y>top && y<end);
            rows.AddRange(cuts.Take(cuts.Count-1));
            stripes.RemoveAll(s=>s.Item1<end && s.Item2>top);
            for(int i=1;i<cuts.Count;i++) stripes.Add(Tuple.Create(cuts[i-1],cuts[i]));
            rows.Sort();
            return split;
        }

        // Equal, repeated sets of column labels under separate panels
        // identify supercolumns even on a dark background with no ink rules.
        static int PanelHeaders(PageInk ink,int top,int head,List<int> cols,List<Line> body,
                                List<PdfTable.Cell> groups) {
            int n=cols.Count-1;
            if(n<6 || head-top<ink.H*.022 || n%2!=0) return 0;
            var bands=ByBaseline(body.Where(l=>ink.Y(l.Box.Top+.5*l.Box.Height)<head));
            if(bands.Count<2 || bands.Count>5 || bands[0].Count!=2 || bands[1].Count!=n) return 0;
            var a=bands[0];var b=bands[1];
            int low=ink.Y(a.Max(l=>l.Box.Bottom)),high=ink.Y(b.Min(l=>l.Box.Top));
            if(high-low<ink.H*.004 || ink.X(a[0].Box.Right)>cols[n/2]+2 ||
                ink.X(a[1].Box.Left)<cols[n/2]-2 || !a.All(l=>l.Text.Any(Char.IsLetter))) return 0;
            for(int j=0;j<n;j++) {
                if(b[j].Box.Left*ink.W<cols[j]-.005*ink.W || b[j].Box.Right*ink.W>cols[j+1]+.005*ink.W ||
                    !b[j].Text.Any(Char.IsLetter) || b[j].Text!=b[j%(n/2)].Text) return 0;
            }
            if(b.Select(l=>l.Text).Distinct().Count()<3) return 0;
            groups.Add(new PdfTable.Cell{Column=0,Across=n/2,Text=""});
            groups.Add(new PdfTable.Cell{Column=n/2,Across=n/2,Text=""});
            return (high+low)/2;
        }
        // A thin rule in a dark header can run under several columns
        // without crossing the row label. Split it only where the subheads
        // actually acquire a new vertical separator and independent text.
        static void HeaderRules(PageInk ink,int top,int head,List<int> cols,List<int> rows,List<Line> body) {
            int n=cols.Count-1,margin=Math.Max(8,(int)(ink.H*.008));
            if(n<3 || head-top<2*margin || head-top>ink.H*.125 ||
                rows.Count>87 || rows.Count(v=>v<=head)>4) return;
            var labels=body.Where(l=>ink.Y(l.Box.Top+.5*l.Box.Height)<head).OrderBy(l=>l.Y).ToList();
            if(labels.Count<4 || labels.Count>n*6 || labels.Last().Y-labels[0].Y<labels[0].Size*.84) return;
            var strokes=new List<int>();
            for(int y=top+margin;y<=head-margin;y+=2) {
                int connected=0;
                for(int j=0;j<n;j++) {
                    if(ink.Horizontal(y,cols[j]+4,cols[j+1]-4,128)) {
                        if(++connected==2) {strokes.Add(y);break;}
                    } else connected=0;
                }
            }
            var cuts=Bands(strokes,3);
            if(cuts.Count==0 || cuts.Count>3) return;
            var points=cuts.Concat(rows.Where(r=>r>top+5 && r<head-5)).OrderBy(r=>r).ToList();
            foreach(int y in cuts) {
                if(rows.Any(r=>Math.Abs(r-y)<margin) || rows.Count(v=>v<=head)>=5) continue;
                int a=points.LastOrDefault(p=>p<y-5),b=points.FirstOrDefault(p=>p>y+5);
                if(a==0) a=top;
                if(b==0) b=head;
                if(y-a<margin || b-y<margin ||
                    labels.Any(l=>Math.Abs(ink.Y(l.Box.Top+l.Box.Height*.5)-y)<4 &&
                    ink.Horizontal(y,ink.X(l.Box.Left),ink.X(l.Box.Right),128))) continue;
                int changed=0;
                for(int j=1;j<n;j++) {
                    int x=cols[j];
                    if(!ink.Horizontal(y,cols[j-1]+4,x-4,128) ||
                        !ink.Horizontal(y,x+4,cols[j+1]-4,128) ||
                        ink.Divider(x,a+3,y-3,128) || !ink.Divider(x,y+3,b-3,128)) continue;
                    changed++;
                }
                if(changed==0 || !labels.Any(l=>ink.Y(l.Box.Top+l.Box.Height*.5)>a &&
                    ink.Y(l.Box.Top+l.Box.Height*.5)<y) ||
                    labels.Count(l=>ink.Y(l.Box.Top+l.Box.Height*.5)>y && ink.Y(l.Box.Top+l.Box.Height*.5)<b)<2)
                    continue;
                rows.Add(y);
            }
            rows.Sort();
        }
    }
}
