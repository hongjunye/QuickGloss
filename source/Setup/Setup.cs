using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly:AssemblyTitle("QuickGloss · 离线解压包")]
[assembly:AssemblyVersion("2.0.0.0")]
[assembly: AssemblyInformationalVersion("2.0.0-beta3")]
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace QuickGloss.Distribution {
    // No installer service, machine-wide settings, startup registration or
    // elevation. Stage within the chosen parent and never overwrite a folder.
    internal sealed class Setup:Form {
        static readonly Assembly self=typeof(Setup).Assembly;
        internal static string Hash(Stream stream) {
            using(var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static void Extract(string destination,Action<string,int> report,CancellationToken stop,string previousFolder=null) {
            if(String.IsNullOrWhiteSpace(destination) || !Path.IsPathRooted(destination)) throw new ArgumentException();
            string target=Path.GetFullPath(destination.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar);
            if(Directory.Exists(target) || File.Exists(target) || target.Length<4 || target[1]!=':' || target[2]!='\\')
                throw new IOException("请选择尚不存在的本机文件夹。");
            SourceAssets.NoLinks(target);
            // A full installer is another valid upgrade path. Keep it out
            // of any existing app tree, even when no delta base was supplied.
            for(string p=Path.GetDirectoryName(target);!String.IsNullOrEmpty(p) && p.Length>3;p=Path.GetDirectoryName(p))
                if(File.Exists(Path.Combine(p,"QuickGloss.exe")) && Directory.Exists(Path.Combine(p,"Resources")))
                    throw new SourceAssets.Mismatch("请使用旧版目录以外的新文件夹。");
            using(var baseline=SourceAssets.Open(previousFolder,target)) {
            var parent=Directory.CreateDirectory(Path.GetDirectoryName(target));
            string stage=Path.Combine(parent.FullName,".QG-"+Guid.NewGuid().ToString("N").Substring(0,16));
            Directory.CreateDirectory(stage);
            try {
                using(var listing=new StreamReader(self.GetManifestResourceStream("index"),Encoding.UTF8))
                using(var stream=new BinaryReader(self.GetManifestResourceStream("content"))) {
                    long total=stream.BaseStream.Length;
                    long progress=0,expected=0;
                    using(var sizes=new StreamReader(self.GetManifestResourceStream("index"),Encoding.UTF8)) {
                        string record;
                        while((record=sizes.ReadLine())!=null) expected+=int.Parse(record.Split('\t')[1]);
                    }
                    if(expected<=0 || expected>600000000) throw new InvalidDataException();
                    byte[] previous=null;
                    string line;
                    while((line=listing.ReadLine())!=null) {
                        stop.ThrowIfCancellationRequested();
                        string[] row=line.Split('\t');
                        string path=Path.GetFullPath(Path.Combine(stage,row[0]));
                        if(row.Length!=7 || row[0].Contains(":") || !path.StartsWith(stage+"\\",StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException();
                        int bytes=Int32.Parse(row[1]),size=Int32.Parse(row[2]),intermediate=Int32.Parse(row[6]);
                        if(intermediate<0 || intermediate>100000000) throw new InvalidDataException();
                        if(bytes<0 || bytes>100000000 || size<0 || size>100000000) throw new InvalidDataException();
                        report(Path.GetFileName(path),(int)(progress*100/expected));
                        progress+=bytes;
                        if(row[5]=="reuse" && size==0 && baseline!=null) {
                            baseline.Restore(row[0],path,bytes,row[3],stop);
                            continue;
                        }
                        if(row[5]=="embedded" && size==0) {
                            // Read only the verified staged application as data.
                            // The three notice files must match their own hashes.
                            if(row[0]!="ThirdParty.txt" && row[0]!="Resources/Notices/Catalog.json" && row[0]!="Resources/Notices/Babel.lock.json")
                                throw new InvalidDataException();
                            if(bytes>1000000 || bytes<=0) throw new InvalidDataException();
                            using(var app=new BinaryReader(File.OpenRead(Path.Combine(stage,"QuickGloss.exe")))) {
                                if(bytes>app.BaseStream.Length-intermediate) throw new InvalidDataException();
                                app.BaseStream.Position=intermediate;
                                var notice=app.ReadBytes(bytes);
                                if(notice.Length!=bytes || Hash(new MemoryStream(notice))!=row[3]) throw new InvalidDataException();
                                Directory.CreateDirectory(Path.GetDirectoryName(path));
                                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                                    file.Write(notice,0,notice.Length);
                            }
                            continue;
                        }
                        if(size<13) throw new InvalidDataException();
                        byte[] buffer=stream.ReadBytes(size);
                        if(buffer.Length!=size || Hash(new MemoryStream(buffer))!=row[4]) throw new InvalidDataException();
                        int header=row[5]=="weights"?BitConverter.ToInt32(buffer,size-4):size;
                        if(header<13 || header>size) throw new InvalidDataException();
                        var decoder=new SevenZip.Compression.LZMA.Decoder();
                        decoder.SetDecoderProperties(buffer.Take(5).ToArray());
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using(var input=new MemoryStream(buffer,13,header-13,false))
                        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,131072)) {
                            if(row[5]=="none" && bytes==intermediate)
                                decoder.Code(input,file,size-13,bytes,null);
                            else using(var temp=new MemoryStream(intermediate)) {
                                decoder.Code(input,temp,header-13,intermediate,null);
                                if(temp.Length!=intermediate) throw new InvalidDataException();
                                stop.ThrowIfCancellationRequested();
                                if(row[5]=="baseline" && baseline!=null)
                                    baseline.Rebuild(row[0],temp.GetBuffer(),file,bytes,stop);
#if !QG_UPGRADE
                                else if(row[5]=="branches") RestoreData.Branches(temp.GetBuffer(),file,bytes,stop);
                                else if(row[5]=="weights") Weights.Restore(temp.GetBuffer(),buffer,header,file,bytes,stop);
                                else if(row[5]=="vocabulary") RestoreData.Vocabulary(temp.GetBuffer(),previous,file,bytes,stop);
                                else if(row[5]=="word_graph") RestoreData.WordGraph(temp.GetBuffer(),file,bytes,stop);
                                else if(row[5]=="columns") RestoreData.Database(temp.GetBuffer(),file,bytes,stop);
                                else if(row[5]=="index_delta") RestoreData.Lexical(temp.GetBuffer(),file,bytes,stop);
#endif
                                else throw new InvalidDataException();
                            }
                            file.Position=0;
                            if(file.Length!=bytes || Hash(file)!=row[3]) throw new InvalidDataException();
                            if(row[0].EndsWith(".spm",StringComparison.Ordinal)) {
                                if(bytes>8000000) throw new InvalidDataException();
                                file.Position=0;
                                previous=new byte[bytes];
                                int offset=0;
                                while(offset<bytes) {
                                    int count=file.Read(previous,offset,bytes-offset);
                                    if(count==0) throw new EndOfStreamException();
                                    offset+=count;
                                }
                            }
                        }
                    }
                    if(progress!=expected || stream.BaseStream.Position!=total) throw new InvalidDataException();
                }
                stop.ThrowIfCancellationRequested();
                if(!File.Exists(Path.Combine(stage,"QuickGloss.exe"))) throw new InvalidDataException();
                Directory.Move(stage,target);
            } finally {if(Directory.Exists(stage)) Directory.Delete(stage,true);}
            }
        }
        readonly Label state=new Label {AutoSize=true,MaximumSize=new Size(460,0),Text="解压到新文件夹，原有设置和个人词典会保留。"};
        readonly TextBox source=new TextBox {Name="source",AllowDrop=true,Dock=DockStyle.Fill};
        readonly Button choose=new Button {Text="选择…",AutoSize=true,FlatStyle=FlatStyle.Flat};
        readonly TextBox destination=new TextBox {Name="destination",Dock=DockStyle.Fill,Margin=new Padding(2,5,10,3)};
        readonly Button browse=new Button {Text="选择…",AutoSize=true,FlatStyle=FlatStyle.Flat};
        readonly Button run=new Button {Text="开始解压",AutoSize=true,Padding=new Padding(10,3,10,3)};
        readonly ProgressBar bar=new ProgressBar{Dock=DockStyle.Fill,Height=6,Style=ProgressBarStyle.Continuous};
        CancellationTokenSource cancel;
        bool complete;
        Setup() {
            Text="QuickGloss · 离线解压";
            Icon=Icon.ExtractAssociatedIcon(self.Location);
            StartPosition=FormStartPosition.CenterScreen; FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;Font=new Font("Microsoft YaHei UI",10);
            BackColor=Color.FromArgb(255,249,240); ForeColor=Color.FromArgb(68,43,26);
            // Keep font, icon and controls proportional on high-DPI displays.
            AutoScaleMode=AutoScaleMode.None;
            float scale;
            using(var graphics=CreateGraphics()) scale=graphics.DpiX/96f;
            Func<int,int> px=points=>(int)Math.Round(points*scale);
            SuspendLayout();
            AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
            var area=new TableLayoutPanel {ColumnCount=2,Padding=new Padding(px(22),px(18),px(22),px(18)),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink};
            area.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,px(368)));
            area.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var header=new FlowLayoutPanel {WrapContents=false,Margin=new Padding(0,0,0,px(8)),AutoSize=true};
            var logo=new PictureBox {Size=new Size(px(36),px(36)),Margin=new Padding(0,0,px(10),0),SizeMode=PictureBoxSizeMode.Zoom};
            using(var file=self.GetManifestResourceStream("mark"))
            using(var image=Image.FromStream(file)) logo.Image=new Bitmap(image);
            header.Controls.Add(logo);
            header.Controls.Add(new Label {Text="QuickGloss",Font=new Font(Font.FontFamily,15,FontStyle.Bold),AutoSize=true,Margin=new Padding(0,px(3),0,0)});
            header.Controls.Add(new Label {Text="2.0.0-beta3",ForeColor=Color.FromArgb(132,99,70),AutoSize=true,Margin=new Padding(px(5),px(9),0,0)});
            area.Controls.Add(header,0,0);area.SetColumnSpan(header,2);
            state.MaximumSize=new Size(px(430),0);state.Margin=new Padding(0,px(4),0,px(12));
            area.Controls.Add(state,0,1);area.SetColumnSpan(state,2);
            destination.Margin=new Padding(px(2),px(5),px(8),px(3));browse.Margin=new Padding(0,px(3),0,px(3));
            browse.Padding=new Padding(px(5),0,px(5),0);
            destination.Text=Suggest(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)+"\\Programs");
            int row=2;
            if(SourceAssets.Needed) {
                Text="QuickGloss · 离线升级";
                state.Text="选择 1.30.1 r15 原目录或拖入原始 ZIP。旧版保持不变。";
                source.Text=SourceAssets.Suggest();
                source.AccessibleName="旧版路径或 ZIP";
                source.Margin=destination.Margin;choose.Margin=browse.Margin;choose.Padding=browse.Padding;
                source.DragEnter+=(s,e)=>e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                source.DragDrop+=(s,e)=>{
                    var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                    if(paths!=null && paths.Length==1) source.Text=paths[0];
                };
                choose.Click+=delegate {
                    using(var dlg=new FolderBrowserDialog{Description="选择原版 1.30.1 r15 目录，需包含 QuickGloss.exe 和 Resources。原始 ZIP 可拖入左侧输入框。"})
                        if(dlg.ShowDialog(this)==DialogResult.OK) source.Text=dlg.SelectedPath;
                };
                area.Controls.Add(new Label {Text="旧版位置 · 仅读取",AutoSize=true,Margin=new Padding(0,0,0,px(3))},0,row++);
                area.Controls.Add(source,0,row);area.Controls.Add(choose,1,row++);
                area.Controls.Add(new Label {Text="新版位置 · 新建文件夹",AutoSize=true,Margin=new Padding(0,px(9),0,px(3))},0,row++);
            }
            destination.AccessibleName="解压位置";
            area.Controls.Add(destination,0,row);area.Controls.Add(browse,1,row++);
            bar.Height=px(4);bar.Margin=new Padding(px(2),px(13),px(2),px(13)); area.Controls.Add(bar,0,row++);area.SetColumnSpan(bar,2);
            run.BackColor=Color.FromArgb(210,78,8);run.ForeColor=Color.White;run.FlatStyle=FlatStyle.Flat;
            run.FlatAppearance.BorderSize=0;run.Anchor=AnchorStyles.Right;
            run.Margin=new Padding(0);run.Padding=new Padding(px(14),px(5),px(14),px(5));
            area.Controls.Add(run,0,row);area.SetColumnSpan(run,2);Controls.Add(area);AcceptButton=run;
            ResumeLayout(true);
            browse.Click+=delegate {
                if(complete) {Open(destination.Text);return;}
                using(var dlg=new FolderBrowserDialog{Description="选择存放 QuickGloss 的文件夹，将创建新的子目录。"})
                    if(dlg.ShowDialog(this)==DialogResult.OK) destination.Text=Suggest(dlg.SelectedPath);
            };
            FormClosing+=(s,e)=>{if(cancel!=null) {e.Cancel=true;cancel.Cancel();state.Text="正在取消…";}};
            run.Click+=async delegate {
                if(complete) {if(Open(Path.Combine(destination.Text,"QuickGloss.exe"))) Close();return;}
                if(cancel!=null) {cancel.Cancel();return;}
                string path=destination.Text.Trim().Trim('"');
                destination.Text=path;
                string prior=SourceAssets.Needed?source.Text:null;
                browse.Enabled=destination.Enabled=source.Enabled=choose.Enabled=false;run.Text="取消";
                cancel=new CancellationTokenSource();
                try {
                    await Task.Run(()=>Extract(path,(name,progress)=>BeginInvoke(new Action(()=>{
                        state.Text="正在解压并校验  ·  "+name;bar.Value=progress;
                    })),cancel.Token,prior));
                    complete=true;state.Text="已解压。可打开文件夹，或启动 QuickGloss。";
                    bar.Value=100;run.Text="启动 QuickGloss";browse.Text="打开目录";
                } catch(OperationCanceledException) {state.Text="已取消。";}
                catch(SourceAssets.Mismatch ex) {state.Text=ex.Message;}
                catch(InvalidDataException) {state.Text="文件校验失败，请重新取得完整的解压包。";}
                catch(Exception) {state.Text="解压失败，请选择未使用的文件夹，检查写入权限和可用空间。";}
                finally {
                    if(!complete) {run.Text="开始解压";destination.Enabled=source.Enabled=choose.Enabled=true;bar.Value=0;}
                    browse.Enabled=true;cancel.Dispose();cancel=null;
                }
            };
        }
        static string Suggest(string parent) {
            string first=Path.Combine(parent,"QuickGloss-2.0.0-beta3"),path=first;
            for(int n=2;Directory.Exists(path) || File.Exists(path);n++) path=first+" ("+n+")";
            return path;
        }
        bool Open(string path) {
            try {Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return true;}
            catch {state.Text="无法打开，请在文件夹中启动 QuickGloss.exe。";return false;}
        }
        [STAThread] static int Main(string[] args) {
            if(SourceAssets.Needed && args.Length==4 && args[0]=="--extract" && args[2]=="--from") {
                try {Extract(args[1],delegate{},CancellationToken.None,args[3]);return 0;} catch {return 1;}
            }
            if(!SourceAssets.Needed && args.Length==2 && args[0]=="--extract") {
                try {Extract(args[1],delegate{},CancellationToken.None);return 0;} catch {return 1;}
            }
            if(args.Length!=0) return 2;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Setup());return 0;
        }
    }
}
