using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace QuickGloss {
    internal sealed class Favorite {
        public string Url,Title,Folder,Keywords;
        static readonly Regex Words=new Regex(@"[A-Za-z][A-Za-z0-9]*([\-'][A-Za-z0-9]+)*|[\u3400-\u9fff]{2,}");
        static readonly HashSet<string> Ignore=new HashSet<string>(("this that with from into their these those which such they were have been more when also about after between before than used using other show through results study article what does your will how and for the are was has can its but not our new all may two one use via").Split(' '),StringComparer.OrdinalIgnoreCase);
        internal Favorite Copy() {return (Favorite)MemberwiseClone();}
        static string Limit(string text,int max) {
            if(text.Length<=max) return text;
            return text.Substring(0,Char.IsHighSurrogate(text[max-1])?max-1:max).TrimEnd();
        }
        internal static Favorite Suggest(Reading article) {
            var title=article.AllRows.Where(r=>r.Level==1).Select(r=>r.Source).FirstOrDefault()??article.Title;
            var tags=Regex.Split(article.MetaKeywords??"", @"[,;，；、|\r\n]+").Select(s=>s.Trim()).Where(s=>s.Length>0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
            if(tags.Length==0) {
                string intro=String.Join(" ",article.AllRows.Where(r=>!r.Heading && !r.HasFigure).Take(5).Select(r=>r.Source));
                var relevant=Words.Matches(title+" "+intro.Substring(0,Math.Min(4000,intro.Length))).Cast<Match>()
                    .Select(m=>m.Value).Where(s=>s.Length<=36 && (s.Length>2 || s[0]>'\u3400' || s==s.ToUpperInvariant()) && !Ignore.Contains(s));
                tags=relevant.GroupBy(s=>s,StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g=>g.Count()+(title.IndexOf(g.Key,StringComparison.OrdinalIgnoreCase)>=0?5:0))
                    .Take(5).Select(g=>g.Key).ToArray();
            }
            return new Favorite {Url=article.ArticleUrl.AbsoluteUri,Title=Limit(title,600),Folder="未分类",Keywords=Limit(String.Join("，",tags),500)};
        }
    }

    // Explicit snapshot schema. Never serialize the reader, options, request headers or browser state.
    internal sealed class SavedParagraph {
        public string Source,Output,Byline,Image,Label,TranslatedBy;
        public int Level;
        public int[] GridSpans;
        public int GridHeaders;
        public bool DisplayMath;
        public int[] MathRuns;
        public double Height;
        public List<TextMark> Marks;
        internal static SavedParagraph Capture(Passage p) {
            var row=new SavedParagraph {Source=p.Source,Output=p.Done?p.Output:null,Level=p.Level,Byline=p.Byline,DisplayMath=p.DisplayMath,MathRuns=p.MathRuns,
                Marks=p.Marks==null?null:p.Marks.Select(m=>m.Copy()).ToList()};
            if(p.HasFigure) {
                row.Image=p.Figure.Url==null?null:p.Figure.Url.AbsoluteUri;
                row.Label=p.Figure.Label;
                if(p.WebTable) {
                    var t=p.Figure.Table;
                    row.GridHeaders=t.HeaderRows;
                    row.GridSpans=new[]{t.Rows,t.Widths.Length}.Concat(t.Cells.SelectMany(c=>
                        new[]{c.Row,c.Column,c.Down,c.Across})).ToArray();
                }
                row.Height=p.Figure.Height;
            }
            return row;
        }
        static bool ValidSpan(string text,int start,int length) {
            if(start==-1) return length==0;
            if(text==null || start<0 || length<=0 || length>text.Length-start) return false;
            return !Char.IsLowSurrogate(text[start]) && !Char.IsHighSurrogate(text[start+length-1]);
        }
        internal void Validate() {
            if(Source==null || Double.IsNaN(Height) || Double.IsInfinity(Height) || Level<0 || Level>10) throw new InvalidDataException();
            if(Marks!=null) foreach(var m in Marks) {
                if(m==null || (m.Left<0 && m.Right<0) || !ValidSpan(Source,m.Left,m.LeftLength) ||
                    !ValidSpan(Output,m.Right,m.RightLength)) throw new InvalidDataException();
            }
        }
        internal void RestoreGrid(Passage row) {
            if(GridSpans==null) return;
            var s=GridSpans;
            if(s.Length<6 || s.Length>3602 || s.Length%4!=2 || Image!=null ||
                s[0]<1 || s[0]>180 || s[1]<2 || s[1]>24 || s[0]*s[1]>1800) throw new InvalidDataException();
            var values=Source.Split('\t','\n');
            if(values.Length!=(s.Length-2)/4+1) throw new InvalidDataException();
            var t=new PdfTable {Rows=s[0],HeaderDepth=GridHeaders,Widths=Enumerable.Repeat(1.0/s[1],s[1]).ToArray(),Title=values[0]};
            var used=new bool[s[0],s[1]];
            int count=0;
            for(int i=2;i<s.Length;i+=4) {
                int r=s[i],c=s[i+1],h=s[i+2],w=s[i+3];
                if(r<0 || c<0 || h<1 || w<1 || h>s[0]-r || w>s[1]-c) throw new InvalidDataException();
                for(int y=r;y<r+h;y++) for(int x=c;x<c+w;x++) {
                    if(used[y,x]) throw new InvalidDataException();
                    used[y,x]=true;count++;
                }
                t.Cells.Add(new PdfTable.Cell{Row=r,Column=c,Down=h,Across=w,Text=values[t.Cells.Count+1]});
            }
            if(count!=used.Length || t.Text!=Source) throw new InvalidDataException();
            row.Figure=new ArticleFigure{Table=t,Label=Label??"表格"};row.TableExpanded=true;
        }
        internal Passage Restore(int n,Uri origin) {
            Validate();
            var p=new Passage(n,Source,Level>0){Level=Level,Byline=Byline,DisplayMath=DisplayMath,MathRuns=InlineMath.Valid(Source,MathRuns)?MathRuns:null};
            RestoreGrid(p);
            Uri url;
            if(Uri.TryCreate(Image,UriKind.Absolute,out url) && WebSource.ImageAddress(origin,url))
                p.Figure=new ArticleFigure {Url=url,Label=Label,Height=Height};
            if(!String.IsNullOrWhiteSpace(Output)) {
                p.RestoreOutput(Output);
                if(TranslatedBy!=null && TranslatedBy.Length<=240 && !TranslatedBy.Any(Char.IsControl)) p.TranslatedBy=TranslatedBy;
            }
            p.Marks=Marks;
            return p;
        }
    }

    // One atomically replaced file per URL. The length-prefixed metadata block
    // makes browsing folders independent of the length of the saved articles.
    internal sealed class FavoriteStore {
        readonly string folder;
        internal string PreferencesPath {get {return Path.Combine(folder,"reader.json");}}
        // A second reader can open the file while Windows is replacing it.
        // Serialize the brief file operations, leaving serialization off the UI thread.
        readonly object fileGate=new object();
        internal FavoriteStore(string directory=null) {
            folder=directory??Path.Combine(Path.GetDirectoryName(Options.Location),"Favorites");
        }
        string PathFor(string url) {
            using(var hash=SHA256.Create())
                return Path.Combine(folder,BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-","")+".qgf");
        }
        static JavaScriptSerializer Json() {return new JavaScriptSerializer {MaxJsonLength=32*1024*1024};}
        static byte[] Encode(object value) {
            return Encoding.UTF8.GetBytes(Json().Serialize(value));
        }
        static T Decode<T>(byte[] bytes) {
            // Version 1.19 protected the two JSON blocks separately. Read those
            // files in place and convert them only on the next explicit write.
            if(bytes.Length==0) throw new InvalidDataException();
            if(bytes[0]!='{' && bytes[0]!='[')
                bytes=ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
            return Json().Deserialize<T>(Encoding.UTF8.GetString(bytes));
        }
        static BinaryReader Open(string path) {
            return new BinaryReader(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete));
        }
        static Favorite Header(BinaryReader input) {
            int size=input.ReadInt32();
            if(size<1 || size>256*1024) throw new InvalidDataException();
            var entry=Decode<Favorite>(input.ReadBytes(size));
            if(entry==null || String.IsNullOrWhiteSpace(entry.Title) || entry.Folder==null || String.IsNullOrEmpty(entry.Url)) throw new InvalidDataException();
            WebSource.Address(entry.Url);
            return entry;
        }
        internal List<Favorite> List(out int failed) {
            failed=0;
            var list=new List<Favorite>();
            if(Directory.Exists(folder)) foreach(string file in Directory.GetFiles(folder,"*.qgf").OrderByDescending(File.GetLastWriteTimeUtc)) {
                try { lock(fileGate) using(var input=Open(file)) list.Add(Header(input)); }
                catch(Exception) { failed++; }
            }
            return list;
        }
        internal bool Exists(Uri uri) {return File.Exists(PathFor(uri.AbsoluteUri));}
        internal Reading Read(Uri uri) {
            Favorite entry;
            byte[] body;
            lock(fileGate) using(var input=Open(PathFor(uri.AbsoluteUri))) {
                entry=Header(input);
                if(entry.Url!=uri.AbsoluteUri) throw new InvalidDataException();
                if(input.BaseStream.Length>100*1024*1024) throw new InvalidDataException();
                body=input.ReadBytes(checked((int)(input.BaseStream.Length-input.BaseStream.Position)));
            }
            var data=Decode<List<SavedParagraph>>(body);
            if(data==null || data.Count==0) throw new InvalidDataException();
            return new Reading(entry.Title,data.Select((p,i)=>p.Restore(i+1,uri)).ToList()){ArticleUrl=uri,Bookmark=entry};
        }
        internal Action Snapshot(Favorite entry,Reading article) {
            if(article.ArticleUrl==null || entry.Url!=article.ArticleUrl.AbsoluteUri) throw new InvalidDataException();
            var rows=article.AllRows.Select(p=>{
                var item=SavedParagraph.Capture(p);
                if(p.Done) item.TranslatedBy=p.TranslatedBy;
                return item;
            }).ToList();
            var metadata=entry.Copy();
            return ()=>Commit(metadata,rows);
        }
        internal void Write(Favorite entry,Reading article) { Snapshot(entry,article)(); }
        void Commit(Favorite entry,List<SavedParagraph> rows) {
            var header=Encode(entry);
            var body=Encode(rows);
            Directory.CreateDirectory(folder);
            string path=PathFor(entry.Url),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var output=new BinaryWriter(File.Create(temp))) {
                    output.Write(header.Length); output.Write(header); output.Write(body);
                }
                lock(fileGate) {
                    LocalWrite.Commit(temp,path);
                }
            } finally { if(File.Exists(temp)) LocalWrite.Retry(()=>File.Delete(temp)); }
        }
        internal void Remove(Favorite item) { lock(fileGate) File.Delete(PathFor(item.Url)); }
    }
}
