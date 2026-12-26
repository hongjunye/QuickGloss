using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using HtmlAgilityPack;

namespace QuickGloss {
    internal sealed class ArticleFigure : INotifyPropertyChanged {
        internal PdfTable Table;
        internal int Rotate;
        internal bool TableImage;
        public bool TableVisual {get {return TableImage || IsTable ||
            Regex.IsMatch(Label??"",@"(?i)^(?:table|表)\s*[A-Z]?\d+$");}}
        internal static bool IsEquationLabel(string label) {
            return label!=null && Regex.IsMatch(label,@"^⟦Eq[1-9][0-9]{0,4}⟧$");
        }
        public bool InlineEquation {get {return IsEquationLabel(Label);}}
        public bool IsTable { get {return Table!=null;} }
        public string ZoomAction { get {return TableVisual?"放大表格":"放大插图";} }
        internal Uri Url, Fallback;
        internal bool BrowserPreview;
        internal System.Windows.Rect Crop=System.Windows.Rect.Empty;
        internal Uri FullSize {
            get {
                if(BrowserPreview) return Url;
                if(Url==null || Url.Host!="media.springernature.com" || !Url.AbsolutePath.StartsWith("/lw685/springer-static/image/",StringComparison.Ordinal)) return null;
                return new Uri(Url.AbsoluteUri.Replace("/lw685/springer-static/image/","/full/springer-static/image/"));
            }
        }
        public string CaptionTitle {get {return Crop.IsEmpty?Label:TableImage?"表注":"图注";}}
        public bool Embedded { get { return Url==null; } }
        public string Label { get; internal set; }
        public BitmapSource Picture { get; private set; }
        public string Message { get; private set; }
        public double Height { get; internal set; }
        public event PropertyChangedEventHandler PropertyChanged;
        internal bool Loading;
        internal void Set(BitmapSource picture,string message) {
            Picture=picture; Message=message;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(""));
        }
    }

    internal static partial class WebSource {
        const string Agent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) QuickGloss/1.18";
        internal const int MaxImage=10*1024*1024;
        internal static bool ImageAddress(Uri origin,Uri url) {
            if(url==null || !url.IsAbsoluteUri || url.UserInfo.Length!=0 || !url.IsDefaultPort ||
               url.IsLoopback || url.HostNameType!=UriHostNameType.Dns || !url.Host.Contains(".") ||
               url.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase)) return false;
            return url.Scheme=="https" || (origin.Scheme=="http" && url.Scheme=="http" && origin.Host==url.Host);
        }
        static readonly SemaphoreSlim downloads=new SemaphoreSlim(3);
        internal static async Task<BitmapSource> LoadFigure(ArticleFigure figure,CancellationToken token,HttpClient http=null) {
            try {return await LoadImage(figure.Url,token,http).ConfigureAwait(false);}
            catch(Exception) {
                token.ThrowIfCancellationRequested();
                if(figure.Fallback==null) throw;
            }
            return await LoadImage(figure.Fallback,token,http).ConfigureAwait(false);
        }
        internal static async Task<BitmapSource> LoadImage(Uri address,CancellationToken token,HttpClient http=null) {
            const int limit=MaxImage;
            await downloads.WaitAsync(token).ConfigureAwait(false);
            try {
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    timeout.CancelAfter(TimeSpan.FromSeconds(22));
                    var stop=timeout.Token;
                    var uri=address;
                    for(int n=0;n<5 && ImageAddress(address,uri);n++) {
                        using(var request=new HttpRequestMessage(HttpMethod.Get,uri)) {
                            request.Headers.UserAgent.ParseAdd(Agent);
                            request.Headers.Accept.ParseAdd("image/png, image/jpeg, image/gif, image/webp, image/svg+xml");
                            using(var res=await (http??client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop).ConfigureAwait(false))
                            using(stop.Register(()=>res.Dispose())) {
                                int code=(int)res.StatusCode;
                                if(code>=300 && code<400 && res.Headers.Location!=null) {
                                    uri=new Uri(uri,res.Headers.Location);
                                    continue;
                                }
                                var type=res.Content.Headers.ContentType;
                                if(!res.IsSuccessStatusCode || type==null || !type.MediaType.StartsWith("image/",StringComparison.OrdinalIgnoreCase) ||
                                    res.Content.Headers.ContentLength>limit) throw new InvalidDataException("Image response "+code+" "+type);
                                using(var bytes=new MemoryStream())
                                using(var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false)) {
                                    var buffer=new byte[32768];
                                    int read;
                                    while((read=await stream.ReadAsync(buffer,0,buffer.Length,stop).ConfigureAwait(false))>0) {
                                        if(bytes.Length+read>limit) throw new InvalidDataException();
                                        bytes.Write(buffer,0,read);
                                    }
                                    stop.ThrowIfCancellationRequested();
                                    return await DecodeArticleImage(bytes,type.MediaType,stop).ConfigureAwait(false);
                                }
                            }
                        }
                    }
                    throw new InvalidDataException("Invalid image address or redirect.");
                }
            } finally { downloads.Release(); }
        }
        internal static BitmapSource DecodeImage(MemoryStream bytes,int limit=MaxImage) {
            if(bytes.Length==0 || bytes.Length>limit) throw new InvalidDataException();
            bytes.Position=0;
            var decoder=BitmapDecoder.Create(bytes,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
            var frame=decoder.Frames[0];
            if(frame.PixelWidth<16 || frame.PixelHeight<16 || (long)frame.PixelWidth*frame.PixelHeight>32000000)
                throw new InvalidDataException("Image dimensions exceed limits.");
            bytes.Position=0;
            var image=new BitmapImage();
            image.BeginInit();
            image.StreamSource=bytes;
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
            if(frame.PixelWidth>=frame.PixelHeight) image.DecodePixelWidth=Math.Min(2400,frame.PixelWidth);
            else image.DecodePixelHeight=Math.Min(2400,frame.PixelHeight);
            image.EndInit();
            image.Freeze();
            return image;
        }
        static readonly Regex auxiliary=new Regex(@"(?i)(?:^|[\s_-])(?:recommendations?|related-(?:articles|subjects|posts)|social-share|share-tools|article-metrics|article-actions|download-pdf|breadcrumb[s]?|visually-hidden|cookie-banner|advertisement|newsletter|author-list|share-one-line|share-buttons?|social-sharing|lightbox-figure|table-link)(?:$|[\s_-])");
        static readonly Regex captionNumber=new Regex(@"(?i)^(?:fig(?:ure)?\.?|图)\s*[A-Z]?\d+[a-z]?[.:：]?$");
        static readonly Regex minorLink=new Regex(@"(?i)^(?:full size (?:image|table)|view (?:full[- ]size )?(?:image|figure|table)|download (?:pdf|figure|image|citation)|open in (?:a )?new (?:tab|window)|google scholar|pubmed|查看大图|下载\s*PDF)$");
        static readonly Regex tailSection=new Regex(@"(?i)^(?:references|bibliography|acknowledg[e]?ments|author information|ethics declarations|additional information|electronic supplementary material|rights and permissions|about this article|参考文献|版权信息)$");

        // Identify complete articles by their section structure. Hosts change
        // domains, and a locally saved copy often has no original host at all.
        // Keep normal web pages on the generic extraction path.
        sealed class JournalArticle {
            internal HtmlNode Core,Title,Floats;
            internal readonly List<HtmlNode> Before=new List<HtmlNode>();
            static readonly Regex containers=new Regex(@"(?:^|\s)(?:ArticleContent|main-content-grid|content_well|main-article)(?:\s|$)");
            static readonly Regex endings=new Regex(@"(?i)^(?:(?:\d+\.?\s+)?references(?: and notes)?|bibliography|citation styles|article access statistics|参考文献|引用文献)\s*[:：]?$");
            static bool Active(HtmlNode n) {
                return n!=null && !ArticleParser.Invisible(n) && !n.Ancestors().Any(a=>
                    a.NodeType==HtmlNodeType.Element && (ArticleParser.Invisible(a) ||
                    a.GetAttributeValue("role","")=="dialog" || a.Attributes["contenteditable"]!=null));
            }
            static bool Eligible(HtmlNode n) {
                if(!Active(n)) return false;
                return n.Descendants().Any(e=>e.NodeType==HtmlNodeType.Element &&
                    (e.Name=="p" || e.GetClasses().Contains("html-p")) && e.InnerText.Length>40 && Active(e));
            }
            // A toolbar login box is common on full open-access articles.
            // Its presence is not evidence of article access. Require a
            // substantial independent body, not a teaser plus a sign-in form.
            internal bool PublicText() {
                return Core!=null && Title!=null && Active(Title) &&
                    Core.Descendants("p").Where(p=>p.InnerText.Length>=96 && Active(p)).Take(5).Count()==5;
            }
            static void Cut(HtmlNode root,HtmlNode node) {
                // Walk up at most as far as this one article. Keep any prior
                // paragraphs in the same section as a bibliography heading.
                if(node==null || !node.Ancestors().Contains(root)) return;
                for(var n=node;n!=root;n=n.ParentNode)
                    while(n.NextSibling!=null) n.NextSibling.Remove();
                node.Remove();
            }
            static bool Header(HtmlNode n) {
                return n.NodeType==HtmlNodeType.Element && n.Name.Length==2 && n.Name[0]=='h' && Char.IsDigit(n.Name[1]);
            }
            static HtmlNode First(HtmlNode n,string cls) {
                return n.Descendants().FirstOrDefault(e=>e.NodeType==HtmlNodeType.Element &&
                    e.GetClasses().Contains(cls) && Active(e));
            }
            void Include(HtmlNode n) {
                if(Active(n)) Before.Add(n);
            }
            internal static JournalArticle Find(HtmlNode body,CancellationToken stop) {
                var result=new JournalArticle();
                foreach(var n in body.Descendants().Where(t=>t.Name=="article" || t.Name=="div" || t.Name=="section")) {
                    stop.ThrowIfCancellationRequested();
                    bool identified=false;
                    var id=n.Id??"";
                    if(id.EndsWith("-body",StringComparison.Ordinal) && n.GetClasses().Contains("body")) {
                        var prefix=id.Substring(0,id.Length-4);
                        var front=n.ParentNode.Elements("div").FirstOrDefault(d=>d.Id==prefix+"front" && d.GetClasses().Contains("front"));
                        if(front==null) continue;
                        result.Title=First(front,"document-title");
                        if(result.Title==null) continue;
                        var floats=n.ParentNode.Elements("div").FirstOrDefault(d=>d.Id==prefix+"floats");
                        if(Active(floats)) result.Floats=floats;
                        foreach(var t in front.Descendants().Where(a=>Header(a) && a.GetClasses().Contains("callout-title"))) {
                            var row=t.Ancestors().FirstOrDefault(a=>a.GetClasses().Contains("row"));
                            if(row!=null && !result.Before.Contains(row) && row.Descendants("p").Any())
                                result.Include(row);
                        }
                        identified=true;
                    } else if(id=="article-context" && n.ChildNodes.Any(c=>c.Name=="div" && c.GetClasses().Contains("generated-article-body"))) {
                        result.Title=First(body,"js-article-title");
                        var intro=body.SelectSingleNode(".//*[@id='anchor-abstract']");
                        if(intro!=null) result.Include(intro);
                        identified=true;
                    } else if(id=="artText" && n.GetClasses().Contains("article-text")) {
                        result.Title=body.SelectSingleNode(".//h1[@id='artTitle']");
                        identified=true;
                    } else if(id=="article-item-main-sections") {
                        var article=n.Ancestors("article").FirstOrDefault()??body;
                        result.Title=First(article,"article-title");
                        var summary=article.SelectSingleNode(".//*[@id='article-item-abstract-container']");
                        if(summary!=null) result.Include(First(summary,"abstract")??summary);
                        identified=true;
                    } else if(id=="article-contents" && n.SelectSingleNode(".//div[contains(concat(' ',normalize-space(@class),' '),' html-p ')]")!=null) {
                        result.Title=body.SelectSingleNode(".//h1");
                        identified=true;
                    } else if(id=="sub_container2" && n.Elements("h1").Any(h=>h.GetClasses().Contains("articlegroup"))) {
                        result.Title=n.Elements("h1").FirstOrDefault(h=>h.GetClasses().Contains("title"));
                        identified=result.Title!=null;
                    } else if(containers.IsMatch(n.GetAttributeValue("class",""))) {
                        var classes=n.GetClasses().ToList();
                        if(classes.Contains("ArticleContent") && n.Descendants("h2").Any()) {
                            result.Title=First(body,"ArticleDetailsV4__main__title")??body.SelectSingleNode(".//h1");
                            identified=true;
                        } else if(classes.Contains("main-content-grid") && n.Elements("section").Any(q=>q.GetClasses().Contains("article-section"))) {
                            result.Title=First(body,"content-header__title");
                            identified=true;
                        } else if(classes.Contains("content_well") && n.Elements("dl").Any(q=>q.GetClasses().Contains("article-section"))) {
                            result.Title=First(body,"article-title");
                            identified=true;
                        } else if(n.Name=="article" && classes.Contains("main-article") && n.ParentNode.GetClasses().Contains("article-content")) {
                            result.Title=body.SelectSingleNode(".//h1");
                            result.Include(n.ParentNode.Elements("article").FirstOrDefault(a=>a.GetClasses().Contains("abstract")));
                            identified=true;
                        }
                    }
                    if(!identified) continue;
                    if(!Eligible(n)) { result=new JournalArticle();continue; }
                    result.Core=n;
                    if(result.Title!=null && !Active(result.Title)) result.Title=null;
                    return result;
                }
                return null;
            }
            internal void Prepare() {
                var root=Core;
                if(root.Id=="sub_container2") {
                    var start=root.Elements("h1").First(h=>h.GetClasses().Contains("articlegroup"));
                    while(start.PreviousSibling!=null) start.PreviousSibling.Remove();
                }
                // Never discard an inline citation, section discussing
                // references, or a following body paragraph on ordinary pages.
                var tail=root.Descendants().FirstOrDefault(e=>e.NodeType==HtmlNodeType.Element &&
                    (e.Id=="BIBL-target" || e.Id=="article1-back" || e.Id=="html-references_list" ||
                    (Header(e) && endings.IsMatch(Clean(e.InnerText)) && Active(e))));
                Cut(root,tail);
                // Keep article prose and supplementary descriptions. Omit
                // only standalone file-type badges and publisher actions
                // in their own navigation/header containers.
                foreach(var item in root.Descendants().Where(n=>n.NodeType==HtmlNodeType.Element && (
                    n.GetClasses().Contains("article-section__header_link") && n.Ancestors("header").Any() &&
                    Clean(n.InnerText)=="Request a detailed protocol" ||
                    n.Name=="p" && n.GetClasses().Contains("postSiDOI") &&
                    Regex.IsMatch(Clean(n.InnerText),@"(?i)^\((?:docx?|xlsx?|pdf|zip|tiff?|csv|pptx?)\)$") ||
                    n.Name=="p" && n.ParentNode.Id=="supplemental-material" &&
                    Regex.IsMatch(Clean(n.InnerText),@"^View (?:Supplemental data|Supporting data values)$"))).ToList()) item.Remove();
                // The public number can sit above a zoom button. Keep the
                // publisher's actual number even if a prior image was missing.
                foreach(var box in root.Descendants("div").Where(n=>n.GetClasses().Contains("ArticleFigure"))) {
                    var labels=box.Descendants("p").Where(n=>n.GetClasses().Contains("ArticleFigure__title") && Active(n)).Take(2).ToList();
                    var images=box.Descendants("figure").Take(2).ToList();
                    if(labels.Count!=1 || images.Count!=1 || !images[0].Descendants("img").Any()) continue;
                    var legend=images[0].Elements("figcaption").FirstOrDefault();
                    var name=Clean(labels[0].InnerText).TrimEnd('.');
                    if(legend==null || ArticleParser.Invisible(legend) || !Regex.IsMatch(name,@"^Figure [S]?\d{1,4}[a-z]?$") ||
                        !Regex.IsMatch(Clean(legend.InnerText),@"\p{L}") ||
                        Regex.IsMatch(Clean(legend.InnerText),@"(?i)^Fig(?:ure)?\.?\s*[S]?\d")) continue;
                    legend.PrependChild(root.OwnerDocument.CreateTextNode(name+". "));
                    labels[0].Remove();
                }
                // Abstract prompts on separate lines need their sentence.
                foreach(var prompt in root.Descendants("p").Where(p=>p.GetClasses().Contains("TitleInline") && Active(p)).ToList()) {
                    var next=prompt.NextSibling;
                    while(next!=null && (next.NodeType==HtmlNodeType.Comment ||
                        next.NodeType==HtmlNodeType.Text && String.IsNullOrWhiteSpace(next.InnerText))) next=next.NextSibling;
                    var text=Clean(prompt.InnerText);
                    if(next==null || next.Name!="p" || !Active(next) || next.GetClasses().Contains("TitleInline") ||
                        !Regex.IsMatch(text,@"^[\p{L} &/\-]{2,45}[:：]$") || prompt.Descendants("img").Any()) continue;
                    next.PrependChild(root.OwnerDocument.CreateTextNode(text+" "));
                    prompt.Remove();
                }
                // Extract only the published number from the asset toolbar.
                // A supplementary figure can occur between two primary figures.
                foreach(var block in root.Descendants("div").Where(n=>n.GetClasses().Contains("asset-viewer-inline") && Active(n))) {
                    var figure=block.Elements("figure").FirstOrDefault();
                    var caption=figure==null?null:figure.Elements("figcaption").FirstOrDefault();
                    var top=block.Elements("div").FirstOrDefault(d=>d.GetClasses().Contains("asset-viewer-inline__header_panel"));
                    if(caption==null || top==null || !Active(top)) continue;
                    var label=First(top,"asset-viewer-inline__header_text__prominent");
                    var name=label==null?"":Clean(label.InnerText);
                    if(Regex.IsMatch(name,@"(?i)^(?:figure|table)\s+[A-Z]?\d+[a-z]?(?:\s*[\-–—:]\s*(?:figure )?supplement\s*\d+)?$") &&
                        !Clean(caption.InnerText).StartsWith(name,StringComparison.OrdinalIgnoreCase))
                        caption.PrependChild(root.OwnerDocument.CreateTextNode(name+". "));
                }
                foreach(var junk in root.Descendants().Where(e=>e.NodeType==HtmlNodeType.Element &&
                    (e.GetClasses().Any(c=>c=="articleinfo" || c=="ref-tooltip" || c=="object-id" || c=="article-metrics" ||
                     c=="table-downloads" || c=="article-section__share" || c=="asset-viewer-inline__header_panel") ||
                    e.Id=="popupFig")).ToList()) junk.Remove();
                foreach(var dl in root.Elements("dl").Where(e=>e.GetClasses().Contains("article-section"))) {
                    var drop=dl.SelectSingleNode("./dd/a");
                    if(drop!=null && drop.InnerText.Length<90) drop.Name="h2";
                }
                foreach(var chapter in root.Elements("h1").Where(t=>t.GetClasses().Contains("articlegroup"))) chapter.Name="h2";
            }
        }

        internal static Reading Parse(string html,string host,CancellationToken token) {
            return Parse(html,new Uri("https://"+host+"/"),token,null);
        }
        internal static Reading Parse(string html,Uri page,CancellationToken token,Uri requested) {
            token.ThrowIfCancellationRequested();
            var doc=new HtmlDocument { OptionReadEncoding=false,OptionFixNestedTags=true,OptionMaxNestedChildNodes=250 };
            doc.LoadHtml(html);
            var body=doc.DocumentNode.SelectSingleNode("//body")??doc.DocumentNode;
            var main=body.SelectSingleNode(".//main|.//*[@role='main']")??body;
            // Ignore small nested recommendation cards when choosing the primary article.
            var articles=main.SelectNodes(".//article[not(ancestor::article)]");
            var root=main;
            if(articles!=null && articles.Count>0) {
                var best=articles.OrderByDescending(a=>a.InnerText.Length).First();
                if((articles.Count==1 && !best.Ancestors("aside").Any() && !best.GetClasses().Any(c=>c.StartsWith("Card")) && !main.Descendants("figure").Any(f=>!f.Ancestors().Contains(best))) ||
                    best.InnerText.Length>main.InnerText.Length*.5) root=best;
            }
            var meta=doc.DocumentNode.Descendants("meta").ToLookup(m=>m.GetAttributeValue("name",""),
                m=>Clean(m.GetAttributeValue("content","")),StringComparer.OrdinalIgnoreCase);
            var title=doc.DocumentNode.SelectSingleNode("//title");
            var layout=JournalArticle.Find(body,token);
            if(IsAccessPage(title==null?"":Clean(title.InnerText)) ||
                body.SelectSingleNode(".//*[@id='challenge-form']")!=null ||
                (body.SelectSingleNode(".//input[translate(@type,'PASSWORD','password')='password']")!=null &&
                 body.SelectSingleNode(".//article//p")==null && (layout==null || !layout.PublicText())))
                throw new WebAccess("网站返回了验证或登录页面。");
            string name=meta["citation_title"].FirstOrDefault()??(title==null?"":Clean(title.InnerText));
            var h1=root.SelectSingleNode(".//h1");
            var core=root.SelectSingleNode(".//*[contains(concat(' ',normalize-space(@class),' '),' c-article-body ')]");
            var journal=root.SelectSingleNode(".//*[contains(concat(' ',normalize-space(@class),' '),' article-body ')][.//*[contains(concat(' ',normalize-space(@class),' '),' widget-ArticleFulltext ')]]");
            if(journal!=null && journal.SelectSingleNode(".//p")!=null) {
                core=journal;
                h1=root.SelectSingleNode(".//h1[contains(@class,'wi-article-title')]")??h1;
                var references=journal.SelectSingleNode(".//*[contains(@class,'backreferences-title')]");
                // Traverse only up to the bibliography within this article.
                if(references!=null) {
                    for(var n=references;n!=journal;n=n.ParentNode)
                        while(n.NextSibling!=null) n.NextSibling.Remove();
                    references.Remove();
                }
            }
            var bodyMatter=main.SelectSingleNode(".//article//section[@id='bodymatter' and @property='articleBody']");
            // Some browser saves remove RDFa. Accept the sibling group only
            // inside a complete article with an abstract and a title.
            if(bodyMatter==null)
                bodyMatter=main.SelectSingleNode(".//article[.//h1]//section[@id='bodymatter' and not(@property) and "+
                    "preceding-sibling::*[@id='abstracts'] and following-sibling::section[@id='backmatter']]");
            if(bodyMatter!=null) {
                var owner=bodyMatter.Ancestors("article").First();
                h1=owner.SelectSingleNode(".//h1");
                core=bodyMatter;
            }
            if(core!=null) layout=null;
            if(layout!=null) {
                layout.Prepare();
                h1=layout.Title;
                core=layout.Core;
            }
            bool paper=core!=null || meta["citation_doi"].Any();
            var extractor=new ArticleParser(page,paper,token) { Formulas=MathText.Prepare(body,token) };
            var baseNode=doc.DocumentNode.SelectSingleNode("//base[@href]");
            Uri basis;
            if(baseNode!=null && Uri.TryCreate(page,baseNode.GetAttributeValue("href",""),out basis) && basis.Host==page.Host)
                extractor.Base=basis;
            if(core!=null && (bodyMatter!=null || layout!=null || core.SelectSingleNode(".//p")!=null)) {
                if(h1!=null && paper) {
                    // Some publishers add subscription icons to the article title.
                    // Remove only their labelled badges, never visible title words.
                    foreach(var node in h1.Descendants().Where(n=>
                        (n.Name=="span" || n.Name=="i" || n.Name=="small") &&
                        n.GetClasses().Any(c=>Regex.IsMatch(c,@"(?i)^(?:screenreader-text|sr-only|visually-hidden|access-badge|js-access-icon-placeholder|icon-availability_\w+)$")) &&
                        Regex.IsMatch(Clean(n.InnerText),@"(?i)^(?:open access|free access|full access|free article|available for purchase|restricted access)$")).ToArray())
                        node.Remove();
                }
                string headline=h1==null?name:Clean(h1.InnerText);
                if(headline.Length>0 && !core.Descendants("h1").Any()) extractor.Add(headline,1,null);
                if(layout!=null) {
                    if(!String.IsNullOrWhiteSpace(headline)) name=headline;
                    foreach(var first in layout.Before) {
                        if(first.GetClasses().Contains("abstract") && !first.Descendants().Any(n=>
                            n.Name.Length==2 && n.Name[0]=='h' && Char.IsDigit(n.Name[1]))) extractor.Add("Abstract",2,null);
                        extractor.Visit(first);
                    }
                    extractor.Flush();
                }
                if(bodyMatter!=null) {
                    var summary=bodyMatter.Ancestors("article").First().SelectSingleNode(".//*[@id='abstracts']");
                    if(summary!=null) extractor.Visit(summary);
                }
                root=core;
            }
            // A typed SVG object inside a figure can have a verbose fallback
            // paragraph. Consume only its image URL, never embed the document.
            foreach(var obj in root.Descendants("object").Where(o=>o.Ancestors("figure").Any() &&
                String.Equals(o.GetAttributeValue("type",""),"image/svg+xml",StringComparison.OrdinalIgnoreCase)).ToArray()) {
                var image=doc.CreateElement("img");
                image.SetAttributeValue("src",obj.GetAttributeValue("data",""));
                image.SetAttributeValue("alt",obj.GetAttributeValue("aria-label",""));
                obj.ParentNode.ReplaceChild(image,obj);
            }
            extractor.Visit(root);
            if(layout!=null && layout.Floats!=null) extractor.Visit(layout.Floats);
            extractor.Flush();
            var rows=extractor.Rows;
            if(rows.Count==0) throw new WebAccess("未找到正文，网页可能需要浏览器加载。");
            if(rows[0].Level==1) {
                if(String.IsNullOrWhiteSpace(name)) name=rows[0].Source;
                var authors=meta["citation_author"].Distinct().ToList();
                string by=String.Join("  ·  ",authors.Take(4));
                if(authors.Count>4) by+=" 等 "+authors.Count+" 位作者";
                var fields=new[]{meta["citation_journal_title"].FirstOrDefault(),
                    meta["citation_publication_date"].FirstOrDefault()??meta["dc.date"].FirstOrDefault(),by};
                string info=String.Join("    /    ",fields.Where(x=>!String.IsNullOrWhiteSpace(x)));
                if(info.Length>0) rows[0].Byline=info;
            }
            return new Reading(name.Length>0?name:page.Host,rows){
                ArticleUrl=requested??page,
                MetaKeywords=String.Join(",",meta["keywords"].Concat(meta["citation_keywords"]).Concat(meta["dc.subject"]))
            };
        }

        sealed class ArticleParser {
            internal readonly List<Passage> Rows=new List<Passage>();
            internal Uri Base;
            readonly Uri origin;
            readonly bool paper;
            readonly CancellationToken token;
            readonly StringBuilder text=new StringBuilder();
            int level,paragraphDepth,figures,numbered,equations,inlineNumber;
            readonly List<ArticleFigure> inlineArt=new List<ArticleFigure>();
            HtmlNode formulaParagraph;
            internal HashSet<HtmlNode> Formulas;
            string singleFormula;
            List<Tuple<int,string>> formulaEnds;
            static string NormalizeRow(string raw) {
                return String.Join("\n",raw.Split('\u0000').Select(Clean)).Trim();
            }
            int[] MathOffsets(string raw,string source) {
                if(formulaEnds==null || raw.Length>32768 || formulaEnds.Count>32) return null;
                var runs=new List<int>();
                int previous=0;
                foreach(var pair in formulaEnds) {
                    // Locate the actual element, including when identical
                    // text also occurs earlier outside of MathML.
                    var prefix=NormalizeRow(raw.Substring(0,pair.Item1));
                    int index=prefix.Length-pair.Item2.Length;
                    if(index<previous || !prefix.EndsWith(pair.Item2,StringComparison.Ordinal) ||
                        !source.StartsWith(prefix,StringComparison.Ordinal)) return null;
                    // Sentence punctuation can be inside the math tag.
                    // Leave it available for target-language punctuation.
                    int length=pair.Item2.TrimEnd('.',',',';',':','。','，','；','：').Length;
                    if(length>=2) {runs.Add(index);runs.Add(length);}
                    previous=prefix.Length;
                }
                return runs.Count==0?null:runs.ToArray();
            }
            HashSet<string> usedTokens;
            bool PrepareInline(HtmlNode img) {
                if(paragraphDepth<1 || level>0 || inlineArt.Count>=64 ||
                    !img.Ancestors().Take(4).Any(a=>a.GetClasses().Any(c=>c=="inline-formula" ||
                        c=="inline-equation" || c=="inline-math"))) return false;
                var p=img.Ancestors("p").FirstOrDefault();
                if(p==null) return false;
                if(p!=formulaParagraph) {
                    formulaParagraph=p;
                    string prose=Clean(p.InnerText);
                    usedTokens=prose.Count(Char.IsLetter)>=5?
                        new HashSet<string>(ReadingFormat.EquationTokens(prose)):null;
                }
                return usedTokens!=null;
            }
            static readonly Regex labelled=new Regex(@"^(?<label>(?:fig(?:ure)?\.?|图)\s*[A-Z]?\d+[a-z]?(?:\s*[\-–—:]\s*(?:figure )?supplement\s*\d+)?)(?:[.:：]|\s+|(?=[\u4e00-\u9fff])|$)",RegexOptions.IgnoreCase);
            static readonly Regex containerClass=new Regex(@"(?:^|\s)(?:fig-section|supplemental-figure-section|fig|figure|figure-wrap|fig-wrapper|article-figure|fig-container|table-wrap)(?:\s|$)",RegexOptions.IgnoreCase);
            static readonly Regex legendClass=new Regex(@"(?:^|\s)(?:fig(?:ure)?-(?:description|legend|caption|caption-content|caption-title)|figcaption|ltx_caption|figure__caption(?:__text__content)?|caption)(?:\s|$)",RegexOptions.IgnoreCase);
            readonly HashSet<HtmlNode> consumed=new HashSet<HtmlNode>();
            static bool CaptionNode(HtmlNode n) {
                return n.Name=="figcaption" || legendClass.IsMatch(n.GetAttributeValue("class","")) ||
                    n.GetAttributeValue("data-test","")=="bottom-caption";
            }
            static HtmlNode FollowingCaption(HtmlNode node) {
                var next=node.NextSibling;
                while(next!=null && (next.NodeType==HtmlNodeType.Comment ||
                    (next.NodeType==HtmlNodeType.Text && String.IsNullOrWhiteSpace(next.InnerText)))) next=next.NextSibling;
                return next!=null && next.NodeType==HtmlNodeType.Element && CaptionNode(next) && !next.Descendants("img").Any()?next:null;
            }
            static readonly Regex collapseClass=new Regex(@"(?:^|\s)(?:accordion__content|collapse|caption-content)(?:\s|$)");
            internal ArticleParser(Uri page,bool scientific,CancellationToken stop) {
                Base=origin=page; paper=scientific; token=stop;
            }
            internal void Add(string content,int style,ArticleFigure figure) {
                if(content.Length==0 && figure==null) return;
                if(Rows.Count>=15000) throw new Problem("网页段落太多，请打开单篇文章。");
                Rows.Add(new Passage(Rows.Count+1,content,style>0) { Level=style,Figure=figure });
            }
            internal void Flush() {
                FlushText();
                // Keep the sentence in a single translation unit. Its image
                // references follow in the same order, including on export.
                foreach(var formula in inlineArt) Add("",0,formula);
                inlineArt.Clear();
            }
            void FlushText() {
                if(text.Length==0) return;
                string raw=text.ToString();
                string content=NormalizeRow(raw);
                text.Clear();
                bool math=singleFormula!=null && singleFormula==content;
                singleFormula=null;
                int[] ranges=math?null:MathOffsets(raw,content);
                formulaEnds=null;
                if(content.Length==0 || minorLink.IsMatch(content)) return;
                if(paper && Regex.IsMatch(content,@"(?i)^(?:[+−–-]?\s*(?:expand|collapse) view|view large(?:\s*download slide)?|download (?:asset|slide)|open asset)$")) return;
                if(paper && (content=="•" || content=="Open access" || content=="Article" || content=="Cite this article")) return;
                Add(content,level,null);
                var row=Rows[Rows.Count-1];
                row.DisplayMath=math;
                row.MathRuns=ranges;
            }
            internal static bool Invisible(HtmlNode node) {
                return skip.Contains(node.Name) || node.Attributes["hidden"]!=null ||
                    node.GetAttributeValue("aria-hidden","")=="true" || hidden.IsMatch(node.GetAttributeValue("style","")) ||
                    (auxiliary.IsMatch(node.GetAttributeValue("class","")) &&
                    !(node.GetAttributeValue("class","")=="table-link" && node.Elements("img").Any() &&
                      node.Ancestors().Take(2).Any(a=>a.GetClasses().Contains("table-wrap")))) || node.GetAttributeValue("role","")=="navigation";
            }
            static string CellText(HtmlNode node) {
                var s=new StringBuilder();
                foreach(var part in node.Descendants()) {
                    if(part.NodeType==HtmlNodeType.Element && (part.Name=="br" || part.Name=="p" || part.Name=="li" || part.Name=="tr")) s.Append(' ');
                    if(part.NodeType!=HtmlNodeType.Text || part.Ancestors().TakeWhile(a=>a!=node).Any(Invisible)) continue;
                    var value=((HtmlTextNode)part).Text;
                    if(part.ParentNode.Name=="sup" || part.ParentNode.Name=="sub") {
                        string glyphs=part.ParentNode.Name=="sup"?"⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻":"₀₁₂₃₄₅₆₇₈₉₊₋";
                        value=Regex.Replace(value,@"[0-9+-]",m=>glyphs["0123456789+-".IndexOf(m.Value[0])].ToString());
                    }
                    s.Append(value);
                }
                return Clean(s.ToString());
            }
            // Some journal templates put the number, caption and content
            // beside one another. Pair them before emitting any of the parts.
            // Only handle an unambiguous, directly labelled panel, otherwise
            // let the regular parser keep its contents in document order.
            static readonly Regex pairedClass=new Regex(@"(?:^|\s)(?:figure-table|table-wrap|ivytablediv|figure|html-fig-wrap|html-table-wrap|fig)(?:$|\s)");
            static readonly Regex pairedTitle=new Regex(@"^(?<number>(?:table|tab\.?|fig(?:ure)?\.?|图|表)\s*[A-Z]?\d{1,3}[a-z]?)(?:[.：:。\s|]+|$)",RegexOptions.IgnoreCase);
            bool PairedPanel(HtmlNode box) {
                var classes=box.GetClasses().ToList();
                bool media=classes.Contains("html-fig-wrap") || classes.Contains("html-table-wrap");
                bool ivy=classes.Contains("ivytablediv");
                var children=box.ChildNodes.Where(e=>e.NodeType==HtmlNodeType.Element && !Invisible(e)).ToList();
                var caption=children.FirstOrDefault(e=>CaptionNode(e) || e.GetClasses().Any(c=>
                    c=="table-wrap-title" || c=="html-fig_description" || c=="html-table_wrap_discription" || c=="html-table_wrap_description"));
                var tag=children.FirstOrDefault(e=>(ivy && e.Name=="b") ||
                    e.GetClasses().Any(c=>c=="label" || c=="figure_number"));
                if(caption==null && tag!=null && (ivy || tag.GetClasses().Contains("figure_number")))
                    caption=children.FirstOrDefault(e=>e.Name=="p" && e!=tag);
                if(caption==null) return false;
                string heading=CellText(caption);
                if(caption.GetClasses().Contains("table-wrap-title")) {
                    var number=caption.ChildNodes.FirstOrDefault(x=>x.GetClasses().Contains("title-label") && !Invisible(x));
                    var wording=caption.ChildNodes.FirstOrDefault(x=>CaptionNode(x) && !Invisible(x));
                    if(number!=null && wording!=null) heading=Clean(CellText(number)+" "+CellText(wording));
                }
                if(tag!=null && !pairedTitle.IsMatch(heading)) heading=Clean(CellText(tag)+" "+heading);
                if(tag!=null && classes.Contains("table-wrap") && Regex.IsMatch(CellText(tag),@"^[A-Z]?\d+[a-z]?$"))
                    heading="Table "+heading;
                var label=pairedTitle.Match(heading);
                if(!label.Success) return false;
                var holder=children.FirstOrDefault(e=>e.GetClasses().Contains("table-overflow"));
                var tables=(holder==null?children.Where(e=>e.Name=="table"):holder.Elements("table").Where(e=>!Invisible(e))).Take(2).ToList();
                if(tables.Count==1 && Regex.IsMatch(label.Value,@"(?i)^(?:tab|表)")) {
                    if(holder!=null && holder.ChildNodes.Any(n=>n!=tables[0] && !String.IsNullOrWhiteSpace(n.InnerText))) return false;
                    if(box.Descendants("table").Take(2).Count()!=1) return false;
                    Flush();
                    if(!ReadGrid(tables[0],heading)) return false;
                    foreach(var sub in children) {
                        if(sub==tag || sub==caption || sub==tables[0] || sub.Name=="img" || sub==holder ||
                            sub.GetClasses().Contains("graphic-wrap") ||
                            sub.GetClasses().Contains("object-id")) continue;
                        Visit(sub);
                    }
                    return true;
                }
                if(tables.Count!=0 || (!media && !ivy && tag==null) || box.Descendants("table").Any()) return false;
                var images=box.Descendants("img").Where(img=>!Invisible(img) && !Decoration(img) &&
                    !img.Ancestors().TakeWhile(parent=>parent!=box).Any(a=>Invisible(a) &&
                    !(media && a.Name=="button" && a.GetClasses().Contains("html-media-button") &&
                        a.Attributes["hidden"]==null && a.GetAttributeValue("aria-hidden","")!="true" &&
                        !hidden.IsMatch(a.GetAttributeValue("style",""))))).Take(2).ToList();
                if(images.Count!=1 || children.Any(e=>e.Name=="p" && e!=caption && e.InnerText.Trim().Length>0)) return false;
                if(Regex.IsMatch(label.Value,@"(?i)^(?:tab|表)")) return Image(images[0],null,heading);
                return Image(images[0],label.Groups["number"].Value,heading.Substring(label.Length).Trim());
            }
            // Some journals publish distinct sub-tables under one label.
            // Preserve each grid and its headings. Only reuse an explicit
            // common label, never a table number inferred from position.
            string SharedGridTitle(HtmlNode node) {
                var container=node.Ancestors().Take(5).FirstOrDefault(a=>a.Name=="figure" ||
                    a.GetClasses().Contains("table-wrap") && a.GetClasses().Contains("panel"));
                if(container==null) return "";
                var legend=container.ChildNodes.FirstOrDefault(c=>c.NodeType==HtmlNodeType.Element &&
                    !Invisible(c) && (c.Name=="figcaption" || c.GetClasses().Contains("caption")));
                if(legend==null) return "";
                string title=CellText(legend);
                var tag=container.ChildNodes.FirstOrDefault(c=>c.NodeType==HtmlNodeType.Element &&
                    c.GetClasses().Contains("label") && !Invisible(c));
                if(tag!=null && !pairedTitle.IsMatch(title)) title=Clean(CellText(tag)+" "+title);
                var id=pairedTitle.Match(title);
                if(!id.Success || !Regex.IsMatch(id.Value,@"(?i)^(?:table|表)\s")) return "";
                var siblings=container.Descendants("table").Where(t=>!Invisible(t) && !t.Ancestors()
                    .TakeWhile(a=>a!=container).Any(a=>Invisible(a) || a.Name=="table" || a.Name=="figure")).Take(7).ToList();
                if(siblings.Count<2 || siblings.Count>6 || !siblings.Contains(node) ||
                    siblings.Any(t=>t.Elements("caption").Any() || t.Descendants("table").Any())) return "";
                if(node!=siblings[0]) return id.Groups["number"].Value;
                Flush();
                consumed.Add(legend);
                if(tag!=null) consumed.Add(tag);
                for(int k=1;k<=Math.Min(3,Rows.Count);k++) {
                    var tail=Rows.Skip(Rows.Count-k);
                    if(tail.Any(r=>r.HasFigure)) break;
                    if(Clean(String.Join(" ",tail.Select(r=>r.Source)))!=title) continue;
                    Rows.RemoveRange(Rows.Count-k,k);break;
                }
                return title;
            }
            void BindLegend(HtmlNode owner,HtmlNode legend,HtmlNode node,string title) {
                consumed.Add(legend);
                // A legend that followed the table cannot have emitted
                // any rows. In particular, never remove an identical
                // sentence at the end of the preceding paragraph.
                if(!owner.Descendants().TakeWhile(x=>x!=node).Contains(legend)) return;
                for(int k=1;k<=Math.Min(8,Rows.Count);k++) {
                    var tail=Rows.Skip(Rows.Count-k);
                    if(tail.Any(r=>r.HasFigure || r.DisplayMath)) break;
                    string joined=Clean(String.Join(" ",tail.Select(r=>r.Source)));
                    if(joined.Length>title.Length) break;
                    if(joined!=title) continue;
                    Rows.RemoveRange(Rows.Count-k,k);
                    break;
                }
            }
            // A display equation may be followed or preceded by an
            // independent number. Keep both as one verbatim passage,
            // including when only the rendered glyph text is supplied.
            bool EquationBlock(HtmlNode node) {
                if(!node.GetClasses().Any(c=>c=="math-block" || c=="display-formula" || c=="disp-formula")) return false;
                var items=node.ChildNodes.Where(n=>n.NodeType==HtmlNodeType.Element && !Invisible(n) &&
                    !(n.Name=="a" && !n.ChildNodes.Any(c=>c.NodeType==HtmlNodeType.Element) &&
                    String.IsNullOrWhiteSpace(n.InnerText))).Take(3).ToList();
                if(items.Count!=2 || node.ChildNodes.Any(n=>n.NodeType==HtmlNodeType.Text &&
                    !String.IsNullOrWhiteSpace(WebUtility.HtmlDecode(n.InnerText)))) return false;
                var label=items.FirstOrDefault(x=>x.GetClasses().Any(c=>c=="math-block__label" || c=="label"));
                if(label==null) return false;
                string number=CellText(label);
                if(node.GetClasses().Contains("disp-formula") &&
                    Regex.IsMatch(number,@"^[A-Z]?\d{1,4}(?:\.\d{1,3})?[a-z]?$")) number="("+number+")";
                if(!Regex.IsMatch(number,@"^\([A-Z]?\d{1,4}(?:\.\d{1,3})?[a-z]?\)$")) return false;
                var equation=items[0]==label?items[1]:items[0];
                if(equation.Descendants().Any(n=>n.Name=="img" || n.Name=="table" || n.Name=="p")) return false;
                bool exact=Formulas!=null && Formulas.Contains(equation);
                if(!exact && !equation.GetClasses().Any(c=>c=="equation" || c=="math-block__math")) return false;
                if(!exact && !equation.Descendants().Any(n=>n.NodeType==HtmlNodeType.Element &&
                    (n.GetClasses().Contains("MathJax") || Formulas!=null && Formulas.Contains(n)))) return false;
                string value=CellText(equation);
                if(value.Length==0 || value.Length>4096 || Regex.IsMatch(value,@"(?:\b[A-Za-z]{3,}\s+){4}")) return false;
                Flush();
                Add(items[0]==label?number+"  "+value:value+"  "+number,0,null);
                Rows.Last().DisplayMath=true;
                return true;
            }
            bool ReadGrid(HtmlNode node,string paired=null) {
                if(node.GetAttributeValue("role","")=="presentation" ||
                    // Layout-only single-column tables are line breaks inside
                    // a cell, never additional rows in the enclosing grid.
                    node.Descendants("table").Any(t=>t.Descendants("tr").Any(tr=>
                        tr.ChildNodes.Count(c=>c.Name=="td" || c.Name=="th")>1)) ||
                    node.Descendants("img").Any(i=>!Decoration(i))) return false;
                var rows=node.Descendants("tr").Where(tr=>tr.Ancestors("table").FirstOrDefault()==node && !Invisible(tr) && tr.ChildNodes.Any(c=>c.Name=="td" || c.Name=="th") &&
                    !(tr.Descendants("hr").Any() && String.IsNullOrWhiteSpace(Clean(tr.InnerText)))).Take(181).ToList();
                if(rows.Count<2 || rows.Count>180) return false;
                var grid=new PdfTable {Rows=rows.Count,Title=""};
                grid.HeaderDepth=rows.TakeWhile(tr=>tr.ParentNode.Name=="thead" ||
                    tr.ChildNodes.Where(c=>c.Name=="td" || c.Name=="th").All(c=>c.Name=="th")).Count();
                var used=new bool[rows.Count,24];
                int count=0;
                for(int r=0;r<rows.Count;r++) {
                    int c=0;
                    foreach(var item in rows[r].ChildNodes.Where(td=>(td.Name=="td" || td.Name=="th") && !Invisible(td))) {
                        while(c<24 && used[r,c]) c++;
                        int across=item.GetAttributeValue("colspan",1),down=item.GetAttributeValue("rowspan",1);
                        // A rowspan terminates with its row group. LaTeX
                        // converters sometimes count wrapped inner lines.
                        int groupRows=rows.Skip(r).TakeWhile(tr=>tr.ParentNode==rows[r].ParentNode).Count();
                        if(down==0 || down>groupRows) down=groupRows;
                        if(across<1 || across>24-c || down<1) return false;
                        for(int y=r;y<r+down;y++) for(int x=c;x<c+across;x++) {
                            if(used[y,x]) return false;
                            used[y,x]=true;
                        }
                        grid.Cells.Add(new PdfTable.Cell{Row=r,Column=c,Across=across,Down=down,Text=CellText(item)});
                        c+=across;count=Math.Max(c,count);
                    }
                }
                // A merged cell covers several logical slots but needs
                // just one view. Retain the limit on actual rendered cells.
                if(count<2 || count*rows.Count>1800 || grid.Cells.Count>900 || grid.Cells.Count(t=>t.Text.Length>0)<3) return false;
                for(int y=0;y<rows.Count;y++) for(int x=0;x<count;x++)
                    if(!used[y,x]) grid.Cells.Add(new PdfTable.Cell{Row=y,Column=x,Text=""});
                if(grid.Cells.Count>900) return false;
                grid.Cells.Sort((a,b)=>a.Row==b.Row?a.Column.CompareTo(b.Column):a.Row.CompareTo(b.Row));
                grid.Widths=Enumerable.Repeat(1.0/count,count).ToArray();
                var caption=node.Elements("caption").FirstOrDefault();
                if(caption!=null) grid.Title=CellText(caption);
                if(grid.Title.Length==0 && paired!=null) grid.Title=paired;
                if(grid.Title.Length==0) grid.Title=SharedGridTitle(node);
                var wrapper=node.ParentNode;
                if(wrapper!=null && wrapper.GetClasses().Contains("ArticleTable__content")) {
                    var info=wrapper.ParentNode.ChildNodes.FirstOrDefault(a=>a.NodeType==HtmlNodeType.Element && a.GetClasses().Contains("ArticleTable__description"));
                    if(info!=null) { grid.Title=CellText(info);consumed.Add(info); }
                    var header=Rows.LastOrDefault();
                    if(header!=null && !header.HasFigure && Regex.IsMatch(header.Source,@"(?i)^table\s+\d+\.?$")) {
                        grid.Title=(header.Source+" "+grid.Title).Trim();
                        Rows.RemoveAt(Rows.Count-1);
                    }
                }
                if(grid.Title.Length==0) {
                    // A semantic table can sit several layout wrappers below
                    // a shared figure caption. Only pair an unambiguous grid.
                    var figure=node.Ancestors("figure").FirstOrDefault();
                    if(figure!=null && figure.Descendants("table").Count(t=>!t.Ancestors().TakeWhile(a=>a!=figure).Any(a=>a.Name=="table"))==1) {
                        var legend=figure.Elements("figcaption").FirstOrDefault();
                        if(legend!=null && !Invisible(legend)) {
                            string label=CellText(legend);
                            if(Regex.IsMatch(label,@"(?i)^(?:table|表)\s*[A-Z]?\d+")) {
                                grid.Title=label;
                                BindLegend(figure,legend,node,label);
                            }
                        }
                    }
                }
                if(grid.Title.Length==0) {
                    var container=node.Ancestors().Take(3).FirstOrDefault(a=>
                        a.GetClasses().Any(c=>c=="table-wrapper" || c=="table-wrap"));
                    var label=container==null?null:container.ChildNodes.FirstOrDefault(a=>
                        a.NodeType==HtmlNodeType.Element && CaptionNode(a) && !Invisible(a));
                    if(label!=null && container.Descendants("table").Take(2).Count()==1) {
                        string heading=CellText(label);
                        if(Regex.IsMatch(heading,@"(?i)^(?:table|表)\s*[A-Z]?\d+")) {
                            grid.Title=heading;BindLegend(container,label,node,heading);
                        }
                    }
                }
                var number=Regex.Match(grid.Title,@"(?i)^(?:table|表)\s*[A-Z]?\d+");
                Flush();
                Add(grid.Text,0,new ArticleFigure{Label=number.Success?number.Value:"表格",Table=grid});
                Rows.Last().TableExpanded=true;
                return true;
            }
            int embeddedBytes;
            bool InlineImage(HtmlNode img,string number,string caption,string source,HashSet<string> seen) {
                int comma=source.IndexOf(',');
                if(comma<0 || comma>35 || source.Length>MaxImage*4/3 || embeddedBytes+source.Length>14*1024*1024 ||
                    !Regex.IsMatch(source.Substring(0,comma),@"(?i)^data:image/(?:png|jpeg);base64$") ||
                    (String.IsNullOrEmpty(number) && String.IsNullOrWhiteSpace(caption) &&
                     !img.Ancestors().Any(a=>a.Name=="figure" || a.GetClasses().Contains("figure")))) return false;
                try {
                    embeddedBytes+=source.Length;
                    byte[] data=Convert.FromBase64String(source.Substring(comma+1));
                    if(data.Length<32 || !((data[0]==137 && data[1]==80 && data[2]==78 && data[3]==71) ||
                        (data[0]==255 && data[1]==216 && data[2]==255))) return false;
                    BitmapSource picture;
                    using(var stream=new MemoryStream(data,false)) picture=DecodeImage(stream);
                    if(picture.PixelWidth<70 || picture.PixelHeight<55 || (seen!=null && !seen.Add(source))) return false;
                    Flush();figures++;numbered++;
                    var f=new ArticleFigure{Label=number??"图 "+numbered,Height=Math.Min(530,Math.Max(100,
                        685.0*picture.PixelHeight/picture.PixelWidth))};
                    f.Set(picture,null);
                    Add(caption??"",0,f);
                    return true;
                } catch(Exception) {token.ThrowIfCancellationRequested();return false;}
            }
            internal void Visit(HtmlNode node) {
                token.ThrowIfCancellationRequested();
                if(node.NodeType==HtmlNodeType.Text) { text.Append(((HtmlTextNode)node).Text); return; }
                string tag=node.Name;
                if(tag=="button" && node.Attributes["hidden"]==null && node.GetAttributeValue("aria-hidden","")!="true" &&
                    !hidden.IsMatch(node.GetAttributeValue("style","")) && !node.Ancestors("form").Any()) {
                    // Some publishers use a dialog button followed by a
                    // sibling caption. Copy only its numbered illustration.
                    var wrapper=node.ParentNode;
                    if(wrapper!=null && Regex.IsMatch(wrapper.Id??"", @"(?i)^fig?\d+$|^f\d+$") &&
                        node.GetAttributeValue("aria-haspopup","")=="dialog" && node.Elements("img").Count()==1) {
                        var outside=FollowingCaption(wrapper);
                        if(outside!=null && !Invisible(outside) && labelled.IsMatch(Clean(outside.InnerText))) {
                            var legend=new StringBuilder();
                            Legend(outside,new HashSet<string>(),legend,false);
                            string words=Clean(legend.ToString());
                            var label=labelled.Match(words);
                            var picture=node.Elements("img").Single();
                            if(label.Success && !Invisible(picture) && Image(picture,label.Groups["label"].Value,words.Substring(label.Length).Trim()))
                                consumed.Add(outside);
                        }
                    }
                    // A click-to-enlarge wrapper may contain the only copy of the
                    // actual figure. Do not import other button content.
                    foreach(var fig in node.Elements("figure").Where(f=>f.Descendants("figcaption").Any() && !Invisible(f))) Figure(fig);
                    return;
                }
                if(node.NodeType==HtmlNodeType.Comment || consumed.Contains(node) || Invisible(node)) return;
                if(tag=="div" && EquationBlock(node)) return;
                if(Formulas!=null && Formulas.Contains(node)) {
                    // Only an entire row of math is verbatim. Inline
                    // expressions stay in their sentence and context.
                    singleFormula=Clean(node.InnerText);
                    text.Append(node.InnerText);
                    if(singleFormula.Length>1 && singleFormula.Length<=4096 &&
                        !Regex.IsMatch(singleFormula,@"^[\p{L}\s]{12,}$")) {
                        if(formulaEnds==null) formulaEnds=new List<Tuple<int,string>>();
                        if(formulaEnds.Count<=32) formulaEnds.Add(Tuple.Create(text.Length,singleFormula));
                    }
                    return;
                }
                if(paper && (node.Id=="trendmd-suggestions" || node.GetClasses().Any(c=>
                    c=="dropBlock__holder" || c=="article-supporting-download" || c=="trendmd-widget"))) return;
                if(paper && (tag=="div" || tag=="section") && pairedClass.IsMatch(node.GetAttributeValue("class","")) && PairedPanel(node)) return;
                if(tag=="table") { Flush();if(ReadGrid(node)) return; }
                if(paper && (node.Id=="MagazineFulltextArticleBodySuffix" ||
                    (tag=="section" && tailSection.IsMatch(node.GetAttributeValue("data-title",""))))) return;
                if((tag=="figure" || ((tag=="div" || tag=="section") &&
                    (node.GetAttributeValue("role","")=="figure" || containerClass.IsMatch(node.GetAttributeValue("class",""))) &&
                    node.Descendants("figure").Count()<2)) && Figure(node)) return;
                if(tag=="img") {
                    var sibling=FollowingCaption(node.ParentNode!=null && node.ParentNode.Name=="picture"?node.ParentNode:node);
                    if(sibling!=null && !consumed.Contains(sibling) && !Invisible(sibling)) {
                        var legend=new StringBuilder();
                        Legend(sibling,new HashSet<string>(),legend,false);
                        string words=Clean(legend.ToString());
                        var title=labelled.Match(words);
                        string label=title.Success?title.Groups["label"].Value:null;
                        if(label==null && sibling.GetClasses().Contains("ltx_caption")) label="插图";
                        if(Image(node,label,words.Substring(title.Length).Trim())) consumed.Add(sibling);
                    } else Image(node,null,null);
                    return;
                }
                if(tag=="br") { if(paragraphDepth>0) text.Append('\0'); else Flush(); return; }
                if(tag=="sup" && node.SelectSingleNode(".//a[@data-test='citation-ref' or contains(@href,'#ref-')]")!=null) {
                    text.Append("[").Append(Clean(node.InnerText)).Append("]");
                    return;
                }
                if(tag=="sup" || tag=="sub") {
                    string value=Clean(node.InnerText);
                    string from="0123456789+-";
                    string to=tag=="sup"?"⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻":"₀₁₂₃₄₅₆₇₈₉₊₋";
                    if(value.All(c=>from.IndexOf(c)>=0)) {
                        foreach(char c in value) text.Append(to[from.IndexOf(c)]);
                        return;
                    }
                }
                bool block=blocks.Contains(tag);
                int prior=level;
                if(block) {
                    Flush();
                    level=tag.Length==2 && tag[0]=='h' && Char.IsDigit(tag[1])?Math.Min(3,tag[1]-'0'):0;
                }
                if(tag=="p") paragraphDepth++;
                if(tag=="td" || tag=="th") text.Append("  ");
                foreach(var child in node.ChildNodes) Visit(child);
                if(tag=="p") paragraphDepth--;
                if(block) { Flush(); level=prior; }
            }
            // Only text from caption containers is eligible, including publisher
            // accordions. Never traverse hidden forms, controls or unrelated panels.
            void Legend(HtmlNode n,HashSet<string> ids,StringBuilder output,bool inCaption) {
                token.ThrowIfCancellationRequested();
                if(n.NodeType==HtmlNodeType.Text) { output.Append(((HtmlTextNode)n).Text.Replace('\n',' ')); return; }
                if(n.NodeType!=HtmlNodeType.Element || skip.Contains(n.Name) ||
                    n.GetAttributeValue("role","")=="button" || n.GetAttributeValue("role","")=="dialog" ||
                    n.Attributes["contenteditable"]!=null) return;
                inCaption|=CaptionNode(n);
                var classes=n.GetAttributeValue("class","");
                if(Invisible(n) && n.Name!="figcaption" && !ids.Contains(n.Id) && !legendClass.IsMatch(classes) &&
                    !(inCaption && collapseClass.IsMatch(classes)) && n.GetAttributeValue("data-test","")!="bottom-caption") return;
                bool line=blocks.Contains(n.Name) || n.Name=="br";
                if(line) output.Append('\n');
                if(n.Name=="sup" || n.Name=="sub") {
                    string plain=Clean(n.InnerText);
                    const string digits="0123456789+-";
                    string glyphs=n.Name=="sup"?"⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻":"₀₁₂₃₄₅₆₇₈₉₊₋";
                    if(!n.HasChildNodes || (n.ChildNodes.All(x=>x.NodeType==HtmlNodeType.Text) && plain.All(c=>digits.Contains(c)))) {
                        foreach(char c in plain) output.Append(glyphs[digits.IndexOf(c)]);
                        return;
                    }
                }
                foreach(var child in n.ChildNodes) Legend(child,ids,output,inCaption);
                if(line) output.Append('\n');
                else if(n.GetClasses().Contains("caption-number")) output.Append(' ');
            }
            bool Figure(HtmlNode figure) {
                if(figure.Descendants("table").Any()) return false;
                var images=figure.Descendants("img").Where(x=>!Decoration(x) && !Invisible(x) && !x.Ancestors().TakeWhile(a=>a!=figure).Any(Invisible)).ToList();
                if(images.Count==0) return false;
                var ids=new HashSet<string>(images.SelectMany(img=>new[]{"aria-describedby","aria-labelledby"}
                    .SelectMany(attr=>img.GetAttributeValue(attr,"").Split(' '))).Where(id=>id.Length>0));
                var roots=figure.Descendants().Where(n=>n.NodeType==HtmlNodeType.Element &&
                    (CaptionNode(n) || ids.Contains(n.Id) || (figure.Name=="figure" && n.Name=="p"))).ToList();
                if(figure.Name!="figure" && figure.ChildNodes.Any(n=>n.NodeType==HtmlNodeType.Element && CaptionNode(n))) {
                    foreach(var p in figure.Elements("p").Where(p=>!p.GetClasses().Contains("table-downloads") && !p.GetClasses().Contains("caption_object") &&
                        p.PreviousSibling!=null && !p.GetClasses().Contains("downloads"))) roots.Add(p);
                }
                var sibling=FollowingCaption(figure);
                if(sibling!=null) roots.Add(sibling);
                if(figure.Name!="figure" && roots.Count==0) return false;
                var candidates=new HashSet<HtmlNode>(roots);
                var text=new StringBuilder();
                foreach(var n in roots.Distinct().Where(n=>!n.Ancestors().Any(candidates.Contains) &&
                    (figure.Name!="figure" || !n.Ancestors().TakeWhile(a=>a!=figure).Any(a=>a.Name=="figure")))) {
                    if(n!=sibling && n.Ancestors().TakeWhile(p=>p!=figure).Any(Invisible)) continue;
                    Legend(n,ids,text,false);
                    text.Append('\n');
                }
                var lines=text.ToString().Split('\n').Select(Clean).Where(s=>s.Length!=0 && !minorLink.IsMatch(s)).Distinct().ToList();
                string number=null;
                if(lines.Count>0) {
                    var match=labelled.Match(lines[0]);
                    if(match.Success) {
                        number=match.Groups["label"].Value;
                        lines[0]=lines[0].Substring(match.Length).TrimStart();
                    }
                }
                if(number==null && (figure.Ancestors().Concat(new[]{figure}).Any(n=>n.Id=="graphical-abstract" || n.GetClasses().Contains("graphical-abstract")) ||
                    images[0].GetAttributeValue("alt","").StartsWith("Graphical abstract",StringComparison.OrdinalIgnoreCase)))
                    number="图形摘要";
                if(number==null) {
                    var marker=figure.Descendants().FirstOrDefault(n=>n.NodeType==HtmlNodeType.Element &&
                        n.GetClasses().Contains("fig-label") && !Invisible(n) && !n.Ancestors().TakeWhile(a=>a!=figure).Any(Invisible));
                    if(marker!=null && captionNumber.IsMatch(Clean(marker.InnerText)))
                        number=Clean(marker.InnerText).TrimEnd('.',':', '：');
                }
                string legend=String.Join("\n",lines.Where(l=>l.Length>0));
                bool added=false;
                var seen=new HashSet<string>(StringComparer.Ordinal);
                foreach(var img in images) {
                    var panel=img.Ancestors("figure").FirstOrDefault();
                    string title=added?null:number,desc=added?"":legend;
                    if(figure.Name=="figure" && panel!=null && panel!=figure && number!=null) {
                        var sub=panel.Elements("figcaption").FirstOrDefault();
                        string detail=sub==null?"":Clean(sub.InnerText);
                        var letter=Regex.Match(detail,@"^\(([a-zA-Z0-9]{1,3})\)\s*");
                        if(letter.Success) {
                            title=number+" ("+letter.Groups[1].Value+")";
                            detail=detail.Substring(letter.Length);
                        } else title=number+" · "+(seen.Count+1);
                        desc=(detail+"\n"+desc).Trim();
                    }
                    if(Image(img,title,desc,seen)) added=true;
                }
                if(added && sibling!=null) consumed.Add(sibling);
                return added;
            }
            static readonly Regex decoration=new Regex(@"(?i)(?:^|[\s./_\-])(?:logos?|logotype|brandmark|favicon|icon|icons|avatar|badge|emoji|spacer|tracking-pixel|spinner|loading|preloader|placeholder)(?:[\s./_\-\d]|$)");
            static readonly Regex scientificLogo=new Regex(@"(?i)\b(?:sequence|motif|protein|dna|rna|residue)[-_\s]+logos?\b|序列标识图");
            static bool Decoration(HtmlNode img) {
                string alt=Clean(img.GetAttributeValue("alt",""));
                string hints=img.Id+" "+img.GetAttributeValue("class","")+" "+img.GetAttributeValue("aria-label","");
                foreach(var parent in img.Ancestors().TakeWhile(p=>p.Name!="figure" && p.Name!="article" && p.Name!="main" && p.Name!="body").Take(3))
                    // A zoom control wraps the actual illustration on some journals.
                    // Ignore only the control's class, never a logo on the image.
                    hints+=" "+parent.Id+" "+Regex.Replace(parent.GetAttributeValue("class",""),
                        @"(?i)(?<!\S)icon-(?:full-?screen|zoom(?:-in)?|expand)(?!\S)","");
                if(scientificLogo.IsMatch(alt+" "+hints)) return false;
                if(img.Attributes["data-src"]!=null || img.Attributes["data-srcset"]!=null || img.Attributes["data-lazy-src"]!=null)
                    hints=Regex.Replace(hints,@"(?i)\b(?:placeholder|loading|preloader)\b","");
                return decoration.IsMatch(hints) ||
                    (alt.Length<80 && Regex.IsMatch(alt,@"(?i)^(?:logo\b|.*\b(?:logo|logotype|avatar|favicon|icon|badge)|.*(?:徽标|站标|网站标志))\s*$"));
            }
            Uri ImageUri(string src,string alt) {
                Uri uri;
                if(String.IsNullOrWhiteSpace(src) || src.Length>4096 || src.TrimStart().StartsWith("#") ||
                   !Uri.TryCreate(Base,WebUtility.HtmlDecode(src.Trim()),out uri) || !ImageAddress(origin,uri)) return null;
                string path=uri.AbsolutePath;
                if(decoration.IsMatch(path) && !scientificLogo.IsMatch(alt+" "+path)) return null;
                return uri;
            }
            Uri ResponsiveSource(HtmlNode img,string alt) {
                var picture=img.Ancestors("picture").FirstOrDefault();
                var choices=picture==null?new[]{img}.AsEnumerable():new[]{img}.Concat(picture.Elements("source"));
                Uri best=null;
                double score=0;
                foreach(var n in choices.Take(16)) {
                    string candidates=n.GetAttributeValue("data-srcset",null)??n.GetAttributeValue("srcset","");
                    if(candidates.Length>16384 || candidates.IndexOf("data:",StringComparison.OrdinalIgnoreCase)>=0) continue;
                    foreach(var raw in candidates.Split(',').Take(32)) {
                        var parts=Regex.Split(raw.Trim(),@"\s+");
                        Uri u=ImageUri(parts[0],alt);
                        if(u==null || Regex.IsMatch(u.AbsolutePath,@"(?i)\.(?:webp|avif|svg)$") ||
                            Regex.IsMatch(u.Query,@"(?i)(?:^|[?&])(?:as|format|f)=(?:webp|avif)(?:&|$)")) continue;
                        double size=1;
                        if(parts.Length==2) {
                            double value;
                            if(!Double.TryParse(parts[1].TrimEnd('w','x'),System.Globalization.NumberStyles.AllowDecimalPoint,
                                System.Globalization.CultureInfo.InvariantCulture,out value) || value<=0) continue;
                            size=parts[1].EndsWith("x")?value*800:value;
                        }
                        // Prefer a readable, bounded variant. Very large originals
                        // may exceed the decoder budget. Keep the plain src as backup.
                        double rank=size<=2400?size:2400*2400/size;
                        if(rank>score) {score=rank;best=u;}
                    }
                }
                return best;
            }
            bool Image(HtmlNode img,string number,string caption,HashSet<string> seen=null) {
                if(Decoration(img)) return false;
                int w=img.GetAttributeValue("width",0),h=img.GetAttributeValue("height",0);
                bool lazy=img.Attributes["data-src"]!=null || img.Attributes["data-original"]!=null ||
                    img.Attributes["data-lazy-src"]!=null || img.Attributes["data-srcset"]!=null;
                // A labelled subfigure can be a genuinely tiny pixel grid. Keep
                // tracking pixels and unlabelled small controls out of the article.
                bool panel=w>=16 && h>=16 && number!=null && Regex.IsMatch(number,@"\([a-zA-Z0-9]{1,3}\)$") &&
                    !String.IsNullOrWhiteSpace(caption) && img.Ancestors("figure").Take(2).Count()==2;
                if((!lazy && !panel && ((w>0 && w<48) || (h>0 && h<40))) ||
                    (caption==null && img.GetAttributeValue("role","")=="presentation")) return false;
                string alt=Clean(img.GetAttributeValue("alt",""));
                string src=img.GetAttributeValue("src","");
                if(!lazy && src.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase))
                    return InlineImage(img,number,caption,src,seen);
                Uri plain=ImageUri(src,alt);
                Uri actual=null;
                foreach(string attribute in new[]{"data-src","data-original","data-lazy-src","data-original-src","data-full-src","data-webversion"}) {
                    actual=ImageUri(img.GetAttributeValue(attribute,""),alt);
                    if(actual!=null) break;
                }
                if(actual==null && caption!=null && img.ParentNode.Name=="a") {
                    var target=ImageUri(img.ParentNode.GetAttributeValue("href",""),alt);
                    if(target!=null && (Regex.IsMatch(target.AbsolutePath,@"(?i)\.(?:png|jpe?g|gif)$") ||
                        (plain!=null && target.Host==plain.Host && target.AbsolutePath==plain.AbsolutePath &&
                        Regex.IsMatch(target.Query,@"(?i)[?&]size=(?:medium|large)(&|$)")))) actual=target;
                }
                var responsive=ResponsiveSource(img,alt);
                Uri uri=actual??responsive??plain;
                if(uri==null || (seen!=null && !seen.Add(uri.AbsoluteUri.Split('#')[0]))) return false;
                Uri backup=new[]{plain,responsive}.FirstOrDefault(u=>u!=null && u!=uri);
                if(number==null && caption==null && alt.Length==0 && PrepareInline(img)) {
                    string mark;
                    do {mark="⟦Eq"+(++inlineNumber)+"⟧";} while(usedTokens.Contains(mark));
                    text.Append(mark);
                    var formula=new ArticleFigure{Label=mark,Url=uri,Fallback=backup,Height=32};
                    formula.Set(null,++figures<=20?"正在加载公式…":"点击加载公式");
                    inlineArt.Add(formula);
                    return true;
                }
                Flush(); figures++;
                if(String.IsNullOrEmpty(number) && img.Ancestors().Take(9).Any(p=>
                    p.Id=="graphical-abstract" || p.GetClasses().Contains("graphical-abstract"))) number="图形摘要";
                if(String.IsNullOrEmpty(number) && String.IsNullOrWhiteSpace(caption) &&
                    Regex.IsMatch(uri.AbsoluteUri,@"(?i)[./_-]e\d{3,4}(?:[.?#&-]|$)") &&
                    img.Ancestors().Any(n=>Regex.IsMatch(n.GetAttributeValue("class",""),"(?i)equation|formula"))) {
                    number="公式 "+(++equations);
                }
                var tableLabel=Regex.Match(caption??"", @"(?i)^(?:table|表)\s*[A-Z]?\d+(?=[\s.:：]|$)");
                if(tableLabel.Success && (number==null || Regex.IsMatch(uri.AbsoluteUri,@"(?i)[./_-]t\d{2,4}(?:[.?#-]|$)"))) {
                    if(uri.Host=="journals.plos.org" && Regex.IsMatch(uri.Query,@"[?&]size=medium(&|$)")) {
                        backup=uri;uri=new Uri(uri.AbsoluteUri.Replace("size=medium","size=large"));
                    }
                    number=tableLabel.Value;
                    caption=caption.Substring(tableLabel.Length).TrimStart(' ','.',':','：');
                } else if(number!="图形摘要" && !(number??"").StartsWith("公式 ")) numbered++;
                if(String.IsNullOrEmpty(number)) number=captionNumber.IsMatch(alt)?alt:"图 "+numbered;
                if(number!="图形摘要" && String.IsNullOrWhiteSpace(caption) && alt!=number && !captionNumber.IsMatch(alt) && !Regex.IsMatch(alt,@"(?i)^(?:refer to caption|thumbnail|https?://)")) caption=alt;
                var figure=new ArticleFigure { Url=uri,Fallback=backup,Label=number,TableImage=tableLabel.Success && number==tableLabel.Value,
                    Height=w>0 && h>0?Math.Min(530,Math.Max(100,685.0*h/w)):310 };
                figure.Set(null,figures<=20?"正在加载图片…":"点击加载图片");
                Add(caption??"",0,figure);
                return true;
            }
        }
    }
}
