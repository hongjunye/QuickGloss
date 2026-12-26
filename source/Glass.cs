using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace QuickGloss {
    internal static class Glass {
        [StructLayout(LayoutKind.Sequential)] struct Accent { public int State, Flags; public uint Colour; public int Animation; }
        [StructLayout(LayoutKind.Sequential)] struct Attribute { public int Type; public IntPtr Data; public int Size; }
        [DllImport("user32.dll")] static extern bool SetWindowCompositionAttribute(IntPtr window, ref Attribute data);
        [DllImport("dwmapi.dll")] static extern int DwmIsCompositionEnabled(out bool enabled);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x1,int y1,int x2,int y2);
        [DllImport("gdi32.dll")] static extern bool SetRectRgn(IntPtr region,int x1,int y1,int x2,int y2);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr result,IntPtr first,IntPtr second,int mode);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr region);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
        internal static void NoFrame(IntPtr handle) {
            // WPF owns the entire outline. Do not add an OS shadow, border or a second radius.
            try {
                int disabled=1, none=-2;
                DwmSetWindowAttribute(handle,2,ref disabled,4);   // DWMWA_NCRENDERING_POLICY
                DwmSetWindowAttribute(handle,33,ref disabled,4);  // DWMWCP_DONOTROUND on Windows 11
                DwmSetWindowAttribute(handle,34,ref none,4);      // DWMWA_COLOR_NONE
            } catch (DllNotFoundException) {} catch (EntryPointNotFoundException) {}
        }
        internal static void TrimMenuPopup(ContextMenu menu) {
            menu.Opened+=delegate {
                var surface=PresentationSource.FromVisual(menu) as HwndSource;
                if(surface!=null) NoFrame(surface.Handle);
            };
        }
        internal static void TrimMenu(ComboBox box) {
            box.DropDownOpened+=delegate {
                var popup=box.Template.FindName("PART_Popup",box) as System.Windows.Controls.Primitives.Popup;
                if (popup==null || popup.Child==null) return;
                var source=PresentationSource.FromVisual(popup.Child) as HwndSource;
                if (source!=null) NoFrame(source.Handle);
            };
        }
        // Match the same pixel-centre circle in all four corners. This region
        // shapes the visible window and hit testing, independently of the blur layer.
        internal static IntPtr RoundedRegion(int width,int height,int radius) {
            int r=Math.Min(radius,Math.Min(width,height)/2);
            if (r<=0) return CreateRectRgn(0,0,width,height);
            var region=CreateRectRgn(0,r,width,height-r);
            if (region==IntPtr.Zero) return region;
            var row=CreateRectRgn(0,0,0,0);
            bool ok=false;
            try {
                if (row==IntPtr.Zero) return IntPtr.Zero;
                const int Union=2;
                for (int y=0;y<r;y++) {
                    double dy=r-y-.5;
                    int x=(int)Math.Round(r-Math.Sqrt((double)r*r-dy*dy));
                    if (!SetRectRgn(row,x,y,width-x,y+1) || CombineRgn(region,region,row,Union)==0 ||
                        !SetRectRgn(row,x,height-1-y,width-x,height-y) || CombineRgn(region,region,row,Union)==0)
                        return IntPtr.Zero;
                }
                ok=true; return region;
            } finally {
                if (row!=IntPtr.Zero) DeleteObject(row);
                if (!ok) DeleteObject(region);
            }
        }
        static bool TryBlur(IntPtr handle) {
            IntPtr mem=IntPtr.Zero;
            try {
                bool enabled;
                if (SystemParameters.HighContrast || DwmIsCompositionEnabled(out enabled)!=0 || !enabled) return false;
                object setting=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1);
                if (setting is int && (int)setting==0) return false;
                // System blur operates on the live desktop behind the window, without taking screenshots.
                var accent=new Accent { State=3, Flags=0, Colour=0, Animation=0 };
                int n=Marshal.SizeOf(typeof(Accent));
                mem=Marshal.AllocHGlobal(n);
                Marshal.StructureToPtr(accent,mem,false);
                var data=new Attribute { Type=19,Data=mem,Size=n };
                return SetWindowCompositionAttribute(handle,ref data);
            } catch { return false; }
            finally { if (mem!=IntPtr.Zero) Marshal.FreeHGlobal(mem); }
        }
        // Win10 may blur the entire HWND rectangle even with a rounded region.
        // Tile the safe area without overlap so each straight edge is frosted
        // and the backdrop can never paint outside the WPF corner arcs.
        internal static System.Drawing.Rectangle[] Bands(Native.Box rect,int radius) {
            int w=rect.Right-rect.Left,h=rect.Bottom-rect.Top;
            if(w<=2*radius || h<=2*radius) return null;
            return new[] {
                new System.Drawing.Rectangle(rect.Left,rect.Top+radius,w,h-2*radius),
                new System.Drawing.Rectangle(rect.Left+radius,rect.Top,w-2*radius,radius),
                new System.Drawing.Rectangle(rect.Left+radius,rect.Bottom-radius,w-2*radius,radius)
            };
        }
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);

        sealed class Frost : IDisposable {
            readonly bool topmost;
            HwndSource layer;
            System.Drawing.Rectangle bounds;
            bool visible,failed;
            internal Frost(bool onTop) { topmost=onTop; }
            internal IntPtr Handle { get { return layer.Handle; } }
            bool Create() {
                if (failed) return false;
                try {
                    var parameters=new HwndSourceParameters("QuickGloss glass",1,1) {
                        WindowStyle=unchecked((int)0x88000000), // WS_POPUP | WS_DISABLED
                        // No activation, no taskbar entry, click-through, never focusable.
                        ExtendedWindowStyle=0x080000a0 | (topmost?8:0),
                        UsesPerPixelOpacity=true,
                        AcquireHwndFocusInMenuMode=false
                    };
                    layer=new HwndSource(parameters);
                    NoFrame(layer.Handle);
                    layer.RootVisual=new Border { Background=new SolidColorBrush(Color.FromArgb(1,255,255,255)),
                                                  IsHitTestVisible=false,Focusable=false };
                    if (TryBlur(layer.Handle)) return true;
                } catch { }
                failed=true; Dispose(); return false;
            }
            internal void Hide() {
                if (visible && layer!=null && !layer.IsDisposed) ShowWindow(layer.Handle,0);
                visible=false;
            }
            internal bool Sync(IntPtr front,System.Drawing.Rectangle box) {
                if (box.IsEmpty) { Hide(); return false; }
                if (layer==null && !Create()) return false;
                if (layer.IsDisposed) return false;
                if (visible && bounds==box && GetWindow(front,2)==layer.Handle) return true;
                // Always behind the rounded surface. Do not move focus or the foreground app.
                const uint flags=0x0010|0x0040|0x0200; // NOACTIVATE | SHOWWINDOW | NOOWNERZORDER
                if (!Native.SetWindowPos(layer.Handle,front,box.X,box.Y,box.Width,box.Height,flags)) {
                    Hide(); return false;
                }
                bounds=box; visible=true; return true;
            }
            public void Dispose() {
                Hide();
                if (layer!=null && !layer.IsDisposed) layer.Dispose();
                layer=null;
            }
        }
        sealed class Backdrop : IDisposable {
            readonly Frost[] parts;
            internal Backdrop(bool onTop) {
                parts=new[]{new Frost(onTop),new Frost(onTop),new Frost(onTop)};
            }
            internal bool Sync(IntPtr front,System.Drawing.Rectangle[] bands) {
                if(bands==null) { Hide(); return false; }
                for(int i=0;i<parts.Length;i++) {
                    if(!parts[i].Sync(front,bands[i])) { Hide(); return false; }
                    front=parts[i].Handle;
                }
                return true;
            }
            internal void Hide() { foreach(var part in parts) part.Hide(); }
            public void Dispose() { foreach(var part in parts) part.Dispose(); }
        }
        internal static Brush SurfaceBrush(bool glass,Size size,double radius) {
            var b=new LinearGradientBrush {StartPoint=new Point(.1,0),EndPoint=new Point(.8,1)};
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glass?215:252),255,244,227),0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glass?207:249),255,253,249),.41));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(glass?218:252),255,245,235),1));
            b.Freeze();
            if(!glass || size.Width<=0 || size.Height<=0) return b;
            // The only unfrosted pixels are inside the four corner squares.
            // Soften those tiny patches without painting along the straight edges.
            var drawing=new DrawingGroup();
            using(var dc=drawing.Open()) {
                dc.DrawRectangle(b,null,new Rect(size));
                double d=radius*1.9;
                foreach(var corner in new[]{new Point(0,0),new Point(0,1),new Point(1,0),new Point(1,1)}) {
                    var wash=new RadialGradientBrush { Center=corner,GradientOrigin=corner,RadiusX=1,RadiusY=1 };
                    var tint=corner.Y==0?Color.FromArgb(216,255,245,232):Color.FromArgb(216,255,248,240);
                    wash.GradientStops.Add(new GradientStop(tint,.65));
                    tint.A=0;
                    wash.GradientStops.Add(new GradientStop(tint,1));
                    dc.DrawRectangle(wash,null,new Rect(corner.X*(size.Width-d),corner.Y*(size.Height-d),d,d));
                }
            }
            var brush=new DrawingBrush(drawing); brush.Freeze(); return brush;
        }

        internal static void Attach(Window window,bool opaque=false) {
            IntPtr h=new WindowInteropHelper(window).EnsureHandle();
            NoFrame(h);
            var panel=(Border)window.FindName("Surface");
            double radius=panel.CornerRadius.TopLeft;
            var src=HwndSource.FromHwnd(h);
            var frost=new Backdrop(window.Topmost);
            bool translucent=false;
            var tintSize=new Size();
            if(!opaque) panel.Background=SurfaceBrush(false,tintSize,radius);
            int oldW=0,oldH=0,oldR=0;
            bool updating=false,closed=false;
            var settle=new System.Windows.Threading.DispatcherTimer {
                Interval=TimeSpan.FromMilliseconds(38)
            };
            Action shape=delegate {
                if (closed || updating) return;
                if (!window.IsVisible || !IsWindowVisible(h) || IsIconic(h) || window.WindowState==WindowState.Minimized) {
                    frost.Hide(); return;
                }
                Native.Box bounds;
                if (src==null || src.IsDisposed || src.CompositionTarget==null || !Native.GetWindowRect(h,out bounds)) {
                    frost.Hide(); return;
                }
                double scale=src.CompositionTarget.TransformToDevice.M11;
                // During a resize the native HWND and the layered WPF bitmap may
                // change in separate passes. Only their common area can be frosted.
                if (panel.ActualWidth>0) bounds.Right=Math.Min(bounds.Right,bounds.Left+(int)Math.Round(panel.ActualWidth*scale));
                if (panel.ActualHeight>0) bounds.Bottom=Math.Min(bounds.Bottom,bounds.Top+(int)Math.Round(panel.ActualHeight*scale));
                int w=bounds.Right-bounds.Left,hgt=bounds.Bottom-bounds.Top;
                if (w<=0 || hgt<=0 || scale<=0) { frost.Hide(); return; }
                int r=(int)Math.Ceiling(radius*scale);
                updating=true;
                try {
                    if (w!=oldW || hgt!=oldH || oldR!=r) {
                        var region=RoundedRegion(w,hgt,r);
                        if (region!=IntPtr.Zero) {
                            if (SetWindowRgn(h,region,true)==0) DeleteObject(region);
                            else {oldW=w;oldH=hgt;oldR=r;}
                        }
                    }
                    bool glass=!opaque && frost.Sync(h,Bands(bounds,r));
                    if (glass!=translucent || tintSize!=panel.RenderSize) {
                        translucent=glass;
                        tintSize=panel.RenderSize;
                        if(!opaque) panel.Background=SurfaceBrush(glass,tintSize,radius);
                    }
                } finally { updating=false; }
            };
            settle.Tick+=delegate {settle.Stop();shape();};
            Action layout=delegate {
                if (updating || closed) return;
                shape();
                // UpdateLayeredWindow can finish after the last WM_WINDOWPOSCHANGED.
                // Recheck once after layout, with no polling while idle.
                settle.Stop();
                if (window.IsVisible && window.WindowState!=WindowState.Minimized) settle.Start();
            };
            panel.SizeChanged+=delegate {
                var clip=new RectangleGeometry(new Rect(panel.RenderSize),radius,radius);
                clip.Freeze(); panel.Clip=clip; layout();
            };
            // Native coordinates track the same physical rectangle even during
            // live drag, streaming resize, minimize and restoration.
            src.AddHook(delegate(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled) {
                if (msg==0x47) layout(); // WM_WINDOWPOSCHANGED
                else if ((msg==0x18 && wp==IntPtr.Zero) || msg==2) frost.Hide();
                return IntPtr.Zero;
            });
            window.ContentRendered+=delegate{layout();};
            window.IsVisibleChanged+=delegate{layout();};
            window.StateChanged+=delegate{layout();};
            window.Closed+=delegate { closed=true; settle.Stop(); frost.Dispose(); };
        }
    }
}
