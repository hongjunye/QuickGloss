using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickGloss {
    // Reader preferences are deliberately separate from credentials and documents.
    internal sealed class ReadingHistory {
        public int Limit=5;
        // Matching is an explicit opt-in for this reader window. Never
        // restore consent from an earlier session or a legacy preference.
        internal bool Smart;
        public List<string> Links=new List<string>();
        internal static ReadingHistory Load(string path) {
            try {
                if(path!=null && File.Exists(path) && new FileInfo(path).Length<=8*1024*1024) {
                    var data=Serializer().Deserialize<ReadingHistory>(File.ReadAllText(path));
                    data.Limit=Math.Max(0,Math.Min(100,data.Limit));
                    data.Links=data.Links.Where(Valid).Distinct(StringComparer.Ordinal).Take(data.Limit).ToList();
                    return data;
                }
            } catch(Exception) { }
            return new ReadingHistory();
        }
        static JavaScriptSerializer Serializer() {return new JavaScriptSerializer {MaxJsonLength=8*1024*1024};}
        static bool Valid(string text) {
            if(String.IsNullOrEmpty(text) || text.Length>8192) return false;
            try { WebSource.Address(text); return true; } catch(Problem) {return false;}
        }
        internal void Visit(Uri uri) {
            if(uri==null || Limit==0 || !Valid(uri.AbsoluteUri)) return;
            Links.Remove(uri.AbsoluteUri);
            Links.Insert(0,uri.AbsoluteUri);
            Trim(Limit);
        }
        internal void Trim(int count) {
            Limit=Math.Max(0,Math.Min(100,count));
            if(Links.Count>Limit) Links.RemoveRange(Limit,Links.Count-Limit);
        }
        internal void Save(string path) {
            if(path==null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(temp,Serializer().Serialize(this),new UTF8Encoding(false));
                LocalWrite.Commit(temp,path);
            } finally {if(File.Exists(temp)) LocalWrite.Retry(()=>File.Delete(temp));}
        }
    }
    internal sealed partial class DocumentReader {
        readonly ReadingHistory history;
        bool recentTab;
        void InitHistory() {
            Btn("SwitchShelf").Click+=delegate { if(recentTab) ShowLibrary(); else ShowRecent(); };
            Btn("EraseHistory").Click+=delegate { history.Links.Clear(); PersistHistory(); ShowRecent(); };
            var limit=Field("HistoryLimit");
            limit.LostKeyboardFocus+=delegate { UpdateLimit(); };
            limit.KeyDown+=(s,e)=>{if(e.Key==Key.Enter) {UpdateLimit(); limit.SelectAll(); e.Handled=true;}};
            limit.GotKeyboardFocus+=delegate {limit.SelectAll();};
        }
        void PersistHistory() {
            try { history.Save(favorites.PreferencesPath); }
            catch(Exception) { Note("无法保存阅读偏好和最近访问记录。"); }
        }
        void RememberPage() {
            if(options.Local.Private || book.ArticleUrl==null || book.Shared || history.Limit==0) return;
            try { TextRules.CheckSecrets(book.ArticleUrl.AbsoluteUri,options); }
            catch(Problem) {return;}
            history.Visit(book.ArticleUrl); PersistHistory();
        }
        void UpdateLimit() {
            if(!recentTab) return;
            int value;
            if(Int32.TryParse(Field("HistoryLimit").Text,out value)) {
                history.Trim(value); PersistHistory(); RenderRecent();
            }
            Field("HistoryLimit").Text=history.Limit.ToString();
        }
        void ShowRecent() {
            recentTab=true;
            DisplayShelf("最近访问",false);
            Field("HistoryLimit").Text=history.Limit.ToString();
            RenderRecent();
        }
        void RenderRecent() {
            var list=Find<StackPanel>("RecentLinks");
            list.Children.Clear();
            Btn("EraseHistory").IsEnabled=history.Links.Count>0;
            foreach(string link in history.Links) {
                var line=new DockPanel();
                var remove=new Button {Content="\uE711",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=11,ToolTip="移除记录",Padding=new Thickness(8)};
                AutomationProperties.SetName(remove,"移除记录");
                DockPanel.SetDock(remove,Dock.Right); line.Children.Add(remove);
                remove.Click+=delegate { history.Links.Remove(link); PersistHistory(); RenderRecent(); };
                var item=new Button {Content=new TextBlock {Text=link,Width=292,FontWeight=FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis},
                    Padding=new Thickness(6,9,6,9),ToolTip=link};
                AutomationProperties.SetName(item,link);
                item.Click+=delegate { HideShelf(); url.Text=link; Web(); };
                line.Children.Add(item); list.Children.Add(line);
            }
            if(history.Links.Count==0) list.Children.Add(new TextBlock {Text=history.Limit==0?"已关闭最近访问":"暂无访问记录",Style=(Style)Window.FindResource("Hint"),
                HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,24,0,24)});
        }
    }
}
