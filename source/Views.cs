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
        internal static ResourceDictionary Styles() {
            using (var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Scroll.xaml"))
                return (ResourceDictionary)XamlReader.Load(s);
        }
        internal static void LoadStyles(Application app) {
            app.Resources.MergedDictionaries.Add(Styles());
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
        // Keep the usual diagonal placement unless it would touch the
        // text (particularly on reverse drags and at large browser zoom).
        // Try the nearer lateral edge, then use the popup's four-side fit.
        internal static D.Point BadgePosition(D.Point p,D.Size size,D.Rectangle area,int offset,int side,D.Rectangle? selected) {
            D.Point at;
            if(side!=0) at=NextToSelection(p,size,area,offset,side);
            else {
                int left=p.X+offset,top=p.Y-size.Height-offset;
                if(left+size.Width>area.Right) left=p.X-size.Width-offset;
                if(top<area.Top) top=p.Y+offset;
                at=Fit(new D.Point(left,top),size,area);
            }
            if(!selected.HasValue || !new D.Rectangle(at,size).IntersectsWith(selected.Value)) return at;
            var box=D.Rectangle.Intersect(area,selected.Value);
            if(box.Width<=0 || box.Height<=0) return at;
            int leftDistance=Math.Abs(p.X-box.Left),rightDistance=Math.Abs(p.X-box.Right);
            bool leftSide=leftDistance<=rightDistance;
            int edge=leftSide?box.Left-offset-size.Width:box.Right+offset;
            if(Math.Min(leftDistance,rightDistance)<=size.Width+offset &&
                edge>=area.Left && edge+size.Width<=area.Right)
                return Fit(new D.Point(edge,p.Y-size.Height/2),size,area);
            return BesideText(p,size,area,offset,box);
        }
        // The release point may be the upper end of a multi-line selection.
        // Prefer the nearer vertical edge. Try the sides for a tall selection.
        // If no free rectangle fits, keep the toolbar on this monitor.
        internal static D.Point BesideText(D.Point p,D.Size size,D.Rectangle area,int offset,D.Rectangle? selected) {
            int x=p.X-offset;
            var box=selected.HasValue?D.Rectangle.Intersect(area,selected.Value):D.Rectangle.Empty;
            if(box.Width<=0 || box.Height<=0) {
                int y=p.Y+offset;
                if(y+size.Height>area.Bottom) y=p.Y-size.Height-offset;
                return Fit(new D.Point(x,y),size,area);
            }
            int above=box.Top-offset-size.Height,below=box.Bottom+offset;
            bool up=p.Y<box.Top+box.Height/2-offset;
            if(above>=area.Top && (up || below+size.Height>area.Bottom))
                return Fit(new D.Point(x,above),size,area);
            if(below+size.Height<=area.Bottom)
                return Fit(new D.Point(x,below),size,area);
            int left=box.Left-offset-size.Width,right=box.Right+offset;
            if(left>=area.Left || right+size.Width<=area.Right) {
                bool placeLeft=left>=area.Left && (right+size.Width>area.Right || p.X-box.Left<box.Right-p.X);
                return Fit(new D.Point(placeLeft?left:right,p.Y-offset),size,area);
            }
            // Minimize the covered text when all four sides are constrained.
            D.Point best=Fit(new D.Point(x,up?above:below),size,area);
            long score=Overlap(best,size,box);
            foreach(var candidate in new[]{new D.Point(x,up?below:above),new D.Point(left,p.Y-offset),
                                           new D.Point(right,p.Y-offset),new D.Point(left,above),
                                           new D.Point(left,below),new D.Point(right,above),new D.Point(right,below)}) {
                var at=Fit(candidate,size,area);
                long covered=Overlap(at,size,box);
                if(covered<score) {score=covered;best=at;}
            }
            return best;
        }
        static long Overlap(D.Point at,D.Size size,D.Rectangle box) {
            var common=D.Rectangle.Intersect(new D.Rectangle(at,size),box);
            return (long)common.Width*common.Height;
        }
        internal static D.Rectangle? PdfClearance(D.Rectangle? selection,double scale) {
            // Some PDF viewers expose no line rectangle. Leave room for
            // zoomed glyphs on both sides of each drag endpoint, in device pixels.
            if(!selection.HasValue) return null;
            return D.Rectangle.Inflate(selection.Value,0,(int)Math.Ceiling(18*scale));
        }
        // Acrobat can supply a point (double-click or confirmed manual copy)
        // without a text rectangle. Reserve room for a zoomed word on either
        // side of the pointer. Keep this estimate out of the selection probe.
        internal static D.Rectangle PdfWordArea(D.Point p,double scale) {
            int x=(int)Math.Ceiling(76*scale),y=(int)Math.Ceiling(25*scale);
            return new D.Rectangle(p.X-x,p.Y-y,2*x+1,2*y+1);
        }
        internal static D.Rectangle PdfResultArea(D.Point p,D.Rectangle? selected,double scale,bool multiline) {
            if(!selected.HasValue) return PdfWordArea(p,scale);
            var box=PdfClearance(selected,scale).Value;
            // Starting a new drag inside an existing Acrobat highlight can
            // keep that entire highlight. A single-row gesture can then
            // yield several lines. Leave one extra line on each side.
            if(multiline && selected.Value.Height<=24+12*scale)
                box.Inflate(0,(int)Math.Ceiling(44*scale));
            return box;
        }
        internal static void Place(Window w, D.Point p, bool small,int side=0,D.Rectangle? selected=null,bool pdf=false,bool multiline=false)
        {
            IntPtr hwnd = new WindowInteropHelper(w).Handle;
            D.Rectangle area = Forms.Screen.FromPoint(p).WorkingArea;
            var matrix = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice;
            D.Size size=PixelSize(w);
            int offset = Math.Max(1,(int)(matrix.M11*6));
            D.Point at;
            if(!small) at=BesideText(p,size,area,offset,pdf?PdfResultArea(p,selected,matrix.M22,multiline):selected);
            else if(pdf && !selected.HasValue) at=BesideText(p,size,area,offset,PdfWordArea(p,matrix.M22));
            else at=BadgePosition(p,size,area,offset,side,selected);
            Native.SetWindowPos(hwnd, new IntPtr(-1), at.X,at.Y,0,0,0x11);
        }
        internal static void Reveal(Window w, D.Point p, bool small,int side=0,D.Rectangle? selected=null,bool pdf=false) {
            if (!w.IsVisible) {
                w.Opacity = 0; w.Show();
            }
            w.UpdateLayout();
            var scale=HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).CompositionTarget.TransformToDevice;
            Place(w,p,small,side,selected,pdf);
            // The move can synchronously change device units on another
            // monitor. Finish layout before revealing the transparent window.
            if(scale!=HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).CompositionTarget.TransformToDevice) {
                w.UpdateLayout();Place(w,p,small,side,selected,pdf);
            }
            w.Opacity=1;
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
        internal void Show(D.Point p,int side=0,D.Rectangle? selected=null,bool pdf=false) { UI.Reveal(Window,p,true,side,selected,pdf); }
        internal void Hide() { if (Window.IsVisible) Window.Hide(); }
    }

    internal sealed partial class ResultView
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
        D.Rectangle? selection;
        bool pdfDrag,pdfLines;
        internal void PdfSource(string text) {
            if(!pdfDrag || !selection.HasValue || String.IsNullOrEmpty(text)) return;
            var value=text.Trim();
            pdfLines=value.IndexOf('\r')>=0 || value.IndexOf('\n')>=0 || value.IndexOf('\u2028')>=0 || value.IndexOf('\u2029')>=0;
        }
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
            InitTools();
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
            Window.DpiChanged+=delegate {
                Window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(Reposition));
            };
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
            if (!moved.HasValue) { UI.Place(Window,anchor,false,0,selection,pdfDrag,pdfLines); return; }
            // While streaming, grow at the chosen position and move only to keep the result visible.
            var size=UI.PixelSize(Window);
            var area=Forms.Screen.FromRectangle(new D.Rectangle(moved.Value,size)).WorkingArea;
            var fit=UI.Fit(moved.Value,size,area);
            moved=fit;
            Native.SetWindowPos(handle,IntPtr.Zero,fit.X,fit.Y,0,0,0x15);
        }
        internal void Show(D.Point p,Candidate from=null) {
            moved=null;
            selection=from==null?null:from.SelectionBounds;
            pdfLines=false;
            pdfDrag=from!=null && from.PdfPage && (from.Probe==null || !from.Probe.Bounds.HasValue);
            anchor=p; SetSource(""); SetText("正在取词…","",false,false);
            UI.Reveal(Window,p,false,0,selection,pdfDrag);
        }
        internal void Manual(bool pdf=false) {
            SetSource(""); SetText("粘贴原文","",false,false);
            ((TextBlock)Window.FindName("ManualHint")).Text=pdf ?
                "在 Acrobat 中选中文字，按 Ctrl+C 后粘贴。" :
                "复制后粘贴，或直接输入文字。";
            manual.Visibility=Visibility.Visible;
        }
        internal void ResetManual() { manual.Visibility=Visibility.Collapsed; input.Clear(); }
        internal void SetSource(string s,bool keepWord=false) {
            Source.Text=s.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ');
            Source.Visibility=s.Length==0?Visibility.Collapsed:Visibility.Visible;
            modeSwitch.Visibility=Source.Visibility;
            if(!keepWord) ResetTools();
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
                // ScrollToHome forces layout even for a new popup already at the top.
                bool scrolled=Translation.VerticalOffset>0 || Translation.HorizontalOffset>0;
                Translation.Text=text;
                if(scrolled) Translation.ScrollToHome();
            }
            displayed=text;
            Translation.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
            Translation.Foreground=status=="Couldn’t translate" ? new SolidColorBrush(Color.FromRgb(146,53,35)) : new SolidColorBrush(Color.FromRgb(53,33,20));
            Tool("Star").IsEnabled=done && text.Length>0;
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
        TranslationMode SelectedMode { get { return ((RadioButton)Window.FindName("DefaultAuto")).IsChecked==true?TranslationMode.Auto:defaultExtended.IsChecked==true?TranslationMode.Extended:TranslationMode.Literal; } }
        internal Func<Options,bool> Commit;
        internal Action Closed;
        readonly PasswordBox key;
        readonly TextBlock hint,notice;
        readonly Button forget,save,keyPage,check;
        readonly TextBlock keyLabel,addressHint;
        readonly StackPanel addressGroup;
        readonly TextBox address;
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
        internal Preferences(Options o, TranslationClient client=null,bool selectionOnly=false) {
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
            Window.PreviewKeyDown+=(s,e)=> { if(e.Key==Key.Escape && !model.IsDropDownOpen && !direction.IsDropDownOpen && !accounts.IsDropDownOpen) Window.Close(); };
            check=(Button)Window.FindName("Check");
            address=(TextBox)Window.FindName("Address");
            addressGroup=(StackPanel)Window.FindName("AddressGroup");

            addressHint=(TextBlock)Window.FindName("AddressHint");
            keyPage=(Button)Window.FindName("KeyPage");
            keyLabel=(TextBlock)Window.FindName("KeyLabel");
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
                        if(profile.Service==Provider.Custom)
                            ApiProfile.CheckEndpoint(current,key.Password.Trim(),profile.Root);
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
            BindPlan();
            refresh.Click+=delegate { RefreshModels(true); };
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
                model.Text=MatchesAddress(saved)?EditorProfile(service).Model:"";
                changing=false;
                ShowKeyState(); Presets();
                if(hadInput) Note("地址已变更，请重新输入密钥。");
            };
            keyPage.Click+=delegate {
                string url=service==Provider.DeepSeek?"https://platform.deepseek.com/api_keys":"https://platform.openai.com/api-keys";
                if (service==Provider.Custom || PlanTab) return;
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute=true }); }
                catch { Note("请打开 "+url); }
            };
            defaultLiteral=(RadioButton)Window.FindName("DefaultLiteral");
            defaultExtended=(RadioButton)Window.FindName("DefaultExtended");
            var preview=(Button)Window.FindName("Preview");
            RoutedEventHandler sample=delegate {
                preview.ToolTip=TextRules.Sample+"\n"+TextRules.SampleTranslation(SelectedMode);
            };
            ((RadioButton)Window.FindName("DefaultAuto")).Checked+=sample;
            defaultLiteral.Checked+=sample;
            defaultExtended.Checked+=sample;
            preview.Click += delegate {
                if(Preview==null) return;
                Point p = preview.PointToScreen(new Point(0,preview.ActualHeight));
                Preview(new D.Point((int)p.X,(int)p.Y),SelectedMode);
            };
            save.Click+=delegate {
                try {
                    var next=BuildScenes();
                    ReadLocal(next.Local);
                    next.Direction=direction.SelectedIndex; next.CopyFallback=fallback.IsChecked==true;
                    next.DefaultMode=SelectedMode;
                    if(Commit(next)) {
                        RememberPlans(next);
                        Saved(next);
                    }
                } catch(Problem ex) { Note(ex.Message); }
            };
            forget.Click+=delegate {
                var saved=current.For(service);
                if(!MatchesAddress(saved) || String.IsNullOrEmpty(saved.Key)) return;
                if(!Panels.Confirm(Window,"移除 "+new Uri(saved.Root).Host+" 的密钥？",
                    "移除密钥","移除")) return;
                var next=original.Forget(service);
                if(!next.Ready) next.Local.Tier=Tier.Fast;
                try {
                    if (Commit(next)) {
                        local=next.Local.Copy();
                        ResetScenes(next);
                        RefreshSceneTier();
                        Load(next);
                        Note("已移除 "+saved.Name+" 密钥。",true);
                    }
                } catch(Problem ex) {Note(ex.Message);}
            };
            Window.Closed+=delegate { changing=true; key.Clear(); if (Closed!=null) Closed(); };
            InitScenes(o,selectionOnly);
            InitLocal(o);
            Load(o);
            InitUpdates();
        }
        void Saved(Options next) {
            // Keep the current tab, scroll offset, account and loaded models.
            // Reset the baseline and remove the typed key without triggering a
            // second catalog request or showing the key on screen.
            ResetScenes(next);
            current=next.Select(next.Snapshot());
            local=next.Local.Copy();
            changing=true;
            try {key.Clear();} finally {changing=false;}
            if(!PlanTab) ShowKeyState();
            notice.Visibility=Visibility.Collapsed;
            if(onlySelection) Note("已保存，关闭此窗口后继续划词翻译。",true);
            Panels.SavedPulse(save,Window);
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

        }
        ApiProfile SelectedProfile(bool needModel) {
            if(PlanTab) return ChosenPlan(needModel);
            var p=current.For(service);
            bool reuse=MatchesAddress(p);
            if (service==Provider.Custom) p.BaseUrl=ApiProfile.Normalize(address.Text);
            p.Key=key.SecurePassword.Length>0 ? key.Password.Trim() : reuse?p.Key:"";
            p.Model=model.Text.Trim();
            p.FastTier=speed.Selected(service,"",p.Model);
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
            CancelPlan();
            NewDestination();
            changing=true; service=next;
   check.Visibility=EditingCloud && !PlanTab?Visibility.Visible:Visibility.Collapsed;
            var profile=EditorProfile(service);
            services[(int)next].IsChecked=true;
            addressGroup.Visibility=service==Provider.Custom?Visibility.Visible:Visibility.Collapsed;
            address.Text=profile.BaseUrl??"";
            key.Clear();
            remember.IsChecked=remember.IsEnabled && profile.Remember;
            model.ItemsSource=null; model.Text=profile.Model;
            model.IsReadOnly=PlanTab;model.IsEnabled=true;
            model.ToolTip=PlanTab?"从此账户允许使用的模型中选择":"选择模型或直接输入模型 ID";
            Field<StackPanel>("PlanPanel").Visibility=PlanTab?Visibility.Visible:Visibility.Collapsed;
            Field<StackPanel>("ApiFields").Visibility=PlanTab?Visibility.Collapsed:Visibility.Visible;
            changing=false;
            if(PlanTab) SelectAccount(profile.PlanId);
            else {ShowKeyState(); Presets();}
            ShowSpeed();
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
            if(!EditingCloud) return;
            if(PlanTab) {
                if(Account!=null && Account.Granted && !Account.Paused) RefreshModels();
                return;
            }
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
        async void RefreshModels(bool clicked=false) {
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
                if(PlanTab) {PlanModels(models,clicked);return;}
                if (models.Count>0) UpdateList(models);
                if(models.Count==0) ModelMessage("未找到模型，可手动输入模型 ID。");
                else refresh.ToolTip="已加载 "+models.Count+" 个模型";
            } catch (Exception ex) {
                if (loading==ct) {
                    if(PlanTab) signIn.Visibility=Visibility.Visible;
                    ModelMessage(ex is Problem ? ex.Message : TranslationClient.Describe(ex));
                }
            } finally {
                if (loading==ct) { loading=null; refresh.IsEnabled=true; refresh.Content="刷新"; }
                ct.Dispose();
            }
        }
        void Load(Options o) {
            current=o.Select(o.Snapshot());
            remember.IsEnabled=Options.CanProtect();
            if (!remember.IsEnabled) remember.Content="仅本次使用";
            direction.SelectedIndex=o.Direction; fallback.IsChecked=o.CopyFallback;
            (o.DefaultMode==TranslationMode.Auto?(RadioButton)Window.FindName("DefaultAuto"):o.DefaultMode==TranslationMode.Extended?defaultExtended:defaultLiteral).IsChecked=true;
            save.Content="保存设置";
            Switch(drafts[0].Service);
        }
        internal void Note(string s,bool ok=false) {
            notice.Foreground=new SolidColorBrush(ok?Color.FromRgb(104,62,24):Color.FromRgb(161,43,15));
            notice.Text=s; notice.Visibility=Visibility.Visible;
        }
        internal void Show() { Window.WindowState=WindowState.Normal; Window.Show(); Window.Activate(); }
    }
}
