using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        readonly FavoriteStore favorites;
        readonly DispatcherTimer saveTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        bool dirty,fromList,confirmRemove;
        Task writing;
        Border shelf;
        Favorite editing;
        List<Favorite> entries;
        string filter;
        TextBox Field(string name) { return Find<TextBox>(name); }
        bool CanBookmark {get {return IsWeb && book.ArticleUrl!=null && url.Text.Trim()==book.ArticleUrl.AbsoluteUri && loading==null && access.Visibility!=Visibility.Visible;}}
        void InitFavorites() {
            shelf=Find<Border>("LibraryCard");
            saveTimer.Tick+=delegate { AutoSave(); };
            Btn("Library").Click+=delegate { ToggleLibrary(false); };
            Btn("Bookmark").Click+=delegate { ToggleLibrary(true); };
            Btn("RefreshTranslations").Click+=delegate { if(book!=null) Translate(true,null,true); };
            Btn("CloseShelf").Click+=delegate { HideShelf(); };
            Btn("CancelFavorite").Click+=delegate { ExitEditor(); };
            Btn("DeleteFavorite").Click+=delegate { RemoveFavorite(); };
            Btn("SaveFavorite").Click+=delegate { SaveFavorite(); };
            Field("ShelfQuery").TextChanged+=delegate { if(entries!=null) RenderEntries(); };
            Field("SavedFolder").GotKeyboardFocus+=delegate { Field("SavedFolder").SelectAll(); };
            Window.PreviewMouseDown+=delegate {
                if(!shelf.IsMouseOver && !Btn("Bookmark").IsMouseOver && !Btn("Library").IsMouseOver) HideShelf();
            };
            Window.PreviewKeyDown+=(s,e)=>{
                if(e.Handled || zoom.Visibility==Visibility.Visible) return;
                if(e.Key==Key.Escape && shelf.Visibility==Visibility.Visible) { HideShelf(); e.Handled=true; }
                if(e.Key==Key.D && Keyboard.Modifiers==ModifierKeys.Control && CanBookmark) { ToggleLibrary(true); e.Handled=true; }
                if(e.Key==Key.O && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)) { ToggleLibrary(false); e.Handled=true; }
            };
        }
        void FavoriteControls() {
            Btn("Library").IsEnabled=loading==null;
            var star=Btn("Bookmark");
            star.Visibility=Visible(CanBookmark);
            bool saved=book!=null && book.Bookmark!=null;
            star.Content=saved?"\uE735":"\uE734";
            star.ToolTip=saved?"编辑收藏  Ctrl+D":"收藏此网页  Ctrl+D";
            var update=Btn("RefreshTranslations");
            update.Visibility=Visible(book!=null && book.AllRows.Any(r=>r.Done && r.InArticle));
            update.IsEnabled=loading==null && translation==null && !paused;
        }
        void ScheduleSave() {
            if(book==null || book.Bookmark==null) return;
            dirty=true;
            if(!saveTimer.IsEnabled) saveTimer.Start();
        }
        // Detach the text/offsets on the dispatcher, then serialize and
        // write long articles off-thread. Never let an older write win.
        async void AutoSave() {
            if(writing!=null) return;
            saveTimer.Stop();
            if(!dirty || book==null || book.Bookmark==null) return;
            var save=writing=Task.Run(favorites.Snapshot(book.Bookmark,book));
            dirty=false;
            try { await save; }
            catch(Exception) {
                if(writing==save) { dirty=true; Note("自动保存失败，请检查本机存储空间或文件权限。"); }
            } finally { if(writing==save) writing=null; }
        }
        void FinishWrite() {
            if(writing==null) return;
            try { writing.GetAwaiter().GetResult(); }
            catch(Exception) { dirty=true; }
            writing=null;
        }
        void FlushFavorite() {
            saveTimer.Stop();
            FinishWrite();
            if(!dirty || book==null || book.Bookmark==null) return;
            try { favorites.Write(book.Bookmark,book); dirty=false; }
            catch(Exception) { Note("未能保存最新译文和标记，请检查本机存储空间或文件权限。"); }
        }
        bool OpenFavorite(Uri uri) {
            if(!favorites.Exists(uri)) return false;
            FlushFavorite();
            if(dirty) return true;
            Load(token=>Task.Run(()=>{
                try {return favorites.Read(uri);}
                catch(Exception) {throw new Problem("无法读取收藏。请确认当前 Windows 账户，或使用浏览器重新导入。");}
            },token),0);
            return true;
        }
        void RestoreMatchingRows(Reading next) {
            if(next==null || next.Bookmark!=null || next.ArticleUrl==null || !favorites.Exists(next.ArticleUrl)) return;
            // An explicit browser import can differ from the saved snapshot.
            // Only carry over exact text, type and occurrence matches.
            Reading previous;
            try { previous=favorites.Read(next.ArticleUrl); }
            catch(Exception) { throw new Problem("无法读取原有收藏，已保留原文件。"); }
            next.Bookmark=previous.Bookmark;
            var matches=previous.AllRows.GroupBy(p=>new {p.Source,p.HasFigure}).ToDictionary(g=>g.Key,g=>new Queue<Passage>(g));
            foreach(var row in next.AllRows) {
                Queue<Passage> found;
                if(!matches.TryGetValue(new {row.Source,row.HasFigure},out found) || found.Count==0) continue;
                var old=found.Dequeue();
                if(old.Done) {row.RestoreOutput(old.Output);row.TranslatedBy=old.TranslatedBy;}
                row.Marks=old.Marks;
            }
        }
        void HideShelf() {
            if(shelf.Visibility==Visibility.Collapsed) return;
            UpdateLimit(); recentTab=false;
            shelf.Visibility=Visibility.Collapsed;
            entries=null; editing=null;
            Find<StackPanel>("ShelfResults").Children.Clear();
        }
        void ToggleLibrary(bool edit) {
            if(loading!=null || (edit && !CanBookmark)) return;
            if(shelf.Visibility==Visibility.Visible && (editing!=null)==edit) { HideShelf(); return; }
            HideChapters(); HideExport(); ClearSelection(); FlushFavorite();
            int errors;
            try { entries=favorites.List(out errors); }
            catch(Exception) { Note("无法读取本机收藏夹。"); return; }
            shelf.Visibility=Visibility.Visible;
            Label("ShelfWarning").Text=errors==0?"":errors+" 条收藏无法读取，已保留原文件。";
            if(edit) EditFavorite(book.Bookmark??Favorite.Suggest(book),false);
            else {
                filter=null; Field("ShelfQuery").Clear(); ShowLibrary();
            }
        }
        void ExitEditor() { if(fromList) ShowLibrary(); else HideShelf(); }
        void DisplayShelf(string heading,bool edit) {
            Label("ShelfHeading").Text=heading;
            Btn("SwitchShelf").Visibility=Visible(!edit);
            Btn("SwitchShelf").Content=recentTab?"收藏夹":"最近访问";
            Find<DockPanel>("RecentView").Visibility=Visible(!edit && recentTab);
            Find<ScrollViewer>("ShelfEdit").Visibility=Find<DockPanel>("EditActions").Visibility=Visible(edit);
            Find<DockPanel>("ShelfList").Visibility=Visible(!edit && !recentTab);
        }
        void EditFavorite(Favorite item,bool list) {
            editing=item; fromList=list; confirmRemove=false;
            bool existing=list || book.Bookmark!=null;
            DisplayShelf(existing?"编辑收藏":"收藏网页",true);
            Field("SavedTitle").Text=item.Title; Field("SavedFolder").Text=item.Folder; Field("SavedTags").Text=item.Keywords;
            Btn("DeleteFavorite").Visibility=Visible(existing);
            Btn("DeleteFavorite").Content="移除收藏";
            var choices=Find<WrapPanel>("FolderChoices");
            choices.Children.Clear();
            foreach(string name in Folders()) AddFolderButton(choices,name,false,()=>{Field("SavedFolder").Text=name;});
            Find<ScrollViewer>("ShelfEdit").ScrollToTop();
            Field("SavedTitle").Focus();
        }
        void SaveFavorite() {
            string title=Field("SavedTitle").Text.Trim(),folder=Field("SavedFolder").Text.Trim();
            if(title.Length==0) { Label("ShelfWarning").Text="请输入标题。"; return; }
            FinishWrite();
            var item=new Favorite {Url=editing.Url,Title=title,Folder=folder.Length>0?folder:"未分类",Keywords=Field("SavedTags").Text.Trim()};
            try {
                var article=book!=null && book.ArticleUrl!=null && book.ArticleUrl.AbsoluteUri==item.Url?book:favorites.Read(new Uri(item.Url));
                favorites.Write(item,article);
                article.Bookmark=item;
                if(article==book) { dirty=false; saveTimer.Stop(); }
                if(fromList) { entries[entries.IndexOf(editing)]=item; filter=item.Folder; }
                Update(); ExitEditor();
            } catch(Exception) { Label("ShelfWarning").Text="收藏保存失败，请检查本机存储空间或文件权限。"; }
        }
        void RemoveFavorite() {
            if(!confirmRemove) { confirmRemove=true; Btn("DeleteFavorite").Content="确认移除"; Label("ShelfWarning").Text="同时删除这篇网页在本机保存的译文和标记。"; return; }
            FinishWrite();
            try { favorites.Remove(editing); }
            catch(Exception) { Label("ShelfWarning").Text="移除失败，请检查文件权限。"; return; }
            if(book!=null && book.Bookmark!=null && book.Bookmark.Url==editing.Url) {
                book.Bookmark=null; dirty=false; saveTimer.Stop();
            }
            entries.Remove(editing); filter=null; Label("ShelfWarning").Text="";
            Update(); ExitEditor();
        }
        IEnumerable<string> Folders() { return entries.Select(e=>e.Folder).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s=>s); }
        static void AddFolderButton(WrapPanel panel,string name,bool active,Action click) {
            var button=new Button {Content=new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis},MaxWidth=280,ToolTip=name,
                FontSize=13,Padding=new Thickness(10,4,10,4),Margin=new Thickness(0,0,5,5),
                Background=new SolidColorBrush(active?Color.FromRgb(255,228,204):Color.FromRgb(246,241,235)),
                Foreground=active?Brushes.SaddleBrown:Brushes.DimGray};
            button.Click+=delegate { click(); };
            panel.Children.Add(button);
        }
        void ShowLibrary() {
            UpdateLimit();
            if(editing!=null) Label("ShelfWarning").Text="";
            editing=null;
            recentTab=false;
            DisplayShelf("网页收藏夹",false);
            var choices=Find<WrapPanel>("ShelfFolders");
            choices.Children.Clear();
            if(entries.Count>0) AddFolderButton(choices,"全部",filter==null,()=>{filter=null; ShowLibrary();});
            foreach(string name in Folders()) AddFolderButton(choices,name,String.Equals(name,filter,StringComparison.OrdinalIgnoreCase),()=>{filter=name; ShowLibrary();});
            RenderEntries();
            Field("ShelfQuery").Focus();
        }
        void RenderEntries() {
            var results=Find<StackPanel>("ShelfResults");
            results.Children.Clear();
            string query=Field("ShelfQuery").Text.Trim();
            Label("ShelfPlaceholder").Visibility=Visible(query.Length==0);
            foreach(var item in entries) {
                if(filter!=null && !String.Equals(item.Folder,filter,StringComparison.OrdinalIgnoreCase)) continue;
                string search=item.Title+" "+item.Folder+" "+item.Keywords+" "+item.Url;
                if(!query.Split(' ').All(q=>search.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)) continue;
                var line=new DockPanel {Margin=new Thickness(0,2,0,2)};
                var edit=new Button {Content="\uE70F",FontFamily=new FontFamily("Segoe MDL2 Assets"),ToolTip="编辑收藏",
                    Margin=new Thickness(3,0,0,0),Padding=new Thickness(7), VerticalAlignment=VerticalAlignment.Center};
                AutomationProperties.SetName(edit,"编辑 "+item.Title);
                DockPanel.SetDock(edit,Dock.Right); line.Children.Add(edit);
                edit.Click+=delegate { EditFavorite(item,true); };
                var text=new StackPanel {Width=286};
                text.Children.Add(new TextBlock {Text=item.Title,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brushes.Black});
                string detail=item.Folder+"  ·  "+(String.IsNullOrEmpty(item.Keywords)?new Uri(item.Url).Host:item.Keywords);
                text.Children.Add(new TextBlock {Text=detail,Style=(Style)Window.FindResource("Hint"),FontWeight=FontWeights.Normal,Margin=new Thickness(0,3,0,0)});
                var open=new Button {Content=text,Padding=new Thickness(5,7,5,7),ToolTip=item.Title+"\n"+item.Url};
                AutomationProperties.SetName(open,item.Title);
                open.Click+=delegate { if(!OpenFavorite(new Uri(item.Url))) Label("ShelfWarning").Text="此收藏已被移除。"; };
                line.Children.Add(open); results.Children.Add(line);
            }
            if(results.Children.Count==0) results.Children.Add(new TextBlock {Text=entries.Count==0?"打开网页后，点地址栏的星标收藏":"没有匹配的收藏",
                Margin=new Thickness(8,22,8,26),HorizontalAlignment=HorizontalAlignment.Center,Style=(Style)Window.FindResource("Hint")});
        }
    }
}
