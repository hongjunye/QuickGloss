using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D = System.Drawing;
using Forms = System.Windows.Forms;

namespace QuickGloss
{
    internal static class UI
    {
        internal static readonly BitmapImage Mark = LoadMark();
        static BitmapImage LoadMark() {
            var icon = new BitmapImage();
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("QuickGloss.png")) {
                icon.BeginInit(); icon.CacheOption=BitmapCacheOption.OnLoad; icon.StreamSource=s; icon.EndInit();
            }
            icon.Freeze();
            return icon;
        }
        internal static void LoadStyles(Application app) {
            using (var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Scroll.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
        }
        internal static Window Load(string file) {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(file)) {
                var w = (Window)XamlReader.Load(s);
                w.Icon = Mark;
                ((Image)w.FindName("Logo")).Source = Mark;
                return w;
            }
        }
        internal static void Prepare(Window w, bool passive) {
            IntPtr handle = new WindowInteropHelper(w).EnsureHandle();
            int ex = Native.GetWindowLong(handle, -20) | 0x80;
            if (passive) {
                Glass.NoFrame(handle);
                ex |= 0x08000000;
                HwndSource.FromHwnd(handle).AddHook(NoActivate);
            }
            Native.SetWindowLong(handle,-20,ex);
        }
        static IntPtr NoActivate(IntPtr w, int msg, IntPtr a, IntPtr b, ref bool handled) {
            if (msg == 0x21) { handled = true; return new IntPtr(3); }
            return IntPtr.Zero;
        }
        internal static D.Point Fit(D.Point origin, D.Size size, D.Rectangle area) {
            return new D.Point(Math.Max(area.Left,Math.Min(area.Right-size.Width,origin.X)),
                               Math.Max(area.Top,Math.Min(area.Bottom-size.Height,origin.Y)));
        }
        internal static D.Size PixelSize(Window w) {
            var m=HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).CompositionTarget.TransformToDevice;
            return new D.Size((int)Math.Ceiling(w.ActualWidth*m.M11),(int)Math.Ceiling(w.ActualHeight*m.M22));
        }
        internal static D.Point NextToSelection(D.Point p,D.Size size,D.Rectangle area,int offset,int side) {
            int left=p.X-size.Width-offset,right=p.X+offset;
            bool useLeft=side<0 ? left>=area.Left : right+size.Width>area.Right;
            return Fit(new D.Point(useLeft?left:right,p.Y-size.Height/2),size,area);
        }
        internal static void Place(Window w, D.Point p, bool small,int side=0)
        {
            IntPtr hwnd = new WindowInteropHelper(w).Handle;
            D.Rectangle area = Forms.Screen.FromPoint(p).WorkingArea;
            var matrix = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice;
            D.Size size=PixelSize(w);
            int width=size.Width, height=size.Height;
            int offset = (int)(matrix.M11*6);
            int left = small ? p.X + offset : p.X - offset;
            if (left + width > area.Right) left = small ? p.X-width-offset : area.Right-width;
            int top = small ? p.Y-height-offset : p.Y+offset;
            if (small && top < area.Top) top = p.Y+offset;
            if (!small && top+height > area.Bottom) top = p.Y-height-offset;
            D.Point at=small && side!=0?NextToSelection(p,size,area,offset,side):Fit(new D.Point(left,top),size,area);
            Native.SetWindowPos(hwnd, new IntPtr(-1), at.X,at.Y,0,0,0x11);
        }
        internal static void Reveal(Window w, D.Point p, bool small,int side=0) {
            if (!w.IsVisible) {
                w.Opacity = 0; w.Show();
            }
            w.UpdateLayout();
            Place(w,p,small,side); w.Opacity=1;
        }
    }

    // A wheel gesture is measured in pixels. Only wheel input is animated; a thumb
    // drag, keyboard navigation or touch immediately takes over from the animation.
    internal sealed class SmoothWheel
    {
        internal readonly FrameworkElement Target;
        readonly Func<ScrollViewer> resolve;
        readonly System.Diagnostics.Stopwatch clock=new System.Diagnostics.Stopwatch();
        ScrollViewer viewer;
        double start, goal, duration;
        readonly Action<ScrollViewer,double> move;
        double velocity,position,rate;

        internal SmoothWheel(FrameworkElement target,Func<ScrollViewer> getViewer,Action<ScrollViewer,double> moveFrame=null) {
            Target=target; resolve=getViewer; move=moveFrame;
            target.PreviewMouseWheel+=Wheel;
            target.PreviewMouseDown+=delegate { Stop(); };
            target.PreviewKeyDown+=delegate { Stop(); };
            target.PreviewTouchDown+=delegate { Stop(); };
            target.IsVisibleChanged+=delegate { if (!Target.IsVisible) Stop(); };
            target.Unloaded+=delegate { Stop(); };
        }
        internal static ScrollViewer Host(TextBox text) {
            return text.Template==null ? null : text.Template.FindName("PART_ContentHost",text) as ScrollViewer;
        }
        internal static double Destination(double current,double pending,double limit,double pixels,int delta) {
            double distance=-delta*(pixels/120.0);
            // Continue the same gesture without losing deltas. Discard queued movement on reversal.
            double basis=(pending-current)*distance>0 ? pending : current;
            return Math.Max(0,Math.Min(limit,basis+distance));
        }
        internal static double Sample(double from,double to,double progress) {
            double u=1-Math.Max(0,Math.Min(1,progress));
            return from+(to-from)*(1-u*u*u);
        }
        // Exact step of a critically damped spring. Wheel bursts change the target
        // without restarting an easing curve or discarding the previous velocity.
        internal static double Glide(double from,double to,ref double speed,double rate,double seconds) {
            double gap=from-to;
            double term=(speed+rate*gap)*seconds;
            double decay=Math.Exp(-rate*seconds);
            speed=(speed-rate*term)*decay;
            double value=to+(gap+term)*decay;
            if((value-to)*gap<=0 || Math.Abs(value-to)<.12) { speed=0; return to; }
            return value;
        }
        void Wheel(object sender,MouseWheelEventArgs e) {
            var v=resolve();
            if (v==null || !v.IsVisible || v.ScrollableHeight<=0 || e.Delta==0) return;
            e.Handled=true;
            Advance(v,e.Delta,SystemParameters.WheelScrollLines);
        }
        internal void Advance(ScrollViewer v,int delta,int lines) {
            if (v.IsMouseCaptureWithin || lines==0) return;
            if (v!=viewer) Stop();
            if(move!=null) {
                if(viewer==null) { position=goal=v.VerticalOffset; velocity=0; }
                double pixelsPerTick=lines<0?v.ViewportHeight:Math.Min(v.ViewportHeight,lines*17.0);
                if(velocity*delta>0) velocity=0;
                goal=Destination(position,goal,v.ScrollableHeight,pixelsPerTick,delta);
                rate=Math.Abs(delta)<120?75:35;
                if(viewer==null && position!=goal) {
                    viewer=v; clock.Restart(); CompositionTarget.Rendering+=Tick;
                }
                return;
            }
            double pixels=lines<0 ? v.ViewportHeight : Math.Min(v.ViewportHeight,lines*11.0);
            double at=viewer==null ? v.VerticalOffset : Sample(start,goal,clock.Elapsed.TotalMilliseconds/duration);
            double next=Destination(at,viewer==null ? at : goal,v.ScrollableHeight,pixels,delta);
            start=at; goal=next;
            duration=Math.Abs(delta)<120 ? 48 : 138;
            if (viewer==null) {
                viewer=v;
                CompositionTarget.Rendering+=Tick;
            }
            clock.Restart();
        }
        void Tick(object sender,EventArgs e) {
            if (viewer==null || !viewer.IsVisible || viewer.IsMouseCaptureWithin) { Stop(); return; }
            if(move!=null) {
                double elapsed=clock.Elapsed.TotalSeconds;
                clock.Restart();
                goal=Math.Min(goal,viewer.ScrollableHeight);
                position=Glide(position,goal,ref velocity,rate,elapsed);
                move(viewer,position);
                if(position==goal) Stop();
                return;
            }
            double t=clock.Elapsed.TotalMilliseconds/duration;
            viewer.ScrollToVerticalOffset(Sample(start,goal,t));
            if (t>=1) Stop();
        }
        // Re-measuring an earlier PDF page moves the document origin during a gesture.
        internal void Shift(ScrollViewer pane,double delta) {
            if(viewer==pane && move!=null) { goal=Math.Max(0,goal+delta); position=Math.Max(0,position+delta); }
        }
        internal void Stop() {
            if (viewer==null) return;
            CompositionTarget.Rendering-=Tick;
            clock.Reset(); viewer=null;
        }
    }

    internal sealed class Badge
    {
        internal Window Window;
        internal Action Activated;
        internal Badge()
        {
            Window = new Window { WindowStyle=WindowStyle.None, AllowsTransparency=true, Background=Brushes.Transparent,
                ShowInTaskbar=false, ShowActivated=false, Topmost=true, Width=34, Height=34, ResizeMode=ResizeMode.NoResize,
                Title="Translate selection", Focusable=false, UseLayoutRounding=true };
            var tile = new Border {
                Background=Brushes.White, CornerRadius=new CornerRadius(8), Margin=new Thickness(5),
                Padding=new Thickness(1.5), Cursor=Cursors.Hand, ToolTip="Translate  ·  翻译",
                Child=new Image { Source=UI.Mark, Stretch=Stretch.Uniform }
            };
            System.Windows.Automation.AutomationProperties.SetName(tile,"Translate selection");
            ToolTipService.SetInitialShowDelay(tile, 620);
            tile.MouseEnter += delegate { tile.Padding=new Thickness(1); };
            tile.MouseLeave += delegate { tile.Padding=new Thickness(1.5); };
            tile.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { e.Handled=true; };
            tile.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                e.Handled=true; if (Activated != null) Activated();
            };
            Window.Content=tile; UI.Prepare(Window,true);
        }
        internal void Show(D.Point p,int side=0) { UI.Reveal(Window,p,true,side); }
        internal void Hide() { if (Window.IsVisible) Window.Hide(); }
    }

    internal sealed class ResultView
    {
        internal Window Window = UI.Load("Popup.xaml");
        internal Action Dismiss, OpenSettings, Retry;
        internal TextBlock Status, Source;
        internal TextBox Translation;
        readonly Button copy, retry;
        readonly StackPanel manual;
        readonly TextBox input;
        internal Action<string> Submit;
        internal Action<TranslationMode> ModeChanged;
        readonly RadioButton literal,extended;
        readonly Border modeSwitch;
        bool settingMode;
        internal void SetMode(TranslationMode mode) {
            settingMode=true;
            try { (mode==TranslationMode.Extended ? extended : literal).IsChecked=true; }
            finally { settingMode=false; }
        }
        void PickMode(object sender,RoutedEventArgs args) {
            if (settingMode || modeSwitch.Visibility!=Visibility.Visible || ModeChanged==null) return;
            ModeChanged(sender==extended ? TranslationMode.Extended : TranslationMode.Literal);
        }
        D.Point anchor, press, origin;
        D.Point? moved;
        bool tracking;
        readonly IntPtr handle;
        readonly SmoothWheel wheel;
        string displayed="";
        internal ResultView() {
            UI.Prepare(Window,false); Glass.Attach(Window);
            handle=new WindowInteropHelper(Window).Handle;
            var bar=(Border)Window.FindName("DragBar");
            var surface=(Border)Window.FindName("Surface");
            modeSwitch=(Border)Window.FindName("ModeSwitch");
            literal=(RadioButton)Window.FindName("Literal");
            extended=(RadioButton)Window.FindName("Extended");
            literal.Checked+=PickMode; extended.Checked+=PickMode;
            SetMode(TranslationMode.Literal);
            manual=(StackPanel)Window.FindName("ManualBox");
            input=(TextBox)Window.FindName("ManualText");
            ((Button)Window.FindName("Paste")).Click+=delegate {
                try { input.Text=Clipboard.GetText(); input.Focus(); }
                catch { Status.Text="剪贴板正忙"; }
            };
            ((Button)Window.FindName("Translate")).Click+=delegate { if(Submit!=null) Submit(input.Text); };
            Status = (TextBlock)Window.FindName("Status"); Source = (TextBlock)Window.FindName("Source");
            Translation = (TextBox)Window.FindName("Translation");
            ((Button)Window.FindName("Close")).Click += delegate { Dismiss(); };
            ((Button)Window.FindName("Settings")).Click += delegate { OpenSettings(); };
            copy=(Button)Window.FindName("Copy"); retry=(Button)Window.FindName("Retry");
            retry.Click += delegate { Retry(); };
            copy.Click += delegate {
                try { Clipboard.SetText(Translation.Text); copy.Content="已复制"; }
                catch { copy.Content="重试"; }
            };
            Window.PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) Dismiss(); };
            // The text editor and scrollbar have their own mouse handling.
            bar.MouseLeftButtonDown+=StartMove;
            Source.MouseLeftButtonDown+=StartMove;
            surface.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) {
                if (e.OriginalSource==surface) StartMove(s,e);
            };
            wheel=new SmoothWheel(Window,()=>SmoothWheel.Host(manual.IsVisible ? input : Translation));
            Window.PreviewMouseMove+=delegate(object sender,MouseEventArgs e) {
                if (!tracking) return;
                if (e.LeftButton==MouseButtonState.Pressed) MoveToPointer();
                else EndMove();
                e.Handled=true;
            };
            Window.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                if (!tracking) return;
                MoveToPointer(); EndMove(); e.Handled=true;
            };
            Window.LostMouseCapture+=delegate { if (tracking && !Window.IsMouseCaptured) EndMove(); };
            Window.SizeChanged+=delegate { Reposition(); };
        }
        void StartMove(object sender,MouseButtonEventArgs e) {
            if (tracking || e.ButtonState!=MouseButtonState.Pressed) return;
            Native.Box bounds;
            if (!Native.GetWindowRect(handle,out bounds)) return;
            press=Forms.Cursor.Position;
            origin=new D.Point(bounds.Left,bounds.Top);
            if (!Window.CaptureMouse()) return;
            tracking=true;
            Window.Cursor=Cursors.SizeAll; Window.ForceCursor=true;
            e.Handled=true;
        }
        void MoveToPointer() {
            // Keep pointer and HWND coordinates in screen pixels, even on a secondary display.
            var pointer=Forms.Cursor.Position;
            var next=new D.Point(origin.X+pointer.X-press.X,origin.Y+pointer.Y-press.Y);
            if (next==(moved??origin)) return;
            moved=next;
            Native.SetWindowPos(handle,IntPtr.Zero,next.X,next.Y,0,0,0x15);
        }
        void EndMove() {
            if (!tracking) return;
            tracking=false;
            Window.ForceCursor=false; Window.ClearValue(FrameworkElement.CursorProperty);
            if (Window.IsMouseCaptured) Window.ReleaseMouseCapture();
            Reposition();
        }
        void Reposition() {
            if (tracking || !Window.IsVisible) return;
            if (!moved.HasValue) { UI.Place(Window,anchor,false); return; }
            // While streaming, grow at the chosen position and move only to keep the result visible.
            var size=UI.PixelSize(Window);
            var area=Forms.Screen.FromRectangle(new D.Rectangle(moved.Value,size)).WorkingArea;
            var fit=UI.Fit(moved.Value,size,area);
            moved=fit;
            Native.SetWindowPos(handle,IntPtr.Zero,fit.X,fit.Y,0,0,0x15);
        }
        internal void Show(D.Point p) {
            moved=null;
            anchor=p; SetSource(""); SetText("正在取词…","",false,false);
            UI.Reveal(Window,p,false);
        }
        internal void Manual(bool pdf=false) {
            SetSource(""); SetText("粘贴原文","",false,false);
            ((TextBlock)Window.FindName("ManualHint")).Text=pdf ?
                "在 Acrobat 中选中文字，按 Ctrl+C 后粘贴。" :
                "复制后粘贴，或直接输入文字。";
            manual.Visibility=Visibility.Visible;
        }
        internal void ResetManual() { manual.Visibility=Visibility.Collapsed; input.Clear(); }
        internal void SetSource(string s) {
            Source.Text=s.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ');
            Source.Visibility=s.Length==0?Visibility.Collapsed:Visibility.Visible;
            modeSwitch.Visibility=Source.Visibility;
        }
        internal void SetText(string status,string text,bool done,bool canRetry) {
            bool hasMode=modeSwitch.Visibility==Visibility.Visible;
            Status.Text=status=="Couldn’t translate"?"翻译失败":status; Status.ToolTip=null;
            if (hasMode) {
                // Keep both tabs fixed when the request starts and when Copy or Retry appears.
                if (status=="QuickGloss  ·  Cached") Status.Text="已缓存";
                else if (status.StartsWith("QuickGloss  ·  ",StringComparison.Ordinal))
                    Status.Text=status.Substring("QuickGloss  ·  ".Length);
                else if (status=="Offline preview") Status.Text="预览";
                else if (status=="Translating…") Status.Text="…";
                else if (status=="Couldn’t translate") Status.Text="失败";
                else if (status=="QuickGloss") Status.Text="完成";
                Status.ToolTip=status=="Offline preview"?"离线预览":null;
            }
            // Append streamed suffixes without replacing the reader's selection or scroll position.
            if (displayed.Length>0 && text.StartsWith(displayed,StringComparison.Ordinal)) {
                if (text.Length>displayed.Length) Translation.AppendText(text.Substring(displayed.Length));
            } else {
                wheel.Stop();
                Translation.Text=text;
                Translation.ScrollToHome();
            }
            displayed=text;
            Translation.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
            Translation.Foreground=status=="Couldn’t translate" ? new SolidColorBrush(Color.FromRgb(146,53,35)) : new SolidColorBrush(Color.FromRgb(53,33,20));
            copy.Content="复制";
            copy.Visibility=done?Visibility.Visible:hasMode && !canRetry?Visibility.Hidden:Visibility.Collapsed;
            retry.Visibility=canRetry?Visibility.Visible:Visibility.Collapsed;
        }
        internal void Hide() {
            if (Window.IsVisible) Window.Hide();
            EndMove(); moved=null;
            ResetManual(); SetSource(""); Translation.Clear(); displayed="";
        }
    }

    internal sealed partial class Preferences
    {
        internal readonly Window Window = UI.Load("Settings.xaml");
        internal Action<D.Point,TranslationMode> Preview;
        readonly RadioButton defaultLiteral,defaultExtended;
        TranslationMode SelectedMode { get { return defaultExtended.IsChecked==true?TranslationMode.Extended:TranslationMode.Literal; } }
        internal Func<Options,bool> Commit;
        internal Action Closed;
        readonly PasswordBox key;
        readonly TextBlock hint,notice;
        readonly Button forget,save,keyPage,check;
        readonly TextBlock keyLabel,addressHint,destination;
        readonly StackPanel addressGroup;
        readonly TextBox address;
        readonly RadioButton[] tabs;
        Provider service;
        bool changing;
        int serial;
        readonly ComboBox model;
        readonly Button refresh;
        readonly TextBlock modelInfo;
        readonly TranslationClient catalog;
        System.Threading.CancellationTokenSource loading;
        bool opened;
        readonly ComboBox direction;
        readonly CheckBox fallback,remember;
        Options current;
        internal Preferences(Options o, TranslationClient client=null) {
            Window.MaxHeight=Math.Max(300,SystemParameters.WorkArea.Height-28);
            Glass.Attach(Window);
            ((Button)Window.FindName("Dismiss")).Click+=delegate { Window.Close(); };
            ((Button)Window.FindName("Minimize")).Click+=delegate { Window.WindowState=WindowState.Minimized; };
            ((DockPanel)Window.FindName("TitleArea")).MouseLeftButtonDown+=delegate(object s, MouseButtonEventArgs args) {
                if(args.ButtonState==MouseButtonState.Pressed) Window.DragMove();
            };
            var surface=(Border)Window.FindName("Surface");
            surface.PreviewMouseLeftButtonDown+=(sender,e)=>{
                var p=e.GetPosition(surface);
                if(p.X>=21 && p.X<surface.ActualWidth-18 && p.Y>=16 && p.Y<surface.ActualHeight-17) return;
                for(var node=e.OriginalSource as Visual;node!=null && node!=surface;node=VisualTreeHelper.GetParent(node) as Visual)
                    if(node is Control && !(node is ScrollViewer)) return;
                e.Handled=true;
                if(e.LeftButton==MouseButtonState.Pressed) Window.DragMove();
            };
            Window.PreviewKeyDown+=(s,e)=> { if(e.Key==Key.Escape && !model.IsDropDownOpen && !direction.IsDropDownOpen) Window.Close(); };
            check=(Button)Window.FindName("Check");
            address=(TextBox)Window.FindName("Address");
            addressGroup=(StackPanel)Window.FindName("AddressGroup");
            destination=(TextBlock)Window.FindName("Destination");
            addressHint=(TextBlock)Window.FindName("AddressHint");
            keyPage=(Button)Window.FindName("KeyPage");
            keyLabel=(TextBlock)Window.FindName("KeyLabel");
            tabs=new[]{(RadioButton)Window.FindName("SelectOpenAI"),(RadioButton)Window.FindName("SelectDeepSeek"),
                (RadioButton)Window.FindName("SelectCustom")};
            var lifetime=new System.Threading.CancellationTokenSource();
            Window.Closed+=delegate { serial++; lifetime.Cancel(); lifetime.Dispose(); };
            check.Click+=async delegate {
                var profile=ApiProfile.New(service);
                profile.BaseUrl=address.Text;
                int stamp=serial;
                check.IsEnabled=false; check.Content="测试中…";
                notice.Visibility=Visibility.Collapsed;
                using(var ct=System.Threading.CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) {
                    ct.CancelAfter(TimeSpan.FromSeconds(14));
                    try {
                        await (client??new TranslationClient()).Check(profile,ct.Token);
                        if(Window.IsVisible && stamp==serial) Note("已连接 "+new Uri(profile.Root).Host,true);
                    } catch(Exception ex) {
                        if(Window.IsVisible && stamp==serial) Note(ex is Problem ? ex.Message : TranslationClient.Describe(ex));
                    } finally {
                        if (stamp==serial) {check.IsEnabled=true; check.Content="测试连接";}
                    }
                }
            };
            key=(PasswordBox)Window.FindName("ApiKey");
            hint=(TextBlock)Window.FindName("Hint"); notice=(TextBlock)Window.FindName("Notice");
            save=(Button)Window.FindName("Save"); forget=(Button)Window.FindName("Forget");
            direction=(ComboBox)Window.FindName("Direction"); fallback=(CheckBox)Window.FindName("Fallback");
            model=(ComboBox)Window.FindName("Model");
            Glass.TrimMenu(model); Glass.TrimMenu(direction);
            SmoothWheel modelWheel=null;
            model.DropDownOpened+=delegate {
                var scroller=model.Template.FindName("ModelViewer",model) as ScrollViewer;
                if (scroller==null) return;
                if (modelWheel==null || modelWheel.Target!=scroller)
                    modelWheel=new SmoothWheel(scroller,()=>scroller);
                int selected=model.SelectedIndex;
                scroller.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                    if(model.IsDropDownOpen) scroller.ScrollToVerticalOffset(Math.Max(0,selected-3)*36.0);
                }));
            };
            modelInfo=(TextBlock)Window.FindName("ModelInfo");
            refresh=(Button)Window.FindName("RefreshModels");
            catalog=client;
            refresh.Click+=delegate { RefreshModels(); };
            Window.Loaded+=delegate {
                if (!opened) LoadSavedModels();
                opened=true;
            };
            Window.Closed+=delegate { StopModels(); };
            remember=(CheckBox)Window.FindName("Remember");
            key.PasswordChanged+=delegate {
                if(changing) return;
                StopModels(); notice.Visibility=Visibility.Collapsed;
                ShowKeyState(); Presets();
            };
            address.TextChanged+=delegate {
                if(changing || service!=Provider.Custom) return;
                NewDestination();
                changing=true;
                bool hadInput=key.SecurePassword.Length!=0;
                key.Clear();
                var saved=current.For(service);
                model.Text=MatchesAddress(saved)?saved.Model:"";
                changing=false;
                ShowKeyState(); Presets();
                if(hadInput) Note("地址已变更，请重新输入密钥。");
            };
            foreach(var tab in tabs) {
                tab.Checked+=delegate(object sender,RoutedEventArgs args) {
                    if(!changing) Switch((Provider)Array.IndexOf(tabs,(RadioButton)sender));
                };
            }
            keyPage.Click+=delegate {
                string url=service==Provider.DeepSeek?"https://platform.deepseek.com/api_keys":"https://platform.openai.com/api-keys";
                if (service==Provider.Custom) return;
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute=true }); }
                catch { Note("请打开 "+url); }
            };
            defaultLiteral=(RadioButton)Window.FindName("DefaultLiteral");
            defaultExtended=(RadioButton)Window.FindName("DefaultExtended");
            var preview=(Button)Window.FindName("Preview");
            RoutedEventHandler sample=delegate {
                preview.ToolTip=TextRules.Sample+"\n"+TextRules.SampleTranslation(SelectedMode);
            };
            defaultLiteral.Checked+=sample;
            defaultExtended.Checked+=sample;
            preview.Click += delegate {
                if(Preview==null) return;
                Point p = preview.PointToScreen(new Point(0,preview.ActualHeight));
                Preview(new D.Point((int)p.X,(int)p.Y),SelectedMode);
            };
            save.Click+=delegate {
                try {
                    var next=current.Select(SelectedProfile(true));
                    next.Direction=direction.SelectedIndex; next.CopyFallback=fallback.IsChecked==true;
                    next.DefaultMode=SelectedMode;
                    if (Commit(next)) Window.Close();
                } catch(Problem ex) { Note(ex.Message); }
            };
            forget.Click+=delegate {
                var saved=current.For(service);
                if(!MatchesAddress(saved) || String.IsNullOrEmpty(saved.Key)) return;
                if (MessageBox.Show(Window,"移除 "+new Uri(saved.Root).Host+" 的密钥？",
                        "QuickGloss",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
                var next=current.Forget(service);
                if (Commit(next)) {
                    Load(next);
                    Note("已移除 "+saved.Name+" 密钥。",true);
                }
            };
            Window.Closed+=delegate { changing=true; key.Clear(); if (Closed!=null) Closed(); };
            Load(o);
            InitUpdates();
        }
        bool MatchesAddress(ApiProfile saved) {
            if (service!=saved.Service) return false;
            if (service!=Provider.Custom) return true;
            try { return ApiProfile.Normalize(address.Text)==saved.Root; }
            catch (Problem) { return false; }
        }
        void ShowKeyState() {
            var profile=current.For(service);
            bool available=MatchesAddress(profile) && !String.IsNullOrEmpty(profile.Key);
            bool custom=service==Provider.Custom;
            addressHint.Visibility=address.Text.Length==0?Visibility.Visible:Visibility.Hidden;
            keyLabel.Text="API 密钥";
            System.Windows.Automation.AutomationProperties.SetName(key,keyLabel.Text);
            hint.Text=available?(profile.Remember?"已保存":"本次有效")+"  ·  输入可替换":"粘贴密钥";
            hint.Visibility=key.SecurePassword.Length>0?Visibility.Hidden:Visibility.Visible;
            forget.Visibility=available?Visibility.Visible:Visibility.Collapsed;
            keyPage.Visibility=custom?Visibility.Collapsed:Visibility.Visible;
            string recipient=profile.Name;
            if (custom) {
                try { recipient=new Uri(ApiProfile.Normalize(address.Text)).Host; }
                catch (Problem) { recipient="自定义接口"; }
            }
            destination.Text="选文发送至 "+recipient+"  ·  API 另计费";
            destination.ToolTip=destination.Text+"\n划词译文仅在内存中保留 10 分钟。";
        }
        ApiProfile SelectedProfile(bool needModel) {
            var p=current.For(service);
            bool reuse=MatchesAddress(p);
            if (service==Provider.Custom) p.BaseUrl=ApiProfile.Normalize(address.Text);
            p.Key=key.SecurePassword.Length>0 ? key.Password.Trim() : reuse?p.Key:"";
            p.Model=model.Text.Trim();
            p.Remember=remember.IsEnabled && remember.IsChecked==true;
            p.Validate(needModel);
            current.CheckDestination(p);
            if (needModel && (current.ExposesKey(p.Model) || p.Model.Contains(p.Key)))
                throw new Problem("请移除模型栏中的密钥。");
            return p;
        }
        void NewDestination() {
            serial++; check.IsEnabled=true; check.Content="测试连接";
            StopModels(); notice.Visibility=Visibility.Collapsed;
        }
        void Switch(Provider next) {
            NewDestination();
            changing=true; service=next;
            var profile=current.For(service);
            tabs[(int)next].IsChecked=true;
            addressGroup.Visibility=service==Provider.Custom?Visibility.Visible:Visibility.Collapsed;
            address.Text=profile.BaseUrl??"";
            key.Clear();
            remember.IsChecked=remember.IsEnabled && profile.Remember;
            model.ItemsSource=null; model.Text=profile.Model;
            changing=false;
            ShowKeyState(); Presets();
            if (opened) LoadSavedModels();
        }
        void Presets() {
            UpdateList(ModelItem.Defaults(service));
            ModelMessage(null);
            refresh.ToolTip="获取此密钥可用的模型";
        }
        void ModelMessage(string message) {
            modelInfo.Text=message;
            modelInfo.Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
        }
        void LoadSavedModels() {
            if (catalog!=null && current.For(service).Key.Length>0 && key.SecurePassword.Length==0) RefreshModels();
        }
        void StopModels() {
            var old=loading; loading=null;
            if (old!=null) old.Cancel();
            refresh.IsEnabled=true; refresh.Content="刷新";
        }
        void UpdateList(System.Collections.Generic.List<ModelItem> items) {
            string selection=model.Text;
            model.ItemsSource=items;
            model.SelectedIndex=items==null?-1:items.FindIndex(entry=>entry.Name==selection);
            model.Text=selection;
        }
        async void RefreshModels() {
            StopModels();
            ApiProfile profile;
            try { profile=SelectedProfile(false); }
            catch(Problem ex) { ModelMessage(ex.Message); return; }
            var ct=new System.Threading.CancellationTokenSource();
            loading=ct; ct.CancelAfter(TimeSpan.FromSeconds(14));
            refresh.IsEnabled=false;
            ModelMessage(null); refresh.Content="刷新中…";
            try {
                var models=await (catalog??new TranslationClient()).ListModels(profile,ct.Token);
                if (loading!=ct) return;
                if (models.Count>0) UpdateList(models);
                if(models.Count==0) ModelMessage("未找到模型，可手动输入模型 ID。");
                else refresh.ToolTip="已加载 "+models.Count+" 个模型";
            } catch (Exception ex) {
                if (loading==ct) ModelMessage(ex is Problem ? ex.Message : TranslationClient.Describe(ex));
            } finally {
                if (loading==ct) { loading=null; refresh.IsEnabled=true; refresh.Content="刷新"; }
                ct.Dispose();
            }
        }
        void Load(Options o) {
            current=o;
            remember.IsEnabled=Options.CanProtect();
            if (!remember.IsEnabled) remember.Content="仅本次使用";
            direction.SelectedIndex=o.Direction; fallback.IsChecked=o.CopyFallback;
            (o.DefaultMode==TranslationMode.Extended?defaultExtended:defaultLiteral).IsChecked=true;
            save.Content=o.Key.Length!=0?"保存设置":"保存并启用";
            Switch(o.Service);
        }
        internal void Note(string s,bool ok=false) {
            notice.Foreground=new SolidColorBrush(ok?Color.FromRgb(104,62,24):Color.FromRgb(161,43,15));
            notice.Text=s; notice.Visibility=Visibility.Visible;
        }
        internal void Show() { Window.WindowState=WindowState.Normal; Window.Show(); Window.Activate(); }
    }
}
