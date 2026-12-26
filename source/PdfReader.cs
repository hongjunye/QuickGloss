using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using Windows.Storage.Streams;
using NativePdf=Windows.Data.Pdf;

namespace QuickGloss {
    // Windows.Data.Pdf can hang on some Windows 10 builds at WPF shutdown.
    // Keep it isolated. The worker sees one document via anonymous pipes and
    // serves a short sequence of page indices without reopening the PDF.
    internal sealed class PdfPreview : IDisposable {
        internal const int Limit=160*1024*1024;
        const int MaxPng=32*1024*1024;
        // Input is a page index (< 50000) and one private protocol flag.
        // The same isolated worker handles both sizes for this document.
        const int DetailFlag=1<<30;
        internal const int DetailWidth=2800,DetailHeight=4200;
        internal static int Run() {
            try {
                using(var input=new BinaryReader(Console.OpenStandardInput()))
                using(var output=new BinaryWriter(Console.OpenStandardOutput()))
                using(var stream=new InMemoryRandomAccessStream()) {
                    int number=input.ReadInt32(), length=input.ReadInt32();
                    if(number<0 || length<1 || length>Limit) return 1;
                    Fill(stream,input,length).GetAwaiter().GetResult();
                    var document=Open(stream).GetAwaiter().GetResult();
                    for(;;) {
                        int index=number&~DetailFlag;
                        if(index<0 || index>=document.PageCount) return 1;
                        byte[] image=Render(document,index,(number&DetailFlag)!=0).GetAwaiter().GetResult();
                        output.Write(image.Length);
                        output.Write(image);
                        output.Flush();
                        try { number=input.ReadInt32(); }
                        catch(EndOfStreamException) { return 0; }
                    }
                }
            } catch(Exception) { return 1; }
        }
        static async Task Fill(InMemoryRandomAccessStream stream,BinaryReader input,int length) {
            using(var writer=new DataWriter(stream)) {
                // Do not retain an extra managed copy of a large PDF.
                while(length>0) {
                    int take=Math.Min(length,1024*1024);
                    byte[] slice=input.ReadBytes(take);
                    if(slice.Length!=take) throw new EndOfStreamException();
                    writer.WriteBytes(slice);
                    await writer.StoreAsync();
                    length-=take;
                }
                writer.DetachStream();
            }
        }
        static async Task<NativePdf.PdfDocument> Open(InMemoryRandomAccessStream stream) {
            stream.Seek(0);
            return await NativePdf.PdfDocument.LoadFromStreamAsync(stream);
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetDpiForSystem();
        static double DisplayScale() {
#if QUICKGLOSS_TEST
            if(Environment.GetEnvironmentVariable("QG_PDF_IGNORE_DPI")=="1") return 1;
#endif
            try { return Math.Max(1,Math.Min(5,GetDpiForSystem()/96.0)); }
            catch(EntryPointNotFoundException) { return 1; }
        }
        static async Task<byte[]> Render(NativePdf.PdfDocument document,int index,bool detail) {
            using(var page=document.GetPage((uint)index))
            using(var output=new InMemoryRandomAccessStream()) {
                // RenderToStreamAsync takes device-independent sizes. For layout
                // detection cap the actual raster, independent of desktop zoom.
                double scale=Math.Min((detail?DetailWidth:1800)/page.Size.Width,
                    (detail?DetailHeight:2700)/page.Size.Height)/DisplayScale();
                var options=new NativePdf.PdfPageRenderOptions {
                    DestinationWidth=(uint)Math.Max(1,page.Size.Width*scale),
                    DestinationHeight=(uint)Math.Max(1,page.Size.Height*scale)
                };
                await page.RenderToStreamAsync(output,options);
                if(output.Size==0 || output.Size>MaxPng) throw new InvalidDataException();
                output.Seek(0);
                using(var reader=new DataReader(output)) {
                    await reader.LoadAsync((uint)output.Size);
                    var png=new byte[reader.UnconsumedBufferLength];
                    reader.ReadBytes(png);
                    return png;
                }
            }
        }
        readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
        readonly CancellationTokenSource closed=new CancellationTokenSource();
        Process worker;
        System.Threading.Timer idle;
        static void Stop(Process process) {
            try { process.Kill(); } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
        }
        void Release() {
            if(idle!=null) { idle.Dispose(); idle=null; }
            if(worker==null) return;
            using(var process=worker) {
                worker=null;
                try { process.StandardInput.BaseStream.Dispose(); } catch(IOException) { }
                try { if(!process.WaitForExit(120)) Stop(process); } catch(InvalidOperationException) { }
                try { process.StandardOutput.BaseStream.Dispose(); } catch(IOException) { }
            }
        }
        internal byte[] Request(byte[] data,int index,CancellationToken token,bool detail) {
            gate.Wait(token);
            try {
                closed.Token.ThrowIfCancellationRequested();
                if(idle!=null) { idle.Dispose();idle=null; }
                for(int attempt=0;;attempt++) {
                    token.ThrowIfCancellationRequested();
#if QUICKGLOSS_TEST
                    if(worker!=null && Environment.GetEnvironmentVariable("QG_PDF_SINGLE_RENDER")=="1") Release();
#endif
                    if(worker!=null && worker.HasExited) Release();
                    bool reuse=worker!=null;
                    if(!reuse) worker=ChildProcesses.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--render-pdf") {
                        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
                    });
                    var live=worker;
                    using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token,closed.Token)) {
                        timeout.CancelAfter(TimeSpan.FromSeconds(35));
                        try {
                            byte[] image;
                            using(timeout.Token.Register(()=>Stop(live)))
                            using(var writer=new BinaryWriter(live.StandardInput.BaseStream,Encoding.UTF8,true))
                            using(var reader=new BinaryReader(live.StandardOutput.BaseStream,Encoding.UTF8,true)) {
                                writer.Write(index|(detail?DetailFlag:0));
                                if(!reuse) { writer.Write(data.Length); writer.Write(data); }
                                writer.Flush();
                                int size=reader.ReadInt32();
                                if(size<=0 || size>MaxPng) throw new InvalidDataException();
                                image=reader.ReadBytes(size);
                                if(image.Length!=size) throw new EndOfStreamException();
                            }
                            timeout.Token.ThrowIfCancellationRequested();
                            // A callback queued during a page change must never
                            // terminate the new preview, even within the same PDF.
                            System.Threading.Timer next=null;
                            next=new System.Threading.Timer(delegate {
                                if(!gate.Wait(0)) return;
                                try { if(idle==next) Release(); }
                                finally { gate.Release(); }
                            },null,20000,Timeout.Infinite);
                            idle=next;
                            return image;
                        } catch(Exception e) {
                            Release();
                            token.ThrowIfCancellationRequested();
                            closed.Token.ThrowIfCancellationRequested();
                            if(attempt!=0 || !reuse || timeout.IsCancellationRequested || !(e is IOException)) throw;
                        }
                    }
                }
            } finally { gate.Release(); }
        }
        public void Dispose() {
            closed.Cancel();
            gate.Wait();
            try { Release(); } finally { gate.Release(); }
        }
    }

    internal sealed partial class PdfSource : IDisposable {
        readonly byte[] data;
        internal byte[] OriginalBytes { get {return data;} }
        readonly PdfDocument pdf;
        internal int Count { get { return pdf.NumberOfPages; } }
        PdfSource(byte[] input) {
            data=input;
            pdf=PdfDocument.Open(input);
            if(pdf.IsEncrypted || pdf.NumberOfPages<1 || pdf.NumberOfPages>50000) {
                pdf.Dispose();
                throw new Problem("请打开未加密、页数在 1 至 50,000 之间的 PDF。");
            }
        }
        readonly PdfPreview preview=new PdfPreview();
        public void Dispose() { preview.Dispose(); pdf.Dispose(); }
        internal static Reading FromPrint(string title,byte[] bytes) {
            if(bytes==null || bytes.Length==0 || bytes.Length>PdfPreview.Limit)
                throw new Problem("网页打印结果为空或超过 160 MB。");
            return new Reading(title,new PdfSource(bytes));
        }
        internal static Reading Open(string path,CancellationToken stop) {
            try {
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(file.Length>PdfPreview.Limit) throw new Problem("PDF 超过 160 MB，请分成较小的文件。");
                    byte[] bytes=new byte[file.Length];
                    for(int pos=0;pos<bytes.Length;) {
                        stop.ThrowIfCancellationRequested();
                        int n=file.Read(bytes,pos,Math.Min(65536,bytes.Length-pos));
                        if(n==0) throw new EndOfStreamException();
                        pos+=n;
                    }
                    stop.ThrowIfCancellationRequested();
                    return new Reading(Path.GetFileName(path),new PdfSource(bytes));
                }
            } catch(UglyToad.PdfPig.Exceptions.PdfDocumentEncryptedException) {
                throw new Problem("此 PDF 有密码保护，请使用有权限读取的未加密文件。");
            } catch(Problem) { throw; }
              catch(OperationCanceledException) { throw; }
              catch(Exception) { throw new Problem("无法打开 PDF。请检查文件是否损坏、加密或无法读取。"); }
        }

        // The WPF sheet and the layout pass often request the same page
        // concurrently. Share that render, with a bounded, document-local cache.
        sealed class PreviewSlot {
            internal readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);
            internal int Index=-1;
            internal byte[] Data;
        }
        readonly PreviewSlot[] previews={new PreviewSlot(),new PreviewSlot(),new PreviewSlot()};
        readonly PreviewSlot detailPage=new PreviewSlot();
        internal byte[] Render(int index,CancellationToken token,bool detail=false) {
            if(index<0 || index>=50000) throw new ArgumentOutOfRangeException("index");
            // A zoomed crop must never evict, replace or enlarge a layout
            // raster. Cache just one compressed detail page, never its pixels.
            var slot=detail?detailPage:previews[index%previews.Length];
            slot.Gate.Wait(token);
            try {
                if(slot.Index==index && slot.Data!=null) return slot.Data;
                var png=preview.Request(data,index,token,detail);
                slot.Index=index;
                slot.Data=png.Length<=(detail?9:6)*1024*1024?png:null;
                return png;
            } finally { slot.Gate.Release(); }
        }

        internal static BitmapSource DecodeImage(byte[] data) {
            using(var stream=new MemoryStream(data,false)) {
                // BitmapFrame can retain a decoder with thread affinity.
                // Eagerly load and freeze the image on the worker so the UI
                // can safely create its own transformed crops.
                var image=new BitmapImage();
                image.BeginInit();
                image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
        // Fall back only on a rendering failure. Never make another
        // request after the reader closed or the caller cancelled.
        internal BitmapSource PageImage(int index,CancellationToken token,bool detail) {
            token.ThrowIfCancellationRequested();
            if(detail) {
                try {
                    var image=DecodeImage(Render(index,token,true));
                    token.ThrowIfCancellationRequested();
                    return image;
                } catch(Exception e) {
                    if(!(e is IOException || e is InvalidDataException || e is FileFormatException ||
                        e is NotSupportedException || e is ArgumentException)) throw;
                    token.ThrowIfCancellationRequested();
                }
            }
            return DecodeImage(Render(index,token));
        }

        static readonly Regex bullet=new Regex(@"^(?:[•●▪◆◦]|(?:\d{1,3}[.)、]|[-–])\s)");
        static readonly Regex cjkSpaces=new Regex(@"(?<=[\u3000-\u9fff\uff00-\uffef]) +(?=[\u3000-\u9fff\uff00-\uffef])");
        static readonly Regex sentenceEnd=new Regex(@"[.!?。！？：:;；][”“’'""）)]?$");
        static double Size(TextLine line) {
            var sizes=line.Words.SelectMany(w=>w.Letters).Select(l=>l.PointSize).Where(s=>s>0).OrderBy(s=>s).ToArray();
            return sizes.Length>0?sizes[sizes.Length/2]:Math.Max(1,line.BoundingBox.Height);
        }
        // A PDF line break usually means wrapping. A new block, indentation, extra
        // leading, a short terminal line or a change of type size can start a paragraph.
        static bool Break(TextLine prev,TextLine line,double prevSize,double size,double width) {
            var a=prev.BoundingBox; var b=line.BoundingBox;
            if(bullet.IsMatch(line.Text) || Math.Abs(size-prevSize)>size*.18) return true;
            if(a.Bottom-b.Bottom>size*1.62 || b.Left-a.Left>size*1.1) return true;
            return sentenceEnd.IsMatch(prev.Text.TrimEnd()) &&
                (a.Width<width*.87 || b.Left-a.Left>size*.5);
        }
        // An explicit hyphen at a line end can belong to a compound
        // (RNA-binding, T-cell, dose-dependent). A discretionary soft
        // hyphen is always removed. Limit the look-back on long pages.
        static bool KeepHyphen(StringBuilder paragraph,string next) {
            int end=paragraph.Length-1,start=end;
            while(start>0 && end-start<24 && Char.IsLetterOrDigit(paragraph[start-1])) start--;
            string left=paragraph.ToString(start,end-start);
            if(Regex.IsMatch(left,@"^[A-Z][A-Z0-9]*$|^[A-Za-z]+\d+$")) return true;
            if(left.Length>=3 && ReadingLanguage.CompoundEnding.IsMatch(next)) return true;
            return Regex.IsMatch(left+"-"+next.Substring(0,Math.Min(16,next.Length)),
                @"(?i)^(?:follow-up|well-(?:known|defined|being)|time-(?:course|point)|case-control|real-time|double-blind|meta-analysis|dose-response|multi-center)\b");
        }
        internal static void AppendLine(StringBuilder para,string line) {
            line=cjkSpaces.Replace(line.Trim(),"");
            if(line.Length==0) return;
            if(para.Length>0) {
                char last=para[para.Length-1];
                if(last=='\u00ad') para.Length--;
                else if(last=='-' && para.Length>1 && Char.IsLetter(para[para.Length-2]) && Char.IsLower(line[0]) && !KeepHyphen(para,line)) para.Length--;
                else if(last!='-' && (last<'\u3000' || line[0]<'\u3000')) para.Append(' ');
            }
            para.Append(line);
        }
        internal void RebuildLayer(int index,CancellationToken stop,List<PdfRun> layer) {
            stop.ThrowIfCancellationRequested();
            Physical(index,stop,layer,null,true);
        }
        List<Passage> Physical(int index,CancellationToken stop,List<PdfRun> layer=null,UglyToad.PdfPig.Content.Page known=null,bool onlyLayer=false) {
            var page=known??pdf.GetPage(index+1);
            var rows=new List<Passage>();
            stop.ThrowIfCancellationRequested();
            if(page.Letters.Count==0) {
                if(onlyLayer) return rows;
                // Vector-only artwork can have its caption on the following page.
                // A scan without this independent evidence keeps the OCR prompt.
                if(page.Width>0 && page.Height>0 && (page.NumberOfImages>0 || page.Paths.Count>=150)) {
                    var lines=new List<Line>();
                    if(WholeArtwork(page,lines,new Artwork(page,0,stop),stop))
                        rows.Add(new Passage(1,""){Figure=lines[0].Figure,Bounds=lines[0].Box});
                }
                return rows;
            }
            if(page.Letters.Count>125000) throw new Problem("本页文字对象过多，无法安全分段。");
            // Use a common baseline and persistent column gutters for horizontal text.
            // Keep the general layout detector for rotated or vertical writing.
            var flowing=ReadHorizontal(page,stop,layer,onlyLayer);
            if(flowing!=null) return GroupLabels(flowing);
            // A rotated page may reject horizontal flow after collecting hit
            // targets. Do not expose both the speculative lines and fallback words.
            if(layer!=null) layer.Clear();
            var words=page.GetWords(NearestNeighbourWordExtractor.Instance).ToList();
            if(words.Count==0) return rows;
            stop.ThrowIfCancellationRequested();
            var cut=new RecursiveXYCut(new RecursiveXYCut.RecursiveXYCutOptions {
                MinimumWidth=page.Width*.12, MaxDegreeOfParallelism=2
            });
            var blocks=cut.GetBlocks(words);
            var sorted=blocks.Count<=250?UnsupervisedReadingOrderDetector.Instance.Get(blocks):blocks;
            var sizes=page.Letters.Select(c=>c.PointSize).OrderBy(x=>x).ToArray();
            double median=sizes[sizes.Length/2];
            foreach(var block in sorted) {
                stop.ThrowIfCancellationRequested();
                var text=new StringBuilder();
                Rect box=Rect.Empty;
                TextLine last=null;
                double prevSize=0;
                Action commit=delegate {
                    string source=text.ToString().Trim();
                    if(source.Length>0)
                        rows.Add(new Passage(rows.Count+1,source,prevSize>median*1.17 && source.Length<240) {Bounds=box});
                    text.Clear();
                    box=Rect.Empty;
                };
                foreach(var line in block.TextLines) {
                    if(layer!=null && page.Width>0 && page.Height>0) foreach(var word in line.Words) {
                        var area=word.BoundingBox;
                        layer.Add(new PdfRun {Text=word.Text, Box=new Rect(new Point(area.Left/page.Width,1-area.Top/page.Height),
                            new Point(area.Right/page.Width,1-area.Bottom/page.Height))});
                    }
                    double size=Size(line);
                    if(last!=null && Break(last,line,prevSize,size,block.BoundingBox.Width)) commit();
                    AppendLine(text,line.Text);
                    var b=line.BoundingBox;
                    if(page.Width>0 && page.Height>0)
                        box.Union(new Rect(new Point(b.Left/page.Width,1-b.Top/page.Height),
                                           new Point(b.Right/page.Width,1-b.Bottom/page.Height)));
                    last=line; prevSize=size;
                }
                commit();
            }
            return GroupLabels(rows);
        }
    }
}

