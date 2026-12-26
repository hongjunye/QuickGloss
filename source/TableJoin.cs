using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    internal sealed partial class PdfTable {
        internal int PageNumber;
        internal System.Windows.Rect PageBox;
        internal bool RepeatsAtTop,ReachesFoot;
        internal bool Previous,Next,HeadJoined,TailJoined,ForwardCaption;
        internal int JoinedCells;
        internal PdfTable Copy() {
            var t=new PdfTable{Title=Title,Continued=Continued,RepeatsAtTop=RepeatsAtTop,ReachesFoot=ReachesFoot,ForwardCaption=ForwardCaption,Rows=Rows,HeaderDepth=HeaderDepth,Widths=(double[])Widths.Clone(),PageNumber=PageNumber,PageBox=PageBox};
            foreach(var c in Cells) t.Cells.Add(new Cell{Row=c.Row,Column=c.Column,Down=c.Down,Across=c.Across,Text=c.Text,Uncertain=c.Uncertain});
            return t;
        }
        static string Key(string text) {return Regex.Replace((text??"").ToLowerInvariant(),@"[^\p{L}\p{N}]","");}
        static string Id(string title) {
            var m=Regex.Match(title??"", @"(?i)^\s*((?:supplementary\s+)?(?:table|tab\.|表)\s*[A-Z]?\.?(?:\d{1,3}|[IVX]{1,6}))(?=[.:|：、–—\s(（]|$)");
            return m.Success?Key(m.Value):"";
        }
        static string HeaderValue(string label) {
            // Keep the sign, units and case: p < 0.1, p > 0.1, mg and
            // Mg can share the same letters without sharing a meaning.
            return Regex.Replace(label??"","\\s+","").Replace('−','-');
        }
        static bool SameHeader(PdfTable a,PdfTable b,int row) {
            var x=a.Cells.Where(c=>c.Row==row).ToList();
            var y=b.Cells.Where(c=>c.Row==row).ToList();
            return x.Count==y.Count && x.Any(c=>!String.IsNullOrWhiteSpace(c.Text)) &&
                x.Zip(y,(p,q)=>p.Column==q.Column && p.Down==q.Down && p.Across==q.Across && HeaderValue(p.Text)==HeaderValue(q.Text)).All(v=>v);
        }
        internal static int SharedHeader(PdfTable a,PdfTable b) {
            if(a==null || b==null || a.Rows<2 || b.Rows<2 || a.Widths.Length!=b.Widths.Length || !SameHeader(a,b,0)) return 0;
            if(b.RepeatsAtTop) {
                // A bare top-of-page grid is a continuation only with a
                // verbatim heading, the same column edges and a preceding
                // grid at the foot of the immediately preceding page.
                if(!a.ReachesFoot || b.PageNumber!=a.PageNumber+1 ||
                    (!a.RepeatsAtTop && Id(a.Title).Length==0) ||
                    a.Cells.Where(c=>c.Row==0).Sum(c=>Key(c.Text).Length)<10) return 0;
            } else if(String.IsNullOrEmpty(Id(a.Title)) || Id(a.Title)!=Id(b.Title) ||
                (!b.Continued && Key(a.Title)!=Key(b.Title))) return 0;
            double delta=0;
            for(int j=0;j<a.Widths.Length;j++) {
                delta+=a.Widths[j]-b.Widths[j];
                if(Math.Abs(delta)>(b.RepeatsAtTop?.006:.085)) return 0;
            }
            if(a.HeaderRows>=2 && a.HeaderRows==b.HeaderRows) {
                // A third physical header row can be made up entirely
                // of unit labels. Exclude it only with an exact match.
                for(int row=1;row<a.HeaderRows;row++) if(!SameHeader(a,b,row)) return 0;
                return a.HeaderRows;
            }
            int k=1;
            while(!b.RepeatsAtTop && k<Math.Min(4,Math.Min(a.Rows,b.Rows)-1) &&
                a.Cells.Any(c=>c.Row<k && (c.Row+c.Down>k || (c.Row==k-1 && c.Across>1))) && SameHeader(a,b,k)) k++;
            if(a.Cells.Any(c=>c.Row<k && c.Row+c.Down>k)) return 0;
            return k;
        }
        // Two physical columns on the same page may carry the start
        // and the continuation of a table. Require the printed continuation,
        // the complete repeated header, matching edges and reading order.
        internal static bool ColumnPair(PdfTable a,PdfTable b) {
            if(a==null || b==null || a.PageNumber!=b.PageNumber || !b.Continued ||
                a.RepeatsAtTop || b.RepeatsAtTop || a.HeaderRows==0 || a.HeaderRows!=b.HeaderRows) return false;
            var left=a.PageBox;
            var right=b.PageBox;
            if(left.IsEmpty || right.IsEmpty || left.Width<.24 || left.Width>.49 ||
                left.Left>=.43 || right.Left<.45 || right.Left-left.Right<.003 ||
                right.Left-left.Right>.13 || Math.Abs(left.Width-right.Width)>.018 ||
                left.Bottom<.73 || right.Top>.24 || left.Bottom-right.Top<.38) return false;
            if(SharedHeader(a,b)!=a.HeaderRows ||
                a.Cells.Where(c=>c.Row<a.HeaderRows).Sum(c=>Key(c.Text).Length)<10) return false;
            double drift=0;
            for(int i=0;i<a.Widths.Length;i++) {
                drift+=a.Widths[i]-b.Widths[i];
                if(Math.Abs(drift)>.018) return false;
            }
            return true;
        }
        static bool Flows(string tail,string head) {
            if(String.IsNullOrWhiteSpace(head) || String.IsNullOrWhiteSpace(tail)) return false;
            if(Regex.IsMatch(tail,@"[。！？!?;；.]\s*$") || !Regex.IsMatch(head,@"^[\p{Ll}\u3400-\u9fff]")) return false;
            return Regex.IsMatch(tail,@"[\p{L}\-‐\u00ad,，(（]\s*$") && (tail.Length>=6 || tail.EndsWith("-"));
        }
        internal static bool Split(PdfTable a,PdfTable b,int header) {
            if(header==0 || !b.Continued) return false;
            var left=a.Cells.Where(c=>c.Row==a.Rows-1).ToArray();
            var right=b.Cells.Where(c=>c.Row==header).ToArray();
            if(left.Length!=a.Widths.Length || right.Length!=left.Length ||
                left.Concat(right).Any(c=>c.Across!=1 || c.Down!=1)) return false;
            bool empty=String.IsNullOrWhiteSpace(right[0].Text);
            if(!empty && !Flows(left[0].Text,right[0].Text)) return false;
            int continuations=0;
            for(int i=0;i<left.Length;i++) {
                string x=left[i].Text??"",y=right[i].Text??"";
                if(y.Length==0 || x.Length==0) continue;
                if(Flows(x,y)) continuations++;
                else if(Regex.IsMatch(x,@"\d") && Regex.IsMatch(y,@"^\s*[+−-]?\d") ||
                    Regex.IsMatch(y,@"^\s*(?:[•●▪]|[-–]\s)")) return false;
            }
            return continuations>=(empty?1:2);
        }
        internal void FinishRow(PdfTable next,int row) {
            foreach(var c in next.Cells.Where(c=>c.Row==row && !String.IsNullOrWhiteSpace(c.Text))) {
                var dest=Cells.First(d=>d.Row==Rows-1 && d.Column==c.Column);
                var text=new StringBuilder(dest.Text);
                PdfSource.AppendLine(text,c.Text);dest.Text=text.ToString();
                JoinedCells++;
            }
            TailJoined=true;
        }
        internal void DropContinuation(int header) {
            Cells.RemoveAll(c=>c.Row==header);
            foreach(var c in Cells.Where(c=>c.Row>header)) c.Row--;
            Rows--;HeadJoined=true;
        }
        internal void AppendRows(PdfTable previous,PdfTable next,int header) {
            if(ForwardCaption && !next.ForwardCaption) {
                Title=next.Title;
                ForwardCaption=false;
            }
            if(Split(previous,next,header)) {FinishRow(next,header);header++;}
            foreach(var c in next.Cells.Where(c=>c.Row>=header))
                Cells.Add(new Cell{Row=Rows+c.Row-header,Column=c.Column,Down=c.Down,Across=c.Across,Text=c.Text,Uncertain=c.Uncertain});
            Rows+=next.Rows-header;
        }
    }
    internal sealed partial class Passage {
        internal void UseGrid(PdfTable t) {Figure.Table=t;Source=t.Text;}
        public bool LinkedTable {get {return HasTable && (Figure.Table.Previous || Figure.Table.Next);}}
    }
    internal sealed partial class PdfSource {
        // Neighbours are raw physical tables. Never update a previously
        // translated passage from a background page or depend on visit order.
        readonly Dictionary<int,List<PdfTable>> tablePages=new Dictionary<int,List<PdfTable>>();
        // A continuation probe already paid to lay out the next page. Retain
        // it until first use (including hit-test runs), never any translation.
        // Access is serialized by Reading.Page. Each object is consumed once.
        sealed class ProbedPage {
            internal List<Passage> Rows;
            internal List<PdfRun> Layer;
        }
        readonly Dictionary<int,ProbedPage> probedPages=new Dictionary<int,ProbedPage>();
        List<Passage> TakePhysical(int index,CancellationToken stop,List<PdfRun> layer) {
            stop.ThrowIfCancellationRequested();
            ProbedPage found;
            if(!probedPages.TryGetValue(index,out found)) return Physical(index,stop,layer);
            probedPages.Remove(index);
            if(layer!=null) layer.AddRange(found.Layer);
            return found.Rows;
        }
        List<PdfTable> TablesAt(int index,CancellationToken stop,bool tryBare=false) {
            if(index<0 || index>=Count) return new List<PdfTable>();
            List<PdfTable> saved;
            if(tablePages.TryGetValue(index,out saved)) return saved;
            stop.ThrowIfCancellationRequested();
            var p=pdf.GetPage(index+1);
            if(p.Letters.Count>125000 || !tryBare && !Regex.IsMatch(String.Concat(p.Letters.Take(18000).Select(l=>l.Value)),@"(?i)t\s*a\s*b\s*(?:l\s*e|\.)|表")) {
                return new List<PdfTable>();
            }
            var layer=new List<PdfRun>();
            var physical=Physical(index,stop,layer,p);
            stop.ThrowIfCancellationRequested();
            if(p.Letters.Count<24000 && physical.Count<600 && layer.Count<1500) {
                if(probedPages.Count==2) probedPages.Remove(probedPages.Keys.OrderByDescending(k=>Math.Abs(k-index)).First());
                probedPages[index]=new ProbedPage{Rows=physical,Layer=layer};
            }
            var list=physical.Where(r=>r.HasTable).Select(r=>r.Figure.Table).ToList();
            StoreTables(index,list);
            return list;
        }
        void StoreTables(int index,List<PdfTable> tables) {
            foreach(var t in tables) t.PageNumber=index;
            if(tablePages.Count>=40) tablePages.Remove(tablePages.Keys.First());
            tablePages[index]=tables;
        }
        static PdfTable Adjacent(PdfTable table,List<PdfTable> possible,bool ahead) {
            var list=possible.Where(t=>(ahead?PdfTable.SharedHeader(table,t):PdfTable.SharedHeader(t,table))>0).Take(2).ToList();
            return list.Count==1?list[0]:null;
        }
        static PdfTable ColumnNeighbor(PdfTable source,List<PdfTable> candidates,bool ahead) {
            if(candidates.Count<2 || candidates.Count>16) return null;
            var peers=candidates.Where(t=>ahead?PdfTable.ColumnPair(source,t):PdfTable.ColumnPair(t,source)).Take(2).ToList();
            if(peers.Count!=1) return null;
            var item=peers[0];
            // Ambiguity in either direction rules out a same-page join.
            return candidates.Count(t=>ahead?PdfTable.ColumnPair(t,item):PdfTable.ColumnPair(item,t))==1?item:null;
        }
        PdfTable Neighbor(PdfTable source,bool ahead,CancellationToken stop) {
            int p=source.PageNumber;
            var local=ColumnNeighbor(source,TablesAt(p,stop,source.RepeatsAtTop),ahead);
            if(local!=null) return local;
            var other=TablesAt(p+(ahead?1:-1),stop,ahead?source.ReachesFoot:source.RepeatsAtTop);
            if(other.Count==2 && (PdfTable.ColumnPair(other[0],other[1]) || PdfTable.ColumnPair(other[1],other[0]))) {
                var pair=other.OrderBy(t=>t.PageBox.Left).ToList();
                other=new List<PdfTable>{ahead?pair[0]:pair[1]};
            }
            return Adjacent(source,other,ahead);
        }
        internal List<Passage> Extract(int index,CancellationToken stop,List<PdfRun> layer=null) {
            var physical=TakePhysical(index,stop,layer);
            var candidates=physical.Where(p=>p.HasTable).ToList();
            StoreTables(index,candidates.Select(r=>r.Figure.Table).ToList());
            if(candidates.Count==0) return physical;
            foreach(var row in candidates) {
                var original=row.Figure.Table;
                if(!original.RepeatsAtTop && String.IsNullOrEmpty(original.Title)) continue;
                try {
                    var prev=Neighbor(original,false,stop);
                    var next=Neighbor(original,true,stop);
                    if(prev==null && next==null) continue;
                    var table=original.Copy();
                    table.Previous=prev!=null;table.Next=next!=null;
                    if(prev!=null && table.RepeatsAtTop) table.Continued=true;
                    int offset=PdfTable.SharedHeader(prev,original);
                    if(prev!=null && prev.PageNumber!=index && PdfTable.Split(prev,original,offset)) table.DropContinuation(offset);
                    int start=PdfTable.SharedHeader(original,next);
                    if(next!=null && next.PageNumber!=index && table.Rows>offset && PdfTable.Split(original,next,start)) {
                        table.FinishRow(next,start);
                        // The middle page of a long entry can contain only the
                        // repeated header and the remainder of that entry.
                        while(next.Rows==start+1 && next.PageNumber-index<30) {
                            stop.ThrowIfCancellationRequested();
                            var more=Adjacent(next,TablesAt(next.PageNumber+1,stop),true);
                            start=PdfTable.SharedHeader(next,more);
                            if(!PdfTable.Split(next,more,start)) break;
                            table.FinishRow(more,start);
                            next=more;
                        }
                    }
                    row.UseGrid(table);
                } catch(OperationCanceledException) {throw;} catch(Exception) {stop.ThrowIfCancellationRequested();}
            }
            return physical;
        }
        internal PdfTable Joined(PdfTable selected,CancellationToken stop,out int from,out int to) {
            int page=selected.PageNumber;
            var panels=TablesAt(page,stop,selected.RepeatsAtTop)
                .Where(t=>t.Title==selected.Title && t.RepeatsAtTop==selected.RepeatsAtTop).ToList();
            var first=panels.Count==1?panels[0]:panels.FirstOrDefault(t=>t.PageBox==selected.PageBox);
            if(first==null) throw new Problem("表格位置已变化，请重新打开该页。");
            from=page;to=page;
            for(;;) {
                stop.ThrowIfCancellationRequested();
                var earlier=Neighbor(first,false,stop);
                if(earlier==null) break;
                if(page-from>=30) throw new Problem("续表过长，请分页面阅读。");
                first=earlier;from=earlier.PageNumber;
            }
            var merged=first.Copy();to=from;
            for(;;) {
                stop.ThrowIfCancellationRequested();
                var other=Neighbor(first,true,stop);
                if(other==null) break;
                if(to-from>=30 || merged.Cells.Count+other.Cells.Count>2200) throw new Problem("续表过长，请分页面阅读。");
                merged.AppendRows(first,other,PdfTable.SharedHeader(first,other));
                first=other;to=other.PageNumber;
            }
            return merged;
        }
    }
    internal sealed partial class Reading {
        internal Task<PdfTable> Combined(PdfTable selected,CancellationToken token) {
            return Task.Run(()=>{lock(pages) {
                token.ThrowIfCancellationRequested();
                int from,to;var merged=Pdf.Joined(selected,token,out from,out to);
                merged.Title=merged.Title+"  ·  第 "+(from+1)+(from==to?" 页 · 分栏续表":"–"+(to+1)+" 页");
                return merged;
            }},token);
        }
    }
}
