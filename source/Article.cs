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
        internal Uri Url;
        internal Uri FullSize {
            get {
                if(Url==null || Url.Host!="media.springernature.com" || !Url.AbsolutePath.StartsWith("/lw685/springer-static/image/",StringComparison.Ordinal)) return null;
                return new Uri(Url.AbsoluteUri.Replace("/lw685/springer-static/image/","/full/springer-static/image/"));
            }
        }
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
                            request.Headers.Accept.ParseAdd("image/png, image/jpeg, image/gif");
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
                                    return DecodeImage(bytes);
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
        static readonly Regex auxiliary=new Regex(@"(?i)(?:^|[\s_-])(?:recommendations?|related-(?:articles|subjects|posts)|social-share|share-tools|article-metrics|article-actions|download-pdf|breadcrumb[s]?|visually-hidden|cookie-banner|advertisement|newsletter|figure-link|author-list)(?:$|[\s_-])");
        static readonly Regex captionNumber=new Regex(@"(?i)^(?:fig(?:ure)?\.?|图)\s*S?\d+[a-z]?[.:：]?$");
        static readonly Regex minorLink=new Regex(@"(?i)^(?:full size (?:image|table)|view (?:full[- ]size )?(?:image|figure|table)|download (?:pdf|figure|image|citation)|open in (?:a )?new (?:tab|window)|google scholar|pubmed|查看大图|下载\s*PDF)$");
        static readonly Regex tailSection=new Regex(@"(?i)^(?:references|bibliography|acknowledg[e]?ments|author information|ethics declarations|additional information|electronic supplementary material|rights and permissions|about this article|参考文献|版权信息)$");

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
                if(articles.Count==1 || best.InnerText.Length>main.InnerText.Length*.5) root=best;
            }
            var meta=doc.DocumentNode.Descendants("meta").ToLookup(m=>m.GetAttributeValue("name",""),
                m=>Clean(m.GetAttributeValue("content","")),StringComparer.OrdinalIgnoreCase);
            var title=doc.DocumentNode.SelectSingleNode("//title");
            if(IsAccessPage(title==null?"":Clean(title.InnerText)) ||
                (body.SelectSingleNode(".//input[translate(@type,'PASSWORD','password')='password']|.//*[@id='challenge-form']")!=null &&
                 body.SelectSingleNode(".//article//p")==null))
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
            if(bodyMatter!=null) {
                var owner=bodyMatter.Ancestors("article").First();
                h1=owner.SelectSingleNode(".//h1");
                core=bodyMatter;
            }
            bool paper=core!=null || meta["citation_doi"].Any();
            var extractor=new ArticleParser(page,paper,token);
            var baseNode=doc.DocumentNode.SelectSingleNode("//base[@href]");
            Uri basis;
            if(baseNode!=null && Uri.TryCreate(page,baseNode.GetAttributeValue("href",""),out basis) && basis.Host==page.Host)
                extractor.Base=basis;
            if(core!=null && (bodyMatter!=null || core.SelectSingleNode(".//p")!=null)) {
                string headline=h1==null?name:Clean(h1.InnerText);
                if(headline.Length>0 && !core.Descendants("h1").Any()) extractor.Add(headline,1,null);
                if(bodyMatter!=null) {
                    var summary=bodyMatter.Ancestors("article").First().SelectSingleNode(".//*[@id='abstracts']");
                    if(summary!=null) extractor.Visit(summary);
                }
                root=core;
            }
            extractor.Visit(root);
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
            int level,paragraphDepth,figures,numbered;
            static readonly Regex labelled=new Regex(@"^(?<label>(?:fig(?:ure)?\.?|图)\s*S?\d+[a-z]?)(?:[.:：]|\s+|(?=[\u4e00-\u9fff])|$)",RegexOptions.IgnoreCase);
            static readonly Regex containerClass=new Regex(@"(?:^|\s)(?:fig-section|fig|figure|figure-wrap|fig-wrapper|article-figure|fig-container)(?:\s|$)",RegexOptions.IgnoreCase);
            static readonly Regex legendClass=new Regex(@"(?:^|\s)(?:fig(?:ure)?-(?:description|legend|caption|caption-content|caption-title)|figcaption|figure__caption(?:__text__content)?|caption)(?:\s|$)",RegexOptions.IgnoreCase);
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
                if(text.Length==0) return;
                string content=String.Join("\n",text.ToString().Split('\u0000').Select(Clean)).Trim();
                text.Clear();
                if(content.Length==0 || minorLink.IsMatch(content)) return;
                if(paper && (content=="•" || content=="Open access" || content=="Article" || content=="Cite this article")) return;
                Add(content,level,null);
            }
            static bool Invisible(HtmlNode node) {
                return skip.Contains(node.Name) || node.Attributes["hidden"]!=null ||
                    node.GetAttributeValue("aria-hidden","")=="true" || hidden.IsMatch(node.GetAttributeValue("style","")) ||
                    auxiliary.IsMatch(node.GetAttributeValue("class","")) || node.GetAttributeValue("role","")=="navigation";
            }
            internal void Visit(HtmlNode node) {
                token.ThrowIfCancellationRequested();
                if(node.NodeType==HtmlNodeType.Text) { text.Append(((HtmlTextNode)node).Text); return; }
                string tag=node.Name;
                if(node.NodeType==HtmlNodeType.Comment || consumed.Contains(node) || Invisible(node)) return;
                if(paper && node.GetClasses().Contains("dropBlock__holder")) return;
                if(paper && (node.Id=="MagazineFulltextArticleBodySuffix" ||
                    (tag=="section" && tailSection.IsMatch(node.GetAttributeValue("data-title",""))))) return;
                if((tag=="figure" || ((tag=="div" || tag=="section") &&
                    (node.GetAttributeValue("role","")=="figure" || containerClass.IsMatch(node.GetAttributeValue("class",""))) &&
                    node.Descendants("figure").Count()<2)) && Figure(node)) return;
                if(tag=="img") { Image(node,null,null); return; }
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
            }
            bool Figure(HtmlNode figure) {
                var images=figure.Descendants("img").Where(x=>!Invisible(x) && !x.Ancestors().TakeWhile(a=>a!=figure).Any(Invisible)).ToList();
                if(images.Count==0) return false;
                var ids=new HashSet<string>(images.SelectMany(img=>new[]{"aria-describedby","aria-labelledby"}
                    .SelectMany(attr=>img.GetAttributeValue(attr,"").Split(' '))).Where(id=>id.Length>0));
                var roots=figure.Descendants().Where(n=>n.NodeType==HtmlNodeType.Element &&
                    (CaptionNode(n) || ids.Contains(n.Id) || (figure.Name=="figure" && n.Name=="p"))).ToList();
                var sibling=FollowingCaption(figure);
                if(sibling!=null) roots.Add(sibling);
                if(figure.Name!="figure" && roots.Count==0) return false;
                var candidates=new HashSet<HtmlNode>(roots);
                var text=new StringBuilder();
                foreach(var n in roots.Where(n=>!n.Ancestors().Any(candidates.Contains))) {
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
                if(number==null && (figure.Ancestors().Any(n=>n.Id=="graphical-abstract") ||
                    images[0].GetAttributeValue("alt","").StartsWith("Graphical abstract",StringComparison.OrdinalIgnoreCase)))
                    number="图形摘要";
                string legend=String.Join("\n",lines.Where(l=>l.Length>0));
                bool added=false;
                foreach(var img in images) {
                    if(Image(img,added?null:number,added?"":legend)) added=true;
                }
                if(added && sibling!=null) consumed.Add(sibling);
                return added;
            }
            bool Image(HtmlNode img,string number,string caption) {
                int w=img.GetAttributeValue("width",0),h=img.GetAttributeValue("height",0);
                if((w>0 && w<48) || (h>0 && h<40) || img.GetAttributeValue("role","")=="presentation") return false;
                string alt=Clean(img.GetAttributeValue("alt",""));
                if(caption==null && (auxiliary.IsMatch(img.GetAttributeValue("class","")) ||
                    Regex.IsMatch(img.GetAttributeValue("class",""),@"(?i)\b(icon|avatar|logo|badge|emoji)\b"))) return false;
                string src=img.GetAttributeValue("data-src",null)??img.GetAttributeValue("data-original",null)??img.GetAttributeValue("src","");
                if(String.IsNullOrWhiteSpace(src) || src.StartsWith("data:",StringComparison.OrdinalIgnoreCase))
                    src=img.GetAttributeValue("srcset","").Split(',')[0].Trim().Split(' ')[0];
                Uri uri;
                if(String.IsNullOrWhiteSpace(src) || !Uri.TryCreate(Base,WebUtility.HtmlDecode(src),out uri) ||
                    !ImageAddress(origin,uri)) return false;
                Flush(); figures++;
                if(number!="图形摘要") numbered++;
                if(String.IsNullOrEmpty(number)) number=captionNumber.IsMatch(alt)?alt:"图 "+numbered;
                if(number!="图形摘要" && String.IsNullOrWhiteSpace(caption) && alt!=number && !captionNumber.IsMatch(alt)) caption=alt;
                var figure=new ArticleFigure { Url=uri,Label=number,
                    Height=w>0 && h>0?Math.Min(530,Math.Max(100,685.0*h/w)):310 };
                figure.Set(null,figures<=20?"正在加载图片…":"点击加载图片");
                Add(caption??"",0,figure);
                return true;
            }
        }
    }
}
