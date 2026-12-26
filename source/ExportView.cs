using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        Border exportCard;
        bool shareFile;
        CancellationTokenSource exportJob;
        void InitExport() {
            exportCard=Find<Border>("ExportCard");
            Btn("Export").Click+=delegate {ToggleExport();};
            Btn("CloseExport").Click+=delegate {HideExport();};
            Btn("AsPdf").Click+=delegate {ChooseFormat(false);};
            Btn("AsGloss").Click+=delegate {ChooseFormat(true);};
            Find<RadioButton>("BothSides").Checked+=delegate {if(book!=null) ShowTermsExport();};
            Find<RadioButton>("SourceOnly").Checked+=delegate {if(book!=null) ShowTermsExport();};
            Btn("SaveExport").Click+=delegate {SaveExport();};
            Window.PreviewMouseDown+=delegate {if(!exportCard.IsMouseOver && !Btn("Export").IsMouseOver) HideExport();};
            Window.PreviewKeyDown+=(s,e)=>{
                if(e.Handled || zoom.Visibility==Visibility.Visible) return;
                if(e.Key==Key.E && Keyboard.Modifiers==ModifierKeys.Control && book!=null && Btn("Export").IsEnabled) {
                    ToggleExport(); e.Handled=true;
                }
                if(e.Key==Key.Escape && exportCard.Visibility==Visibility.Visible) {HideExport(); e.Handled=true;}
            };
            Label("Name").SizeChanged+=delegate {Label("Name").Opacity=Label("Name").ActualWidth<45?0:1;};
            var root=(FrameworkElement)Window.Content;
            root.SizeChanged+=delegate {
                bool narrow=root.ActualWidth<930;
                Btn("Origin").Content=narrow?"↗":"原网页 ↗";
                Btn("Chapters").Padding=new Thickness(narrow?5:11,4,narrow?5:11,4);
                Btn("Chapters").ToolTip="目录与插图";
                Label("Name").Margin=new Thickness(narrow?2:12,0,narrow?2:12,0);
            };
        }
        void HideExport() { exportCard.Visibility=Visibility.Collapsed; }
        void ToggleExport() {
            if(exportCard.Visibility==Visibility.Visible) { HideExport(); return; }
            if(book==null || exportJob!=null || loading!=null || translation!=null) return;
            HideChapters(); HideShelf(); HideMatchTip(); ClearSelection();
            Find<RadioButton>(book.AllRows.Any(p=>p.Done)?"BothSides":"SourceOnly").IsChecked=true;
            Find<CheckBox>("IncludeTerms").IsChecked=false;
            ChooseFormat(false);
            exportCard.Visibility=Visibility.Visible;
            Btn("AsPdf").Focus();
        }
        void ShowTermsExport() {
            var button=Find<CheckBox>("IncludeTerms");
            button.Visibility=Visible(shareFile && book!=null && Find<RadioButton>("BothSides").IsChecked==true && Lexicon.HasEntries());
        }
        void ChooseFormat(bool share) {
            shareFile=share;ShowTermsExport();
            foreach(string name in new[]{"AsPdf","AsGloss"}) {
                bool on=(name=="AsGloss")==share;
                Btn(name).Background=on?Brushes.White:Brushes.Transparent;
                Btn(name).Foreground=on?Brushes.SaddleBrown:Brushes.DimGray;
            }
            Label("ExportHint").Text=share?(book.Pdf!=null?"包含完整原 PDF 和标记，可用 QuickGloss 打开。":
                "保存正文、标记和已加载的插图，可用 QuickGloss 离线打开。"):
                (book.Pdf!=null?"按正文重新排版，保留标记，不含原页图像。":"保留正文标记和已加载的插图，不自动翻译。");
        }
        void StopExport() {if(exportJob!=null) {exportJob.Cancel(); exportJob=null;}}
        internal static SaveFileDialog ExportDialog(string title,bool share,bool both) {
            string name=new string(title.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).Take(90).ToArray()).Trim(' ','.');
            if(name.Length>0 && Char.IsHighSurrogate(name[name.Length-1])) name=name.Substring(0,name.Length-1);
            if(name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)) name=name.Substring(0,name.Length-4);
            string ext=share?".qgloss":".pdf";
            return new SaveFileDialog {Title="导出文档",FileName=(name.Length==0?"QuickGloss":name)+(both?" - 对照":" - 原文")+ext,
                Filter=share?"QuickGloss 文档 (*.qgloss)|*.qgloss":"PDF 文档 (*.pdf)|*.pdf",DefaultExt=ext,
                AddExtension=true,OverwritePrompt=true};
        }
        internal static bool ValidExportPath(SaveFileDialog dialog) {
            return String.Equals(Path.GetExtension(dialog.FileName),"."+dialog.DefaultExt.TrimStart('.'),StringComparison.OrdinalIgnoreCase);
        }
        async void SaveExport() {
            if(book==null || exportJob!=null || loading!=null || translation!=null) return;
            var source=book;
            bool both=Find<RadioButton>("BothSides").IsChecked==true;
            var dialog=ExportDialog(book.Bookmark==null?book.Title:book.Bookmark.Title,shareFile,both);
            if(dialog.ShowDialog(Window)!=true || source!=book) return;
            if(!ValidExportPath(dialog)) {
                Label("ExportHint").Text="请使用 ."+dialog.DefaultExt.TrimStart('.')+" 扩展名。"; return;
            }
            HideExport();
            using(var op=new CancellationTokenSource()) {
                exportJob=op; Update(); Note("正在导出…");
                try {
                    int missing=await ExportTo(book,dialog.FileName,shareFile,both,op.Token,null,Find<CheckBox>("IncludeTerms").IsChecked==true);
                    if(exportJob==op) Note("已导出 "+Path.GetFileName(dialog.FileName)+(missing>0?"  ·  "+missing+" 张插图未加载，仅保留图注。":""));
                } catch(Exception ex) {
                    if(exportJob==op) Note(ex is Problem?ex.Message:shareFile?"导出失败，请检查文件权限和空间。":"PDF 导出失败，请检查文件权限和 WebView2 运行时。");
                } finally {if(exportJob==op) {exportJob=null; Update();}}
            }
        }
        internal static async Task<int> ExportTo(Reading source,string path,bool share,bool both,CancellationToken token,string profile=null,bool includeTerms=false) {
            if(source.Pdf==null) {
                for(int i=0;i<50 && source.AllRows.Any(r=>r.HasFigure && r.Figure.Loading);i++) await Task.Delay(100,token);
            }
            var data=await ReadingFile.Capture(source,both,token,!share);
            if(share && both && includeTerms)
                data.Terms=await Task.Run(()=>Lexicon.SharedTerms(data.Pages.SelectMany(p=>p).Select(p=>p.Source),token),token);
            string temp=Path.Combine(Path.GetDirectoryName(path),".quickgloss-"+Guid.NewGuid().ToString("N")+".tmp");
            try {
                if(share) await Task.Run(()=>data.Write(temp,token),token);
                else await PdfExport.Write(data,temp,token,profile);
                token.ThrowIfCancellationRequested();
                LocalWrite.Commit(temp,path);
                return data.Pages.SelectMany(p=>p).Count(p=>p.Image=="");
            } finally {if(File.Exists(temp)) LocalWrite.Retry(()=>File.Delete(temp));}
        }
    }
}
