using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using Microsoft.Win32;

namespace QuickGloss {
    internal sealed partial class Panels {
        internal static void ReviewPdf(Window owner,DocumentBatch.Item item,Action<Window> capture=null) {
            var p=new Panels(owner,"核对译文",572);
            p.body.Children.Add(p.Text(Path.GetFileName(item.File),15));
            p.body.Children.Add(p.Text("提示来自本机规则，可能包含等价表达。请对照原文判断。"+
                (item.Warnings>item.Review.Count?"为限制内存用量，显示前 "+item.Review.Count+" 处，共 "+item.Warnings+" 处。":"")));
            const int perPage=6;
            int count=item.Review.Count;
            var list=new StackPanel();
            p.page.RegisterName("ReviewItems",list);
            p.body.Children.Add(list);
            Action<int> show=offset=>{
                list.Children.Clear();
                for(int i=offset;i<Math.Min(count,offset+perPage);i++) {
                    var issue=item.Review[i];
                    var label=p.Text((i+1)+"   "+issue[0],14);label.Foreground=orange;
                    label.Margin=new Thickness(0,16,0,4);list.Children.Add(label);
                    var pair=new TextBox {IsReadOnly=true,Text=issue[1]+"\n\n"+issue[2],TextWrapping=TextWrapping.Wrap,
                        MaxHeight=215,FontSize=14,Padding=new Thickness(9,7,9,7),Background=Brushes.FloralWhite,
                        BorderThickness=new Thickness(0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                    list.Children.Add(pair);
                }
                p.scroll.ScrollToTop();
            };
            if(count>perPage) {
                var position=new ComboBox {Width=146,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,4,0)};
                StyleChoice(position);
                System.Windows.Automation.AutomationProperties.SetName(position,"选择核对范围");
                for(int k=0;k<count;k+=perPage)
                    position.Items.Add((k+1)+"–"+Math.Min(count,k+perPage)+" / "+count);
                var prev=p.ButtonFor("上一页",()=>{if(position.SelectedIndex>0) position.SelectedIndex--;});
                var next=p.ButtonFor("下一页",()=>{if(position.SelectedIndex+1<position.Items.Count) position.SelectedIndex++;});
                p.page.RegisterName("ReviewPrevious",prev);
                p.page.RegisterName("ReviewPage",position);
                p.page.RegisterName("ReviewNext",next);
                position.SelectionChanged+=delegate {
                    int index=position.SelectedIndex;
                    if(index<0) return;
                    show(index*perPage);
                    prev.IsEnabled=index>0;
                    next.IsEnabled=index+1<position.Items.Count;
                };
                var nav=new StackPanel {Orientation=Orientation.Horizontal};
                nav.Children.Add(prev);nav.Children.Add(position);nav.Children.Add(next);
                DockPanel.SetDock(nav,Dock.Left);
                p.foot.Children.Insert(1,nav);
                position.SelectedIndex=0;
                p.page.Loaded+=delegate {
                    if(p.page.ActualHeight>0) {
                        p.page.Height=p.page.ActualHeight;
                        p.page.SizeToContent=SizeToContent.Manual;
                    }
                };
            } else show(0);
            if(capture!=null) capture(p.page);else p.Show();
        }
        internal static bool ConfirmPdf(Window owner,Options provider,PdfEstimate usage,Action<Window> capture=null) {
            var p=new Panels(owner,provider.Subscription?"确认使用 ChatGPT 订阅":"确认云端翻译费用",490);
            p.body.Children.Add(p.Text(SceneChoice.ServiceName(provider.Service)+"   ·   "+provider.Model+provider.SpeedSuffix+"\n"+new Uri(provider.Root).Host,15));
            if(usage.Remaining) p.body.Children.Add(p.Text("仅估算本次切换后尚未处理的内容。已完成的文件和片段会保留。当前文件可能混用两种模型，页数含部分完成的页面。",14));
            p.body.Children.Add(p.Text("共 "+usage.Pages+" 页"+(usage.Scans>0?"，含 "+usage.Scans+" 页扫描件":"")+"。确认后将分段发送提取的文字和相关术语，PDF 文件留在本机。文字可能含隐藏内容，发送前请确认已脱敏。"));
            if(usage.Plates>0 || usage.Forms>0)
                p.body.Children.Add(p.Text((usage.Forms>0?"专利首页仅翻译题名和摘要。":"")+
                    (usage.Plates>0?"保留 "+usage.Plates+" 页编号附图，已从估算中扣除。":"")));
            p.body.Children.Add(p.Text(String.Format("预计输入 {0:N0}   ·   输出 {1:N0} Tokens",usage.Input,usage.Output),14));
            if(provider.Subscription) {
                p.body.Children.Add(p.Text("将使用当前 ChatGPT 订阅额度，或你在 ChatGPT 中允许使用的点数。上限由账户与应用设置决定。额度不足时将暂停。只有手动选择 API 并确认剩余费用后才会继续使用 API。"));
                p.body.Children.Add(p.Text((provider.FastTier==""?"":"快速模式会更快消耗订阅额度或点数。")+"排版、拆分和推理都会影响用量。即使取消任务，已提交的请求仍可能消耗额度。"));
                bool usePlan=false;
                var available=p.ButtonFor("管理用量 ↗",()=>{
                    try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PlanAccess.Usage){UseShellExecute=true});}
                    catch {Tell(p.page,PlanAccess.Usage,"ChatGPT");}
                });
                p.FooterActions(p.ButtonFor("确认并翻译",()=>{usePlan=true;p.page.Close();}),p.ButtonFor("取消",()=>p.page.Close()),available);
                if(capture!=null) capture(p.page);else p.Show();
                return usePlan;
            }
            bool custom=provider.Service==Provider.Custom;
            TokenPrice rate=null;
            TextBox a=null,b=null;
            TextBlock rateNote=null;
            Button reload=null;
            if(custom) {
                p.body.Children.Add(p.Text("可按自定义 API 的报价填写单价。两项都留空时仅估算用量。"));
                Func<TextBox> box=()=>new TextBox{Width=110,MaxLength=14,Style=(Style)p.page.FindResource("PanelInput")};
                a=box();b=box();
                p.Row(p.Text("输入单价  ·  美元 / 百万 Tokens"),a);
                p.Row(p.Text("输出单价  ·  美元 / 百万 Tokens"),b);
                p.page.RegisterName("InputRate",a);p.page.RegisterName("OutputRate",b);
                System.Windows.Automation.AutomationProperties.SetName(a,"输入单价");
                System.Windows.Automation.AutomationProperties.SetName(b,"输出单价");
            } else {
                rateNote=p.Text("");
                reload=p.ButtonFor("更新价格",delegate{});
                reload.ToolTip="仅查询官方公开报价，不发送账户、密钥或原文。";
                p.Row(rateNote,reload);
                p.page.RegisterName("RefreshPrice",reload);p.page.RegisterName("QuoteSource",rateNote);
                rate=PricePanel.Describe(rateNote,provider);
            }
            var amount=p.Text("",16);amount.Foreground=orange;p.body.Children.Add(amount);
            p.page.RegisterName("CostText",amount);
            p.body.Children.Add(p.Text("本地估算仅供参考。版面拆分、推理和缓存会影响账单，已发送的请求仍可能计费。最终费用以服务商账单为准。"));
            bool accepted=false,busy=false;
            var cancel=p.ButtonFor("取消",()=>p.page.Close());
            var ok=p.ButtonFor("确认并翻译",()=>{if(!busy) {accepted=true;p.page.Close();}});
            p.page.RegisterName("ApproveCost",ok);
            p.FooterActions(ok,cancel);
            Action update=()=>{
                decimal x=0,y=0;
                bool missing=rate==null,valid=rate!=null;
                if(custom) {
                    missing=a.Text.Trim()=="" && b.Text.Trim()=="";
                    valid=decimal.TryParse(a.Text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out x) && x>=0 && x<1000000 &&
                          decimal.TryParse(b.Text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out y) && y>=0 && y<1000000;
                } else if(valid) {x=rate.Input;y=rate.Output;}
                bool range=valid && rate!=null && rate.Variable;
                string minimum=range?"$"+usage.Cost(rate.LowInput,rate.LowOutput).ToString("0.0000##")+" – ":"";
                amount.Text=valid?"预计费用   "+minimum+"$"+usage.Cost(x,y).ToString("0.0000##")+
                    (range?"（低峰至高峰）":""):missing?"费用未知，服务商可能收费":"请填写两项非负单价。";
                ok.IsEnabled=!busy && (valid || missing && provider.FastTier=="");
                ok.Content=missing?"了解费用未知，继续":"确认并翻译";
                if(missing && !custom && provider.FastTier!="") ok.Content="快速报价不可用";
            };
            if(custom) {
                a.TextChanged+=delegate{update();};b.TextChanged+=delegate{update();};
            } else reload.Click+=async delegate {
                if(busy) return;
                busy=true;update();
                try {
                    await PricePanel.Refresh(reload,rateNote,provider.Service,()=>p.page.IsVisible,
                        ()=>{rate=PricePanel.Describe(rateNote,provider);});
                } finally {busy=false;if(p.page.IsVisible) update();}
            };
            update();
            if(capture!=null) capture(p.page);else p.Show();
            return accepted;
        }
    }
    internal sealed class DocumentWindow {
        sealed class Row {
            internal string File;
            internal DockPanel Line;
            internal TextBlock Detail;
            internal Button Remove;
            internal StackPanel Links;
            internal int Percent;
            internal bool Saved;
        }
        internal readonly Window Window=UI.Load("DocumentWindow.xaml");
        readonly List<Row> rows=new List<Row>();
        readonly TranslationClient api;
        readonly ComboBox tier,direction,output;
        List<SceneChoice> choices;
        SceneChoice initialRoute;
        bool rebuilding;
        readonly TextBox range,folder;
        readonly TextBlock status;
        readonly ProgressBar progress;
        readonly Func<Options> profile;
        CancellationTokenSource active;
        bool closing,customFolder;
        internal Action<string> Notify;
        internal bool Running {get {return active!=null;}}
        T Find<T>(string name) where T:FrameworkElement {return (T)Window.FindName(name);}
        Button Button(string name) {return Find<Button>(name);}
        ComboBox Choice(string name,string[] choices,int initial) {
            var box=Find<ComboBox>(name);Panels.StyleChoice(box);
            box.ItemsSource=choices;box.SelectedIndex=initial;
            return box;
        }
        internal DocumentWindow(TranslationClient client,Func<Options> preferences,Action settings) {
            api=client;profile=preferences;
            Window.MaxHeight=Math.Max(300,SystemParameters.WorkArea.Height-30);
            Window.Width=Math.Min(Window.Width,Math.Max(490,SystemParameters.WorkArea.Width-25));
            Glass.Attach(Window);
            tier=Find<ComboBox>("Engine");Panels.StyleChoice(tier);
            SetTiers();
            direction=Choice("Direction",new[]{"自动识别","译为简体中文","译为英文"},profile().Direction);
            output=Choice("Output",new[]{"双语对照","纯译文","两种都生成"},0);
            range=Find<TextBox>("Range");folder=Find<TextBox>("Destination");
            progress=Find<ProgressBar>("Total");status=Find<TextBlock>("Status");
            Window.Closing+=(s,e)=>{if(Running && !closing) {e.Cancel=true;Background();}};
            Window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape && !tier.IsDropDownOpen && !direction.IsDropDownOpen && !output.IsDropDownOpen) Window.Close();};
            Button("Dismiss").Click+=delegate {Window.Close();};
            Button("Minimize").Click+=delegate {Window.WindowState=WindowState.Minimized;};
            Button("Settings").Click+=delegate {settings();};
            Find<DockPanel>("TitleArea").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed) Window.DragMove();};
            Window.PreviewDragOver+=(s,e)=>{
                e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            Window.PreviewDrop+=(s,e)=>{
                if(e.Data.GetDataPresent(DataFormats.FileDrop)) Add(e.Data.GetData(DataFormats.FileDrop) as string[]);
                e.Handled=true;
            };
            tier.SelectionChanged+=delegate {if(!rebuilding) Refresh();};
            Button("PinEngine").Click+=delegate {
                if(!Running && !SelectedRoute.Same(initialRoute) && RememberModel!=null && RememberModel(SelectedRoute)) {
                    SetTiers(true);status.Text="已设为文档翻译默认模型。";
                }
            };
            range.TextChanged+=delegate {Find<TextBlock>("Hint").Visibility=range.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
            folder.TextChanged+=delegate {
                if(folder.IsKeyboardFocusWithin) customFolder=folder.Text.Length!=0;
                folder.ToolTip=(folder.Text.Length==0?"默认输出到首个文件所在的文件夹":folder.Text)+"\n已有文件将保留，重名时自动添加序号。";
                if(!folder.IsKeyboardFocused) folder.CaretIndex=folder.Text.Length;
            };
            Button("Add").Click+=delegate {Pick();};Button("Pick").Click+=delegate {Pick();};
            Button("Clear").Click+=delegate {rows.Clear();Find<StackPanel>("Rows").Children.Clear();SetTiers(true);};
            Button("Folder").Click+=delegate {Open(folder.Text,true);};
            Button("Browse").Click+=delegate {
                using(var dlg=new Forms.FolderBrowserDialog {Description="选择译文输出文件夹",SelectedPath=folder.Text}) {
                    if(dlg.ShowDialog(new Owner(Window))==Forms.DialogResult.OK) {customFolder=true;folder.Text=dlg.SelectedPath;}
                }
            };
            Button("Stop").Click+=delegate {Cancel();};
            Button("Start").Click+=async delegate {if(Running) Background();else await Start();};
            Window.Activated+=delegate {if(!Running) {SetTiers();Describe();}};
            Refresh();
        }
        sealed class Owner:Forms.IWin32Window {
            internal Owner(Window window) {Handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;}
            public IntPtr Handle {get;private set;}
        }
        // An inline decision keeps the other windows usable. Never keep a
        // document worker, its scratch area or the batch lock indefinitely.
        internal async Task<bool> RetryDecision(CancellationToken stop,TimeSpan interval) {
            if(closing || stop.IsCancellationRequested) return false;
            var pane=Find<Border>("RetryPanel");
            var retry=Button("RetryMissing");
            string prompt="云端翻译中断，请在 "+DateTime.Now.Add(interval).ToString("HH:mm:ss")+" 前重试。";
            var decision=new TaskCompletionSource<bool>();
            RoutedEventHandler choose=(s,e)=>decision.TrySetResult(true);
            using(var timer=CancellationTokenSource.CreateLinkedTokenSource(stop)) {
                var expiry=Task.Delay(interval,timer.Token);
                retry.Click+=choose;
                try {
                    Find<TextBlock>("RetryDeadline").Text=prompt;
                    pane.Visibility=Visibility.Visible;
                    status.Text="正在等待手动重试";
                    if((!Window.IsActive || Window.WindowState==WindowState.Minimized) && Notify!=null)
                        Notify(prompt+"可从托盘打开文档翻译。");
                    await Task.WhenAny(decision.Task,expiry);
                    bool accepted=decision.Task.IsCompleted && !expiry.IsCompleted && !closing && !stop.IsCancellationRequested;
                    if(accepted) status.Text="正在重试未完成的段落…";
                    return accepted;
                } finally {
                    retry.Click-=choose;
                    pane.Visibility=Visibility.Collapsed;
                    timer.Cancel();
                }
            }
        }
        void Background() {
            Window.Hide();
            if(Notify!=null) Notify(Find<Border>("RetryPanel").Visibility==Visibility.Visible?
                Find<TextBlock>("RetryDeadline").Text+"可从托盘打开文档翻译。":"文档任务在后台继续，可从托盘重新打开。");
        }
        internal void Show() {Window.WindowState=WindowState.Normal;Window.Show();Window.Activate();}
        internal void Shutdown() {closing=true;Cancel();}
        void Cancel() {
            if(active==null) return;
            status.Text="正在取消…";Button("Stop").IsEnabled=false;active.Cancel();
        }
        void Pick() {
            var dlg=new OpenFileDialog {Multiselect=true,Filter="PDF 文档 (*.pdf)|*.pdf",CheckFileExists=true};
            if(dlg.ShowDialog(Window)==true) Add(dlg.FileNames);
        }
        internal void Add(IEnumerable<string> paths) {
            if(paths==null) return;
            int ignored=0;
            foreach(string path in paths) {
                string file=PdfShell.LocalFile(path);
                if(file==null || rows.Any(x=>String.Equals(x.File,file,StringComparison.OrdinalIgnoreCase))) {ignored++;continue;}
                var item=new Row {File=file,Line=new DockPanel{Margin=new Thickness(3,4,5,4),MinHeight=42}};
                var remove=item.Remove=new Button {Content="×",FontSize=17,Padding=new Thickness(9,1,9,3),ToolTip="从列表移除",VerticalAlignment=VerticalAlignment.Center};
                remove.Click+=delegate {rows.Remove(item);Find<StackPanel>("Rows").Children.Remove(item.Line);Refresh();};
                DockPanel.SetDock(remove,Dock.Right);item.Line.Children.Add(remove);
                var links=item.Links=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                DockPanel.SetDock(links,Dock.Right);item.Line.Children.Add(links);
                var title=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                title.Children.Add(new TextBlock {Text=Path.GetFileName(file),ToolTip=file,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold});
                item.Detail=new TextBlock {Text=Running?"下次开始时处理":"等待翻译",FontSize=12,Foreground=Brushes.SaddleBrown,Margin=new Thickness(0,3,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
                title.Children.Add(item.Detail);item.Line.Children.Add(title);
                rows.Add(item);Find<StackPanel>("Rows").Children.Add(item.Line);
                if(!customFolder && rows.Count==1) folder.Text=Path.GetDirectoryName(file);
                if(Running) remove.IsEnabled=false;
            }
            Refresh();
            if(ignored>0 && !Running) status.Text="已略过 "+ignored+" 个重复或无效的文件。";
        }
        SceneChoice SelectedRoute {
            get {return tier.SelectedIndex<0 || tier.SelectedIndex>=choices.Count?initialRoute:choices[tier.SelectedIndex];}
        }
        internal Tier Selected {get {return SelectedRoute.Tier;}}
        internal Func<SceneChoice,bool> RememberModel;
        internal void SetTiers(bool reset=false) {
            if(Running) return;
            var root=profile();
            var next=root.Choice(Scene.Printing);
            var old=!reset && initialRoute!=null && initialRoute.Same(next)?SelectedRoute:next;
            var list=root.Local.DocumentTiers.Where(t=>t!=Tier.Cloud).Select(t=>next.At(t)).ToList();
            list.AddRange(root.AvailableCloud(Scene.Printing));
            if(next.Tier==Tier.Cloud && !list.Any(t=>t.Same(next))) list.Add(next);
            if(!list.Any(t=>t.Tier==Tier.Cloud)) list.Add(next.At(Tier.Cloud));
            int selected=list.FindIndex(t=>t.Same(old));
            if(selected<0) selected=list.FindIndex(t=>t.Same(next));
            if(choices!=null && choices.Count==list.Count && choices.Zip(list,(a,b)=>a.Same(b)).All(x=>x)
               && initialRoute.Same(next) && tier.SelectedIndex==selected) {Refresh();return;}
            initialRoute=next;
            choices=list;
            rebuilding=true;
            try {
                tier.ItemsSource=choices.Select(c=>c.Tier!=Tier.Cloud?c.Label+(c.Tier==Tier.Fast?" · 不推荐":""):
                    c.Label+(root.Credentials(c).HasValidKey()?"":"（需配置）")).ToArray();
                tier.SelectedIndex=selected;
            } finally {rebuilding=false;}
            if(status!=null) Refresh();
        }
        void Describe() {
            var o=profile().Resolve(Scene.Printing,SelectedRoute);
            var pin=Button("PinEngine");
            bool pinned=SelectedRoute.Same(initialRoute);
            pin.Content=pinned?"✓ 已设为默认":"设为默认模型";
            pin.IsEnabled=!Running && !pinned && o.Ready;
            pin.ToolTip=pinned?"当前为文档翻译的默认模型":!o.Ready?"请先配置所选服务":"仅更改文档翻译的默认模型";
            System.Windows.Automation.AutomationProperties.SetName(pin,pinned?"已设为文档翻译默认模型":"设为文档翻译默认模型");
            tier.ToolTip=SelectedRoute.Label+"\n本次队列生效，设为默认后下次继续使用。";
            Find<TextBlock>("Description").Text=Selected==Tier.Fast?PreferencesData.FastWarning:Selected==Tier.Cloud?
                o.Subscription?(o.HasValidKey()?"使用 ChatGPT 订阅 · "+o.Model+o.SpeedSuffix+"，发送前将确认预计用量。":"请在设置中登录并授权使用 ChatGPT 订阅。"):
                o.Ready && o.HasValidKey()?"使用已保存的 "+Panels.Destination(o)+"。发送前确认用量和费用。":"请在文档翻译设置中配置所选服务。":
                "本机离线处理，使用已启用的词典和个人术语。扫描页将自动尝试文字识别。";
        }
        void Refresh() {
            bool empty=rows.Count==0;
            Find<TextBlock>("Count").Text=empty?"待翻译文件":"文档列表  ·  "+rows.Count+" 份";
            Find<ScrollViewer>("Queue").Visibility=empty?Visibility.Collapsed:Visibility.Visible;
            Button("Pick").Visibility=empty?Visibility.Visible:Visibility.Collapsed;
            Button("Clear").IsEnabled=!empty && !Running;
            foreach(var row in rows) row.Remove.IsEnabled=!Running;
            Find<StackPanel>("Options").IsEnabled=!Running;
            Button("Start").IsEnabled=!empty;
            if(Running) Button("PinEngine").IsEnabled=false;
            Button("Start").Content=Running?"后台运行":!empty && rows.All(r=>r.Saved)?"重新翻译":Selected==Tier.Cloud?SelectedRoute.Service==Provider.ChatGPT?"预估用量":"预估费用":"开始翻译";
            Button("Stop").Visibility=Running?Visibility.Visible:Visibility.Collapsed;
            Button("Stop").IsEnabled=Running;
            if(!Running) {
                Describe();
                if(empty) {
                    if(!customFolder) folder.Clear();
                    progress.Visibility=Button("Folder").Visibility=Visibility.Collapsed;
                }
                status.Text=Catalog.Ready("babel")?"BabelDOC  ·  已就绪":"首次使用需下载文档组件（"+Catalog.Items["babel"].Size+"）。";
            }
        }
        void Open(string path,bool directory) {
            try {
                if(directory?!Directory.Exists(path):PdfShell.LocalFile(path)==null) throw new IOException();
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            } catch {status.Text="无法打开，请检查文件路径或默认应用。";}
        }
        void ShowResult(Row row,string path) {
            var link=new Button {Content=Path.GetFileName(path).Contains(" · 双语对照")?"双语":"译文",ToolTip=path,FontSize=13,Padding=new Thickness(8,4,8,4),Background=Brushes.Linen,Margin=new Thickness(2,0,2,0)};
            link.Click+=delegate {Open(path,false);};row.Links.Children.Add(link);
        }
        internal async Task Start() {
            if(Running || rows.Count==0) return;
            CancellationTokenSource cancel=null;
            string message="";
            var batch=new DocumentBatch(api);
            var view=new Dictionary<DocumentBatch.Item,Row>();
            try {
                batch.Pages=DocumentBatch.Range(range.Text);
                var dest=folder.Text.Trim().Trim('"');
                if(dest.Length<3 || !Path.IsPathRooted(dest) || dest[1]!=':' || dest[2]!='\\') throw new Problem("请选择本机输出文件夹。");
                batch.Destination=Path.GetFullPath(dest);
                batch.Output=new[]{"dual","mono","both"}[output.SelectedIndex];
                var current=profile();
                var o=current.Resolve(Scene.Printing,SelectedRoute);
                if(o.Cloud && o.Subscription && PlanAccess.Paused(o.PlanId)) {
                    var choice=Panels.OnLimit(Window,o,Scene.Printing,"本次文档翻译");
                    if(choice==null) {status.Text="订阅已暂停。文件和设置均已保留。";return;}
                    o=current.Resolve(Scene.Printing,choice);
                }
                batch.Profile=o;
                o.Direction=direction.SelectedIndex;
                if(o.Cloud) o.Validate(true);
                if(!Panels.Ensure(Window,"babel") || (!o.Cloud && !Panels.Ensure(Window,o.Local.Active))) {status.Text="组件就绪后请重新开始。";return;}
                // Dropping files into a running batch queues them for the
                // next pass, without resubmitting already paid documents.
                bool rerun=rows.All(r=>r.Saved);
                foreach(var row in rows.Where(r=>rerun || !r.Saved)) {
                    var item=new DocumentBatch.Item {File=row.File};
                    view[item]=row;batch.Files.Add(item);row.Links.Children.Clear();
                    row.Saved=false;row.Percent=0;row.Detail.Text="排队中";row.Detail.ToolTip=null;
                }
                active=cancel=new CancellationTokenSource();Refresh();
                progress.Value=0;progress.Visibility=Visibility.Visible;progress.IsIndeterminate=true;
                Button("Folder").Visibility=Visibility.Collapsed;
                status.Text="正在分析文档…";
                batch.Confirm=estimate=>Window.Dispatcher.InvokeAsync(new Func<bool>(()=>{
                    if(cancel.IsCancellationRequested) return false;
                    Show();return Panels.ConfirmPdf(Window,o,estimate);
                })).Task;
                batch.SwitchAfterLimit=from=>Window.Dispatcher.InvokeAsync(new Func<SceneChoice>(()=> {
                    if(cancel.IsCancellationRequested || closing) return null;
                    Show();
                    return Panels.OnLimit(Window,from,Scene.Printing,"本次文档翻译");
                })).Task;
                batch.RetryInterrupted=()=>Window.Dispatcher.InvokeAsync(new Func<Task<bool>>(()=>
                    active==cancel?RetryDecision(cancel.Token,TimeSpan.FromMinutes(5)):Task.FromResult(false))).Task.Unwrap();
                batch.ApproveRemaining=(target,usage)=>Window.Dispatcher.InvokeAsync(new Func<bool>(()=> {
                    if(cancel.IsCancellationRequested || closing) return false;
                    Show();
                    return Panels.ConfirmPdf(Window,target,usage);
                })).Task;
                batch.Update=(item,n,phase)=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(active!=cancel || cancel.IsCancellationRequested) return;
                    var row=view[item];
                    row.Percent=item.Error==null?Math.Max(n,row.Percent):100;
                    row.Detail.Text=(n>0 && n<100?row.Percent+"%  ·  ":"")+phase;
                    row.Detail.ToolTip=row.Detail.Text;
                    progress.Value=view.Values.Average(r=>r.Percent);
                    progress.IsIndeterminate=progress.Value==0;
                    status.Text="已处理 "+view.Values.Count(r=>r.Percent>=100)+" / "+view.Count+"   ·   "+phase;
                }));
                await Task.Run(()=>batch.Run(cancel.Token));
                int failed=batch.Files.Count(x=>x.Error!=null);
                message="已完成 "+(batch.Files.Count-failed)+" / "+batch.Files.Count+" 份"+(failed>0?"，失败 "+failed+" 份":"")+(rows.Any(r=>!r.Saved && !view.ContainsValue(r))?"，另有文件待处理":"");
                if(o.Usage!=null && o.Usage.Requests>0) message+=" · "+SceneChoice.ServiceName(o.Service)+" 已回报 "+(o.Usage.Input+o.Usage.Output).ToString("N0")+" Tokens";
                var final=batch.Profile;
                if(final.Usage!=null && final.Usage!=o.Usage && final.Usage.Requests>0)
                    message+=" · "+SceneChoice.ServiceName(final.Service)+" 已回报 "+(final.Usage.Input+final.Usage.Output).ToString("N0")+" Tokens";
            } catch(OperationCanceledException) {message="已取消，已生成的文件会保留。";}
            catch(Problem e) {message=e.Message;}
            catch(Exception e) {message=e is IOException || e is UnauthorizedAccessException?"请检查文件、输出路径或磁盘空间。":"处理失败，请检查组件或网络连接。";}
            finally {
                if(cancel!=null) {
                    cancel.Dispose();active=null;SetTiers();
                    foreach(var pair in view) {
                        var row=pair.Value;var item=pair.Key;
                        row.Saved=item.Saved.Count!=0;
                        if(row.Saved && item.Review.Count>0) {
                            var review=new Button {Content="核对 "+item.Warnings,ToolTip="查看建议核对的原文和译文",FontSize=13,
                                Padding=new Thickness(8,4,8,4),Background=Brushes.Linen,Margin=new Thickness(2,0,2,0)};
                            review.Click+=delegate {Panels.ReviewPdf(Window,item);};row.Links.Children.Add(review);
                        }
                        foreach(var path in item.Saved) ShowResult(row,path);
                        if(item.Error!=null) row.Detail.Text=item.Error;
                        else if(item.Saved.Count==0) row.Detail.Text="未完成";
                        else if(row.Percent<100) row.Detail.Text="已生成 "+item.Saved.Count+" 份文件";
                        row.Detail.ToolTip=row.Detail.Text;
                    }
                    progress.IsIndeterminate=false;
                    Button("Folder").Visibility=rows.Any(r=>r.Saved)?Visibility.Visible:Visibility.Collapsed;
                    if(rows.All(r=>r.Saved)) SetTiers(true);else Refresh();
                    if(!Window.IsVisible && Notify!=null && !closing) Notify(message);
                }
                if(message.Length>0) {status.Text=message;status.ToolTip=message;}
            }
        }
    }
}
