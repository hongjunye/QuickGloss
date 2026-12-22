using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using SegmentKey=System.Tuple<QuickGloss.Provider,string,string,int,QuickGloss.TranslationMode,string>;

namespace QuickGloss {
    internal static class ReaderLibraries {
        static readonly Dictionary<string,Assembly> cache=new Dictionary<string,Assembly>();
        internal static void Register() {
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs args) {
                string name=new AssemblyName(args.Name).Name;
                lock(cache) {
                    Assembly lib;
                    if(cache.TryGetValue(name,out lib)) return lib;
                    using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name+".dll")) {
                        if(s==null) return null;
                        using(var input=new BinaryReader(s)) lib=Assembly.Load(input.ReadBytes((int)s.Length));
                        return cache[name]=lib;
                    }
                }
            };
        }
    }

    // One in-memory index per open document. It only contains completed
    // requests. The reader clears it when credentials change or it is paused.
    internal sealed class PassageMemory {
        const int Limit=1024;
        readonly Dictionary<SegmentKey,string> results=new Dictionary<SegmentKey,string>();
        readonly Queue<SegmentKey> order=new Queue<SegmentKey>();
        static SegmentKey Key(Options o,string part) {
            return Tuple.Create(o.Service,o.BaseUrl,o.Model,o.Direction,o.DefaultMode,part);
        }
        internal string Get(Options o,string part) {
            string value;
            return results.TryGetValue(Key(o,part),out value)?value:null;
        }
        internal void Add(Options o,string part,string value) {
            var key=Key(o,part);
            if(!results.ContainsKey(key)) {
                if(order.Count>=Limit) results.Remove(order.Dequeue());
                order.Enqueue(key);
            }
            results[key]=value;
        }
        internal void Clear() { order.Clear(); results.Clear(); }
    }

    // One displayed row is always one source paragraph, even when several API calls are needed.
    internal sealed partial class Passage : INotifyPropertyChanged {
        public string Number { get; private set; }
        public string Source { get; private set; }
        public bool Heading { get; private set; }
        public int Level { get; internal set; }
        public string Byline { get; internal set; }
        public ArticleFigure Figure { get; internal set; }
        public bool Translatable { get { return !String.IsNullOrWhiteSpace(Source); } }
        public string Output { get; private set; }
        public string Display { get { return Output??Source; } }
        bool showOriginal;
        public bool HasFigure { get { return Figure!=null; } }
        public string CaptionText { get { return Done && !showOriginal?Output:Source; } }
        internal bool ChineseCaption { get { return HasFigure && Regex.IsMatch(Source,@"[\u3400-\u9fff]"); } }
        public string CaptionAction {
            get {
                if(Running) return "翻译中…";
                if(Error!=null) return "重试";
                if(Done && showOriginal) return "查看译文";
                if(Done) return ChineseCaption?"中文原文":"英文原文";
                return ChineseCaption?"译成英文":"译成中文";
            }
        }
        internal void ToggleCaption() {
            if(!Done) return;
            showOriginal=!showOriginal;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
        }
        public bool Done { get; private set; }
        public bool Running { get; private set; }
        public string Error { get; private set; }
        internal System.Windows.Rect Bounds=System.Windows.Rect.Empty;
        internal System.Windows.Rect Continuation=System.Windows.Rect.Empty;
        public event PropertyChangedEventHandler PropertyChanged;

        internal Passage(int index,string text,bool heading=false) {
            Number=index.ToString("00");
            Source=text;
            Heading=heading;
        }
        internal void Set(string result=null,bool done=false,string error=null) {
            ReconcileMarks(result,done);
            showOriginal=false;
            Output=result;
            Done=done;
            Running=result!=null && !done;
            Error=error;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
        }
        internal static IEnumerable<string> Parts(string text) {
            int start=0;
            while(text.Length-start>TextRules.Limit) {
                int end=start+TextRules.Limit;
                int cut=end;
                for(;cut>start+TextRules.Limit/2;cut--) {
                    char ch=text[cut-1];
                    if("。！？\n".IndexOf(ch)>=0 || (".!?".IndexOf(ch)>=0 && Char.IsWhiteSpace(text[cut]))) break;
                }
                if(cut<=start+TextRules.Limit/2) {
                    for(cut=end;cut>start+TextRules.Limit/2;cut--)
                        if(Char.IsWhiteSpace(text[cut-1]) || "，；、".IndexOf(text[cut-1])>=0) break;
                    if(cut<=start+TextRules.Limit/2) cut=end;
                }
                if(Char.IsHighSurrogate(text[cut-1])) cut--;
                string part=text.Substring(start,cut-start).Trim();
                if(part.Length>0) yield return part;
                start=cut;
            }
            string last=text.Substring(start).Trim();
            if(last.Length>0) yield return last;
        }
        // Only pass through entire non-prose rows. In particular, never strip
        // numbers or citations from text that the translator needs to see.
        static readonly Regex Verbatim=new Regex(
            @"\A(?:[+\-−]?[0-9][0-9.,%+\-−–/ :]*|https?://[\x21-\x7e]+|(?:doi:\s*)?10\.[0-9]{4,9}/[\x21-\x7e]+)\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal async Task Translate(TranslationClient api,Options options,CancellationToken token,PassageMemory memory=null) {
            token.ThrowIfCancellationRequested();
            TextRules.CheckSecrets(Source,options);
            if(Verbatim.IsMatch(Source.Trim())) { Set(Source,true); return; }
            string complete="";
            foreach(string part in Parts(Source)) {
                token.ThrowIfCancellationRequested();
                string prefix=complete;
                if(prefix.Length>0 && prefix[prefix.Length-1]<128) prefix+=" ";
                string cached=memory==null?null:memory.Get(options,part);
                if(cached!=null) { complete=prefix+cached; continue; }
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    timeout.CancelAfter(TimeSpan.FromSeconds(90));
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    bool accepting=true;
                    var progress=new Progress<string>(s=>{
                        if(accepting && !token.IsCancellationRequested) Set(prefix+s);
                    });
                    try {
                        string answer=await api.Translate(options,part,s=>{
                            if(watch.ElapsedMilliseconds<70) return;
                            watch.Restart();
                            ((IProgress<string>)progress).Report(s);
                        },timeout.Token);
                        timeout.Token.ThrowIfCancellationRequested();
                        if(memory!=null) memory.Add(options,part,answer);
                        complete=prefix+answer;
                        Set(complete);
                    } finally { accepting=false; }
                }
            }
            token.ThrowIfCancellationRequested();
            Set(complete,true);
        }
    }

    internal sealed class Reading {
        internal readonly string Title;
        internal readonly PdfSource Pdf;
        internal Uri ArticleUrl;
        internal bool Shared;
        internal List<List<SavedParagraph>> SharedPdf;
        internal string MetaKeywords;
        internal Favorite Bookmark;
        internal IEnumerable<Passage> AllRows { get { return pages.Where(p=>p!=null).SelectMany(p=>p); } }
        internal readonly int Count;
        internal readonly PassageMemory Memory=new PassageMemory();
        readonly List<Passage>[] pages;
        List<PdfRun> firstLayer;
        internal Reading(string title,PdfSource pdf) {
            Title=title; Pdf=pdf;
            Count=pdf.Count;
            pages=new List<Passage>[Count];
        }
        internal Reading(string title,List<Passage> rows) {
            Title=title;
            // Keep ordinary articles continuous. Bound the live WPF tree on very large sites.
            const int limit=240;
            Count=(rows.Count+limit-1)/limit;
            pages=new List<Passage>[Count];
            for(int i=0;i<Count;i++) pages[i]=rows.GetRange(i*limit,Math.Min(limit,rows.Count-i*limit));
        }
        internal Task<List<Passage>> Page(int index,CancellationToken token,List<PdfRun> layer=null) {
            token.ThrowIfCancellationRequested();
            if(pages[index]!=null && layer==null) return Task.FromResult(pages[index]);
            return Task.Run(()=>{
                lock(pages) {
                    token.ThrowIfCancellationRequested();
                    // Character positions live only for resident sheets. Rebuild
                    // on return to a page without replacing translated passages.
                    if(pages[index]==null) {
                        var positions=index==0 && layer==null?new List<PdfRun>():layer;
                        var extracted=Pdf.Extract(index,token,positions);
                        if(SharedPdf!=null && SharedPdf[index]!=null) {
                            var saved=SharedPdf[index];
                            for(int j=0;j<Math.Min(saved.Count,extracted.Count);j++) {
                                var row=extracted[j];
                                if(row.Source!=saved[j].Source) continue;
                                if(saved[j].Output!=null) row.Set(saved[j].Output,true);
                                row.Marks=saved[j].Marks;
                            }
                            SharedPdf[index]=null;
                        }
                        pages[index]=extracted;
                        if(positions!=layer) firstLayer=positions;
                    } else if(layer!=null && index==0 && firstLayer!=null) {
                        layer.AddRange(firstLayer); firstLayer=null;
                    }
                    else if(layer!=null) Pdf.Extract(index,token,layer);
                    return pages[index];
                }
            },token);
        }
        internal IEnumerable<Passage> Outline {
            get { return pages.SelectMany(p=>p).Where(r=>r.Heading || r.HasFigure); }
        }
        internal int PageOf(Passage row) { return Array.FindIndex(pages,p=>p.Contains(row)); }
        internal void Reset() {
            Memory.Clear();
            foreach(var page in pages) if(page!=null) foreach(var row in page) row.Set();
        }
        internal void Close() {
            Memory.Clear();
            if(Pdf!=null) Task.Run(()=>{lock(pages) Pdf.Dispose();});
        }
    }

    internal static partial class WebSource {
        const int MaxBytes=6*1024*1024;
        static readonly HttpClient client=new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,
            AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate
        });
        internal static Uri Address(string input) {
            Uri uri;
            if(!Uri.TryCreate(input.Trim(),UriKind.Absolute,out uri) ||
                (uri.Scheme!=Uri.UriSchemeHttps && uri.Scheme!=Uri.UriSchemeHttp) ||
                uri.UserInfo.Length!=0 || String.IsNullOrEmpty(uri.Host))
                throw new Problem("请输入完整的 http:// 或 https:// 网页地址，不要包含账号和密码。");
            return uri;
        }
        // Website requests never share headers, cookies or credentials with the translation API.
        internal static async Task<Reading> Load(string input,CancellationToken token,HttpClient http=null) {
            Uri uri=Address(input);
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(35));
                var stop=deadline.Token;
                for(int n=0;n<7;n++) {
                    using(var request=new HttpRequestMessage(HttpMethod.Get,uri)) {
                        request.Headers.UserAgent.ParseAdd(Agent);
                        request.Headers.Accept.ParseAdd("text/html, application/xhtml+xml");
                        using(var res=await (http??client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false))
                        using(stop.Register(()=>res.Dispose())) {
                            int code=(int)res.StatusCode;
                            if(code>=300 && code<400 && res.Headers.Location!=null) {
                                Uri next=Address(new Uri(uri,res.Headers.Location).AbsoluteUri);
                                if(uri.Scheme=="https" && next.Scheme!="https") throw new Problem("网页重定向到了不安全的 HTTP 地址。");
                                uri=next;
                                continue;
                            }
                            if(code==403 || code==401) throw new WebAccess("网站拒绝直接读取（HTTP "+code+"）。");
                            if(!res.IsSuccessStatusCode) throw new Problem("网页返回 HTTP "+code+"，请检查地址和访问权限。");
                            var type=res.Content.Headers.ContentType;
                            if(type!=null && !String.Equals(type.MediaType,"text/html",StringComparison.OrdinalIgnoreCase) &&
                               !String.Equals(type.MediaType,"application/xhtml+xml",StringComparison.OrdinalIgnoreCase))
                                throw new Problem("该地址没有返回 HTML 网页。PDF 请下载后从本地打开。");
                            const string sizeError="网页过大，请选择小于 6 MB 的 HTML 页面。";
                            if(res.Content.Headers.ContentLength>MaxBytes) throw new Problem(sizeError);
                            using(var data=new MemoryStream())
                            using(var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false)) {
                                var buffer=new byte[16384];
                                int read;
                                while((read=await stream.ReadAsync(buffer,0,buffer.Length,stop).ConfigureAwait(false))>0) {
                                    if(data.Length+read>MaxBytes) throw new Problem(sizeError);
                                    data.Write(buffer,0,read);
                                }
                                stop.ThrowIfCancellationRequested();
                                string html=Decode(data.ToArray(),type==null?null:type.CharSet);
                                return Parse(html,uri,stop,Address(input));
                            }
                        }
                    }
                }
            }
            throw new Problem("网页重定向次数过多。");
        }
        internal static string Decode(byte[] data,string charset) {
            if(String.IsNullOrWhiteSpace(charset)) {
                var header=Encoding.ASCII.GetString(data,0,Math.Min(data.Length,8192));
                charset=Regex.Match(header,@"(?i)<meta\b[^>]*?\bcharset\s*=\s*['""]?\s*([\w.-]+)").Groups[1].Value;
            }
            Encoding enc=Encoding.UTF8;
            string label=charset.Trim(' ','\'','"').ToLowerInvariant();
            if(label=="gb2312" || label=="gbk") label="gb18030";
            if(label.Length>0) try { enc=Encoding.GetEncoding(label); } catch(ArgumentException) { }
            using(var input=new StreamReader(new MemoryStream(data),enc,true)) return input.ReadToEnd();
        }

        static readonly HashSet<string> skip=new HashSet<string>(
            "head script style noscript template svg canvas nav aside footer form select textarea button iframe object audio video dialog".Split(' '));
        static readonly HashSet<string> blocks=new HashSet<string>(
            "address article blockquote caption dd details div dl dt figcaption figure h1 h2 h3 h4 h5 h6 header hr li main ol p pre section summary table tr ul".Split(' '));
        static readonly Regex hidden=new Regex(@"(?i)(?:display\s*:\s*none|visibility\s*:\s*hidden)");
        static string Clean(string text) { return Regex.Replace(WebUtility.HtmlDecode(text),@"\s+"," ").Trim(); }

    }
}
