using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Page=UglyToad.PdfPig.Content.Page;
using Letter=UglyToad.PdfPig.Content.Letter;
using UglyToad.PdfPig.Core;

namespace QuickGloss {
    // Real WPF text controls preserve selection and keyboard copying. The grid
    // exists only while the user is reading its text, never in the page cache.
    public sealed class TableCells : Grid {
        public static readonly DependencyProperty ValueProperty=DependencyProperty.Register("Value",typeof(string),
            typeof(TableCells),new PropertyMetadata(null,(d,e)=>((TableCells)d).Refresh()));
        public string Value {get {return (string)GetValue(ValueProperty);} set {SetValue(ValueProperty,value);}}
        internal bool Editable;
        public TableCells() {
            IsVisibleChanged+=delegate {Refresh();};
            DataContextChanged+=delegate {Refresh();};
        }
        void Refresh() {
            Children.Clear(); RowDefinitions.Clear();ColumnDefinitions.Clear();
            var row=DataContext as Passage;
            if(!IsVisible || row==null || !row.HasTable || Value==null) return;
            var table=row.Figure.Table;
            var parts=Value.Split('\t','\n');
            bool aligned=parts.Length==table.Cells.Count+1;
            MinWidth=Math.Max(295,table.Widths.Length*140);
            foreach(double w in table.Widths)
                ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w,GridUnitType.Star),MinWidth=100});
            for(int i=0;i<table.Rows;i++) RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var line=new SolidColorBrush(Color.FromRgb(229,224,218));
            var head=new SolidColorBrush(Color.FromRgb(255,241,225));
            var band=new SolidColorBrush(Color.FromRgb(247,246,244));
            int headers=Math.Max(1,table.HeaderRows);
            for(int i=0;i<table.Cells.Count;i++) {
                var cell=table.Cells[i];
                bool heading=cell.Row<headers || cell.Across>1 ||
                    (cell.Row==1 && table.Cells[0].Across==table.Widths.Length);
                var text=new TextBox {Text=aligned?parts[i+1]:cell.Text,Style=null,IsReadOnly=!Editable,
                    TextWrapping=TextWrapping.Wrap, BorderThickness=new Thickness(0),Background=Brushes.Transparent,
                    VerticalAlignment=VerticalAlignment.Center, Padding=new Thickness(0), FontSize=14,
                    Foreground=new SolidColorBrush(Color.FromRgb(56,48,42)),
                    FontWeight=heading?FontWeights.SemiBold:FontWeights.Normal,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
                if(cell.Uncertain) {
                    text.Background=new SolidColorBrush(Color.FromRgb(255,241,192));
                    text.ToolTip="OCR 识别不确定，请对照原图核对";
                }
                if(Editable) {
                    var sourceCell=cell;
                    text.TextChanged+=delegate {
                        sourceCell.Uncertain=false;text.Background=Brushes.Transparent;text.ToolTip=null;
                        sourceCell.Text=Regex.Replace(text.Text,@"[\t\r\n]+"," "); };
                }
                var frame=new Border {Background=heading?head:cell.Row%2==0?band:Brushes.White,
                    BorderBrush=line,BorderThickness=new Thickness(0,0,1,1),Padding=new Thickness(8,7,8,7),Child=text};
                SetRow(frame,cell.Row); SetColumn(frame,cell.Column);
                SetColumnSpan(frame,cell.Across); SetRowSpan(frame,cell.Down);
                Children.Add(frame);
            }
        }
    }

    internal sealed partial class PdfTable {
        internal sealed class Cell {
            internal int Row,Column,Across=1,Down=1;
            internal bool Uncertain;
            internal string Text;
        }
        internal double[] Widths;
        internal int Rows,HeaderDepth;
        // Never repeat a header through the middle of a row span.
        // Preserve all rows in the body when the depth is uncertain.
        internal int HeaderRows {
            get {
                int n=HeaderDepth;
                if(n<1 || n>5 || n>=Rows) return 0;
                return Cells.Any(c=>c.Row<n && c.Down>n-c.Row)?0:n;
            }
        }
        internal readonly List<Cell> Cells=new List<Cell>();
        internal string Title;
        // When the raster fallback splits an unruled band at each
        // baseline, a second line of intervals belongs to the estimates
        // above. Do not combine a labelled band, different units, a lone
        // parenthesis, an explicit divider, or any merged cells.
        internal void FoldIntervals(Func<int,bool> separated) {
            int width=Widths.Length;
            if(width<3 || Rows<3) return;
            var bands=Cells.GroupBy(c=>c.Row).ToDictionary(g=>g.Key,g=>g.OrderBy(c=>c.Column).ToArray());
            Func<Cell[],bool> plain=b=>b.Length==width &&
                !b.Where((c,i)=>c.Column!=i || c.Across!=1 || c.Down!=1).Any();
            var removed=new HashSet<int>();
            for(int i=Math.Max(2,HeaderDepth+1);i<Rows;i++) {
                Cell[] top,bottom;
                if(removed.Contains(i-1) || !bands.TryGetValue(i-1,out top) || !bands.TryGetValue(i,out bottom) ||
                    !plain(top) || !plain(bottom) || String.IsNullOrWhiteSpace(top[0].Text) ||
                    !String.IsNullOrWhiteSpace(bottom[0].Text)) continue;
                int n=0;
                for(int j=1;j<width;j++) {
                    string line=bottom[j].Text;
                    if(String.IsNullOrWhiteSpace(line)) continue;
                    if(!point.IsMatch(top[j].Text) || !interval.IsMatch(line) ||
                        (line[0]=='(')!=(line[line.Length-1]==')') ||
                        line.Contains("%")!=top[j].Text.Contains("%")) {n=0;break;}
                    n++;
                }
                if(n<2 || separated(i)) continue;
                for(int c=1;c<width;c++) if(!String.IsNullOrWhiteSpace(bottom[c].Text))
                    top[c].Text+=" "+bottom[c].Text;
                removed.Add(i);
            }
            if(removed.Count==0) return;
            Cells.RemoveAll(c=>removed.Contains(c.Row));
            foreach(var c in Cells) c.Row-=removed.Count(r=>r<c.Row);
            Rows-=removed.Count;
        }
        const string measurement=@"[+−-]?(?:\d+(?:\.\d+)?|\.\d+)%?";
        static readonly Regex point=new Regex("^"+measurement+"$");
        static readonly Regex interval=new Regex(@"^[\[(]\s*"+measurement+@"\s*(?:,|–|−|‑|-|to)\s*"+measurement+@"\s*[\])]$");
        // A measure over its confidence level and the corresponding
        // statistic alongside it are one subheader. Require repeated
        // matched pairs under a complete set of parent headings.
        internal void PairedHeadings() {
            if(HeaderDepth!=0 || Rows<5 || Widths.Length<5) return;
            var top=Cells.Where(c=>c.Row==0 && !String.IsNullOrWhiteSpace(c.Text)).ToList();
            var names=Cells.Where(c=>c.Row==1 && !String.IsNullOrWhiteSpace(c.Text)).ToList();
            var hints=Cells.Where(c=>c.Row==2 && !String.IsNullOrWhiteSpace(c.Text)).ToList();
            int pairs=names.Count,offset=Widths.Length-2*pairs;
            if(pairs<2 || offset<1 || top.Count!=pairs+offset || hints.Count!=pairs*2 ||
                Cells.Any(c=>c.Row<=2 && c.Down!=1)) return;
            for(int i=0;i<offset;i++) if(top[i].Column!=i || top[i].Across!=1) return;
            for(int i=0;i<pairs;i++) {
                int col=offset+2*i;
                if(top[offset+i].Column!=col || top[offset+i].Across>2 ||
                    names[i].Column!=col || names[i].Across!=1 || names[i].Text.Length>26 ||
                    !names[i].Text.Any(Char.IsLetter) ||
                    hints[i*2].Column!=col || hints[i*2+1].Column!=col+1 ||
                    hints[2*i].Across!=1 || hints[2*i+1].Across!=1 ||
                    !Regex.IsMatch(hints[2*i].Text,@"(?i)^\(\s*\d{1,2}(?:\.\d+)?\s*%\s*(?:CI|CrI|PI)\s*\)$") ||
                    !hints[2*i+1].Text.Any(Char.IsLetter) || hints[2*i+1].Text.Any(Char.IsDigit)) return;
            }
            for(int i=0;i<offset;i++) top[i].Down=2;
            for(int i=0;i<pairs;i++) {
                top[offset+i].Across=2;
                hints[2*i].Text=names[i].Text+" "+hints[2*i].Text;
            }
            Cells.RemoveAll(c=>c.Row==1 || (c.Row==0 || c.Row==2) && String.IsNullOrWhiteSpace(c.Text));
            foreach(var c in Cells) if(c.Row>=2) c.Row--;
            Rows--;HeaderDepth=2;
        }
        internal bool Continued;
        internal string Text {
            get {
                var parts=new StringBuilder(Title);
                int prior=-1;
                foreach(var cell in Cells) {
                    parts.Append(cell.Row==prior?'\t':'\n').Append(cell.Text);
                    prior=cell.Row;
                }
                return parts.ToString();
            }
        }
    }

    internal sealed partial class PdfSource {
        static readonly Regex tableStart=new Regex(
            @"^(?<label>(?:Supplementary\s+)?(?:Table|Tab\.|表)\s*(?:[A-Z]?\.?\d{1,3}|[IVX]{1,6}))(?=[.．:：、|｜\s–—]|$)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        // Some PDFs place all rules and artwork on a single background image,
        // then paint words on top. Work in rendered page coordinates to respect
        // clipping paths, transparency and the PDF's crop box.
        sealed class PageInk {
            internal readonly int W,H;
            internal readonly byte[] Gray;
            internal struct Bar {
                internal int Left,Right,Y;
                internal int Width {get {return Right-Left;}}
            }
            internal readonly List<Bar> Rules=new List<Bar>();
            internal PageInk(byte[] png,CancellationToken token,int rotate=0) {
                using(var stream=new MemoryStream(png,false)) {
                    var frame=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                    BitmapSource image=frame;
                    if(rotate!=0) image=new TransformedBitmap(frame,new RotateTransform(rotate));
                    var gray=new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0);
                    W=gray.PixelWidth; H=gray.PixelHeight;
                    Gray=new byte[W*H];
                    gray.CopyPixels(Gray,W,0);
                }
                for(int y=0;y<H;y++) {
                    if(y%64==0) token.ThrowIfCancellationRequested();
                    int begin=-1,end=-1;
                    for(int x=0;x<W+4;x++) {
                        if(x<W && Gray[y*W+x]<239) {
                            if(begin<0) begin=x;
                            end=x;
                        } else if(begin>=0 && x-end>3) {
                            if(end-begin>W*.085) Rules.Add(new Bar{Left=begin,Right=end+1,Y=y});
                            begin=-1;
                        }
                    }
                }
            }
            internal int X(double v) {return Math.Max(0,Math.Min(W-1,(int)Math.Round(v*W)));}
            internal int Y(double v) {return Math.Max(0,Math.Min(H-1,(int)Math.Round(v*H)));}
            internal double Vertical(int x,int t,int b,int threshold=240) {
                int count=0;
                for(int y=t;y<b;y++) if(Gray[y*W+x]<threshold) count++;
                return (double)count/Math.Max(1,b-t);
            }
            internal bool VerticalRule(int x,int t,int b) {
                // A subtotal can span several numeric columns. A long single
                // stroke is better evidence of a divider than scattered glyphs.
                int required=(int)Math.Max(H*.021,(b-t)*.11),run=0;
                for(int y=t;y<b;y++) {
                    if(Gray[y*W+x]>=240) run=0;
                    else if(++run>=required) return true;
                }
                return false;
            }
            internal bool Divider(int x,int t,int b,int threshold=240) {
                for(int i=Math.Max(0,x-3);i<=Math.Min(W-1,x+3);i++)
                    if(Vertical(i,t,b,threshold)>.65) return true;
                return false;
            }
            internal bool Horizontal(int y,int l,int r,int threshold=241) {
                for(int k=Math.Max(0,y-2);k<=Math.Min(H-1,y+2);k++) {
                    int count=0;
                    for(int x=l;x<r;x++) if(Gray[k*W+x]<threshold) count++;
                    if(count>(r-l)*.77) return true;
                }
                return false;
            }
            internal Rect Region(int l,int t,int r,int b) {
                return new Rect((double)l/W,(double)t/H,(double)(r-l)/W,(double)(b-t)/H);
            }
            // An empty text region alone is never enough: require distributed
            // ink and a real caption. Ignore a thin surrounding page frame.
            internal Rect Diagram(Rect area) {
                int l=X(area.Left),r=X(area.Right),t=Y(area.Top),b=Y(area.Bottom);
                if(r-l<W*.18 || b-t<H*.06) return Rect.Empty;
                int x0=r,x1=l,y0=b,y1=t,rows=0;
                for(int y=t;y<b;y++) {
                    int min=r,max=l,n=0;
                    for(int x=l;x<r;x++) if(Gray[y*W+x]<197) {
                        min=Math.Min(min,x); max=Math.Max(max,x); n++;
                    }
                    if(n<6 || n>(r-l)*.96) continue;
                    rows++;
                    x0=Math.Min(x0,min); x1=Math.Max(x1,max);
                    y0=Math.Min(y0,y); y1=y;
                }
                if(rows<H*.035 || x1-x0<W*.11 || y1-y0<H*.052) return Rect.Empty;
                return Region(Math.Max(l,x0-14),Math.Max(t,y0-14),Math.Min(r,x1+15),Math.Min(b,y1+15));
            }
        }

        static bool BracketedContinuation(List<Line> row,int[] columns,StringBuilder[] prior) {
            if(prior[0].Length<=7 || row[0].Text.Length==0) return false;
            bool allBrackets=true;
            for(int j=1;j<row.Count;j++) {
                var cell=prior[columns[j]];
                var line=row[j];
                if(cell.Length==0 || !(Regex.IsMatch(line.Text,@"^[\[(]\s*[+−-]?\d") ||
                    cell[cell.Length-1]==',' && MeasureCell(line))) return false;
                if(!line.Text.StartsWith("(",StringComparison.Ordinal)) allBrackets=false;
            }
            return Char.IsLower(row[0].Text[0]) || prior[0][prior[0].Length-1]==',' ||
                allBrackets && row[0].Text.Contains("(");
        }
        // Some multi-page tables put the descriptive caption below the
        // final block. Earlier pages carry an explicit numbered pointer
        // instead. Use the same grid tests for both ends of the chain.
        static readonly Regex nextPanel=new Regex(
            @"(?i)^\(?(?<caption>(?:table|tab\.)\s*[a-z]?\.?\d{1,3}\s+continues\s+on\s+(?:the\s+)?next\s+page)\)?\.?$",
            RegexOptions.CultureInvariant);
        static readonly Regex previousPanel=new Regex(
            @"(?i)^\(?continued\s+from\s+(?:the\s+)?previous\s+page\)?\.?$",RegexOptions.CultureInvariant);
        // In an inset panel the table number and caption may occur after
        // the last data line. Do not pair that caption with the next inset.
        // Require a containing background and a separate closing rule.
        static bool BottomCaption(List<Rect> paths,Line title,List<Line> lines,double w,double h) {
            var pointer=nextPanel.Match(title.Text);
            bool forward=pointer.Success;
            var box=paths.Where(b=>b.Width>.29 && b.Height>.08 && b.Height<.87 &&
                b.Left<=title.Box.Left+.003 && (forward || b.Left>title.Box.Left-.04) && b.Right>=title.Box.Right-.005 &&
                b.Bottom>title.Box.Bottom-.002 && b.Bottom<title.Box.Top+.04)
                .OrderBy(b=>b.Width*b.Height).FirstOrDefault();
            if(box.Width<.29) return false;
            var rule=paths.Where(b=>b.Width>=box.Width*.78 && b.Height<.004 &&
                b.Left>=box.Left-.006 && b.Right<=box.Right+.006 && b.Bottom<=title.Box.Top+.001 &&
                b.Bottom>title.Box.Top-.022).OrderByDescending(b=>b.Top).FirstOrDefault();
            if(!forward && rule.Width==0) return false;
            double edge=forward?title.Box.Top:rule.Bottom;
            if(edge<=box.Top+.06) return false;
            var area=new Rect(box.Left,box.Top,box.Width,edge-box.Top);
            var body=lines.Where(l=>l!=title && Artwork.Inside(area,l.Box)).OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(body.Count<9 || body.Count>1200 || body.Any(l=>l.Figure!=null || l.Box.Left<area.Left-.008 ||
                l.Box.Right>area.Right+.008 || tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text))) return true;
            var note=body.FirstOrDefault(l=>l.Box.Top<area.Top+.075 && previousPanel.IsMatch(l.Text));
            if(note!=null) body.Remove(note);
            var bands=new List<List<Line>>();
            foreach(var line in body) {
                var prior=bands.Count==0?null:bands.Last()[0];
                bool marks=prior!=null && prior.Size<line.Size*.78 && line.Y-prior.Y<=line.Size*.54 &&
                    bands.Last().All(l=>l.Text.Length==1 && Char.IsLetter(l.Text[0]));
                if(prior==null || !marks && line.Y-prior.Y>line.Size*.37) bands.Add(new List<Line>());
                bands.Last().Add(line);
            }
            foreach(var band in bands) band.Sort((a,b)=>a.Left.CompareTo(b.Left));
            // Do not count a wrapped subheading or a note as a data column.
            var active=bands.Where(r=>r.Count>=2 && r.Count<=14 && r[0].Box.Left<box.Left+.065 &&
                r.Last().Box.Left>box.Left+box.Width*.34 && r.Any(l=>l.Text.Any(Char.IsDigit))).ToList();
            if(active.Count<(note==null?3:2)) return true;
            int count=active.Select(r=>r.Count).OrderByDescending(x=>x).Skip(1).First();
            var matched=active.Where(r=>r.Count==count).ToList();
            if(matched.Count<2 || count<2 || bands.Count>135) return true;
            var anchors=new List<double>{area.Left};
            for(int i=1;i<count;i++) {
                var starts=matched.Select(r=>r[i].Box.Left).OrderBy(x=>x).ToArray();
                var center=starts[starts.Length/2];
                if(starts.Count(x=>Math.Abs(x-center)<.022)<starts.Length*.72 ||
                    center-anchors.Last()<.026 || center>area.Right-.018) return true;
                anchors.Add(center-.008);
            }
            anchors.Add(area.Right);
            int last=bands.FindLastIndex(row=>row.Count>=2 && row.Any(l=>l.Box.Left>=anchors[1]-.005));
            if(last<3) return true;
            var grid=new PdfTable{Widths=anchors.Skip(1).Select((x,i)=>(x-anchors[i])/area.Width).ToArray()};
            int header=InsetHeader(paths,area,bands,anchors,grid);
            var matrix=new List<StringBuilder[]>();
            var consumed=bands.Take(header).SelectMany(b=>b).ToList();
            for(int i=header;i<=last;i++) {
                var row=bands[i];
                var indices=row.Select(l=>anchors.FindLastIndex(x=>x<=l.Box.Left+.006)).ToArray();
                if(indices.Any(c=>c<0 || c>=count) || (row.Count>1 && indices.Distinct().Count()<row.Count*.7)) return true;
                // A short wrapped data label shares the previous row. Tall
                // single-column notes after the last data row stay in prose.
                bool wrap=i>header && row[0].Y-bands[i-1][0].Y<row[0].Size*1.36 &&
                    ((indices[0]!=0 && !((forward || note!=null) && row.Count>=3 && row.Count>=count-1 && row.Skip(1).Any(MeasureCell))) ||
                    (row.Count==1 && bands[i-1].Count>1 &&
                       Math.Abs(row[0].Box.Left-bands[i-1][0].Box.Left)<.004));
                // A second baseline can carry the end of a long label and
                // only bracketed continuations of measurements, or a second
                // part of a comma-separated estimate. Never wrap a row
                // that starts a new set of observations.
                if(!wrap && i>header && row.Count>1 && indices[0]==0 &&
                    row[0].Y-bands[i-1][0].Y<row[0].Size*1.44)
                    wrap=BracketedContinuation(row,indices,matrix.Last());
                if(!wrap) matrix.Add(Enumerable.Range(0,count).Select(n=>new StringBuilder()).ToArray());
                for(int j=0;j<indices.Length;j++) AppendLine(matrix.Last()[indices[j]],row[j].Text);
                consumed.AddRange(row);
            }
            if(matrix.Count+grid.Rows<4 || (matrix.Count+grid.Rows)*count>600 || matrix.Count(r=>r.Count(t=>t.Length>0)>=2)<3 ||
                Enumerable.Range(0,count).Any(c=>matrix.Count(row=>row[c].Length!=0)<2)) return true;
            int offset=grid.Rows;
            grid.Rows+=matrix.Count;
            for(int r=0;r<matrix.Count;r++) {
                var cells=matrix[r];
                bool shared=cells[0].Length!=0 && cells.Skip(1).All(v=>v.Length==0);
                if(shared) grid.Cells.Add(new PdfTable.Cell{Row=r+offset,Column=0,Across=count,Text=cells[0].ToString()});
                else for(int c=0;c<count;c++) grid.Cells.Add(new PdfTable.Cell{Row=r+offset,Column=c,Text=cells[c].ToString()});
            }
            var caption=new List<Line>{title};
            caption.AddRange(lines.Where(l=>l!=title && l.Box.Top>=title.Box.Bottom-.002 &&
                l.Box.Bottom<=box.Bottom && l.Box.Left>=box.Left && l.Box.Right<=box.Right && l.Figure==null &&
                !tableStart.IsMatch(l.Text)).OrderBy(l=>l.Y));
            if(forward) title.Text=pointer.Groups["caption"].Value;
            if(note!=null) consumed.Add(note);
            int at=lines.IndexOf(consumed[0]);
            CompleteTable(grid,caption,consumed,area,title,lines,w,h,false);
            if(note!=null) grid.Continued=true;
            grid.ForwardCaption=forward;
            // Preserve the order of any independent footnotes below the data.
            lines.Remove(title);
            lines.Insert(Math.Min(at,lines.Count),title);
            return true;
        }
        // Some journals paint each row or cell in place of visible
        // borders. Aligned fills supply exact row bounds at any display DPI.
        // A single coloured rectangle alone is insufficient.
        sealed class PaintRow {
            internal double Top,Bottom,Left,Right;
            internal List<Line> Parts;
            internal List<double> Cuts;
        }
        static bool PaintedGrid(List<Rect> shapes,Line title,List<Line> lines,double width,double height) {
            if(shapes.Count<4 || shapes.Count>5000) return false;
            var anchors=shapes.Where(b=>b.Top>=title.Box.Bottom-.003 && Math.Abs(b.Left-title.Box.Left)<.027 &&
                b.Width>.033 && b.Height>.007 && b.Height<.22).OrderBy(b=>b.Top).ToList();
            if(anchors.Count<4 || anchors[0].Top>title.Box.Bottom+.036) return false;
            var rows=new List<PaintRow>();
            var first=anchors[0];
            foreach(var band in anchors) {
                if(rows.Count>85) return false;
                if(rows.Count!=0) {
                    var last=rows.Last();
                    if(band.Top<last.Bottom-.002) continue;
                    if(band.Top-last.Bottom>.007) break;
                }
                var starts=new List<double>{band.Left};
                double right=band.Right;
                foreach(var next in shapes.Where(b=>b.Left>band.Left+.015 && Math.Abs(b.Top-band.Top)<.002 &&
                    Math.Abs(b.Bottom-band.Bottom)<.002 && b.Width>.018).OrderBy(b=>b.Left)) {
                    if(next.Left>right+.005 || next.Left<right-.033 || next.Right<=right+.01) continue;
                    starts.Add(next.Left);right=next.Right;
                }
                if(right-band.Left<.24 || (rows.Count>0 && Math.Abs(rows[0].Right-right)>.012)) break;
                rows.Add(new PaintRow{Top=band.Top,Bottom=band.Bottom,Left=band.Left,Right=right,Cuts=starts});
            }
            if(rows.Count<4 || rows.Last().Bottom-first.Top<.07 || rows.Last().Bottom>.974) return false;
            var zone=new Rect(first.Left,first.Top,rows[0].Right-first.Left,rows.Last().Bottom-first.Top);
            var body=lines.Where(l=>l!=title && Artwork.Inside(zone,l.Box)).ToList();
            if(body.Count<7 || body.Count>1100 || body.Any(l=>l.Figure!=null || l.Box.Left<zone.Left-.009 ||
                l.Box.Right>zone.Right+.009 || captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text))) return false;
            foreach(var r in rows) {
                r.Parts=body.Where(l=>l.Box.Top+l.Box.Height*.5>=r.Top && l.Box.Top+l.Box.Height*.5<r.Bottom)
                    .OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
                if(r.Parts.Count==0) return false;
            }
            if(rows.Sum(r=>r.Parts.Count)!=body.Count) return false;
            int count=rows.GroupBy(r=>r.Cuts.Count).OrderByDescending(g=>g.Count()).First().Key;
            bool stripes=count==1;
            if(stripes) {
                // Full-row fills imply no column boundaries. Only use
                // independently repeated aligned runs on *every* row.
                count=rows.Min(r=>r.Parts.Count);
                if(count<2 || rows.Any(r=>r.Parts.Count!=count || r.Parts.Max(l=>l.Box.Top)-r.Parts.Min(l=>l.Box.Top)>.004)) return false;
                foreach(var r in rows) r.Cuts=r.Parts.OrderBy(l=>l.Left).Select(l=>l.Box.Left).ToList();
            }
            if(count<2 || count>14 || count*rows.Count>480 || rows.Count(r=>r.Cuts.Count==count)<3 ||
                rows.Any(r=>r.Cuts.Count!=count && r.Cuts.Count!=1)) return false;
            var cols=new List<double>{zone.Left};
            for(int i=1;i<count;i++) {
                var edges=rows.Where(r=>r.Cuts.Count==count).Select(r=>r.Cuts[i]).OrderBy(x=>x).ToList();
                double edge=edges[edges.Count/2];
                if(edges.Count(x=>Math.Abs(x-edge)<.006)<Math.Max(3,edges.Count-1) ||
                    edge-cols.Last()<.02 || edge>=zone.Right-.018) return false;
                if(stripes) {
                    double left=rows.Max(r=>r.Parts.OrderBy(l=>l.Left).ElementAt(i-1).Box.Right);
                    if(left>edges.First()+.001) return false;
                    edge=(left+edges.First())*.5;
                }
                cols.Add(edge);
            }
            cols.Add(zone.Right);
            var grid=new PdfTable{Rows=rows.Count,Widths=cols.Skip(1).Select((x,i)=>(x-cols[i])/zone.Width).ToArray()};
            for(int i=0;i<rows.Count;i++) {
                var r=rows[i];
                bool span=r.Cuts.Count==1;
                var cells=Enumerable.Range(0,span?1:count).Select(c=>new StringBuilder()).ToArray();
                foreach(var l in r.Parts) {
                    int c=span?0:cols.FindLastIndex(x=>x<=l.Box.Left+l.Box.Width*.5);
                    if(c<0 || c>=cells.Length || (!span && (l.Box.Left<cols[c]-.025 || l.Box.Right>cols[c+1]+.014))) return false;
                    AppendLine(cells[c],l.Text);
                }
                for(int c=0;c<cells.Length;c++) grid.Cells.Add(new PdfTable.Cell{
                    Row=i,Column=c,Across=span?count:1,Text=cells[c].ToString()});
            }
            if(grid.Cells.Where(c=>c.Across==1 && c.Text.Length>0).GroupBy(c=>c.Row).Count(g=>g.Count()>1)<3) return false;
            var caption=new List<Line>{title};
            foreach(var more in lines.Where(l=>l!=title && l.Box.Top>=title.Box.Bottom-.002 && l.Box.Bottom<=first.Top+.001 &&
                l.Box.Left>=zone.Left-.012 && l.Box.Right<=zone.Right+.012).OrderBy(l=>l.Y)) {
                if(more.Figure!=null || more.Y<=caption.Last().Y || more.Size>title.Size*1.14 || more.Size<title.Size*.83 ||
                    Math.Abs(more.Box.Left-title.Box.Left)>.022) return false;
                caption.Add(more);
            }
            CompleteTable(grid,caption,body,zone,title,lines,width,height,false);
            return true;
        }
        static void JoinTableLabels(List<Line> lines,double width) {
            // Table numbers and the descriptive title are often separate
            // runs in different fonts on the same baseline.
            foreach(var header in lines.Where(l=>l.Figure==null && (tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text)) &&
                Regex.IsMatch(l.Text.Substring(Math.Max(tableStart.Match(l.Text).Length,captionStart.Match(l.Text).Length)),@"^\s*[.:：|｜]?\s*$")).Take(14).ToArray()) {
                var description=lines.FirstOrDefault(l=>l!=header && l.Figure==null && l.Text.Length>7 &&
                    l.Box.Left>=header.Box.Right-.001 && l.Box.Left<header.Box.Right+.05 &&
                    Math.Abs(l.Y-header.Y)<header.Size*.28 && Math.Abs(l.Size-header.Size)<header.Size*.20 &&
                    !tableStart.IsMatch(l.Text) && !captionStart.IsMatch(l.Text) && l.Left<width*.72);
                if(description==null) continue;
                header.Text+=" "+description.Text;
                header.Right=description.Right;
                header.Box.Union(description.Box);
                lines.Remove(description);
            }
        }
        void DetectPageObjects(Page page,List<Line> lines,double width,double height,CancellationToken stop) {
            if(lines.Count==0 || lines.Count>4000) return;
            JoinTableLabels(lines,width);
            var tables=lines.Where(l=>tableStart.IsMatch(l.Text) && l.Box.Top>.018 && l.Box.Bottom<.952 &&
                !Regex.IsMatch(l.Text.Substring(tableStart.Match(l.Text).Length),@"(?i)^\s+(?:shows?|lists?|is|was|and|in|provides?|summarizes?|illustrates?)\b")).Take(12).ToArray();
            var pointers=lines.Where(l=>l.Figure==null && l.Box.Top>.15 && l.Text.Length<88 && nextPanel.IsMatch(l.Text)).Take(4).ToArray();
            List<Rect> strokes=null,painted=null;
            bool possibleTop=page.Number>1 && page.Paths.Count>=4 && page.Paths.Count<240 &&
                lines.Count(l=>l.Box.Top<.19 && l.Box.Top>.06 && l.Text.Length<80 && l.Box.Width<.45)>=4 &&
                lines.Any(l=>l.Box.Left>.32 && l.Box.Top<.29 && MeasureCell(l));
            if((tables.Length>0 || pointers.Length>0 || possibleTop) && page.Paths.Count>=2) {
                var shapes=new Artwork(page,0,stop).Paths;
                // Fine dot patterns can add tens of thousands of tiny
                // paths. Only horizontal rules and sizeable fills are
                // candidates here. Keep the scan and allocation bounded.
                if(shapes.Count>3500 && shapes.Count<50000) {
                    var large=shapes.Where(b=>b.Width>=.01 && (b.Height>.006 ||
                        b.Height<=.003 && b.Width>=.02)).Take(3501).ToList();
                    if(large.Count<=3500) shapes=large;
                }
                painted=shapes;
                if(shapes.Count<12000) strokes=ThinRules(shapes);
                HeaderSegments(shapes,strokes,lines,tables,page.Number,width,height);
                tables=tables.Where(l=>l.Figure==null && lines.Contains(l)).ToArray();
                var paint=shapes.Where(b=>b.Height>.006 && b.Width>.01).ToList();
                if(shapes.Count<10000) foreach(var marker in pointers)
                    if(lines.Contains(marker)) BottomCaption(shapes,marker,lines,width,height);
                if(pointers.Any(l=>l.Figure!=null) && tables.Length==0 && !lines.Any(l=>captionStart.IsMatch(l.Text))) return;
                var trailing=new HashSet<Line>();
                foreach(var title in tables) {
                    stop.ThrowIfCancellationRequested();
                    if(title.Figure!=null || !lines.Contains(title)) continue;
                    if(shapes.Count<10000 && BottomCaption(shapes,title,lines,width,height)) trailing.Add(title);
                    else if(!RuledBoxes(shapes,title,lines,width,height) && !SegmentedRows(page.Letters,shapes,title,lines,width,height) &&
                         !PaintedGrid(paint,title,lines,width,height) &&
                        !SparseGrid(page.Letters,shapes,title,lines,width,height) &&
                        !StripCaption(shapes,title,lines,width,height) &&
                        !PaintedHeader(shapes,strokes,title,lines,width,height) &&
                        !ColumnRules(shapes,title,lines,width,height) &&
                    (tables.Length!=1 || !BandedGrid(strokes,title,lines,width,height)))
                        SegmentedGrid(page,shapes,title,lines,width,height);
                }
                if(trailing.Count>0 || tables.Any(l=>l.Figure!=null)) {
                    tables=tables.Where(l=>l.Figure==null && !trailing.Contains(l) && lines.Contains(l)).ToArray();
                    if(tables.Length==0 && !lines.Any(l=>captionStart.IsMatch(l.Text))) return;
                }
            }
            var labels=lines.Where(l=>l.Box.Top>.12 && captionStart.IsMatch(l.Text)).Take(16).ToArray();
            // Untitled grids need repeated short entries in at least two
            // columns before paying the cost of rendering a page.
            bool grid=tables.Length==0 && labels.Length==0 && (page.Paths.Count>=4 || page.NumberOfImages>0) &&
                lines.Where(l=>l.Box.Width<.32 && l.Text.Length<48)
                    .GroupBy(l=>Math.Round(l.Box.Top+l.Box.Height*.5,3))
                    .Count(g=>g.Count()>=2 && g.Max(l=>l.Box.Left)-g.Min(l=>l.Box.Left)>.075)>=3;
            if(!grid && tables.Length==0 && (labels.Length==0 || page.NumberOfImages==0)) return;
            try {
                bool background=labels.Length>0 && page.GetImages().Take(20).Any(image=>
                    Math.Abs(image.BoundingBox.Width)>width*.88 && Math.Abs(image.BoundingBox.Height)>height*.88);
                if(!grid && !background && tables.Length==0) return;
                var ink=new PageInk(Render(page.Number-1,stop),stop);
                if(grid) DetectUntitledGrids(ink,lines,width,height,stop);
                foreach(var line in tables) {
                    stop.ThrowIfCancellationRequested();
                    if(lines.Contains(line)) {
                        if(tables.Length>1 && BandedGrid(strokes,line,lines,width,height)) continue;
                    CompareMeasurements(ink,page.Letters,strokes,line,lines,width,height);
                        if(line.Figure==null && strokes!=null && lines.Contains(line))
                            MeasuredRows(painted,strokes,line,lines,width,height);
                    }
                }
                if(background) foreach(var label in labels) {
                    stop.ThrowIfCancellationRequested();
                    if(lines.Contains(label) && label.Figure==null) DetectScannedArt(ink,label,lines,width,height);
                }
            } catch(OperationCanceledException) {throw;}
            catch(Exception) {
                // Unsupported scans and render failures retain the text layer.
                stop.ThrowIfCancellationRequested();
            }
        }
        // Work in upright coordinates only when a substantial vertical text
        // layer contains a table. The original PDF, page view and hit targets
        // stay in the PDF's coordinate system.
        List<Passage> SidewaysTable(Page page,List<Letter> glyphs,CancellationToken token,List<PdfRun> layer) {
            double w=page.Height,h=page.Width;
            int up=glyphs.Count(g=>g.EndBaseLine.Y-g.StartBaseLine.Y>.1);
            bool cw=up>glyphs.Count*.22;
            if(!cw && glyphs.Count(g=>g.StartBaseLine.Y-g.EndBaseLine.Y>.1)<glyphs.Count*.22) return null;
            Func<PdfPoint,PdfPoint> turn=p=>cw?new PdfPoint(p.Y,h-p.X):new PdfPoint(w-p.Y,p.X);
            Func<PdfRectangle,PdfRectangle> bounds=box=>{
                var pts=new[]{turn(box.TopLeft),turn(box.TopRight),turn(box.BottomLeft),turn(box.BottomRight)};
                return new PdfRectangle(pts.Min(p=>p.X),pts.Min(p=>p.Y),pts.Max(p=>p.X),pts.Max(p=>p.Y));
            };
            Func<Rect,Rect> original=b=>cw?new Rect(b.Y,1-b.Right,b.Height,b.Width):new Rect(1-b.Bottom,b.X,b.Height,b.Width);
            var letters=new List<Letter>();
            foreach(var g in glyphs) {
                var a=turn(g.StartBaseLine);var b=turn(g.EndBaseLine);
                if(Math.Abs(b.Y-a.Y)>.4 || b.X<a.X || g.FontDetails==null) continue;
                var r=bounds(g.BoundingBox);
                letters.Add(new Letter(g.Value,r,r,a,b,g.Width,g.FontSize,g.FontDetails,
                    g.RenderingMode,g.StrokeColor,g.FillColor,g.PointSize,g.TextSequence));
            }
            var lines=BuildLines(letters,w,h,token,layer!=null);
            var title=lines.FirstOrDefault(l=>l.Box.Top<.7 && tableStart.IsMatch(l.Text));
            if(title==null || lines.Count<8) return null;
            var all=lines.ToList();
            JoinTableLabels(lines,w);
            int rotate=cw?90:270;
            var paths=new Artwork(page,0,token).Paths;
            var upright=paths.Count>=12000?null:paths.Select(b=>cw?
                new Rect(1-b.Bottom,b.X,b.Height,b.Width):
                new Rect(b.Y,1-b.Right,b.Height,b.Width)).ToList();
            if(upright==null || !RuledBoxes(upright,title,lines,w,h)) {
                PageInk ink=new PageInk(Render(page.Number-1,token),token,rotate);
                if(upright!=null) CompareMeasurements(ink,letters,ThinRules(upright),title,lines,w,h);
                else DetectTable(ink,title,lines,w,h);
            }
            if(title.Figure==null) return null;
            if(layer!=null) foreach(var l in all) {
                var run=l.Run;
                foreach(Match m in Regex.Matches(run.Text,@"\S+")) {
                    var box=new Rect(new Point(run.Edges[m.Index],run.Box.Top),
                        new Point(run.Edges[m.Index+m.Length],run.Box.Bottom));
                    layer.Add(new PdfRun{Text=m.Value,Box=original(box)});
                }
            }
            title.Figure.Rotate=rotate;
            title.Figure.Crop=original(title.Figure.Crop);
            var rows=new List<Passage>();
            AddColumn(rows,lines,false,w);
            foreach(var row in rows) row.Bounds=original(row.Bounds);
            return rows;
        }
        static void DetectScannedArt(PageInk ink,Line first,List<Line> lines,double w,double h) {
            var m=captionStart.Match(first.Text);
            bool stand=first.Text.Substring(m.Length).Trim(' ','.',':','：').Length==0;
            if(!stand && !Regex.IsMatch(first.Text.Substring(m.Length),@"^\s*[.:：|｜]")) return;
            bool right=first.Box.Left>=.49 && first.Box.Width>.15;
            bool left=first.Box.Right<.50 && first.Box.Left<.32 &&
                lines.Count(l=>l.Box.Left>.49 && l.Box.Top<first.Box.Top && l.Box.Bottom>first.Box.Top-.18 && Prose(l))>=2;
            double x1=right?.50:.025,x2=left?.50:.975;
            var above=lines.Where(l=>l!=first && l.Box.Right>x1 && l.Box.Left<x2 &&
                l.Box.Bottom<=first.Box.Top && (l.Figure!=null || Prose(l) || l.Text.Length>16));
            double top=Math.Max(.062,above.Select(l=>l.Box.Bottom+.004).DefaultIfEmpty(0).Max());
            double end=first.Box.Top-.003;
            if(end-top<.065) return;
            var box=ink.Diagram(new Rect(x1,top,x2-x1,end-top));
            if(box.IsEmpty || lines.Any(l=>l!=first && Artwork.Inside(box,l.Box) && (l.Figure!=null || Prose(l)))) return;
            var text=new StringBuilder(first.Text);
            var cap=first.Box;
            var block=new List<Line>();
            var prior=first;
            foreach(var l in lines.Where(l=>l!=first && l.Box.Top>=first.Box.Bottom-.001 &&
                l.Box.Left>=x1-.002 && l.Box.Left<x2).OrderBy(l=>l.Y).ThenBy(l=>l.Left)) {
                if(l.Figure!=null || Math.Abs(l.Box.Left-first.Box.Left)>.023 || l.Box.Right>x2+.014 ||
                    l.Box.Top-prior.Box.Bottom>Math.Max(.009,prior.Box.Height*.93) ||
                    l.Size>prior.Size*(prior==first && stand?1.7:1.22) ||
                    captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text)) break;
                if(l.Box.Width<.10 && l.Text.Length<15) break;
                cap.Union(l.Box); block.Add(l); AppendLine(text,l.Text);prior=l;
                if(block.Count>=50) break;
            }
            if(stand && block.Count==0) return;
            lines.RemoveAll(l=>l!=first && (block.Contains(l) || Artwork.Inside(box,l.Box)));
            first.Text=text.ToString(); first.Box=cap; first.Left=cap.Left*w;first.Right=cap.Right*w;
            first.Figure=EmbeddedArt(m.Groups["label"].Value,box,w,h);
        }
        static List<int> Bands(IEnumerable<int> points,int gap) {
            var result=new List<int>();
            int start=-1000,end=-1000;
            foreach(int x in points.OrderBy(v=>v)) {
                if(x-end>gap) {
                    if(start>=0) result.Add((start+end)/2);
                    start=x;
                }
                end=x;
            }
            if(start>=0) result.Add((start+end)/2);
            return result;
        }
        static void DetectUntitledGrids(PageInk ink,List<Line> lines,double w,double h,CancellationToken stop) {
            // Without a caption, accept closed grids only. Never convert
            // whitespace, a page frame or a chart axis by itself into a table.
            foreach(var group in ink.Rules.Where(b=>b.Width>ink.W*.24 && b.Y>ink.H*.025 && b.Y<ink.H*.94)
                .GroupBy(b=>Tuple.Create(b.Left/8,b.Right/8)).Where(g=>g.Count()>=4).Take(16)) {
                stop.ThrowIfCancellationRequested();
                var bar=group.First();
                int t=bar.Y,bottom=group.Last().Y;
                if(Bands(group.Select(b=>b.Y),3).Count<4 || bottom-t<ink.H*.05 ||
                    !ink.Divider(bar.Left,t,bottom) || !ink.Divider(bar.Right-1,t,bottom)) continue;
                var title=new Line{Box=ink.Region(bar.Left,t-1,bar.Right,t),Y=h*t/ink.H,Text=""};
                DetectTable(ink,title,lines,w,h,true);
                if(title.Figure==null) continue;
                int index=lines.FindIndex(l=>l.Y>title.Y);
                lines.Insert(index<0?lines.Count:index,title);
            }
        }
        // Derive columns from repeated row starts under a multi-column header.
        // Long prose within a cell wraps independently of every other column.
        static bool ReadFlowingCells(PageInk ink,List<Line> body,List<int> borders,Rect area,Line title,
                                     out PdfTable table) {
            table=null;
            if(body.Count<7 || borders.Count<3) return false;
            int headerEnd=borders[1];
            if(borders.Count>3 && borders[2]-headerEnd<ink.H*.16) return false;
            var first=body.OrderBy(l=>l.Y).First();
            var starts=body.Where(l=>Math.Abs(l.Y-first.Y)<first.Size*.45).OrderBy(l=>l.Left).ToArray();
            if(starts.Length<3 || starts.Length>16 || starts.Last().Box.Left<area.Left+.57*area.Width) return false;
            var cols=starts.Select(l=>l.Box.Left).ToArray();
            var data=body.Where(l=>ink.Y(l.Box.Top+l.Box.Height*.5)>headerEnd).ToList();
            if(data.Count<3) return false;
            double step=cols.Zip(cols.Skip(1),(a,b)=>b-a).Min();
            if(step<.017) return false;
            double tol=Math.Min(step*.42,.014);
            Func<Line,int> column=l=>Math.Max(0,Array.FindLastIndex(cols,x=>x<=l.Box.Left+tol));
            // Require independent alignments in the body, not a text line
            // containing several long spaces or a multi-line running header.
            var anchors=new List<Line>();
            foreach(var l in data.Where(l=>column(l)==0).OrderBy(l=>l.Y)) {
                if(anchors.Count>0 && l.Y-anchors.Last().Y<l.Size*.8) continue;
                var peers=data.Where(a=>Math.Abs(a.Y-l.Y)<l.Size*.65).ToList();
                if(anchors.Count>0 && l.Y-anchors.Last().Y<l.Size*1.8 && !peers.Any(a=>column(a)==1)) continue;
                if(peers.Select(column).Distinct().Count()>=3) anchors.Add(l);
            }
            if(anchors.Count==0 || anchors.Count>85 || (anchors.Count==1 && !IsContinuation(title.Text))) return false;
            var groups=new List<Line>();
            foreach(var l in data.Where(l=>column(l)==0 && !anchors.Contains(l))) {
                if((l.Bold || l.Box.Right>cols[1]+.003) && !anchors.Any(a=>Math.Abs(a.Y-l.Y)<l.Size*1.5) &&
                    !data.Any(a=>a!=l && Math.Abs(a.Y-l.Y)<l.Size*.65)) groups.Add(l);
            }
            anchors.AddRange(groups);
            anchors=anchors.OrderBy(l=>l.Y).ToList();
            // Preserve the orphaned first lines on a continuation page
            // rather than silently folding them into the next record.
            if(IsContinuation(title.Text) && anchors.Count>0 && data[0].Y<anchors[0].Y-data[0].Size*.83 &&
                column(data[0])>0) anchors.Insert(0,data[0]);
            if(anchors.Count>85 || (anchors.Count+1)*starts.Length>480) return false;
            var widths=cols.Skip(1).Concat(new[]{area.Right}).Select((x,i)=>x-(i>0?cols[i]:area.Left)).ToArray();
            if(widths.Any(v=>v<=.005)) return false;
            var grid=new PdfTable{Title=title.Text,Widths=widths.Select(v=>v/area.Width).ToArray(),Rows=anchors.Count+1};
            var slots=new Dictionary<int,PdfTable.Cell>();
            for(int y=0;y<grid.Rows;y++) {
                bool span=y>0 && groups.Contains(anchors[y-1]);
                for(int x=0;x<(span?1:cols.Length);x++) {
                    var c=new PdfTable.Cell{Row=y,Column=x,Across=span?cols.Length:1,Text=""};
                    grid.Cells.Add(c);slots[y*cols.Length+x]=c;
                }
            }
            var values=new Dictionary<PdfTable.Cell,StringBuilder>();
            foreach(var l in body.OrderBy(v=>v.Y).ThenBy(v=>v.Left)) {
                int row=ink.Y(l.Box.Top+l.Box.Height*.5)<=headerEnd?0:
                    Math.Max(1,anchors.FindLastIndex(a=>a.Y<=l.Y+l.Size*.58)+1);
                int col=row>0 && groups.Contains(anchors[row-1])?0:column(l);
                var c=slots[row*cols.Length+col];
                StringBuilder content;
                if(!values.TryGetValue(c,out content)) values[c]=content=new StringBuilder();
                AppendLine(content,l.Text);
            }
            foreach(var pair in values) pair.Key.Text=pair.Value.ToString();
            table=grid;return true;
        }
        // Some tables have a single vertical stroke before the totals,
        // or a spanning group heading covering several numeric columns.
        // Infer missing separators only from repeated, non-overlapping
        // data rows, preserving any physical dividers already found.
        static List<int> RepeatedColumns(PageInk ink,List<Line> body,List<int> borders,List<int> existing) {
            if(borders.Count<4) return existing;
            var starts=body.GroupBy(l=>borders.FindLastIndex(y=>y<=ink.Y(l.Box.Top+l.Box.Height*.5)))
                .Where(g=>g.Key>=1 && g.Key<borders.Count-1)
                .Select(g=>g.Where(l=>Math.Abs(l.Y-g.First().Y)<g.First().Size*.55).OrderBy(l=>l.Left).ToArray())
                .Where(row=>row.Length>=4 && row.Length<=16 && row.Length>existing.Count+1);
            foreach(var sample in starts.GroupBy(row=>row.Length).Where(g=>g.Count()>=2).OrderByDescending(g=>g.Count())) {
                var inferred=new List<int>();
                for(int i=1;i<sample.Key;i++) {
                    int lo=sample.Max(row=>ink.X(row[i-1].Box.Right));
                    int hi=sample.Min(row=>ink.X(row[i].Box.Left));
                    if(hi-lo<ink.W*.002) break;
                    int boundary=existing.FirstOrDefault(x=>x>=lo-2 && x<=hi+2);
                    inferred.Add(boundary==0?(lo+hi)/2:boundary);
                }
                if(inferred.Count==sample.Key-1 && existing.All(inferred.Contains)) return inferred;
            }
            return existing;
        }
        static bool IsContinuation(string value) {
            return Regex.IsMatch(value,@"(?i)^\s*(?:table|tab\.|表)\s*[A-Z]?\.?\d+\s*[.:：|（）()\s–—-]*\s*(?:cont(?:inued|['’]d)?\b|续)");
        }
        static void DetectTable(PageInk ink,Line title,List<Line> lines,double width,double height,bool untitled=false) {
            int start=ink.Y(title.Box.Bottom),end=ink.Y(title.Box.Top);
            var nearby=ink.Rules.Where(b=>b.Width>.24*ink.W && (Math.Abs(b.Left-ink.X(title.Box.Left))<.065*ink.W ||
                (title.Box.Left<.28 && b.Width>.36*ink.W && Math.Abs((b.Left+b.Right)*.5-ink.W*.5)<.035*ink.W))).ToList();
            // A caption may follow the grid. Only walk back from a nearby
            // bottom border when several rules share the same endpoints.
            var bar=nearby.Where(b=>b.Y>=start && b.Y<=start+.08*ink.H).OrderBy(b=>b.Y).ThenByDescending(b=>b.Width).FirstOrDefault();
            var above=nearby.Where(b=>b.Y<=end && b.Y>=end-.027*ink.H).OrderByDescending(b=>b.Y).FirstOrDefault();
            bool below=above.Width>0 && (bar.Width==0 || end-above.Y<ink.H*.019 && end-above.Y<bar.Y-start);
            // A solitary rule above a top-of-page caption is often the
            // running header. It is not a lower table border without a grid.
            if(below && !nearby.Any(b=>b.Y<above.Y-ink.H*.028 && b.Y>above.Y-ink.H*.32 &&
                Math.Abs(b.Left-above.Left)<10 && Math.Abs(b.Right-above.Right)<10)) below=false;
            if(!below && bar.Width==0 && title.Text.Length>44) {
                // A descriptive table legend can wrap across many lines.
                var last=title;
                foreach(var l in lines.Where(l=>l.Y>title.Y && Math.Abs(l.Box.Left-title.Box.Left)<.003 &&
                        Math.Abs(l.Size-title.Size)<title.Size*.1).OrderBy(l=>l.Y).Take(14)) {
                    if(l.Y-last.Y>title.Size*1.72 || l.Box.Top-title.Box.Bottom>.21 ||
                        l.Figure!=null || tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text)) break;
                    last=l;
                }
                if(last!=title) {
                    int after=ink.Y(last.Box.Bottom);
                    bar=nearby.Where(b=>b.Y>=after-1 && b.Y<after+ink.H*.02).OrderBy(b=>b.Y).ThenByDescending(b=>b.Width).FirstOrDefault();
                }
            }
            if(below) bar=above;
            if(bar.Width==0 || bar.Right>ink.W) return;
            int x0=bar.Left,x1=bar.Right,t=bar.Y;
            int cut=below?end+1:ink.Y(lines.Where(l=>l!=title && l.Box.Top>title.Box.Bottom+.035 &&
                l.Box.Left>=title.Box.Left-.015 && l.Box.Left<(double)x1/ink.W &&
                (l.Figure!=null || tableStart.IsMatch(l.Text) || captionStart.IsMatch(l.Text)))
                .Select(l=>l.Box.Top).DefaultIfEmpty(.95).Min());
            if(below) {
                foreach(var b in nearby.Where(b=>b.Y<bar.Y && Math.Abs(b.Left-x0)<10 && Math.Abs(b.Right-x1)<10).OrderByDescending(b=>b.Y)) {
                    if(b.Y<ink.H*.025 || t-b.Y>ink.H*.22) break;
                    if(t-b.Y>ink.H*.14 && !ink.Rules.Any(p=>p.Y>b.Y+4 && p.Y<t-4 &&
                        Math.Abs(p.Right-x1)<10 && p.Left>x0+12 && p.Width>bar.Width*.4)) break;
                    t=b.Y;
                }
            }
            var rules=ink.Rules.Where(b=>b.Y>=t && b.Y<cut && b.Left>=x0-10 && b.Right<=x1+10 &&
                b.Width>bar.Width*.145).ToList();
            var full=rules.Where(b=>Math.Abs(b.Left-x0)<10 && Math.Abs(b.Right-x1)<10).Select(b=>b.Y).ToList();
            int bands=Bands(full,3).Count;
            if(bands<2) return;
            int bottom=full.Max();
            int continuation=lines.Where(l=>l.Box.Top>.5 && ink.Y(l.Box.Top)>t &&
                Regex.IsMatch(l.Text,@"(?i)^\(?continued\)?\.?$")).Select(l=>ink.Y(l.Box.Top)).DefaultIfEmpty(ink.H).Min();
            // Notes below the last grid rule can be followed by a footer
            // with exactly the same width as the table.
            int note=lines.Where(l=>Math.Abs(ink.X(l.Box.Left)-x0)<ink.W*.023 &&
                ink.Y(l.Box.Top)>t && ink.Y(l.Box.Top)<bottom &&
                Regex.IsMatch(l.Text,@"(?i)^\s*(?:notes?|sources?)\s*[:：]"))
                .Select(l=>ink.Y(l.Box.Top)).DefaultIfEmpty(ink.H).Min();
            if(note<bottom && Bands(full.Where(y=>y<note),3).Count>=3) continuation=Math.Min(continuation,note);
            if(continuation<bottom && full.Count(y=>y<continuation)>=2) {
                full.RemoveAll(y=>y>=continuation);bottom=full.Max();
                rules.RemoveAll(r=>r.Y>bottom);bands=Bands(full,3).Count;
            }
            // A page-wide footer stroke is not an extra row. Do not
            // swallow notes, the article DOI, or normal prose under the grid.
            if(!below && bottom>ink.H*.922 && bands>=4) {
                int next=full.Where(y=>y<bottom-.018*ink.H).DefaultIfEmpty(bottom).Max();
                if(next<bottom && (bottom-next>.076*ink.H ||
                    !lines.Any(l=>l.Box.Top>(double)next/ink.H && l.Box.Bottom<(double)bottom/ink.H &&
                        l.Box.Left>(double)x0/ink.W+.06 && l.Box.Right<(double)x1/ink.W))) {
                    bottom=next;
                    full.RemoveAll(y=>y>bottom);
                    rules.RemoveAll(b=>b.Y>bottom);
                    bands=Bands(full,3).Count;
                }
            }
            if(!below && bands>=4 && bottom>ink.H*.58) {
                // A full-width note block under a grid is normal reading text.
                // Require an uninterrupted sequence of multiple wide lines,
                // and a genuine closing stroke above those lines.
                int previous=full.Where(y=>y<bottom-.028*ink.H).DefaultIfEmpty(bottom).Max();
                var prose=lines.Where(l=>ink.Y(l.Box.Top)>previous && ink.Y(l.Box.Bottom)<bottom &&
                    ink.X(l.Box.Left)>=x0-5 && ink.X(l.Box.Right)<=x1+5).ToArray();
                if(previous>t && bottom-previous>.055*ink.H && prose.Count(l=>ink.X(l.Box.Width)>.72*bar.Width)>=2 &&
                    prose.All(l=>ink.X(l.Box.Left)<x0+bar.Width*.12)) {
                    bottom=previous;full.RemoveAll(y=>y>bottom);
                    rules.RemoveAll(b=>b.Y>bottom);bands=Bands(full,3).Count;
                }
            }
            if(bottom-t<ink.H*.041) return;
            // In two-rule designs the first rule is under the column headings.
            if(bands==2 && !below || below && bands>=3) {
                var headers=lines.Where(l=>l!=title && (below || ink.Y(l.Box.Top)>=start) && ink.Y(l.Box.Bottom)<=t+2 &&
                    ink.Y(l.Box.Bottom)>t-ink.H*.019 && ink.X(l.Box.Left)>=x0-5 && ink.X(l.Box.Right)<=x1+5).ToList();
                if(headers.Count>=3 && (!below || headers.Max(l=>l.Box.Top)-headers.Min(l=>l.Box.Top)<.007))
                    t=ink.Y(headers.Min(l=>l.Box.Top)-.004);
            }
            var caption=new List<Line>{title};
            foreach(var l in lines.Where(l=>l!=title && l.Box.Top>title.Box.Bottom-.002 &&
                l.Box.Left>=title.Box.Left-.012 && l.Box.Left<title.Box.Left+.02 &&
                (below?l.Box.Top<title.Box.Bottom+.09:ink.Y(l.Box.Bottom)<=t+1)).OrderBy(l=>l.Y)) {
                if(l.Box.Top-caption.Last().Box.Bottom>Math.Max(.008,title.Box.Height*.8) ||
                    l.Size>title.Size*1.14 || l.Size<title.Size*.8 || l.Figure!=null ||
                    l.Box.Right>Math.Max(title.Box.Right,(double)x1/ink.W)+.033 ||
                    captionStart.IsMatch(l.Text) || tableStart.IsMatch(l.Text)) break;
                caption.Add(l);
            }
            if(!below && t-ink.Y(caption.Last().Box.Bottom)>ink.H*.035) return;
            int head=t;
            while(head<bottom && ink.Horizontal(head+2,x0,x1)) head++;
            if(head-t>ink.H*.12 || bottom-head<ink.H*.025) return;
            // Keep a labelled table only when the body has independent vertical
            // dividers, or repeated aligned text cells between the horizontal rules.
            var inside=Bands(Enumerable.Range(x0+8,x1-x0-16).Where(x=>ink.VerticalRule(x,head+3,bottom)),5);
            var area=ink.Region(x0,t,x1,bottom);
            var body=lines.Where(l=>l!=title && Artwork.Inside(area,l.Box)).OrderBy(l=>l.Y).ThenBy(l=>l.Left).ToList();
            if(body.Count<4 || body.Count>1500 || body.Any(l=>l.Figure!=null || l.Box.Left<area.Left-.012 ||
                l.Box.Right>area.Right+.012 || captionStart.IsMatch(l.Text))) return;
            // A source note between the data and the closing border can
            // bridge two columns. Keep it in the reading stream, not a cell.
            var credit=body.FirstOrDefault(l=>l.Box.Left<=area.Left+.02 && l.Box.Top>area.Top+area.Height*.53 &&
                Regex.IsMatch(l.Text,@"^(?:[\p{Ll}*†‡]\s*)?(?i:source|sources)\s*[:：]"));
            if(credit!=null && credit==body.Last() && body.Count>=5 &&
                body.Take(body.Count-1).All(l=>l.Box.Bottom<=credit.Box.Top+.001)) body.Remove(credit);
            var measured=RepeatedColumns(ink,body,Bands(full,3),inside);
            bool expanded=measured.Count>inside.Count;
            bool ruled=inside.Count>0 && !expanded;
            if(expanded) inside=measured;
            PdfTable flowing;
            if(!expanded && !ruled && !below && !untitled && ReadFlowingCells(ink,body,Bands(full,3),area,title,out flowing)) {
                CompleteTable(flowing,caption,body,area,title,lines,width,height,false);
                return;
            }
            if(untitled && (!ruled || bands<4)) return;
            if(!expanded && !ruled && bands>=2) {
                // Whitespace has to persist through the body of the table.
                // Allow a spanning header, but require data in every column.
                var data=body.Where(l=>ink.Y(l.Box.Top)>=(bands==2?bar.Y:Bands(full,3)[1])-2).ToList();
                int prev=x0;
                foreach(var l in data.OrderBy(l=>l.Box.Left)) {
                    int next=ink.X(l.Box.Left);
                    if(prev>x0 && next-prev>ink.W*.009) inside.Add((prev+next)/2);
                    prev=Math.Max(prev,ink.X(l.Box.Right));
                }
                if(inside.Count<1 || inside.Count>15) return;
                if(data.GroupBy(l=>inside.Count(x=>x<ink.X(l.Box.Left))).Any(group=>group.Count()<2)) return;
            }
            if(inside.Count==0 || inside.Count>15) return;
            var cols=new List<int>{x0};cols.AddRange(inside);cols.Add(x1);
            if(cols.Skip(1).Where((x,i)=>x-cols[i]<ink.W*.011).Any()) return;
            var rows=new List<int>{t};
            var stripes=new List<Tuple<int,int>>();
            // A pale full-width band can be a section heading within a table.
            // Split it from the darker column headings above it.
            int stripeStart=-1;
            for(int y=t;y<bottom;y++) {
                int mid=0,total=0;
                for(int x=x0+2;x<x1-2;x+=5) {
                    byte value=ink.Gray[y*ink.W+x]; total++;
                    if(value>=166 && value<239) mid++;
                }
                if(mid>total*.72) { if(stripeStart<0) stripeStart=y; }
                else if(stripeStart>=0) {
                    if(y-stripeStart>ink.H*.011 && y-stripeStart<ink.H*.055 &&
                        body.Count(l=>ink.Y(l.Box.Top)>=stripeStart && ink.Y(l.Box.Bottom)<=y)==1)
                        stripes.Add(Tuple.Create(stripeStart,y));
                    stripeStart=-1;
                }
            }
            var groupedHead=new List<PdfTable.Cell>();
            var inferredRules=new HashSet<int>();
            bool shaded=head-t>ink.H*.009;
            if(shaded) {
                // A dark stroke inside a lighter title band may separate two
                // levels of column headings. Only count isolated strokes.
                var dark=Bands(Enumerable.Range(t+4,head-t-4).Where(y=>ink.Horizontal(y,x0,x1,128)),3);
                foreach(int y in dark) if(y-t>ink.H*.009 && head-y>ink.H*.009 &&
                    !ink.Horizontal(y-6,x0,x1,128) && !ink.Horizontal(y+6,x0,x1,128)) rows.Add(y);
                var headLines=body.Where(l=>l.Box.Bottom<=(double)head/ink.H+.002).ToList();
                if(headLines.Count>1) {
                    var first=headLines[0];
                    var rest=headLines.FirstOrDefault(l=>l.Box.Top>first.Box.Bottom+.003);
                    if(rest!=null && headLines.Count(l=>l.Box.Top<first.Box.Bottom)==1 &&
                        rest.Box.Top-first.Box.Bottom>.006)
                    {
                        int boundary=ink.Y((first.Box.Bottom+rest.Box.Top)/2);
                        if(rows.All(y=>Math.Abs(y-boundary)>ink.H*.007)) rows.Add(boundary);
                    }
                }
                // Light rules on a shaded background can disappear during
                // rendering. Accept a centred parent over a row of subheads
                // only if the subheads fill the remaining adjacent columns.
                if(ruled && rows.Count==1 && headLines.Count>=5) {
                    var first=headLines[0];
                    var upper=headLines.Where(l=>Math.Abs(first.Y-l.Y)<first.Size*.55).OrderBy(l=>l.Left).ToList();
                    var lower=headLines.Except(upper).ToList();
                    if(upper.Count>=2 && lower.Count>=3 && lower.Min(l=>l.Box.Top)>upper.Max(l=>l.Box.Bottom)+.005) {
                        Func<Line,int> slot=l=>cols.FindLastIndex(v=>v<=ink.X(l.Box.Left+l.Box.Width*.5));
                        int from=lower.Min(slot),endColumn=cols.Count-1;
                        var parent=upper.Last();
                        if(from>0 && from<=endColumn-3 && lower.Select(slot).Distinct().Count()==endColumn-from &&
                            Math.Abs(ink.X(parent.Box.Left+parent.Box.Width*.5)-(cols[from]+x1)/2)<ink.W*.025 &&
                            slot(upper[0])==0 && upper.Take(upper.Count-1).All(l=>slot(l)<from) &&
                            upper.Select(slot).Distinct().Count()==upper.Count) {
                            for(int j=0;j<upper.Count-1;j++) {
                                int left=slot(upper[j]),right=j==upper.Count-2?from:slot(upper[j+1]);
                                groupedHead.Add(new PdfTable.Cell{Column=left,Across=right-left,Down=2,Text=""});
                            }
                            groupedHead.Add(new PdfTable.Cell{Column=from,Across=endColumn-from,Text=""});
                            rows.Add(ink.Y((lower.Min(l=>l.Box.Top)+upper.Max(l=>l.Box.Bottom))/2));
                        }
                    }
                }
                rows.Add(head);rows.Sort();
            }
            var runs=Bands(rules.Where(b=>b.Y>head+5 && b.Y<bottom-5).Select(b=>b.Y),3);
            foreach(var y in runs) if(y-rows.Last()>ink.H*.008 && bottom-y>ink.H*.008) rows.Add(y);
            rows.Add(bottom);
            foreach(var band in stripes) {
                rows.RemoveAll(v=>v>band.Item1+3 && v<band.Item2-3 && v!=t && v!=bottom);
                foreach(int y in new[]{band.Item1,band.Item2})
                    if(rows.All(v=>Math.Abs(v-y)>ink.H*.007)) rows.Add(y);
            }
            rows.Sort();
            if(rows.Count<3 || rows.Count>90) return;
            // When one printed horizontal rule is missing, two otherwise
            // independent records can share a tall band. Require a whitespace
            // gap across the full grid and simultaneous restarts in the first
            // four columns, not just a wrapped paragraph in one cell.
            if(ruled && cols.Count>=5 && rows.Count>=5) {
                for(int r=1;r<rows.Count-1;r++) {
                    var band=body.Where(l=>ink.Y(l.Box.Top)>=rows[r]-1 && ink.Y(l.Box.Bottom)<=rows[r+1]+2).ToList();
                    if(band.Count<8) continue;
                    var anchors=band.Where(l=>ink.X(l.Box.Left)<cols[1] && !String.IsNullOrWhiteSpace(l.Text)).ToList();
                    foreach(var a in anchors.Skip(1)) {
                        var peers=band.Where(l=>Math.Abs(l.Y-a.Y)<a.Size*.48).ToList();
                        if(!Enumerable.Range(0,4).All(c=>peers.Any(l=>ink.X(l.Box.Left)>=cols[c] && ink.X(l.Box.Left)<cols[c+1]))) continue;
                        double top=peers.Min(l=>l.Box.Top);
                        double prev=band.Where(l=>l.Y<a.Y-a.Size*.48).Select(l=>l.Box.Bottom).DefaultIfEmpty(top).Max();
                        if(top-prev<Math.Max(.006,a.Box.Height*.78) || top-anchors[0].Box.Top<.023) continue;
                        int boundary=ink.Y((prev+top)/2);
                        if(rows.All(y=>Math.Abs(y-boundary)>ink.H*.013)) inferredRules.Add(boundary);
                    }
                }
                rows.AddRange(inferredRules);rows.Sort();
            }
            // In sparse scientific tables a rule can separate whole
            // groups rather than individual measurements. Split a tall
            // band only when every occupied baseline has a distinct label
            // and independently aligned values. Never split wrapped cells.
            if(!ruled && rows.Count>=4 && cols.Count>=5 && cols.Count<=15) {
                var cuts=new List<int>();
                for(int i=1;i<rows.Count-1;i++) {
                    if(rows[i+1]-rows[i]<ink.H*.034) continue;
                    var strip=body.Where(l=>ink.Y(l.Box.Top+l.Box.Height*.5)>=rows[i] &&
                        ink.Y(l.Box.Top+l.Box.Height*.5)<rows[i+1]).ToList();
                    if(strip.Count<7 || strip.Count>650) continue;
                    var matrix=new List<List<Line>>();
                    foreach(var item in strip.OrderBy(l=>l.Y)) {
                        if(matrix.Count==0 || item.Y-matrix.Last()[0].Y>item.Size*.42)
                            matrix.Add(new List<Line>());
                        matrix.Last().Add(item);
                    }
                    Func<Line,int> column=l=>cols.FindLastIndex(v=>v<=ink.X(l.Box.Left+l.Box.Width*.5));
                    if(matrix.Count<2 || matrix.Any(b=>b.Count<3 || Amounts(b)<2 ||
                        (!b.Any(l=>column(l)==0) && b.Count<cols.Count-2) ||
                        b.Select(column).Distinct().Count()!=b.Count) ||
                        matrix.Count(b=>b.Count>=cols.Count-2)*2<matrix.Count) continue;
                    var sectionCuts=new List<int>();
                    for(int j=1;j<matrix.Count;j++) {
                        double top=matrix[j].Min(l=>l.Box.Top);
                        double bandFloor=matrix[j-1].Max(l=>l.Box.Bottom);
                        if(top<bandFloor+.0004 || matrix[j][0].Y-matrix[j-1][0].Y<matrix[j][0].Size*.94) break;
                        sectionCuts.Add(ink.Y((top+bandFloor)*.5));
                    }
                    if(sectionCuts.Count==matrix.Count-1) cuts.AddRange(sectionCuts);
                }
                if(rows.Count+cuts.Count<=90 && (rows.Count+cuts.Count-1)*(cols.Count-1)<=480) {
                    rows.AddRange(cuts);rows.Sort();
                }
            }
            if(!ruled && rows.Count==3) {
                // Measure shared baselines instead of assuming every wrapped
                // line in the first column starts a new row.
                var data=body.Where(l=>ink.Y(l.Box.Top)>=rows[1]-2).ToList();
                var anchors=Bands(data.Select(l=>ink.Y(l.Box.Top+l.Box.Height*.5)),(int)(ink.H*.004));
                var keys=data.Where(l=>ink.X(l.Box.Left)<cols[1]).ToList();
                bool numbered=keys.Count>=4 && keys.All(l=>Regex.IsMatch(l.Text,@"^\d{1,5}[.)]?$"));
                int last=-1;
                foreach(int y in anchors) {
                    var aligned=data.Where(l=>Math.Abs(ink.Y(l.Box.Top+l.Box.Height*.5)-y)<ink.H*.005).ToList();
                    if(numbered && !aligned.Any(l=>ink.X(l.Box.Left)<cols[1])) continue;
                    if(aligned.Count<2 && !aligned.Any(l=>ink.X(l.Box.Left)<cols[1] && l.Bold)) continue;
                    if(last>=0 && y-last>ink.H*.008) {
                        int previous=numbered?anchors.Last(z=>z<y):last;
                        rows.Add((previous+y)/2);
                    }
                    last=y;
                }
                rows.Sort();
            }
            if(rows.Count>90 || (rows.Count-1)*(cols.Count-1)>480) return;
            if(ruled && shaded && groupedHead.Count==0) {
                head=SectionBands(ink,t,head,cols,rows,body,stripes);
                HeaderRules(ink,t,head,cols,rows,body);
                if(rows[1]==head) {
                    int split=PanelHeaders(ink,t,head,cols,body,groupedHead);
                    if(split!=0) rows.Insert(1,split);
                }
            }
            var table=new PdfTable{Rows=rows.Count-1,HeaderDepth=shaded?rows.IndexOf(head):0,
                Widths=cols.Skip(1).Select((x,i)=>(double)(x-cols[i])/(x1-x0)).ToArray()};
            var slots=new PdfTable.Cell[table.Rows,table.Widths.Length];
            foreach(var label in groupedHead) {
                table.Cells.Add(label);
                for(int y=0;y<label.Down;y++) for(int x=label.Column;x<label.Column+label.Across;x++) slots[y,x]=label;
            }
            // A short underline just below a group heading, followed by a
            // full-width rule, marks a second header tier. Never merge data.
            if(expanded && rows.Count>=5 && rows[2]-rows[0]<ink.H*.12 &&
                full.All(y=>Math.Abs(y-rows[1])>3) && full.Any(y=>Math.Abs(y-rows[2])<=3)) {
                var firstRow=body.Where(l=>ink.Y(l.Box.Top+l.Box.Height*.5)<rows[1]).ToList();
                var subheads=body.Where(l=>ink.Y(l.Box.Top+l.Box.Height*.5)>=rows[1] &&
                    ink.Y(l.Box.Top+l.Box.Height*.5)<rows[2]).ToList();
                var divisions=new List<int>{x0};divisions.AddRange(inside.Where(x=>ink.VerticalRule(x,head+3,bottom)));divisions.Add(x1);
                for(int i=0;i<divisions.Count-1;i++) {
                    var group=Enumerable.Range(0,cols.Count-1).Where(j=>cols[j]>=divisions[i] && cols[j]<divisions[i+1] &&
                        subheads.Any(l=>ink.X(l.Box.Left+l.Box.Width*.5)>=cols[j] && ink.X(l.Box.Left+l.Box.Width*.5)<cols[j+1])).ToArray();
                    if(group.Length<2 || group.Last()-group[0]+1!=group.Length) continue;
                    int left=cols[group[0]],right=cols[group.Last()+1];
                    if(firstRow.Count(l=>ink.X(l.Box.Left+l.Box.Width*.5)>=left && ink.X(l.Box.Left+l.Box.Width*.5)<right)!=1) continue;
                    var label=new PdfTable.Cell{Column=group[0],Across=group.Length,Text=""};
                    foreach(int j in group) slots[0,j]=label;
                    table.Cells.Add(label);
                }
            }
            for(int y=0;y<table.Rows;y++) for(int x=0;x<table.Widths.Length;x++) {
                if(slots[y,x]!=null) continue;
                var cell=new PdfTable.Cell{Row=y,Column=x,Text=""};
                slots[y,x]=cell;
                // A title strip spans the header. Merged body cells extend
                // vertically only where the intervening segment is absent.
                bool strip=stripes.Any(s=>Math.Abs(s.Item1-rows[y])<ink.H*.007);
                if(x==0 && (strip || (shaded && rows[y]<head && rows[y+1]<head &&
                    body.Count(l=>ink.Y(l.Box.Top)>=rows[y] && ink.Y(l.Box.Bottom)<=rows[y+1])==1))) {
                    cell.Across=table.Widths.Length;
                    for(int k=1;k<table.Widths.Length;k++) slots[y,k]=cell;
                } else if(ruled) {
                    bool header=shaded && rows[y]<head;
                    int threshold=header?128:240;
                    // Never use a low-contrast fill as evidence of a missing divider.
                    bool clear=!header || Enumerable.Range(1,cols.Count-2).Any(j=>ink.Divider(cols[j],rows[y]+3,rows[y+1]-3,threshold));
                    if(clear && (!header || rows[y+1]<head)) {
                        for(int j=x+1;j<table.Widths.Length && slots[y,j]==null &&
                            !ink.Divider(cols[j],rows[y]+3,rows[y+1]-3,threshold);j++) {
                            slots[y,j]=cell;cell.Across++;
                        }
                    }
                    if(cell.Across==1 && (!header || clear)) {
                        for(int k=y+1;k<table.Rows && slots[k,x]==null && !inferredRules.Contains(rows[k]) && !(header && rows[k]>=head) &&
                            !ink.Horizontal(rows[k],cols[x]+3,cols[x+1]-3,threshold);k++) {
                            slots[k,x]=cell;cell.Down++;
                        }
                    }
                }
                table.Cells.Add(cell);
            }
            if(expanded) table.Cells.Sort((a,b)=>a.Row==b.Row?a.Column.CompareTo(b.Column):a.Row.CompareTo(b.Row));
            var content=new Dictionary<PdfTable.Cell,StringBuilder>();
            foreach(var l in body) {
                int x=cols.FindLastIndex(v=>v<=ink.X(l.Box.Left+l.Box.Width*.5));
                int y=rows.FindLastIndex(v=>v<=ink.Y(l.Box.Top+l.Box.Height*.5));
                if(x<0 || x>=table.Widths.Length || y<0 || y>=table.Rows) return;
                var cell=slots[y,x];
                StringBuilder text;
                if(!content.TryGetValue(cell,out text)) content[cell]=text=new StringBuilder();
                AppendLine(text,l.Text);
            }
            if(content.Count<4 || content.Keys.Select(c=>c.Column).Distinct().Count()<2) return;
            if(untitled && content.Keys.GroupBy(c=>c.Row).Count(g=>g.Count()>=2)<3) return;
            foreach(var item in content) item.Key.Text=item.Value.ToString();
            if(!ruled && !untitled) table.FoldIntervals(r=>ink.Horizontal(rows[r],x0,x1,180));
            CompleteTable(table,caption,body,area,title,lines,width,height,untitled);
        }
        static void CompleteTable(PdfTable table,List<Line> caption,List<Line> body,Rect area,Line title,
                                  List<Line> lines,double width,double height,bool untitled) {
            // A PDF font may report a zero-height box for an entire
            // caption. Use its baselines to recover wrapped lines outside
            // the grid, never a header, cell, note or the prose that follows.
            if(!untitled && title.Text.Length>=54 && title.Box.Width>=.33 && lines.Count<3000 &&
                (title.Box.Bottom<=area.Top+.002 || title.Box.Top>=area.Bottom-.004)) {
                var tail=caption.Last();
                bool above=title.Box.Bottom<=area.Top+.002;
                foreach(var more in lines.Where(l=>l.Y>tail.Y+.4*tail.Size &&
                    (above?l.Box.Bottom<area.Top+.001:l.Box.Top>=area.Bottom-.003) &&
                    Math.Abs(l.Box.Left-title.Box.Left)<.006 && l.Box.Right<=Math.Max(title.Box.Right,area.Right)+.064)
                    .OrderBy(l=>l.Y).Take(10)) {
                    if(more.Y-tail.Y>tail.Size*1.54 || more.Y-tail.Y<tail.Size*.72 ||
                        Math.Abs(more.Size-title.Size)>title.Size*.055 || more.Text.Length<3 ||
                        more.Figure!=null || more.IsBand || body.Contains(more) || caption.Contains(more) ||
                        endOfParagraph.IsMatch(tail.Text) || tableStart.IsMatch(more.Text) || captionStart.IsMatch(more.Text) ||
                        bullet.IsMatch(more.Text) || section.IsMatch(more.Text) ||
                        (caption.Count==1 && !Char.IsLower(more.Text[0])) ||
                        Regex.IsMatch(more.Text,@"^(?:[a-z][A-Z]|[a-z][0-9]|\w:|[nN]ote\b|[sS]ource\b)")) break;
                    if(lines.Any(l=>l!=more && Math.Abs(l.Y-more.Y)<tail.Size*.34 &&
                        l.Box.Left>=more.Box.Right && l.Box.Left<Math.Max(title.Box.Right,area.Right)-.01)) break;
                    caption.Add(more);tail=more;
                }
            }
            var captionText=new StringBuilder(title.Text);
            foreach(var l in caption.Skip(1)) AppendLine(captionText,l.Text);
            table.Title=captionText.ToString();
            table.Continued=IsContinuation(title.Text);
            table.PageBox=area;
            var crop=area;crop.Inflate(.003,.002);
            var fig=EmbeddedArt(untitled?"表格":tableStart.Match(title.Text).Groups["label"].Value,crop,width,height);
            fig.Table=table;
            title.Text=table.Text; title.Figure=fig;
            title.Box=Rect.Union(title.Box,area);
            title.Left=title.Box.Left*width;title.Right=title.Box.Right*width;
            var used=new HashSet<Line>(body.Concat(caption.Skip(1)));
            lines.RemoveAll(used.Contains);
        }
    }
}
