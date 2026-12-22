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
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using Windows.Storage.Streams;
using NativePdf=Windows.Data.Pdf;

namespace QuickGloss {
    // On some Windows 10 builds the native PDF component can hang during WPF
    // shutdown. A short-lived copy of this executable renders just one page.
    // The two redirected pipes carry the bytes without filenames or temp files.
    internal static class PdfPreview {
        internal const int Limit=160*1024*1024;
        internal static int Run() {
            try {
                using(var input=new BinaryReader(Console.OpenStandardInput()))
                using(var output=new BinaryWriter(Console.OpenStandardOutput())) {
                    int number=input.ReadInt32(), length=input.ReadInt32();
                    if(number<0 || length<1 || length>Limit) return 1;
                    var data=input.ReadBytes(length);
                    if(data.Length!=length) return 1;
                    byte[] image=Render(data,number).GetAwaiter().GetResult();
                    output.Write(image.Length);
                    output.Write(image);
                    return 0;
                }
            } catch(Exception) { return 1; }
        }
        static async Task<byte[]> Render(byte[] data,int index) {
            using(var input=new InMemoryRandomAccessStream()) {
                using(var writer=new DataWriter(input)) {
                    writer.WriteBytes(data);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                input.Seek(0);
                var document=await NativePdf.PdfDocument.LoadFromStreamAsync(input);
                using(var page=document.GetPage((uint)index))
                using(var output=new InMemoryRandomAccessStream()) {
                    double scale=Math.Min(1800/page.Size.Width,2700/page.Size.Height);
                    var options=new NativePdf.PdfPageRenderOptions {
                        DestinationWidth=(uint)Math.Max(1,page.Size.Width*scale),
                        DestinationHeight=(uint)Math.Max(1,page.Size.Height*scale)
                    };
                    await page.RenderToStreamAsync(output,options);
                    output.Seek(0);
                    using(var reader=new DataReader(output)) {
                        await reader.LoadAsync((uint)output.Size);
                        var png=new byte[reader.UnconsumedBufferLength];
                        reader.ReadBytes(png);
                        return png;
                    }
                }
            }
        }
        static void Stop(Process process) {
            try { process.Kill(); } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
        }
        internal static byte[] Request(byte[] data,int index,CancellationToken token) {
            var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--render-pdf") {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            };
            token.ThrowIfCancellationRequested();
            using(var worker=Process.Start(info))
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            using(timeout.Token.Register(()=>Stop(worker))) {
                timeout.CancelAfter(TimeSpan.FromSeconds(35));
                try {
                    using(var writer=new BinaryWriter(worker.StandardInput.BaseStream)) {
                        writer.Write(index); writer.Write(data.Length); writer.Write(data);
                    }
                    using(var reader=new BinaryReader(worker.StandardOutput.BaseStream)) {
                        int size=reader.ReadInt32();
                        if(size<=0 || size>32*1024*1024) throw new InvalidDataException();
                        var image=reader.ReadBytes(size);
                        if(image.Length!=size) throw new EndOfStreamException();
                        return image;
                    }
                } finally { if(!worker.WaitForExit(1500)) Stop(worker); }
            }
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
        public void Dispose() { pdf.Dispose(); }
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

        internal byte[] Render(int index,CancellationToken token) { return PdfPreview.Request(data,index,token); }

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
        internal static void AppendLine(StringBuilder para,string line) {
            line=cjkSpaces.Replace(line.Trim(),"");
            if(line.Length==0) return;
            if(para.Length>0) {
                char last=para[para.Length-1];
                if(last=='\u00ad') para.Length--;
                else if(last=='-' && para.Length>1 && Char.IsLetter(para[para.Length-2]) && Char.IsLower(line[0])) para.Length--;
                else if(last!='-' && (last<'\u3000' || line[0]<'\u3000')) para.Append(' ');
            }
            para.Append(line);
        }
        internal List<Passage> Extract(int index,CancellationToken stop,List<PdfRun> layer=null) {
            var page=pdf.GetPage(index+1);
            var rows=new List<Passage>();
            stop.ThrowIfCancellationRequested();
            if(page.Letters.Count==0) return rows;
            if(page.Letters.Count>125000) throw new Problem("本页文字对象过多，无法安全分段。");
            // Use a common baseline and persistent column gutters for horizontal text.
            // Keep the general layout detector for rotated or vertical writing.
            var flowing=ReadHorizontal(page,stop,layer);
            if(flowing!=null) return GroupLabels(flowing);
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

