using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace QuickGloss {
    // The exchange format has no dependency on a Windows account or the library.
    // Only an explicit content manifest, image bytes and (for PDFs) the original
    // PDF travel with it. Never extract paths or follow URLs from a shared file.
    internal sealed class ReadingFile {
        public int Version;
        public string Title;
        public List<string[]> Terms;
        public bool OriginalPdf,Bilingual;
        public List<List<SavedParagraph>> Pages;
        internal readonly Dictionary<string,BitmapSource> Pictures=new Dictionary<string,BitmapSource>();
        // Ephemeral print geometry. Shared PDF files always retain their
        // original bytes and reconstruct the layout locally on open.
        internal readonly Dictionary<SavedParagraph,PdfTable> Tables=new Dictionary<SavedParagraph,PdfTable>();
        internal byte[] Original;
        const int MaxManifest=32*1024*1024,MaxArchive=256*1024*1024;
        const long MaxPixels=100000000;
        static JavaScriptSerializer Json() {return new JavaScriptSerializer {MaxJsonLength=MaxManifest,RecursionLimit=20};}
        // Earlier imports sometimes put a numbered caption in the next
        // paragraph. Reattach only an explicitly labelled matching figure.
        static readonly Regex FigureNumber=new Regex(@"^(?:Figure|Fig\.?|图)\s*(S?\d+[a-z]?)(?=[\s.:：]|$)",RegexOptions.IgnoreCase);
        static bool AttachCaption(SavedParagraph last,SavedParagraph item) {
            if(last==null || last.Image==null || item.Image!=null || last.Output!=null ||
                !String.IsNullOrWhiteSpace(last.Source) || item.Source==null) return false;
            var figure=FigureNumber.Match(last.Label??"");
            var caption=FigureNumber.Match(item.Source);
            if(!figure.Success || !caption.Success || !String.Equals(figure.Groups[1].Value,caption.Groups[1].Value,StringComparison.OrdinalIgnoreCase)) return false;
            last.Source=item.Source; last.Output=item.Output; last.Marks=item.Marks;
            return true;
        }
        // For a reflowed PDF the WebView needs PNG bytes, not a second
        // collection of decoded bitmaps. Flatten each crop before moving
        // to the next page. The exchange format has no extra copies.
        internal readonly Dictionary<string,byte[]> PrintImages=new Dictionary<string,byte[]>();
        sealed class PrintClip {
            internal string Name;
            internal int Page;
            internal ArticleFigure Figure;
            internal double Estimate {
                get {
                    var r=Figure.Crop;
                    if(r.IsEmpty) return MaxPixels;
                    return (PdfPreview.DetailWidth*r.Width+3)*(PdfPreview.DetailHeight*r.Height+3);
                }
            }
        }
        void CapturePrintImages(PdfSource pdf,List<PrintClip> clips,CancellationToken stop) {
            // A large atlas should not suddenly hit the existing pixel
            // limit just because a small paper now gets finer labels.
            bool detail=clips.Sum(c=>c.Estimate)<=MaxPixels;
            long pixels=0;
            foreach(var group in clips.GroupBy(c=>c.Page)) {
                stop.ThrowIfCancellationRequested();
                BitmapSource page=null;
                foreach(var clip in group) {
                    stop.ThrowIfCancellationRequested();
                    var figure=clip.Figure;
                    var image=figure.Picture;
                    if(!figure.Crop.IsEmpty && (detail || image==null)) {
                        if(page==null) page=pdf.PageImage(group.Key,stop,detail);
                        image=PdfSource.CropFigure(page,figure)??image;
                    }
                    if(image==null) throw new Problem("无法导出第 "+(group.Key+1)+" 页插图。");
                    pixels+=(long)image.PixelWidth*image.PixelHeight;
                    if(pixels>MaxPixels) throw new Problem("插图过多，超出单份文档的导出上限。");
                    PrintImages.Add(clip.Name,Png(image));
                }
            }
        }
        internal static async Task<ReadingFile> Capture(Reading article,bool both,CancellationToken stop,bool pdfOutput=false) {
            var file=new ReadingFile {Version=1,Title=article.Bookmark==null?article.Title:article.Bookmark.Title,
                OriginalPdf=article.Pdf!=null, Bilingual=both,Pages=new List<List<SavedParagraph>>()};
            if(article.Pdf!=null) file.Original=article.Pdf.OriginalBytes;
            long pixels=0;
            var clips=new List<PrintClip>();
            SavedParagraph previous=null;
            for(int i=0;i<article.Count;i++) {
                stop.ThrowIfCancellationRequested();
                var page=await article.Page(i,stop);
                var saved=new List<SavedParagraph>();
                foreach(var row in page) {
                    var item=SavedParagraph.Capture(row);
                    if(!both) {
                        item.Output=null;
                        if(item.Marks!=null) {
                            item.Marks.RemoveAll(m=>m.Left<0);
                            foreach(var m in item.Marks) m.Put(true,-1,0);
                        }
                    }
                    if(pdfOutput && row.HasTable) file.Tables.Add(item,row.Figure.Table);
                    if(row.HasFigure && !row.WebTable && (!file.OriginalPdf || pdfOutput)) {
                        item.Image="";
                        var picture=row.Figure.Picture;
                        if(file.OriginalPdf) {
                            item.Image="images/"+clips.Count+".png";
                            clips.Add(new PrintClip{Page=i,Name=item.Image,Figure=row.Figure});
                        } else if(picture!=null) {
                            pixels+=(long)picture.PixelWidth*picture.PixelHeight;
                            if(pixels>MaxPixels) throw new Problem("插图过多，超出单份文档的导出上限。");
                            if(!picture.IsFrozen) {picture=picture.Clone(); picture.Freeze();}
                            item.Image="images/"+file.Pictures.Count+".png";
                            file.Pictures.Add(item.Image,picture);
                        }
                    }
                    if(AttachCaption(previous,item)) continue;
                    saved.Add(item);
                    previous=item;
                }
                file.Pages.Add(saved);
            }
            if(clips.Count>0) await Task.Run(()=>file.CapturePrintImages(article.Pdf,clips,stop),stop);
            return file;
        }
        internal static byte[] Png(BitmapSource image) {
            using(var buffer=new MemoryStream()) {
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image,null,null,null));
                encoder.Save(buffer);
                return buffer.ToArray();
            }
        }
        static void Entry(ZipArchive zip,string name,byte[] bytes,int max) {
            if(bytes.Length>max) throw new Problem("文档或插图超过分享文件大小上限。");
            var entry=zip.CreateEntry(name,CompressionLevel.Optimal);
            using(var stream=entry.Open()) stream.Write(bytes,0,bytes.Length);
        }
        internal void Write(string path,CancellationToken stop) {
            using(var stream=File.Create(path))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)) {
                Entry(zip,"quickgloss.json",Encoding.UTF8.GetBytes(Json().Serialize(this)),MaxManifest);
                if(OriginalPdf) Entry(zip,"original.pdf",Original,PdfPreview.Limit);
                foreach(var pair in Pictures) {
                    stop.ThrowIfCancellationRequested();
                    Entry(zip,pair.Key,Png(pair.Value),32*1024*1024);
                }
            }
            if(new FileInfo(path).Length>MaxArchive) throw new Problem("QuickGloss 分享文件超过 256 MB。");
        }
        static byte[] ReadBytes(ZipArchive zip,string name,int limit) {
            var entry=zip.GetEntry(name);
            if(entry==null || entry.Length<1 || entry.Length>limit) throw new InvalidDataException();
            using(var input=entry.Open())
            using(var buffer=new MemoryStream()) {
                var block=new byte[65536];
                int n;
                while((n=input.Read(block,0,block.Length))>0) {
                    if(buffer.Length+n>limit) throw new InvalidDataException();
                    buffer.Write(block,0,n);
                }
                if(buffer.Length!=entry.Length) throw new InvalidDataException();
                return buffer.ToArray();
            }
        }
        internal static Reading Open(string path,CancellationToken stop) {
            try {
                using(var stream=File.OpenRead(path)) {
                    if(stream.Length>MaxArchive) throw new InvalidDataException();
                    using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
                        var bytes=ReadBytes(zip,"quickgloss.json",MaxManifest);
                        var file=Json().Deserialize<ReadingFile>(Encoding.UTF8.GetString(bytes));
                        if(file==null || file.Version!=1) throw new Problem("无法识别分享文件版本，请检查 QuickGloss 是否需要更新。");
                        return file.Restore(zip,stop);
                    }
                }
            } catch(Problem) {throw;}
              catch(OperationCanceledException) {throw;}
              catch(Exception) {throw new Problem("无法读取 QuickGloss 文件，请确认文件完整且格式正确。");}
        }
        Reading Restore(ZipArchive zip,CancellationToken stop) {
            if(String.IsNullOrWhiteSpace(Title) || Pages==null || Pages.Count==0 || Pages.Count>50000) throw new InvalidDataException();
            if(Terms!=null && (!Bilingual || Terms.Count>5000 || Terms.Any(t=>t==null || t.Length!=2 || t.Any(String.IsNullOrWhiteSpace)
                || t[0].Length>200 || t[1].Length>2000 || t.Any(s=>s.Any(Char.IsControl))))) throw new InvalidDataException();
            var rows=new List<Passage>();
            long pixels=0;
            int number=0;
            foreach(var group in Pages) foreach(var item in group) {
                stop.ThrowIfCancellationRequested();
                item.Validate();
                if(OriginalPdf) continue;
                var p=new Passage(rows.Count+1,item.Source,item.Level>0){Level=item.Level,Byline=item.Byline,DisplayMath=item.DisplayMath,
                        MathRuns=InlineMath.Valid(item.Source,item.MathRuns)?item.MathRuns:null};
                item.RestoreGrid(p);
                if(item.Output!=null) p.RestoreOutput(item.Output);
                p.Marks=item.Marks;
                if(item.Image!=null) {
                    var figure=new ArticleFigure {Label=item.Label??"插图",Height=ArticleFigure.IsEquationLabel(item.Label)?32:Math.Min(530,Math.Max(100,item.Height))};
                    if(item.Image.Length==0) figure.Set(null,"分享文件未包含此插图");
                    else {
                        string name="images/"+number+++".png";
                        if(item.Image!=name) throw new InvalidDataException();
                        using(var bytes=new MemoryStream(ReadBytes(zip,name,32*1024*1024))) {
                            var image=WebSource.DecodeImage(bytes,32*1024*1024);
                            pixels+=(long)image.PixelWidth*image.PixelHeight;
                            if(pixels>MaxPixels) throw new InvalidDataException();
                            figure.Set(image,null);
                        }
                    }
                    p.Figure=figure;
                }
                rows.Add(p);
            }
            if(!OriginalPdf) {
                if(rows.Count==0 || rows.Count>50000) throw new InvalidDataException();
                return new Reading(Title,rows){Shared=true,ImportedTerms=Terms};
            }
            var reading=PdfSource.FromPrint(Title,ReadBytes(zip,"original.pdf",PdfPreview.Limit));
            if(reading.Count!=Pages.Count) {reading.Close(); throw new InvalidDataException();}
            reading.Shared=true;reading.ImportedTerms=Terms;
            reading.SharedPdf=Pages;
            return reading;
        }
    }
}
