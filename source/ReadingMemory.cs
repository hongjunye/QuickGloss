using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace QuickGloss {
    internal static class ReadingMemory {
        static readonly object gate=new object();
        internal static bool Enabled=true;
        static Lite db;
        static string PathDb {get {return Path.Combine(Catalog.Data,"ReadingCache.db");}}
        static Lite Store {
            get {
                if(db==null) {
                    db=new Lite(PathDb);
                    db.Query("CREATE TABLE IF NOT EXISTS memory (doc TEXT, source TEXT, engine TEXT, answer TEXT, stamp INTEGER, PRIMARY KEY(doc,source,engine))");
                    db.Query("CREATE INDEX IF NOT EXISTS by_age ON memory(stamp)");
                    db.Query("CREATE TABLE IF NOT EXISTS places(doc TEXT PRIMARY KEY,page INTEGER)");
                }
                return db;
            }
        }
        internal static string Hash(byte[] data) {
            using(var sha=SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(data));
        }
        static string Digest(string s) {return Hash(Encoding.UTF8.GetBytes(s??""));}
        // Keep annotation coordinates tied to the original text, even on translation upgrades.
        static string TranslationKey(Passage row,Options o) {
            if(row.DisplayMath) return Digest("math-display-v1|"+row.Source);
            if(row.MathRuns!=null) return Digest("math-inline-v1|"+String.Join(",",row.MathRuns)+"|"+row.Source);
            if(row.HasTable) return Digest("grid-v4|"+(o.Cloud?"api|":"local|")+row.Source);
            // A code once translated as a calendar date must not be replayed.
            // Annotation identifiers and reading positions remain stable.
            if(ReadingLanguage.PublicationCode(row.Source)) return Digest("code-v1|"+row.Source);
            if(row.HasFigure || ReadingFormat.IsLabelled(row.Source)) return Digest("caption-v2|"+row.Source);
            // Keep compatible body text, while retiring old dictionary-style headings.
            if(row.Heading || ReadingLanguage.Heading(row.Source)!=null)
                return Digest("section-v3|"+(o.Cloud?"api|":"local|")+row.Source);
            return Digest(o.Cloud?"prose-v2|"+row.Source:ReadingLanguage.Version+"|body|"+row.Source);
        }
        internal static string Identify(Reading book) {
            if(book.Pdf!=null) return Hash(book.Pdf.OriginalBytes);
            return Digest((book.ArticleUrl==null?"":book.ArticleUrl.AbsoluteUri)+"\n"+String.Join("\n",book.AllRows.Select(x=>x.Source)));
        }
        internal static int Position(string doc) {
            if(!Enabled || doc=="") return 0;
            lock(gate) try {
                var p=Store.Query("SELECT page FROM places WHERE doc=?",doc).FirstOrDefault();
                return p==null?0:Math.Max(0,Int32.Parse(p[0]));
            } catch {return 0;}
        }
        internal static void Remember(Reading book,int page,Options options) {
            if(!Enabled || book==null || book.Shared || book.Identity=="" || options.Local.Private || book.Pdf==null) return;
            lock(gate) try {
                Store.Query("INSERT OR REPLACE INTO places VALUES(?,?)",book.Identity,page.ToString());
                var json=new JavaScriptSerializer();
                foreach(var r in book.AllRows.Where(a=>a.Marks!=null || a.HadMarks)) {
                    var id=r.MemoryKey;
                    if(id==null) continue;
                    if(r.Marks==null || r.Marks.Count==0) AnnotationStore.Query("DELETE FROM notes WHERE doc=? AND pos=?",book.Identity,id);
                    else AnnotationStore.Query("INSERT OR REPLACE INTO notes VALUES(?,?,?,?)",book.Identity,id,Digest(r.Output),json.Serialize(r.Marks));
                }
            } catch {}
        }
        static Lite notes;
        static Lite AnnotationStore {
            get {
                if(notes==null) {
                    notes=new Lite(Path.Combine(Catalog.Data,"Marks.db"));
                    notes.Query("CREATE TABLE IF NOT EXISTS notes(doc TEXT,pos TEXT,output TEXT,marks TEXT,PRIMARY KEY(doc,pos))");
                }
                return notes;
            }
        }
        internal static bool Restore(Reading book,List<Passage> rows,int page,Options o) {
            if(!Enabled || book==null || book.Identity=="" || book.Bookmark!=null || book.Shared || o.Local.Private) return false;
            bool old=false;
            lock(gate) try {
                // The same heading can occur in both ordinary and clinical
                // sections. Reuse only the result from its actual context.
                var choice=o.Select(o.Snapshot());
                choice.Biomedical=false;
                string plain=Digest(choice.CacheId);
                choice.Biomedical=true;
                string clinical=Digest(choice.CacheId);
                var json=new JavaScriptSerializer();
                for(int n=0;n<rows.Count;n++) {
                    var r=rows[n];
                    if(r.MemoryKey!=null) continue;
                    string key=Digest(r.Source);
                    r.MemoryKey=page+"."+n+"."+key;
                    if(!r.Done && !r.Running) {
                        var hits=Store.Query("SELECT answer,engine FROM memory WHERE doc=? AND source=? AND engine IN (?,?)",book.Identity,TranslationKey(r,o),plain,clinical);
                        string profile=hits.Count>0 && TranslationStyle.BiomedicalNeighborhood(rows,n)?clinical:plain;
                        var hit=hits.FirstOrDefault(x=>x[1]==profile);
                        if(hit!=null && hit[0].Length!=0) {r.RestoreOutput(hit[0]);r.TranslatedBy=o.Engine;}
                    }
                    if(book.Pdf==null) continue;
                    var mark=AnnotationStore.Query("SELECT output,marks FROM notes WHERE doc=? AND pos=?",book.Identity,r.MemoryKey).FirstOrDefault();
                    if(mark==null) continue;
                    var marks=json.Deserialize<List<TextMark>>(mark[1]);
                    if(mark[0]!=Digest(r.Output)) foreach(var m in marks) m.Put(true,-1,0);
                    marks.RemoveAll(m=>m.Left<0 && m.Right<0);
                    r.Marks=marks;r.HadMarks=true;
                }
            } catch {}
            book.OldCache|=old;return old;
        }
        // Commit the small set of completed rows in a single SQLite statement.
        // A cancellation flushes only already displayed, complete results. A
        // cache clear while a request was pending always wins.
        static volatile int generation;
        internal sealed class Writes {
            readonly int revision=generation;
            readonly List<string> values=new List<string>();
            int capacity;
            internal void Add(string doc,Options options,Passage row,string answer,string vocabulary) {
                if(!Enabled || doc=="" || options.Local.Private || String.IsNullOrEmpty(answer)) return;
                string profile=options.CacheId;
                if(vocabulary!=null && vocabulary!=options.Local.Fingerprint()) return;
                values.AddRange(new[]{doc,TranslationKey(row,options),Digest(profile),answer,DateTime.UtcNow.Ticks.ToString()});
                capacity=options.Local.Capacity;
            }
            internal void Flush() {
                if(values.Count==0) return;
                lock(gate) try {
                    if(!Enabled || generation!=revision) return;
                    var slots=String.Join(",",Enumerable.Repeat("(?,?,?,?,?)",values.Count/5));
                    Store.Query("INSERT OR REPLACE INTO memory VALUES"+slots,values.ToArray());
                    if(new FileInfo(PathDb).Length>capacity*1000000L) {
                        Store.Query("DELETE FROM memory WHERE rowid IN (SELECT rowid FROM memory ORDER BY stamp LIMIT (SELECT count(*)/5+1 FROM memory))");
                        Store.Query("VACUUM");
                    }
                } catch {} finally {values.Clear();}
            }
        }
        internal static void Put(string doc,Options options,Passage row,string vocabulary=null) {
            if(!row.Done) return;
            var writes=new Writes();
            writes.Add(doc,options,row,row.Output,vocabulary);
            writes.Flush();
        }
        internal static string Usage() {lock(gate) return (File.Exists(PathDb)?new FileInfo(PathDb).Length/1e6:0).ToString("0.0")+" MB";}
        internal static void Clear(string doc) {
            lock(gate) {
                generation++;
                if(doc=="") {Store.Query("DELETE FROM memory");Store.Query("DELETE FROM places");}
                else {Store.Query("DELETE FROM memory WHERE doc=?",doc);Store.Query("DELETE FROM places WHERE doc=?",doc);}
                Store.Query("VACUUM");
            }
        }
    }
    internal sealed partial class DocumentReader {
        CancellationTokenSource prefetch;
        bool prefetchOn;
        void HaltAhead() {
            prefetchOn=false;
            if(prefetch!=null) {prefetch.Cancel();prefetch=null;}
        }
        internal void InterruptAhead() {HaltAhead();}
        async void Pretranslate(Passage current=null,int page=-1) {
            if(!prefetchOn || options.Cloud || paused || book==null || (book.Pdf==null && current==null) || translation!=null) return;
            if(!options.Local.AllowsDocument(options.Local.Tier) || !Catalog.Ready(options.Local.Active)) return;
            if(prefetch!=null) prefetch.Cancel();
            using(var op=prefetch=new CancellationTokenSource()) {
                var source=book;
                int from=current!=null?page:index+1;
                var profile=options.Select(options.Snapshot());
                profile.Document=source.Identity;
                try {
                    await Task.Delay(900,op.Token);
                    // After a single translation, warm at most two neighbours
                    // (including articles); never enqueue an entire web page.
                    int remaining=current!=null?2:options.Local.Tier==Tier.Balanced?5:24;
                    for(int i=from;i<Math.Min(source.Count,from+2) && remaining>0;i++) {
                        var list=await source.Page(i,op.Token);
                        op.Token.ThrowIfCancellationRequested();
                        ReadingMemory.Restore(source,list,i,profile);
                        int start=current!=null && i==from?list.IndexOf(current)+1:0;
                        if(current!=null && i==from && start==0) return;
                        for(int n=start;n<list.Count && remaining>0;n++) {
                            var row=list[n];
                            if(!row.InArticle || row.HasTable || row.Done || row.Running) continue;
                            if(source!=book || options.Cloud || profile.Cloud || paused || profile.CacheId!=options.CacheId) return;
                            remaining--;
                            await Task.Delay(80,op.Token);
                            var preview=row.TranslationCopy(1);
                            var local=profile.Select(profile.Snapshot());
                            local.Biomedical=TranslationStyle.BiomedicalNeighborhood(list,n);
                            string vocabulary=local.Local.Fingerprint();
                            await preview.Translate(api,local,op.Token,source.Memory);
                            op.Token.ThrowIfCancellationRequested();
                            if(!row.Done && !row.Running && source==book && !options.Cloud) {
                                row.TranslatedBy=profile.Engine;row.Set(preview.Output,true);
                                if(!source.Shared) ReadingMemory.Put(source.Identity,local,row,vocabulary);
                            }
                        }
                    }
                    Update();
                } catch(Exception) { /* A background miss must never interrupt the foreground reader. */ }
                finally {if(prefetch==op) prefetch=null;}
            }
        }
        IEnumerable<int> InReadingOrder(List<Passage> list) {
            var order=Enumerable.Range(0,list.Count);
            if(!IsWeb || list!=rows || !Window.IsVisible) return order;
            return order.OrderBy(i=>{
                var container=pairs.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
                if(container==null || !container.IsVisible) return 1;
                var y=container.TranslatePoint(new Point(),scroll).Y;
                return y<scroll.ActualHeight && y+container.ActualHeight>0?0:1;
            }).ToArray();
        }
        void EditTerms(string selection) {
            var source=book;
            if(source==null || !Panels.Terms(Window,selection) || book!=source) return;
            HaltAhead();source.Memory.Clear();
            Note(options.Local.Disabled.Contains("user")?"词条已保存。请在词典管理中启用用户词典。":
                "用户词典已更新，划词和所有文档共用。点击 ↻ 可重译。");
        }
        void InitTerminology() {
            Btn("Terms").Click+=delegate { EditTerms(null); };
            Btn("ClearBookCache").Click+=delegate {
                if(book==null || book.Identity=="") return;
            if(!Panels.Confirm(Window,"清除本文的翻译记忆？已打开的内容、收藏和高亮将保留。","清除本文翻译记忆","清除")) return;
                try {HaltAhead();ReadingMemory.Clear(book.Identity);book.Memory.Clear();Note("已清除本文翻译记忆。");}
                catch {Note("无法清理翻译记忆。");}
            };
            selectionIcon.ToolTip="点击翻译，右键添加到用户词典";
            selectionIcon.PreviewMouseRightButtonUp+=(s,e)=>{
                if(book==null || String.IsNullOrWhiteSpace(selected)) return;
                e.Handled=true;string term=selected;ClearSelection();
                EditTerms(term);
            };
        }
    }
}
