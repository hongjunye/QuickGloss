using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Imaging=Windows.Graphics.Imaging;

namespace QuickGloss {
    // All recognizer input is in memory. No page or image is sent to a service.
    internal sealed class TableOcr {
        internal sealed class Word {
            internal int L,T,R,B;
            internal bool Uncertain;
            internal int Y { get {return (T+B)/2;} }
            internal string Text;
        }
        internal List<Word> Words=new List<Word>();
        internal List<int> Horizontal=new List<int>(), Vertical=new List<int>();
        internal int Width,Height;
        internal string Language;
        static List<int> Rules(byte[] pixels,int w,int h,bool across,List<int> strokes) {
            var found=new List<int>();int start=-1;
            int length=across?w:h,count=across?h:w;
            for(int y=0;y<=count;y++) {
                int run=0,peak=0;
                if(y<count) for(int x=0;x<length;x++) {
                    if(pixels[across?y*w+x:x*w+y]<236) {run++;peak=Math.Max(peak,run);}
                    else run=0;
                }
                if(peak>length*(across?.48:.38)) {
                    if(start<0) start=y;
                } else if(start>=0) {
                    if(y-start<Math.Max(15,count*.013)) {
                        found.Add((start+y-1)/2);
                        for(int j=Math.Max(0,start-1);j<=Math.Min(count-1,y);j++) strokes.Add(j);
                    }
                    start=-1;
                }
            }
            return found;
        }
        // Several separate tables may share one image. Split only on an
        // ordered run of centred subcaptions with data above each one.
        internal List<PdfTable> Grids(string title) {
            var single=new List<PdfTable>();
            var markers=Words.Where(w=>w.L<Width*.5 && Regex.IsMatch(w.Text,@"^\([a-z]\)$"))
                .OrderBy(w=>w.Y).ToList();
            if(markers.Count>=2 && markers.Count<=16 && markers.Last().Y>Height*.82 &&
                markers.Select((m,k)=>m.Text[1]=='a'+k).All(v=>v)) {
                int previous=0;
                foreach(var m in markers) {
                    int pad=Math.Max(2,(m.B-m.T)/2);
                    var data=Words.Where(w=>w.Y>=previous && w.Y<m.T-pad).ToList();
                    var caption=Words.Where(w=>Math.Abs(w.Y-m.Y)<pad && w!=m).ToList();
                    if(data.Count<4 || caption.Count==0 || caption.Any(w=>w.L<m.L)) {single.Clear();break;}
                    var part=new TableOcr{Width=Width,Height=m.T-previous,Language=Language,Vertical=Vertical,
                        Horizontal=Horizontal.Where(y=>y>previous && y<m.T).ToList(),Words=data};
                    var grid=part.Grid("");
                    single.Add(grid);
                    previous=m.B+pad;
                }
                if(single.Count==markers.Count) return single;
            }
            return new List<PdfTable>{Grid(title)};
        }
        // Use the printed ruling where present. Without it, require
        // repeated gutters across independent baselines before splitting.
        internal PdfTable Grid(string title) {
            if(Words.Count<4 || Words.Count>6500) return null;
            int em=Math.Max(5,Words.Select(w=>w.B-w.T).OrderBy(n=>n).ElementAt(Words.Count/2));
            var lines=new List<List<Word>>();
            foreach(var w in Words.OrderBy(q=>q.Y)) {
                if(w.B-w.T>em*3 || w.R-w.L>Width*.87 || w.Text=="|" || w.Text=="||") continue;
                if(lines.Count==0 || w.Y-lines.Last()[0].Y>em*.67) lines.Add(new List<Word>());
                lines.Last().Add(w);
            }
            lines=lines.Select(row=>row.OrderBy(w=>w.L).ToList()).Where(row=>
                !row.Any(w=>w.Text.Contains("doi.org/"))).ToList();
            var hs=new List<int>();
            foreach(int y in Horizontal)
                if(hs.Count==0 || y-hs.Last()>em*.67) hs.Add(y);
            bool rules=hs.Count>=4 && hs.Last()-hs.First()>Height*.44;
            if(rules) lines.RemoveAll(r=>r[0].Y<hs[0] || r[0].Y>hs.Last());
            if(lines.Count<2) return null;
            Func<List<Word>,int> baseline=r=>r.Sum(w=>w.Y)/r.Count;
            if(rules && Vertical.Count<2 && hs.Count<=5 && lines.Count>hs.Count+1 &&
                hs.Skip(1).Where((y,i)=>y-hs[i]>em*4).Any()) rules=false;
            if(rules && hs.Count>5 && hs.Last()-hs[hs.Count-2]>em*7 &&
                hs.Last()-hs[hs.Count-2]>3*(hs[hs.Count-2]-hs[0])/(hs.Count-2)) {
                var tail=lines.Where(r=>baseline(r)>hs[hs.Count-2]).ToList();
                if(tail.Count>=4 && tail.Count(r=>r.Count>9)>=tail.Count*.6) lines.RemoveAll(tail.Contains);
            }
            var vertical=Vertical.Where(x=>x>em && x<Width-em).ToList();
            var cols=new List<int>{0};
            foreach(int x in vertical) if(x-cols.Last()>em*1.45) cols.Add(x);
            bool centered=false;
            if(cols.Count==1 && lines[0].Count>=3 && lines.Count>=3 && !rules) {
                var head=lines[0];
                var cuts=new List<int>();
                if(lines.Skip(1).Count(l=>l[0].R<head[0].L)>1 && head[0].L>Width*.18)
                    cuts.Add(head[0].L-em/2);
                for(int k=1;k<head.Count;k++) {
                    int gap=head[k].L-head[k-1].R;
                    if(gap<=em*1.12) continue;
                    int cut=(head[k-1].R+head[k].L)/2;
                    // A short left header may sit above much longer names.
                    // Shift the separator into shared whitespace instead of
                    // slicing through those names.
                    var crossing=Words.Where(w=>w.L<cut && w.R>cut).ToArray();
                    if(crossing.Length>0 && crossing.All(w=>w.R<head[k].L-em*.35))
                        cut=(crossing.Max(w=>w.R)+head[k].L)/2;
                    cuts.Add(cut);
                }
                if(cuts.Count>=2 && cuts.Count<=15 && cuts.All(c=>lines.Count(row=>row.Any(w=>w.L<c && w.R>c))<=lines.Count*.18) &&
                    cuts.Concat(new[]{Width}).Select((x,i)=>lines.Skip(1).Count(row=>row.Any(w=>w.L>=(i==0?0:cuts[i-1]) && w.R<=x)))
                        .All(n=>n>=Math.Min(2,lines.Count-1))) {
                    cols.AddRange(cuts);centered=true;
                }
            }
            // The left edge of the next column stays fixed even when the
            // column before it has short values and very different lengths.
            if(cols.Count==1 && lines.Count>=3) {
                var anchors=new List<int>();
                foreach(var row in lines) for(int j=1;j<row.Count;j++)
                    if(row[j].L-row[j-1].R>em*.80) anchors.Add(row[j].L);
                anchors.Sort();
                var starts=new List<int>();
                foreach(int x in anchors) {
                    if(x<em*2 || Width-x<em*1.4 || starts.Count>0 && x-starts.Last()<em*1.75) continue;
                    if(anchors.Count(a=>Math.Abs(x-a)<em*.33)<Math.Max(3,(rules?hs.Count-1:lines.Count)*.42)) continue;
                    int cut=x-(int)(em*.41);
                    if(lines.Count(row=>row.Any(w=>w.L<cut && w.R>cut))>lines.Count*.13) continue;
                    starts.Add(cut);
                }
                // A long, right-aligned header can begin much earlier
                // than its values. A separator must not cut through it.
                if(starts.Count==1 && lines[0].Count>=2) {
                    var head=lines[0];
                    int k=Enumerable.Range(1,head.Count-1).OrderByDescending(j=>head[j].L-head[j-1].R).First();
                    if(head[k].L-head[k-1].R>em*2 && starts[0]>head[k].L) {
                        int edge=head[k].L-(int)(em*.42);
                        if(!lines.Any(r=>r.Any(w=>w.L<edge && w.R>edge))) starts[0]=edge;
                    }
                }
                if(starts.Count>0 && starts.Count<17 && starts.Count>=lines.Take(1).Max(line=>
                    line.Skip(1).Where((v,j)=>v.L-line[j].R>em*1.2).Count())) cols.AddRange(starts);
            }
            if(cols.Count==1) {
                var channels=new int[Width+1];
                int sample=0;
                foreach(var line in lines) {
                    if(line.Count<2 || line.Last().R-line[0].L<Width*.31) continue;
                    sample++;
                    for(int j=1;j<line.Count;j++) {
                        int a=line[j-1].R,b=line[j].L;
                        if(b-a<em*.70) continue;
                        channels[a]++;channels[b]--;
                    }
                }
                int left=-1,score=0;
                int min=Math.Max(2,(int)Math.Ceiling(sample*.38));
                for(int x=0;x<=Width;x++) {
                    score+=channels[x];
                    if(score>=min) {
                        if(left<0) left=x;
                    } else if(left>=0) {
                        if(x-left>Math.Max(em*.74,Width*.006)) {
                            int cut=(left+x)/2;
                            if(cut-cols.Last()>em*1.35 && Width-cut>em*1.35) cols.Add(cut);
                        }
                        left=-1;
                    }
                }
            }
            if(cols.Count<2 || cols.Count>20) return null;
            cols.Add(Width);
            var groups=new List<List<List<Word>>>();
            if(rules) {
                foreach(var g in lines.GroupBy(line=>hs.FindLastIndex(y=>y<=baseline(line))))
                    groups.Add(g.ToList());
            } else {
                foreach(var line in lines) {
                    bool heading=hs.Count>=3 && baseline(line)<hs[1] && groups.Count==1 && baseline(groups[0][0])<hs[1];
                    if(groups.Count>0 && (heading || (line[0].L>=cols[1] && (!centered ||
                        !line.Any(w=>Regex.IsMatch(w.Text,@"\d"))))) &&
                        baseline(line)-baseline(groups.Last().Last())<em*1.85)
                        groups.Last().Add(line);
                    else groups.Add(new List<List<Word>>{line});
                }
            }
            int count=cols.Count-1;
            if(groups.Count<2 || groups.Count>220 || groups.Count*count>1800) return null;
            var table=new PdfTable{Title=title,Rows=groups.Count,Widths=cols.Skip(1).Select((x,k)=>(x-cols[k])/(double)Width).ToArray()};
            int multiple=0;
            for(int r=0;r<groups.Count;r++) {
                var uncertain=new bool[count];
                var cells=Enumerable.Range(0,count).Select(x=>new StringBuilder()).ToArray();
                foreach(var line in groups[r]) {
                    foreach(var words in line.GroupBy(w=>Math.Min(count-1,cols.FindLastIndex(x=>x<=(w.R+w.L)/2)))) {
                        var s=new StringBuilder();
                        Word last=null;
                        foreach(var w in words) {
                            if(last!=null && (w.L>last.R || w.Text.Length>1) && !",.;:)]%".Contains(w.Text[0])) s.Append(" ");
                            s.Append(w.Text);last=w;uncertain[words.Key]|=w.Uncertain;
                        }
                        PdfSource.AppendLine(cells[words.Key],s.ToString());
                    }
                }
                if(cells.Count(c=>c.Length!=0)>=2) multiple++;
                for(int c=0;c<count;c++) {
                    string value=cells[c].ToString();
                    bool formula=Regex.IsMatch(value,@"(?:\d\s*(?:[eE][+−-]?|[~°^±])\s*\d|[~^]|[⁰¹²³⁴⁵⁶⁷⁸⁹])");
                    table.Cells.Add(new PdfTable.Cell{Row=r,Column=c,Text=value,Uncertain=uncertain[c] || formula});
                }
            }
            return multiple>=2?table:null;
        }
        const string native="tesseract50.dll";
        static readonly object gate=new object();
        static IntPtr library;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr TessBaseAPICreate();
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern void TessBaseAPIDelete(IntPtr api);
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern int TessBaseAPIInit3(IntPtr api,byte[] folder,string language);
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern void TessBaseAPISetPageSegMode(IntPtr api,int mode);
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern void TessBaseAPISetImage(IntPtr api,byte[] bytes,int w,int h,int channels,int stride);
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr TessBaseAPIGetTsvText(IntPtr api,int page);
        [DllImport(native,CallingConvention=CallingConvention.Cdecl)] static extern void TessDeleteText(IntPtr text);
        static bool TryNative(TableOcr t,byte[] pixels,CancellationToken token,string model) {
            string folder=Path.GetFullPath(Path.Combine(Catalog.Root,"Ocr"));
            if(!Environment.Is64BitProcess || !File.Exists(Path.Combine(folder,model+".traineddata"))) return false;
            lock(gate) try {
                token.ThrowIfCancellationRequested();
                if(library==IntPtr.Zero) library=LoadLibraryEx(Path.Combine(folder,native),IntPtr.Zero,0x1100);
                if(library==IntPtr.Zero) return false;
                var api=TessBaseAPICreate();
                if(api==IntPtr.Zero) return false;
                try {
                    if(TessBaseAPIInit3(api,Encoding.UTF8.GetBytes(folder+"\\\0"),model)!=0) return false;
                    TessBaseAPISetPageSegMode(api,6);
                    TessBaseAPISetImage(api,pixels,t.Width,t.Height,1,t.Width);
                    var txt=TessBaseAPIGetTsvText(api,0);
                    if(txt==IntPtr.Zero) return false;
                    try {
                        token.ThrowIfCancellationRequested();
                        int n=0;while(n<4194304 && Marshal.ReadByte(txt,n)!=0) n++;
                        if(n==4194304) return false;
                        var data=new byte[n];Marshal.Copy(txt,data,0,n);
                        var words=new List<Word>();
                        foreach(string line in Encoding.UTF8.GetString(data).Split('\n')) {
                            var cells=line.Split('\t');
                            if(cells.Length!=12 || cells[0]!="5" || String.IsNullOrWhiteSpace(cells[11])) continue;
                            int x=int.Parse(cells[6]),y=int.Parse(cells[7]);
                            double confidence;
                            bool weak=double.TryParse(cells[10],System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture,out confidence) && confidence<80;
                            words.Add(new Word{L=x,T=y,Uncertain=weak,R=x+int.Parse(cells[8]),B=y+int.Parse(cells[9]),Text=cells[11].Trim()});
                        }
                        if(words.Count<4) return false;
                        t.Language=model;t.Words=words;
                        return true;
                    } finally {TessDeleteText(txt);}
                } finally {TessBaseAPIDelete(api);}
            } catch(DllNotFoundException) {return false;} catch(EntryPointNotFoundException) {return false;}
        }
        // Re-read digit runs in Chinese tables with the Latin model. Match
        // exact glyph boxes only, never numeric neighbours or partial words.
        static void CheckNumbers(TableOcr t,byte[] pixels,CancellationToken stop) {
            var numeric=new Regex(@"^[+\-−]?\d+(?:[.,]\d+)*[%‰]?$");
            if(!t.Words.Any(w=>numeric.IsMatch(w.Text))) return;
            var alternate=new TableOcr{Width=t.Width,Height=t.Height};
            if(!TryNative(alternate,pixels,stop,"eng")) return;
            Func<Word,Tuple<int,int,int,int>> box=w=>Tuple.Create(w.L,w.T,w.R,w.B);
            var hits=alternate.Words.Where(w=>numeric.IsMatch(w.Text)).ToLookup(box);
            foreach(var w in t.Words.Where(w=>numeric.IsMatch(w.Text))) {
                var match=hits[box(w)];
                if(match.Count()!=1) continue;
                var other=match.First();
                if(w.Text==other.Text) continue;
                w.Uncertain=true;
                if(!other.Uncertain && Regex.Replace(w.Text,@"\d","")==Regex.Replace(other.Text,@"\d",""))
                    w.Text=other.Text;
            }
        }
        internal static async Task<TableOcr> Recognize(BitmapSource input,CancellationToken stop,bool chinese=false) {
            stop.ThrowIfCancellationRequested();
            var available=OcrEngine.AvailableRecognizerLanguages;
            var language=available.FirstOrDefault(l=>l.LanguageTag.StartsWith(chinese?"zh":"en"))??
                available.FirstOrDefault(l=>l.LanguageTag.StartsWith("zh"))??available.FirstOrDefault();
            if(chinese && language!=null && !language.LanguageTag.StartsWith("zh")) language=null;
            var engine=language==null?null:OcrEngine.TryCreateFromLanguage(language);
            if(engine==null && !Environment.Is64BitProcess) throw new Problem("未安装 Windows OCR 语言包。请在系统语言设置中添加文字识别。");
            int cap=(int)Math.Min(3600,OcrEngine.MaxImageDimension);
            double scale=Math.Min(Math.Min(3.5,Math.Max(1,2050.0/input.PixelWidth)),(double)cap/Math.Max(input.PixelWidth,input.PixelHeight));
            BitmapSource img=input;
            if(Math.Abs(scale-1)>.001) img=new TransformedBitmap(input,new ScaleTransform(scale,scale));
            int w=img.PixelWidth,h=img.PixelHeight;
            var gray=new FormatConvertedBitmap(img,PixelFormats.Gray8,null,0);
            var pixels=new byte[w*h]; gray.CopyPixels(pixels,w,0);
            var t=new TableOcr{Width=w,Height=h,Language=language==null?"":language.LanguageTag};
            var rows=new List<int>();var columns=new List<int>();
            t.Horizontal=Rules(pixels,w,h,true,rows);t.Vertical=Rules(pixels,w,h,false,columns);
            stop.ThrowIfCancellationRequested();
            foreach(int j in rows)
                for(int x=0;x<w;x++) pixels[j*w+x]=255;
            foreach(int j in columns)
                for(int y=0;y<h;y++) pixels[y*w+j]=255;
            if(TryNative(t,pixels,stop,chinese?"chi_sim":"eng")) {
                if(chinese) CheckNumbers(t,pixels,stop);
                return t;
            }
            if(engine==null) throw new Problem("未找到本地 OCR 资源，请检查 Resources/Ocr 或 Windows OCR 语言包。");
            using(var data=new DataWriter()) {
                data.WriteBytes(pixels);
                using(var bitmap=Imaging.SoftwareBitmap.CreateCopyFromBuffer(data.DetachBuffer(),Imaging.BitmapPixelFormat.Gray8,w,h)) {
                    var result=await engine.RecognizeAsync(bitmap).AsTask(stop).ConfigureAwait(false);
                    foreach(var line in result.Lines) foreach(var word in line.Words) {
                        var r=word.BoundingRect;
                        if(r.Width<1 || r.Height<1 || String.IsNullOrWhiteSpace(word.Text)) continue;
                        t.Words.Add(new Word{Text=word.Text,L=(int)r.X,T=(int)r.Y,R=(int)r.Right,B=(int)r.Bottom});
                    }
                }
            }
            return t;
        }
    }
}
