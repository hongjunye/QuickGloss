using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using D=System.Drawing;
namespace QuickGloss {
    internal static partial class Tests {
        static void AcrobatTests() {
            var pdfHost=new IntPtr(101); var bubble=new IntPtr(102);
            Check(Acrobat.KeepFocus(pdfHost,bubble,bubble) && Acrobat.KeepFocus(pdfHost,bubble,pdfHost) &&
                !Acrobat.KeepFocus(pdfHost,bubble,new IntPtr(103)) && !Acrobat.KeepFocus(pdfHost,bubble,IntPtr.Zero) &&
                !Acrobat.KeepFocus(IntPtr.Zero,bubble,bubble),
                "retain PDF focus across icon clicks, dismiss on switching windows");
            string testLine="First line.\r\n第二行";
            Check(Selection.SamePdfCopy(34,43,testLine,testLine) &&
                !Selection.SamePdfCopy(34,34,testLine,testLine) && !Selection.SamePdfCopy(0,43,testLine,testLine) &&
                !Selection.SamePdfCopy(34,0,testLine,testLine),"two independent PDF clipboard updates required when the owner is missing");
            Check(!Selection.SamePdfCopy(34,43,testLine,"First line.") && !Selection.SamePdfCopy(34,43," "," ") &&
                !Selection.SamePdfCopy(34,43,testLine,null) && !Selection.SamePdfCopy(34,43,"Hello","hello") &&
                !Selection.SamePdfCopy(34,43,new string('x',TextRules.Limit+1),new string('x',TextRules.Limit+1)),
                "reject different, empty, incomplete or oversized PDF selection copies");
            Check(Acrobat.Host("Acrobat") && Acrobat.Host("AcroRd32") && !Acrobat.Host("AcrobatHelper"),"only the Acrobat and Reader processes qualify as PDF hosts");
            Check(Acrobat.FrameClass("AcrobatSDIWindow") && Acrobat.PageSurface("AVL_AVView","AVPageView",320,500) &&
                Acrobat.PageSurface("AVL_AVView","AVScrolledPageView",800,1024) && Acrobat.PageSurface("AVL_AVView","",805,544),
                "Acrobat native and unnamed PDF page panes");
            Check(!Acrobat.PageSurface("AVL_AVView","AVToolbar",680,300) && !Acrobat.PageSurface("AVL_AVView","",20,20) &&
                !Acrobat.PageSurface("Edit","AVPageView",800,1000),"exclude Adobe toolbars, buttons and edit controls");
            var a=new D.Point(143,40);var b=new D.Point(73,40);
            Check(Acrobat.PageGesture(a,b,false,false) && Acrobat.PageGesture(b,a,false,false) &&
                Acrobat.PageGesture(a,a,true,false) && !Acrobat.PageGesture(a,a,false,false) &&
                !Acrobat.PageGesture(a,new D.Point(143,188),false,false),"custom pointer, reverse drag, double-click and vertical pan");
            var screen=new D.Rectangle(0,0,1200,720);
            var icon=new D.Size(34,34);
            var p=new D.Point(118,468);
            var left=UI.NextToSelection(p,icon,screen,6,-1);
            var right=UI.NextToSelection(p,icon,screen,6,1);
            Check(left.X+icon.Width<p.X && right.X>p.X && left.Y+17==p.Y && right.Y+17==p.Y,
                "PDF icon stays outside the selection and clear of the Acrobat toolbar");
            Check(UI.NextToSelection(new D.Point(5,300),icon,screen,6,-1).X==11 &&
                UI.NextToSelection(new D.Point(1191,300),icon,screen,6,1).X==1151,
                "PDF icon switches sides at either screen edge");
            var pdf=new Candidate{Start=a,End=b,Adobe=true,PdfPage=true};
            Check(pdf.TextGesture && Selection.Eligible(pdf,State.Empty) && Selection.Eligible(pdf,State.Unsupported) &&
                Selection.SplitRange(pdf)==State.Unsupported,"Acrobat copy fallback for missing, collapsed or fragmented ranges");
            Check(!Selection.Eligible(pdf,State.Protected) && !Selection.Eligible(pdf,State.Oversize) &&
                !Selection.Eligible(new Candidate(),State.Empty) && Selection.SplitRange(new Candidate())==State.Protected,
                "protected and unrelated fields keep their original restrictions");
            string viewer=@"C:\Program Files\Adobe\Acrobat DC\Acrobat\Acrobat.exe";
            Check(Acrobat.SameInstallation(viewer,viewer) &&
                Acrobat.SameInstallation(viewer,@"C:\Program Files\Adobe\Acrobat DC\Acrobat\AcroBroker.exe") &&
                Acrobat.SameInstallation(viewer,@"C:\Program Files\Adobe\Acrobat DC\Acrobat\AcroCEF\AcroCEF.exe") &&
                !Acrobat.SameInstallation(viewer,@"C:\Other\Acrobat.exe") &&
                !Acrobat.SameInstallation(viewer,@"C:\Program Files\Adobe\Acrobat DC\Acrobat\Other.exe") &&
                !Acrobat.SameInstallation(viewer,""),"only verified same-install Acrobat broker paths qualify");
            Check(Selection.Polls(true,67)>Selection.Polls(false,67) && Selection.Polls(false,67)==14 &&
                Selection.Polls(false,45)==22 && !Selection.IsCurrentCopy(0),"Acrobat delayed copy budget and stale clipboard rejection");
        }
        static void InsetTests() {
            foreach(double scale in new[]{1,1.25,1.5,1.75,2,2.5,3}) {
                bool ok=true;
                foreach(int height in new[]{46,116,350,612,674}) {
                    int width=height<500?366:462;
                    int radius=height<500?19:24;
                    int r=(int)Math.Ceiling(radius*scale);
                    var rect=new Native.Box {Left=-1765, Top=-250, Right=-1765+(int)Math.Round(width*scale),
                        Bottom=-250+(int)Math.Round(height*scale)};
                    var bands=Glass.Bands(rect,r);
                    var region=Glass.RoundedRegion(rect.Right-rect.Left,rect.Bottom-rect.Top,r);
                    try {
                        foreach(var tile in bands) {
                            foreach(int x in new[]{tile.Left,tile.Right-1}) foreach(int y in new[]{tile.Top,tile.Bottom-1})
                                ok &= PtInRegion(region,x-rect.Left,y-rect.Top);
                        }
                        ok &= bands[0].Left==rect.Left && bands[0].Right==rect.Right &&
                            bands[1].Top==rect.Top && bands[2].Bottom==rect.Bottom &&
                            bands[1].Bottom==bands[0].Top && bands[0].Bottom==bands[2].Top;
                    } finally { if(region!=IntPtr.Zero) DeleteObject(region); }
                }
                Check(ok,"blur reaches all straight edges within the rounded region at "+(scale*100)+"%");
            }
            Check(Glass.Bands(new Native.Box{Right=12,Bottom=10},24)==null,"no blur layer for a collapsed window");
            foreach(int radius in new[]{19,24}) {
                int w=radius==19?366:462,h=radius==19?116:612;
                var drawing=new DrawingVisual();
                using (var dc=drawing.RenderOpen()) {
                    var rect=new Rect(0,0,w,h);
                    dc.DrawRoundedRectangle(Glass.SurfaceBrush(true,rect.Size,radius),null,rect,radius,radius);
                }
                var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                bmp.Render(drawing);
                var bytes=new byte[w*h*4]; bmp.CopyPixels(bytes,w*4,0);
                Func<int,int,int> alpha=(x,y)=>bytes[4*(y*w+x)+3];
                Check(alpha(0,0)==0 && alpha(w-1,h-1)==0 && alpha(w-1,0)==0 && alpha(0,h-1)==0 &&
                    alpha(2,h/2)<239 && alpha(w/2,2)<239 && alpha(w/2,h/2)<239 && alpha(2,h/2)>185 &&
                    alpha(radius/2,radius/2)>240,
                    "uniform translucency through the edge without a white rim, r="+radius);
            }
        }
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        static void FinishFrame() {
            var frame=new DispatcherFrame();
            var tick=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(115)};
            tick.Tick+=delegate {tick.Stop();frame.Continue=false;};
            tick.Start(); Dispatcher.PushFrame(frame);
        }
        static void CheckHost(Window w) {
            // Exercise only this test process's own offscreen, non-activating window.
            w.ShowActivated=false; w.ShowInTaskbar=false;
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.Left=-5500;w.Top=-5500;w.Show();w.UpdateLayout();
            FinishFrame();
            var handle=new WindowInteropHelper(w).Handle;
            var layer=GetWindow(handle,2);
            var panel=(Border)w.FindName("Surface");
            bool glass=panel.Background is DrawingBrush;
            if (glass) {
                Check(Native.Pid(layer)==Native.Self && IsWindowVisible(layer) &&
                    (Native.GetWindowLong(layer,-20)&0x080000a0)==0x080000a0,
                    "separate inert non-activating glass surface immediately below "+w.Title);
                for(int i=0;i<4;i++) {
                    if (i==1) {
                        w.Left+=41; w.Top+=21; w.Width+=12; w.UpdateLayout();
                        FinishFrame();
                    }
                    if(i==2 || i==3) {
                        if(w.FindName("SelectCustom")!=null) {
                            ((RadioButton)w.FindName(i==2?"SelectCustom":"SelectOpenAI")).IsChecked=true;
                        } else {
                            ((TextBox)w.FindName("Translation")).Text=i==2?new string('x',1600):"Done.";
                        }
                        w.UpdateLayout(); FinishFrame();
                    }
                    Native.Box a,b;
                    Native.GetWindowRect(handle,out a); Native.GetWindowRect(layer,out b);
                    int r=(int)Math.Ceiling(panel.CornerRadius.TopLeft*HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice.M11);
                    var bands=Glass.Bands(a,r);
                    IntPtr current=GetWindow(handle,2);
                    bool matches=true;
                    foreach(var box in bands) {
                        Native.GetWindowRect(current,out b);
                        matches &= Native.Pid(current)==Native.Self && IsWindowVisible(current) &&
                            b.Left==box.Left && b.Top==box.Top && b.Right==box.Right && b.Bottom==box.Bottom;
                        current=GetWindow(current,2);
                    }
                    Check(matches,new[]{"all blur bands reach the edges on show","blur follows move and resize","blur follows content growth","blur follows content shrink"}[i]);
                }
            } else {
                Check(panel.Background is LinearGradientBrush,"tinted fallback when system blur is off");
            }
            w.Hide(); if (glass) Check(!IsWindowVisible(layer),"hiding a surface removes the backing layer");
            w.Show();w.UpdateLayout();
            if (glass) Check(IsWindowVisible(layer),"reshowing a surface restores its edge-to-edge glass");
            w.Close(); if (glass) Check(!IsWindowVisible(layer),"closing a surface releases the glass layer");
        }
    }
}
