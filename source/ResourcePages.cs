using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace QuickGloss {
    internal sealed partial class Preferences {
        PreferencesData local;
        bool movingTier;
        T Field<T>(string name) where T:FrameworkElement {return (T)Window.FindName(name);}
        void InitLocal(Options o) {
            local=o.Local.Copy();
            Field<CheckBox>("Phonetic").IsChecked=local.Phonetic;
            Field<CheckBox>("Speak").IsChecked=local.Voice;
            Field<CheckBox>("General").IsChecked=local.General;
            Field<RadioButton>(local.GeneralFirst?"GeneralFirst":"Bio").IsChecked=true;
            RefreshSceneTier();
            Field<Button>("Lexicons").Click+=delegate {Panels.Dictionaries(Window,local);};
            Field<Button>("LocalModels").Click+=delegate {
                Panels.Models(Window,local);
                drafts[0].Tier=local.Tier;
                RefreshSceneTier();
            };
            Field<Button>("SavedWords").Click+=delegate {Panels.Saved(Window);};
            Field<Button>("Advanced").Click+=delegate {ShowAdvanced();};
            Field<Button>("Legal").Click+=delegate {Panels.Legal(Window);};
        }
        void ReadLocal(PreferencesData p) {
            p.Phonetic=Field<CheckBox>("Phonetic").IsChecked==true;
            p.General=Field<CheckBox>("General").IsChecked==true;
            p.Voice=Field<CheckBox>("Speak").IsChecked==true;
            p.GeneralFirst=Field<RadioButton>("GeneralFirst").IsChecked==true;
            if(p.Tier!=Tier.Cloud && !Catalog.Ready(p.Active) && !Panels.Ensure(Window,p.Active))
                throw new Problem("未更改设置，请选择已安装的模型。");
        }
        void UpdateTier() {
            bool cloud=local.Tier==Tier.Cloud;
            foreach(string name in new[]{"CloudPanel","CloudModel","CloudDomain","Check"}) Field<FrameworkElement>(name).Visibility=cloud?Visibility.Visible:Visibility.Collapsed;
            Field<FrameworkElement>("DomainPanel").Visibility=cloud?Visibility.Collapsed:Visibility.Visible;
            if(!cloud) {CancelPlan(); StopModels(); ModelMessage(null);}
            check.Visibility=cloud && !PlanTab?Visibility.Visible:Visibility.Collapsed;
            ShowSpeed();
        }
    }
    internal sealed partial class ResultView {
        internal Action<Tier> Pick;
        internal Action<SceneChoice> PickModel,RememberModel;
        internal Action Explain;
        EntryCard card;
        Options owner;
        bool expanded,engineResult,contextAvailable;
        internal Action ReturnWord;
        TextBox InlineWord {get {return (TextBox)Window.FindName("InlineWord");}}
        void ShowInlineWord(bool visible) {
            InlineWord.Text=visible?card.Display(true,true,true):"";
            InlineWord.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
            if(!engineResult) return;
            Tool("MoreWord").Content=visible?"收起 ⌃":"展开 ⌄";
            Tool("MoreWord").ToolTip=visible?"收起下方的词典释义":"在译文下方对照完整词典释义";
            UpdatePronunciation();
        }
        SpeechSynthesizer voice;
        Button Tool(string id) {return (Button)Window.FindName(id);}
        internal static int EnglishVoice(string[] cultures) {
            int index=Array.FindIndex(cultures,c=>String.Equals(c,"en-US",StringComparison.OrdinalIgnoreCase));
            return index>=0?index:Array.FindIndex(cultures,c=>c=="en" || c.StartsWith("en-",StringComparison.OrdinalIgnoreCase));
        }
        internal void InitTools() {
            Tool("MoreWord").Click+=delegate {
                if(engineResult) {ShowInlineWord(InlineWord.Visibility!=Visibility.Visible);return;}
                expanded=!expanded;RenderCard();
            };
            Tool("Explain").Click+=delegate {
                if(engineResult) {if(ReturnWord!=null) ReturnWord();return;}
                if(Explain!=null) Explain();
            };
            Tool("Star").Click+=delegate {
                try {Lexicon.Star(Source.Text,card!=null && !engineResult?card.Primary:Translation.Text);Tool("Star").Content="★";}
                catch {Status.Text="收藏失败";}
            };
            Tool("Say").Click+=delegate {
                try {
                    if(voice==null) {
                        var tts=new SpeechSynthesizer();
                        try {
                            var voices=tts.GetInstalledVoices().Where(v=>v.Enabled).ToArray();
                            int index=EnglishVoice(voices.Select(v=>v.VoiceInfo.Culture.Name).ToArray());
                            if(index<0) {Status.Text="请安装英语语音";return;}
                            tts.SelectVoice(voices[index].VoiceInfo.Name);voice=tts;
                        } finally {if(voice==null) tts.Dispose();}
                    }
                    voice.SpeakAsyncCancelAll();voice.SpeakAsync(Source.Text);
                } catch { Status.Text="本机语音不可用"; }
            };
            Tool("PickTier").Click+=delegate {
                if(owner==null) return;
                var menu=new ContextMenu {PlacementTarget=Tool("PickTier"),Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                foreach(var t in Catalog.Tiers) {
                    if(t==Tier.Cloud && PickModel!=null && owner.AvailableCloud(Scene.Selection).Any()) continue;
                    string engine=Catalog.Engine(t);
                    string label=t==Tier.Cloud?owner.Name+" · 在线":Catalog.Title(engine)+(Catalog.Ready(engine)?"":" · 下载");
                    var item=new MenuItem{Header=Catalog.TierName(t)+"    "+label,IsChecked=owner.Local.Tier==t};
                    item.Click+=delegate {if(Pick!=null) Pick(t);};
                    menu.Items.Add(item);
                }
                if(PickModel!=null) {
                    var snapshot=owner;
                    Panels.SceneMenu(menu,snapshot,Scene.Selection,PickModel,RememberModel==null?null:
                        new Action(()=>RememberModel(SceneChoice.From(snapshot,snapshot.Local.Tier))));
                }
                Tool("PickTier").ContextMenu=menu;
                menu.Closed+=delegate {Tool("PickTier").ClearValue(FrameworkElement.ContextMenuProperty);};
                Panels.OpenMenu(menu);
            };
        }
        void ResetTools() {
            card=null;expanded=engineResult=contextAvailable=false;owner=null;
            ShowInlineWord(false);
            ((DockPanel)Window.FindName("Tools")).Visibility=Visibility.Collapsed;
            Tool("Star").Content="☆";
            modeSwitch.IsEnabled=true;modeSwitch.ToolTip=null;
        }
        internal void DisplayTools(Options o,EntryCard word=null,bool hasContext=false,bool translatingWord=false) {
            owner=o;
            if(!translatingWord) {card=word;contextAvailable=hasContext;}
            engineResult=translatingWord && card!=null;
            ShowInlineWord(engineResult && InlineWord.Visibility==Visibility.Visible);
            modeSwitch.IsEnabled=true;modeSwitch.ToolTip=null;
            var tools=(DockPanel)Window.FindName("Tools");tools.Visibility=Visibility.Visible;
            Tool("Star").Visibility=Visibility.Visible;
            Tool("MoreWord").Visibility=Tool("Explain").Visibility=card!=null?Visibility.Visible:Visibility.Collapsed;
            Tool("PickTier").Visibility=Visibility.Visible;
            Tool("PickTier").Content=Catalog.TierName(o.Local.Tier)+" ⌄";
            Tool("PickTier").ToolTip=o.Engine+" · 仅切换本次选文的档位，优先使用该档缓存";
            if(!engineResult) Tool("Say").Visibility=Visibility.Collapsed;
            if(word!=null) { RenderCard();return; }
            if(engineResult) {
                Tool("Explain").Content="返回词典";
                Tool("Explain").ToolTip="恢复上次查词结果，未完成的翻译会停止";
            }
            if(o.Local.Active=="mozilla") modeSwitch.ToolTip="极速翻译的意译优先使用本地习语，直译保留原句结构。";
        }
        internal bool HasWord {get {return card!=null;}}
        internal string RestoreWord() {
            if(card==null) return null;
            engineResult=false;
            ShowInlineWord(false);
            RenderCard();
            return card.Primary;
        }
        void UpdatePronunciation() {
            Tool("Say").Visibility=(expanded || owner.Local.Voice || InlineWord.Visibility==Visibility.Visible) && !System.Text.RegularExpressions.Regex.IsMatch(card.Word,@"[\u3400-\u9fff]")?Visibility.Visible:Visibility.Collapsed;
        }
        void RenderCard() {
            if(card==null) return;
            modeSwitch.Visibility=Visibility.Collapsed;
            Tool("MoreWord").Content=expanded?"收起 ⌃":"展开 ⌄";
            Tool("MoreWord").ToolTip=expanded?"只显示首选释义":"显示音标、词性和更多释义";
            string model=owner.Local.Active;
            bool sentence=model=="mozilla";
            Tool("Explain").Content=!contextAvailable?"单独翻译":sentence?"翻译上下文":"结合原句释义";
            Tool("Explain").ToolTip=!contextAvailable?"未获取上下文。用当前档位只翻译所选文字。":
                sentence?"翻译选词附近的原文，帮助判断词义。":"让当前模型根据附近的原文解释这个词在此处的意思。";
            UpdatePronunciation();
            bool compact=Source.Text.Length<=15;
            Source.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            SetText(compact?Source.Text:"本地词典",card.Display(expanded,owner.Local.Phonetic,owner.Local.General),true,false);
            Status.ToolTip=compact?null:Source.Text;
        }
    }
    internal sealed partial class Panels {
        internal static void OpenMenu(ContextMenu menu) {
            menu.Style=(Style)Application.Current.FindResource("PaperMenu");
            menu.ItemContainerStyle=(Style)Application.Current.FindResource("PaperChoice");
            menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
            Glass.TrimMenuPopup(menu);
            menu.IsOpen=true;
        }
        internal static void StyleChoice(ComboBox box) {
            box.Style=(Style)Application.Current.FindResource("PanelDrop");
            Glass.TrimMenu(box);
        }
        readonly Button done;
        Func<bool> accept;
        readonly DockPanel foot;
        readonly ScrollViewer scroll;
        readonly Window page;
        readonly StackPanel body=new StackPanel();
        readonly TextBlock notice=new TextBlock {Foreground=Brushes.SaddleBrown,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        static readonly Brush orange=new SolidColorBrush(Color.FromRgb(164,62,10));
        static readonly Brush light=new SolidColorBrush(Color.FromRgb(249,238,228));
        static readonly Brush muted=new SolidColorBrush(Color.FromRgb(110,85,68));
        internal Panels(Window parent,string title,int width=550) {
            page=new Window {Title="QuickGloss · "+title,Icon=UI.Mark,Owner=parent,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=width,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI"),FontSize=14,SizeToContent=SizeToContent.Height,
                MaxHeight=Math.Max(360,SystemParameters.WorkArea.Height-44),Background=Brushes.Transparent,AllowsTransparency=true,UseLayoutRounding=true};
            TextOptions.SetTextFormattingMode(page,TextFormattingMode.Display);
            if(parent==null) {
                page.WindowStartupLocation=WindowStartupLocation.CenterScreen;
                page.ShowInTaskbar=true;
            } else {
                foreach(object key in parent.Resources.Keys)
                    if((key is Type && !Equals(key,typeof(TextBox)) && !Equals(key,typeof(TextBlock))) || Equals(key,"field"))
                        page.Resources[key]=parent.Resources[key];
            }
            if(page.TryFindResource("OrangeAction")==null) page.Resources.MergedDictionaries.Add(UI.Styles());
            page.Resources[typeof(Button)]=(Style)page.FindResource("OrangeAction");
            page.Resources[typeof(CheckBox)]=(Style)page.FindResource("PanelCheck");
            var frame=new DockPanel{Margin=new Thickness(22,18,22,16)};
            page.Content=new Border {Child=frame,CornerRadius=new CornerRadius(22),Background=new SolidColorBrush(Color.FromRgb(255,249,241)),BorderBrush=Brushes.Bisque,BorderThickness=new Thickness(1)};
            var header=new DockPanel{Margin=new Thickness(0,0,0,12),Background=Brushes.Transparent};
            var dismiss=ButtonFor("×",()=>page.Close());
            dismiss.ToolTip="关闭";dismiss.FontSize=19;dismiss.Padding=new Thickness(6,0,6,2);dismiss.Background=Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetName(dismiss,"关闭");
            DockPanel.SetDock(dismiss,Dock.Right);header.Children.Add(dismiss);
            header.Children.Add(new Image {Source=UI.Mark,Width=26,Height=26,Margin=new Thickness(0,0,10,0)});
            header.Children.Add(new TextBlock {Text=title,Foreground=orange,FontSize=18,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
            header.Cursor=Cursors.SizeAll;
            header.MouseLeftButtonDown+=(s,e)=>{
                if(e.Handled || e.ButtonState!=MouseButtonState.Pressed || dismiss.IsMouseOver) return;
                page.WindowStartupLocation=WindowStartupLocation.Manual;
                page.DragMove();e.Handled=true;
            };
            DockPanel.SetDock(header,Dock.Top);frame.Children.Add(header);
            foot=new DockPanel{Margin=new Thickness(0,14,0,0)};
            var close=done=ButtonFor("完成",delegate {if(accept==null || accept()) page.Close();});
            close.MinWidth=82;close.Background=Brushes.FloralWhite;close.Foreground=orange;close.BorderBrush=new SolidColorBrush(Color.FromRgb(234,180,135));
            DockPanel.SetDock(close,Dock.Right);foot.Children.Add(close);foot.Children.Add(notice);
            DockPanel.SetDock(foot,Dock.Bottom);frame.Children.Add(foot);
            scroll=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            frame.Children.Add(scroll);
            page.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape) page.Close();};
            NameScope.SetNameScope(page,new NameScope());page.RegisterName("Surface",page.Content);page.RegisterName("Dismiss",dismiss);
            Glass.Attach(page,true);
        }
        void Show() {page.ShowDialog();}
        internal Button ButtonFor(string title,Action run) {
            var b=new Button{Content=title,Foreground=orange,Background=light,Padding=new Thickness(11,5,11,5),Margin=new Thickness(3,1,0,1),Cursor=Cursors.Hand};
            b.Click+=delegate {try {run();} catch(Problem e){notice.Text=e.Message;} catch {notice.Text="无法完成操作，请检查文件和权限。";}};
            return b;
        }
        TextBlock Text(string value,int size=13) {return new TextBlock{Text=value,FontSize=size,Foreground=muted,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,4,4,4)};}
        DockPanel Row(UIElement label,params UIElement[] right) {
            var row=new DockPanel{Margin=new Thickness(0,4,4,4)};
            foreach(var el in right.Reverse()) {DockPanel.SetDock(el,Dock.Right);row.Children.Add(el);}
            row.Children.Add(label);body.Children.Add(row);return row;
        }
        CheckBox Toggle(string text,bool state,Action<bool> apply) {
            var x=new CheckBox {Content=text,IsChecked=state,VerticalAlignment=VerticalAlignment.Center,Foreground=muted,Margin=new Thickness(0,6,0,6)};
            x.Click+=delegate {apply(x.IsChecked==true);};return x;
        }
        internal static bool Ensure(Window owner,string id) {
            if(Catalog.Ready(id)) return true;
            if(id=="mozilla") {
                if(!Environment.Is64BitProcess) {Tell(owner,"内置模型需要 Windows x64。");return false;}
                var missing=Catalog.Items.Values.Where(x=>x.Id=="mozilla" || x.Count>0 && !x.Installed && !File.Exists(x.LocalPack) && !File.Exists(x.Disabled)).ToArray();
                return Download(owner,missing) && Catalog.Ready(id);
            }
            var asset=Catalog.Items[id];
            var list=new List<AssetInfo>();
            if(id=="hy3") {
                if(!Catalog.Items["cpu"].Installed) list.Add(Catalog.Items["cpu"]);
            }
            if(id=="babel" && !Catalog.Items["bridge"].Installed) list.Add(Catalog.Items["bridge"]);
            if(!asset.Installed) list.Add(asset);
            return Download(owner,list.ToArray()) && Catalog.Ready(id);
        }
        internal static bool Download(Window owner,params AssetInfo[] parts) {
            return DownloadView(owner,parts,null);
        }
        internal static bool DownloadView(Window owner,AssetInfo[] parts,Action<Window> render,LocalComponents source=null) {
            if(parts.Length==0) return true;
            var job=Transfer.Get(parts);
            var p=new Panels(owner,"安装与校验",480);
            if(source==null && render==null) source=LocalComponents.Find(AppDomain.CurrentDomain.BaseDirectory,job.Parts);
            foreach(var x in job.Parts) p.body.Children.Add(p.Text(x.Name+"   ·   "+x.Size+"   ·   "+x.License));
            p.body.Children.Add(p.Text("建议预留 "+Math.Ceiling(job.Parts.Sum(x=>x.Space)/1000000.0)+" MB。关闭窗口后任务继续，网络下载可在退出后续传。"));
            var local=p.ButtonFor("本机安装",delegate{});
            local.Background=new SolidColorBrush(Color.FromRgb(255,226,200));
            local.BorderBrush=new SolidColorBrush(Color.FromRgb(234,180,135));
            bool direct=LocalComponents.AcceptsFiles(job.Parts);
            string formats=direct?String.Join("、",job.Parts.Select(a=>a.Id=="hy3"?"GGUF":"ZIP").Distinct()):"";
            string guide=direct?"可拖入官方 "+formats+" 文件或本机索引。":"可拖入 .qgsources 本机组件索引。";
            var found=p.Text(guide);
            p.page.RegisterName("LocalInstall",local);
            p.page.AllowDrop=true;
            string information=direct?String.Join("\n",job.Parts.Select(a=>(a.Url??a.Id).Split('/').Last())):guide;
            found.ToolTip=information;
            Action<string[]> select=files=>{
                if(job.Running || job.Complete) return;
                var supplied=LocalComponents.Pick(files,job.Parts);
                if(supplied==null) {
                    source=null;
                    job.Message=direct?"文件不匹配，请检查格式、版本与大小。":"请选择与当前组件匹配的 .qgsources 索引。";
                    return;
                }
                source=supplied;
                job.Message="点击「本机安装」后校验并安装，不会联网。";
            };
            var pick=p.ButtonFor("选择文件…",()=>{
                var dialog=new OpenFileDialog {Multiselect=direct,Title="选择本机组件",
                    Filter=direct?"本机组件或索引|*.zip;*.gguf;*.qgsources":"本机组件索引|*.qgsources"};
                if(dialog.ShowDialog(p.page)==true) select(dialog.FileNames);
            });
            pick.ToolTip=information;
            p.page.RegisterName("PickComponents",pick);
            p.Row(found,pick);
            var bar=new ProgressBar{Height=6,Maximum=1,Foreground=orange,Background=light,BorderThickness=new Thickness(0),Margin=new Thickness(0,12,0,9)};
            p.body.Children.Add(bar);
            var detail=p.Text("");detail.ToolTip=guide;p.body.Children.Add(detail);
            var start=p.ButtonFor("开始下载",delegate{});
            var pause=p.ButtonFor("暂停",job.Pause);
            var discard=p.ButtonFor("移除临时文件",job.Discard);
            var choices=new Grid();
            choices.ColumnDefinitions.Add(new ColumnDefinition());
            choices.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            choices.Children.Add(local);choices.Children.Add(start);
            p.Row(choices,pause,discard);
            Action refresh=()=>{
                bar.Value=job.Fraction;
                if(source!=null && source.Individual && !job.Running &&
                    !job.Parts.Any(x=>source.Has(x) && !x.Installed)) source=null;
                found.Text=source==null?guide:!source.Individual?"已找到本机索引，安装时逐个校验。":
                    source.Supports(job.Parts)?"已选择本机文件，安装时逐个校验。":
                    job.Parts.Any(x=>x.Id=="cpu" && source.Has(x))?"仅安装运行库。模型可另行选择或下载。":"仅安装模型。运行库可另行选择或下载。";
                pick.IsEnabled=!job.Running && !job.Complete;
                local.Visibility=source!=null?Visibility.Visible:Visibility.Collapsed;
                Grid.SetColumn(start,source!=null?1:0);
                local.IsEnabled=!job.Running && !job.Complete;
                local.ToolTip=source==null?null:source.Index;
                local.Content=job.Running && job.Local?"安装中":"本机安装";
                detail.Text=String.Format("{0:0.0} / {1:0.0} MB    {2:P1}",job.Received/1e6,job.Total/1e6,job.Fraction);
                p.notice.Text=job.Running && job.Fraction>=1?"正在校验并安装…":job.Message;
                start.IsEnabled=!job.Running && !job.Complete;
                discard.IsEnabled=start.IsEnabled && job.Received>0;
                pause.IsEnabled=job.Running;
                start.Content=job.Running && !job.Local?"下载中":source!=null?"联网下载":job.Received==0?"开始下载":"继续下载";
                p.done.Content=job.Running?(job.Local?"后台安装":"后台下载"):"完成";
                if(job.Complete && p.page.IsVisible) p.page.Close();
            };
#if QUICKGLOSS_TEST
            p.page.RegisterName("SelectParts",new Action<string[]>(files=>{select(files);refresh();}));
#endif
            start.Click+=async delegate {var task=job.Run();refresh();await task;};
            local.Click+=async delegate {
                if(source==null) return;
                var task=job.Run(source);refresh();await task;
            };
            p.page.Drop+=(sender,e)=>{
                e.Handled=true;
                if(job.Running || job.Complete) return;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                select(files);
                refresh();
            };
            discard.Click+=delegate {refresh();};
            p.page.RegisterName("Progress",bar);
            p.page.RegisterName("BackgroundDownload",p.done);
            refresh();p.Watch(refresh);
            if(render==null) p.Show();else render(p.page);
            return job.Complete;
        }
        void Watch(Action refresh) {
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
            timer.Tick+=delegate {refresh();};
            page.Loaded+=delegate {if(page.IsVisible) timer.Start();};
            page.Closed+=delegate {timer.Stop();};
        }
        internal static void Models(Window owner,PreferencesData prefs,Action<Window> render=null) {
            var p=new Panels(owner,"组件管理",595);
            p.body.Children.Add(p.Text("内置资源",14));
            p.Row(p.Text("Mozilla 增强版    ·    中英双向   ·   离线"),
                Catalog.Ready("mozilla")?(UIElement)p.Text("已内置"):p.ButtonFor("补齐资源",()=>Ensure(p.page,"mozilla")));
            p.body.Children.Add(p.Text("可选组件",14));
            var updates=new List<Action>();
            foreach(var id in new[]{"hy3","extra","babel"}) {
                var asset=Catalog.Items[id];
                string title=id=="babel"?"BabelDOC  0.8.2":id=="extra"?"ECDICT 扩展版  1.0.28":asset.Name;
                string detail=id=="babel"?"独立 PDF 排版引擎及运行环境":id=="extra"?"约 340 万词条":"CPU 推理 · GPU 暂不可用";
                var label=p.Text("");label.ToolTip=asset.License+"    SHA-256 "+asset.Hash+"\n"+asset.Url;
                var action=p.ButtonFor("",delegate{});
                Action update=()=>{
                    var job=Transfer.Find(id);
                    bool busy=job!=null && job.Running;
                    bool ready=Catalog.Ready(id);
                    string state=busy?(job.Local?"安装中":"下载中"):ready?"已安装":asset.PreviousVersion?"有更新":"未安装";
                    string next=title+"   ·   "+asset.Size+"    "+state+"\n"+detail;
                    if(label.Text!=next) label.Text=next;
                    action.Content=busy?job.Fraction.ToString("P0")+" · 查看":ready?"卸载":
                        job!=null && job.Received>0 && !job.Complete?"继续":asset.Installed?"补齐依赖":
                        File.Exists(asset.Partial)?"继续":File.Exists(asset.Target)?"修复":asset.PreviousVersion?"更新":"下载";
                };
                updates.Add(update);
                action.Click+=delegate {
                    try {
                        if(!Catalog.Ready(id)) {
                            if(Ensure(p.page,id) && id=="extra") prefs.Disabled=prefs.Disabled.Except(new[]{id}).ToArray();
                    } else if(Confirm(p.page,"要卸载 "+title+" 吗？个人词典和已输出的文档会保留。","卸载组件","卸载")) {
                            if(BabelRuntime.Busy || Transfer.Busy(id)) throw new Problem("当前有任务正在运行，请稍后重试。");
                            if(id=="hy3") {
                                LocalEngine.Release();
                                Catalog.Items["cpu"].Remove();
                                if(prefs.Tier==Tier.Balanced) prefs.Tier=Tier.Fast;
                            }
                            asset.Remove();
                            if(id=="babel") Catalog.Items["bridge"].Remove();
                        }
                        update();
                    } catch(Problem e) {p.notice.Text=e.Message;}
                    catch {p.notice.Text="无法修改组件，请关闭使用它的任务后重试。";}
                };
                update();p.Row(label,action);
            }
            p.body.Children.Add(p.Text("均衡模式按需加载，空闲 3 分钟后自动释放。首次安装另需约 28 MB 的 CPU 运行库。"));
            p.notice.Text="组件按版本校验。离线档位不会调用云端翻译。";
            if(render==null) p.Watch(()=>updates.ForEach(fn=>fn()));
            if(render==null) p.Show();else render(p.page);
        }
        internal static void Dictionaries(Window owner,PreferencesData prefs,Action<Window> render=null) {
            var p=new Panels(owner,"词典管理");
            Action redraw=null;
            redraw=delegate {
                p.body.Children.Clear();
                p.body.Children.Add(p.Text("个人词条始终优先。可拖动或点箭头调整顺序。"));
                var mainland=p.Toggle("优先使用大陆常用译名",!prefs.OriginalTerms,v=>prefs.OriginalTerms=!v);
                mainland.ToolTip="适用于已核对的专业词条，原词保留在展开详情中。不会覆盖个人词条。";
                p.body.Children.Add(mainland);
                foreach(var id in prefs.Order) {
                    var toggle=p.Toggle(Lexicon.Label(id),!prefs.Disabled.Contains(id),value=>{
                        if(value && id=="extra" && !Ensure(p.page,id)) {redraw();return;}
                        prefs.Disabled=value?prefs.Disabled.Except(new[]{id}).ToArray():prefs.Disabled.Union(new[]{id}).ToArray();
                    });
                    Action<int> move=dest=>{
                        if(id=="user" || dest<1 || dest>=prefs.Order.Length) return;
                        var items=prefs.Order.ToList();items.Remove(id);items.Insert(dest,id);prefs.Order=items.ToArray();redraw();
                    };
                    int at=Array.IndexOf(prefs.Order,id);
                    UIElement state=p.Text("内置");
                    if(id!="user" && id!="extra") {
                        var pack=Catalog.Items[id];
                        bool active=pack.Installed || File.Exists(pack.LocalPack) && !File.Exists(pack.Disabled);
                        toggle.ToolTip=pack.Count.ToString("N0")+" 条  ·  "+pack.Hash.Substring(0,8);
                        var menu=p.ButtonFor(active?"内置  ⌄":"恢复",delegate{});
                        menu.Click+=delegate {
                            Action restore=()=>{
                                try {
                                    if(File.Exists(pack.LocalPack)) Lexicon.Manage(pack,true);
                                    else Download(p.page,pack);
                                    redraw();
                                } catch {p.notice.Text="请检查词典文件或重新解压完整包。";}
                            };
                            if(!active) {restore();return;}
                            var ops=new ContextMenu {PlacementTarget=menu};
                            var update=new MenuItem{Header="更新或修复本地索引"};
                            update.Click+=delegate {restore();};
                            var remove=new MenuItem{Header="卸载本地索引"};
                            remove.Click+=delegate {
                                try {Lexicon.Manage(pack,false);redraw();}
                                catch {p.notice.Text="卸载未完成，请重试。";}
                            };
                            ops.Items.Add(update);ops.Items.Add(remove);OpenMenu(ops);
                        };
                        state=menu;
                    }
                    if(id=="user") state=p.ButtonFor("编辑",()=>Terms(p.page,null));
                    if(id=="extra") state=p.ButtonFor(Catalog.Items["extra"].Installed?"卸载":"下载",()=>{
                        if(!Catalog.Items["extra"].Installed) Ensure(p.page,id);
                else if(Confirm(p.page,"移除扩展词库后仍可使用基础版。","移除扩展词库","移除")) {
                            Catalog.Items["extra"].Remove();
                        }
                        redraw();
                    });
                    if(id=="extra") toggle.IsChecked=Catalog.Items["extra"].Installed && !prefs.Disabled.Contains("extra");
                    if(id!="extra" && id!="user") {
                        var pack=Catalog.Items[id];
                        if(File.Exists(pack.Disabled) || !pack.Installed && !File.Exists(pack.LocalPack)) {toggle.IsEnabled=false;toggle.IsChecked=false;}
                    }
                    var row=id=="user"?p.Row(toggle,state,p.Text("  置顶  ")):p.Row(toggle,state,p.ButtonFor("↑",()=>move(at-1)),p.ButtonFor("↓",()=>move(at+1)));
                    row.AllowDrop=true;row.Background=Brushes.Transparent;
                    Point start=new Point(); bool drag=false;
                    row.PreviewMouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(row);drag=true;};
                    row.PreviewMouseMove+=(s,e)=>{
                        if(drag && e.LeftButton==MouseButtonState.Pressed && Math.Abs(e.GetPosition(row).Y-start.Y)>6) {
                            drag=false; DragDrop.DoDragDrop(row,new DataObject("QG.Source",id),DragDropEffects.Move);
                        }
                    };
                    row.Drop+=(s,e)=>{
                        string from=e.Data.GetData("QG.Source") as string;
                        if(at==0 || from=="user" || from==null || !prefs.Order.Contains(from)) return;
                        var items=prefs.Order.ToList();items.Remove(from);items.Insert(at,from);prefs.Order=items.ToArray();redraw();
                    };
                }
                p.notice.Text="词典顺序及启用状态随主设置保存。";
            };
            bool installed=Catalog.Items["extra"].Installed;
            if(render==null) p.Watch(()=>{
                bool current=Catalog.Items["extra"].Installed;
                if(current!=installed) {installed=current;redraw();}
                var job=Transfer.Find("extra");
                if(job!=null && !current) p.notice.Text=job.Message+"   "+job.Fraction.ToString("P0");
            });
            redraw();if(render==null) p.Show();else render(p.page);
        }
        internal static bool Terms(Window owner,string selection,Action<Window> render=null) {
            var p=new Panels(owner,"用户词典",575);
            bool changed=false;
            var field=(Style)p.page.FindResource("PanelInput");
            var word=new TextBox {Text=selection??"",Style=field,MaxLength=200};
            var meaning=new TextBox{Style=field,MaxLength=2000};
            p.page.RegisterName("TermWord",word);p.page.RegisterName("TermGloss",meaning);
            p.body.Children.Add(p.Text("划词、网页和 PDF 共用，保存后用于后续翻译。"));
            p.body.Children.Add(p.Text("原文词条"));p.body.Children.Add(word);
            p.body.Children.Add(p.Text("指定译名"));p.body.Children.Add(meaning);
            var list=new ListBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),
                ItemContainerStyle=(Style)p.page.FindResource("TermRow")};
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            p.body.Children.Add(new Border{Child=list,CornerRadius=new CornerRadius(11),BorderThickness=new Thickness(1),
                BorderBrush=new SolidColorBrush(Color.FromRgb(230,207,188)),Background=Brushes.FloralWhite,
                Padding=new Thickness(4),Height=198,Margin=new Thickness(0,12,0,10)});
            List<string[]> data=null;
            Action reload=()=>{data=Lexicon.Entries();list.ItemsSource=data.Select(x=>x[0]+"    ·    "+x[1]).ToArray();};
            reload();
            list.SelectionChanged+=delegate {int i=list.SelectedIndex;if(i>=0 && i<data.Count){word.Text=data[i][0];meaning.Text=data[i][1];}};
            if(selection!=null) {
                int index=data.FindIndex(row=>row[0]==selection.Trim());
                if(index>=0) {list.SelectedIndex=index;list.ScrollIntoView(list.SelectedItem);}
                p.page.ContentRendered+=delegate {meaning.Focus();meaning.SelectAll();};
            }
            Action<string> put=value=>{
                if(word.Text.Trim()=="" || (value!="" && value.Trim()=="")) throw new Problem("请输入原词及译名。");
                Lexicon.Change(new[]{new[]{word.Text.Trim(),value}});changed=true;reload();p.notice.Text=value==""?"已删除。":"已保存到用户词典。";
            };
            var actions=new WrapPanel();p.body.Children.Add(actions);
            actions.Children.Add(p.ButtonFor("保存词条",()=>{if(meaning.Text.Trim().Length==0) throw new Problem("请输入指定译名。");put(meaning.Text);}));
            actions.Children.Add(p.ButtonFor("删除",()=>{if(Confirm(p.page,"要从用户词典中删除所填词条吗？","删除词条","删除")) put("");}));
            actions.Children.Add(p.ButtonFor("导入 TSV",()=>{
                var file=new OpenFileDialog{Filter="UTF-8 制表符文本|*.tsv;*.txt"};
                if(file.ShowDialog(p.page)!=true) return;
                var rows=File.ReadAllLines(file.FileName,Encoding.UTF8).Where(x=>!String.IsNullOrWhiteSpace(x)).Select(x=>x.Split('\t')).ToList();
                if(rows.Any(x=>x.Length!=2 || x.Any(String.IsNullOrWhiteSpace))) throw new Problem("请每行填写原词、制表符及译名。");
                var duplicates=rows.Count-rows.Select(x=>x[0]).Except(data.Select(x=>x[0])).Count();
                    var choice=Ask(p.page,"导入预览","共 "+rows.Count+" 条，其中 "+duplicates+" 条重复。请选择重复词条的处理方式。","跳过重复项","覆盖重复项");
                    if(choice!=Reply.Cancel) {Lexicon.Change(rows,choice==Reply.Secondary);changed=true;reload();p.notice.Text="已导入用户词典。";}
            }));
            actions.Children.Add(p.ButtonFor("导出 TSV",()=>{
                var file=new SaveFileDialog{Filter="TSV|*.tsv",FileName="QuickGloss-terms.tsv"};
                if(file.ShowDialog(p.page)==true) File.WriteAllLines(file.FileName,data.Select(x=>String.Join("\t",x)),Encoding.UTF8);
            }));
            if(render==null) p.Show();else render(p.page);
            return changed;
        }
        internal static void Saved(Window owner,Action<Window> render=null) {
            var p=new Panels(owner,"划词收藏");
            var entries=Lexicon.Stars();
            if(entries.Count==0) p.body.Children.Add(p.Text("在译文浮窗中点击 ☆，可以收藏常用词句。"));
            foreach(var r in entries) {
                var row=p.Row(p.Text(r[0]+"\n"+r[1]),p.ButtonFor("复制",()=>Clipboard.SetText(r[1])));
                row.Margin=new Thickness(0,6,0,6);
            }
            if(render==null) p.Show();else render(p.page);
        }
        internal static bool SetFastDocuments(PreferencesData prefs,bool enable,Func<bool> confirm) {
            if(!enable || prefs.AllowFastDocuments || confirm()) prefs.AllowFastDocuments=enable;
            return prefs.AllowFastDocuments;
        }
        internal static bool Advanced(Window owner,PreferencesData prefs,Action<Window> render=null,SceneForm scenes=null,Func<Window,bool> save=null) {
            var p=new Panels(owner,"基础设置");
            p.scroll.Style=(Style)p.page.FindResource("SlimViewer");
            bool accepted=false;
            p.page.RegisterName("Done",p.done);
            if(save!=null) {
                p.done.Content="保存设置";
                p.done.Style=(Style)p.page.FindResource("DialogAction");
                p.done.Padding=new Thickness(17,7,17,7);
                p.page.RegisterName("Save",p.done);
            }
            p.accept=()=>{
                if(scenes!=null && !scenes.Finish()) return false;
                if(save==null) return accepted=true;
                p.notice.Text="";
                if(save(p.page)) {
                    accepted=true;
                    SavedPulse(p.done,p.page);
                }
                return false;
            };
            if(scenes!=null) scenes.Attach(p,prefs);
            p.body.Children.Add(p.Toggle("登录 Windows 时启动",prefs.AutoStart,x=>prefs.AutoStart=x));
            p.body.Children.Add(p.Toggle("Ctrl + Alt + Q   快速打开翻译设置",prefs.Shortcut!="",x=>prefs.Shortcut=x?"Q":""));
            p.body.Children.Add(p.Toggle("在 PDF 文件右键菜单中显示「用 QuickGloss 翻译」",prefs.PdfMenu,x=>prefs.PdfMenu=x));
            p.body.Children.Add(p.Toggle("隐私模式   ·   不新增翻译记忆和最近访问",prefs.Private,x=>prefs.Private=x));
            var prices=p.Toggle("每 7 天自动更新 API 参考价",prefs.AutoPrices,x=>prefs.AutoPrices=x);
            prices.ToolTip="只查询已配置服务的公开报价，不发送密钥或文档。也可在文档翻译的费用确认窗口手动更新。";
            p.page.RegisterName("AutoPrices",prices);
            p.body.Children.Add(prices);
            CheckBox allowFast=null;
            allowFast=p.Toggle("允许在对照阅读和文档翻译中选择极速翻译",prefs.AllowFastDocuments,requested=>{
                allowFast.IsChecked=SetFastDocuments(prefs,requested,()=>Confirm(p.page,
                    PreferencesData.FastWarning+"\n\n启用后仍需单独选择极速翻译。关闭此选项时，使用极速翻译的场景会恢复均衡。",
                    "全文翻译风险提示","仍要启用"));
                if(scenes!=null) scenes.RefreshFast();
            });
            p.page.RegisterName("AllowFastDocuments",allowFast);
            p.body.Children.Add(allowFast);
            int minutes=prefs.SelectionCacheMinutes;
            var duration=new TextBox {Width=108,MaxLength=10,Style=(Style)p.page.FindResource("PanelInput"),
                TextAlignment=TextAlignment.Center,
                Text=(minutes%60==0?minutes/60:minutes).ToString()};
            var units=new ComboBox {ItemsSource=new[]{"分钟","小时","天"},Width=88,Margin=new Thickness(8,0,0,0),
                SelectedIndex=minutes%60==0?1:0};
            p.page.RegisterName("SelectionDuration",duration);p.page.RegisterName("SelectionUnit",units);
            System.Windows.Automation.AutomationProperties.SetName(duration,"划词缓存时长");
            System.Windows.Automation.AutomationProperties.SetName(units,"时间单位");
            Action change=()=>{
                int value,multiplier=units.SelectedIndex==2?1440:units.SelectedIndex==1?60:1;
                bool ok=Int32.TryParse(duration.Text,out value) && value>=0 && value<=Int32.MaxValue/multiplier;
                p.done.IsEnabled=ok;
    
                p.notice.Text=ok?"":"请输入有效的非负整数，0 表示关闭。";
                if(ok) prefs.SelectionCacheMinutes=value*multiplier;
            };
            duration.TextChanged+=delegate {change();};
            units.SelectionChanged+=delegate {change();};
            p.Row(p.Text("划词缓存时长"),duration,units);
            p.body.Children.Add(p.Text("各档独立缓存，切回原档时优先使用该档译文。仅保存在内存中，退出即清空。填 0 可关闭。"));
            var box=new ComboBox{ItemsSource=new[]{64,128,256,512,1024},SelectedItem=prefs.Capacity,Width=204};
            StyleChoice(units);StyleChoice(box);
            p.page.RegisterName("MemoryLimit",box);
            System.Windows.Automation.AutomationProperties.SetName(box,"翻译记忆容量上限（MB）");
            box.SelectionChanged+=delegate {if(box.SelectedItem!=null) prefs.Capacity=(int)box.SelectedItem;};
            p.Row(p.Text("翻译记忆容量上限（MB）"),box);
            p.Row(p.Text("已用 "+ReadingMemory.Usage()),p.ButtonFor("清空翻译记忆",()=>{
                if(Confirm(p.page,"清空全部文档翻译缓存？收藏不受影响。","清空翻译记忆","清空")) {
                    ReadingMemory.Clear("");p.notice.Text="已清空";
                }
            }));
            p.body.Children.Add(p.Text("主动收藏、导出及自定义词条会保存在本地。"));
            if(render==null) p.Show();else render(p.page);
   return accepted;
        }
        internal static void Legal(Window owner) {
            var p=new Panels(owner,"第三方组件与资源",620);
            Action<string,Func<string>,bool> section=(name,load,open)=>{
                var item=new Expander{Header=name,Margin=new Thickness(0,2,0,4)};
                item.Expanded+=async delegate {
                    if(item.Content!=null) return;
                    item.Content=p.Text("读取中…");
                    try {
                        string text=await Task.Run(load);
                        // Let the user select and copy source URLs and license text.
                        item.Content=new TextBox{Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                            MaxHeight=304,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Brushes.Transparent,
                            BorderThickness=new Thickness(0),Foreground=muted,FontSize=13,Padding=new Thickness(12,6,4,6)};
                    } catch {item.Content=p.Text("无法读取说明文件，请查看程序目录中的 Resources 文件夹。");}
                };
                p.body.Children.Add(item);item.IsExpanded=open;
            };
            string notices=Path.Combine(Catalog.Root,"Notices");
            string bridge=BabelRuntime.Bridge;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string folder in new[]{notices,bridge==null?null:Path.GetDirectoryName(bridge),Path.Combine(Catalog.Root,"Ocr")}) {
                if(!Directory.Exists(folder)) continue;
                foreach(string f in Directory.GetFiles(folder).OrderByDescending(x=>x.EndsWith("README.md")).ThenBy(x=>x)) {
                    string file=Path.GetFileName(f);
                    if(!new[]{".json",".md",".license",".txt"}.Contains(Path.GetExtension(f)) && file!="LICENSE") continue;
                    string label=folder==notices || file.StartsWith("Babel.")?file:Path.GetFileName(folder)+" / "+file;
                    if(names.Add(label)) section(label,()=>File.ReadAllText(f),file=="README.md" && folder==notices);
                }
            }
            section("应用组件许可",()=>{
                using(var reader=new StreamReader(typeof(Panels).Assembly.GetManifestResourceStream("ThirdParty.txt"))) return reader.ReadToEnd();
            },false);
            p.Show();
        }
    }
}
