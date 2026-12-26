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
        static void SelectionPlacementTests() {
            var area=new D.Rectangle(0,0,2560,1520);
            var size=new D.Size(732,350);
            var upper=new D.Point(104,552);
            var lower=new D.Point(909,651);
            var reverse=new Candidate {Start=lower,End=upper};
            D.Point? anchor; D.Rectangle? outline;
            var lines=new[]{Rect.Empty,new Rect(104.8,510.4,562.4,73),new Rect(105,607,803.75,65.8),
                            new Rect(10,10,0,5),new Rect(-1,0,1,double.PositiveInfinity),
                            new Rect(double.NaN,0,4,4),new Rect(1e8,1e8,32,32)};
            Check(Selection.RangeAnchor(reverse,lines,out anchor,out outline) &&
                outline==new D.Rectangle(104,510,805,163) && anchor==new D.Point(908,672),
                "round the union outwards and discard invalid, remote and trailing caret rectangles");
            reverse.Probe=new Hit(State.Found) { Bounds=outline };
            Check(UI.BesideText(upper,size,area,12,reverse.SelectionBounds)==new D.Point(92,148) &&
                  UI.BesideText(lower,size,area,12,outline)==new D.Point(897,685),
                "both directions keep a 200% popup clear of the whole multi-line selection");
            Check(UI.BesideText(new D.Point(450,530),size,area,12,new D.Rectangle(100,510,350,40))==new D.Point(438,562),
                "a single line opens below the text with the requested margin");
            var mark=new D.Size(68,68);
            var word=new D.Rectangle(104,392,139,56);
            var single=UI.BadgePosition(new D.Point(103,422),mark,area,12,0,word);
            var multi=UI.BadgePosition(upper,mark,area,12,0,outline);
            Check(single.X==24 && multi.X==24 && !new D.Rectangle(single,mark).IntersectsWith(word) &&
                !new D.Rectangle(multi,mark).IntersectsWith(outline.Value),
                "reverse word and multi-line drags keep the entire icon clear of the selection at 200 percent");
            Check(UI.BadgePosition(new D.Point(688,551),mark,area,12,0,new D.Rectangle(104,520,582,56))==new D.Point(700,471) &&
                UI.BadgePosition(upper,mark,area,12,0,null)==new D.Point(116,472),
                "preserve the familiar diagonal icon when it already fits or no outline is available");
            var crowded=new D.Rectangle(8,5,2529,80);
            var under=UI.BadgePosition(new D.Point(16,45),mark,area,12,-1,crowded);
            Check(under.Y>=crowded.Bottom+12 && area.Contains(new D.Rectangle(under,mark)),
                "at the top left, flipping across a wide selection must not cover the word");
            var tall=new D.Rectangle(800,15,380,1500);
            Check(UI.BesideText(upper,size,area,12,tall).X==56 &&
                  UI.BesideText(new D.Point(1180,200),size,area,12,tall).X==1192,
                "place the result beside a full-height column at the nearer end");
            Check(UI.BesideText(new D.Point(2556,1518),size,area,12,null)==new D.Point(1828,1156) &&
                  UI.BesideText(upper,size,area,12,new D.Rectangle(-600,0,600,350))==new D.Point(92,564),
                "preserve edge placement when no geometry touches the current monitor");
            var forward=new Candidate {Start=upper,End=lower};
            reverse.Probe=null;
            Check(reverse.SelectionBounds==forward.SelectionBounds && reverse.SelectionBounds.Value.Contains(lower) &&
                  reverse.SelectionBounds.Value.Contains(upper) && !new Candidate {Keyboard=true,End=lower}.SelectionBounds.HasValue &&
                  !new Candidate {CopiedPdf=2,End=lower}.SelectionBounds.HasValue &&
                  !new Candidate {Start=lower,End=lower}.SelectionBounds.HasValue,
                "drag endpoints provide a symmetric fallback only for real drags");
            foreach(int scale in new[]{100,125,150,175,200,225,250,300}) {
                var work=new D.Rectangle(-1950*scale/100,-300*scale/100,1920*scale/100,1040*scale/100);
                var popup=new D.Size(366*scale/100,212*scale/100);
                int gap=6*scale/100;
                bool good=true;
                foreach(int x in new[]{work.Left,work.Left+work.Width/2,work.Right-1}) {
                    foreach(int y in new[]{work.Top,work.Top+work.Height/2,work.Bottom-1}) {
                        var target=new D.Rectangle(x-95,y-80,190,160);
                        var pos=UI.BesideText(new D.Point(x,y),popup,work,gap,target);
                        var result=new D.Rectangle(pos,popup);
                        good &= work.Contains(result) && !target.IntersectsWith(result);
                    }
                }
                Check(good,"selection avoids covered text on a negative-coordinate monitor at "+scale+"%");
            }
            var margin=new Candidate {Start=new D.Point(500,815),End=new D.Point(473,762),WordPane=true};
            var row=new Rect(537,737,594,54);
            Check(Selection.Touches(margin,row) && !Selection.Touches(margin,new Rect(537,790,628,54)),
                "match the Word selection bar to the actual selected row, not its neighbour");
            margin.WordPane=false;
            Check(!Selection.Touches(margin,row),"the margin rule cannot admit a distant selection in other applications");
            margin.WordPane=true; margin.LineClick=true; margin.Start=margin.End;
            Check(Selection.RangeAnchor(margin,new[]{row},out anchor,out outline) && outline==new D.Rectangle(537,737,594,54) &&
                !Selection.RangeAnchor(margin,new Rect[0],out anchor) &&
                !Selection.Touches(margin,new Rect(810,737,82,54)) && !Selection.Touches(margin,new Rect(404,737,232,54)),
                "a single Word click needs a nearby visible line to its right");
            margin.Adobe=true;
            Check(!Selection.Touches(margin,row),"never use the selection bar rule in a PDF");
            var small=new D.Rectangle(0,0,800,450);
            var large=new D.Rectangle(40,0,760,420);
            var limited=UI.BesideText(new D.Point(790,60),size,small,12,large);
            Check(limited==new D.Point(0,100),
                "oversized selection keeps controls visible and reduces obstruction");
        }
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
            var pdf=new Candidate{Start=a,End=b,Adobe=true,PdfPage=true,Window=pdfHost,Focus=bubble};
            var copied=new Candidate{Window=pdfHost,Focus=bubble,Start=b,End=b,PdfPage=true,CopiedPdf=32};
            var repeated=new Candidate{Window=pdfHost,Focus=bubble,Start=b,End=b,PdfPage=true,CopiedPdf=33};
            Check(copied.InheritPdfGeometry(pdf)==-1 && copied.SelectionBounds==pdf.SelectionBounds &&
                repeated.InheritPdfGeometry(copied)==-1 && repeated.SelectionBounds==pdf.SelectionBounds &&
                copied.Probe==null && copied.Start==b && copied.CopiedPdf==32,
                "PDF manual copy retains only the prior drag geometry and side across notifications");
            var other=new Candidate{Window=new IntPtr(201),Focus=bubble,PdfPage=true,CopiedPdf=41};
            Check(other.InheritPdfGeometry(pdf)==1 && !other.SelectionBounds.HasValue,
                "copy in a different PDF window cannot inherit a drag");
            other.Window=pdfHost;other.Focus=new IntPtr(203);
            Check(other.InheritPdfGeometry(pdf)==1 && !other.SelectionBounds.HasValue &&
                !UI.PdfClearance(null,2.0).HasValue,"a different PDF pane or keyboard copy has no stale geometry");
            bool free=true;
            foreach(double factor in new[]{1,1.25,1.5,1.75,2,2.5,3}) {
                int half=(int)Math.Round(20*factor);
                var area=UI.PdfClearance(copied.SelectionBounds,factor);
                var work=new D.Rectangle(-500,-900,2300,1960);
                var size=new D.Size((int)(365*factor),(int)(160*factor));
                var where=UI.BesideText(b,size,work,(int)(6*factor),area);
                free &= !new D.Rectangle(where,size).IntersectsWith(new D.Rectangle(b.X,b.Y-half,a.X-b.X,2*half))
                    && area.Value.Contains(a) && area.Value.Contains(b);
            }
            Check(free,"PDF popup leaves the selection clear on scaled screens, even without accessible text bounds");
            bool wordClear=true;
            foreach(double scale in new[]{1,1.25,1.5,1.75,2,2.25,2.5,3}) {
                var work=new D.Rectangle(-2350,-877,2280,1960);
                foreach(int px in new[]{work.Left+5,work.Right-5,work.Left+230})
                foreach(int py in new[]{work.Top+6,work.Bottom-2,work.Top+533}) {
                    var point=new D.Point(px,py);
                    var box=UI.PdfWordArea(point,scale);
                    int half=(int)(21*scale);
                    var word=new D.Rectangle(px-104,py-half,214,2*half);
                    foreach(var dims in new[]{new D.Size((int)(20*scale),(int)(20*scale)),new D.Size((int)(365*scale),(int)(134*scale))}) {
                        var placement=UI.BesideText(point,dims,work,(int)(6*scale),box);
                        var shown=new D.Rectangle(placement,dims);
                        wordClear &= work.Contains(shown) && !shown.IntersectsWith(word);
                    }
                    wordClear &= box==UI.PdfResultArea(point,null,scale,false);
                }
            }
            Check(wordClear,"PDF double click and manual-copy icon and popup clear zoomed text at any screen edge");
            var retained=new D.Rectangle(215,751,812,43);
            Check(UI.PdfResultArea(new D.Point(215,763),retained,2,true).Bottom>909 &&
                UI.PdfResultArea(b,retained,2,false)==UI.PdfClearance(retained,2) &&
                UI.PdfResultArea(b,new D.Rectangle(215,751,812,125),2,true)==UI.PdfClearance(new D.Rectangle(215,751,812,125),2),
                "Reserve a second Acrobat line only for a short drag yielding a multiline copy");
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
        static void SavePanel(FrameworkElement el,string name) {
            string dir=Environment.GetEnvironmentVariable("QG_PANEL_RENDER");
            if(String.IsNullOrEmpty(dir)) return;
            System.IO.Directory.CreateDirectory(dir);
            foreach(int dpi in new[]{96,120,144,192}) {
                var bmp=new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth*dpi/96),
                    (int)Math.Ceiling(el.ActualHeight*dpi/96),dpi,dpi,PixelFormats.Pbgra32);
                bmp.Render(el);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                using(var dest=System.IO.File.Create(System.IO.Path.Combine(dir,name+"-"+dpi+".png"))) png.Save(dest);
            }
        }
        static void PanelChoices(Window w,string name) {
            QuietTests.Verify();
            w.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            w.ShowActivated=false;w.ShowInTaskbar=false;
            w.Show();w.UpdateLayout();FinishFrame();
            var root=(FrameworkElement)w.Content;
            SavePanel(root,name);
            int i=0;
            foreach(var box in System.Linq.Enumerable.ToArray(ChildrenOfType<ComboBox>(root))) {
                if(!box.IsVisible) continue;
                string key=name+(++i);
                box.IsDropDownOpen=true;FinishFrame();
                var popup=(System.Windows.Controls.Primitives.Popup)box.Template.FindName("PART_Popup",box);
                var menu=(FrameworkElement)popup.Child;
                var origin=box.PointToScreen(new Point());
                var end=box.PointToScreen(new Point(box.ActualWidth,box.ActualHeight));
                var start=menu.PointToScreen(new Point());
                var far=menu.PointToScreen(new Point(menu.ActualWidth,menu.ActualHeight));
                Console.WriteLine("Panel {0} field {1} {2} popup {3} {4}",key,origin,end,start,far);
                Check(popup.IsOpen && Math.Abs(origin.X-start.X)<=2 && Math.Abs(end.X-far.X)<=2 &&
                    Math.Min(Math.Abs(origin.Y-far.Y),Math.Abs(end.Y-start.Y))<=10,"menu aligns with field "+key);
                var arrow=(FrameworkElement)box.Template.FindName("Arrow",box);
                var middle=arrow.TranslatePoint(new Point(0,arrow.ActualHeight*.5),box);
                Check(Math.Abs(middle.Y-box.ActualHeight*.5)<1.2,"dropdown icon vertically centered "+key);
                SavePanel(menu,key);box.IsDropDownOpen=false;FinishFrame();
            }
            Check(i==(name=="advanced"?2:0),"all secondary dropdowns opened "+name);
        }
        static void SharedDictionaryCheck(Window owner) {
            string prior=Catalog.Data;
            Lexicon.Close();
            Catalog.Data=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dictionary-"+Guid.NewGuid().ToString("N"));
            try {
                using(var db=new Lite(System.IO.Path.Combine(Catalog.Data,"Terms.db"))) {
                    db.Query("CREATE TABLE terms(doc TEXT,word TEXT,gloss TEXT,PRIMARY KEY(doc,word))");
                    db.Query("INSERT INTO terms VALUES('','alpha','用户译名'),('1','alpha','旧译名'),('1','beta','较早译名'),('2','beta','最近译名'),('1','gamma','待删译名')");
                }
                var entries=Lexicon.Entries();
                Check(entries.Count==3 && entries[0][1]=="用户译名" && entries[1][1]=="最近译名","legacy terms merge with user priority then newest");
                Lexicon.Change(new[]{new[]{"gamma",""},new[]{"beta","改后译名"}});
                Lexicon.Change(new[]{new[]{"alpha","分享文件中的译名"}},false);
                Lexicon.Close();entries=Lexicon.Entries();
                Check(entries.Count==2 && entries[0][1]=="用户译名" && entries[1][1]=="改后译名","restart respects shared edits, import conflicts and deletion");
                var options=new Options();
                string key=options.CacheId;
                bool updated=Panels.Terms(owner,"river bank",w=>{
                    ((TextBox)w.FindName("TermGloss")).Text="河岸";
                    var root=(FrameworkElement)w.Content;
                    ArrangeWindow(w,575);
                    var save=System.Linq.Enumerable.First(ChildrenOfType<Button>(root),b=>Equals(b.Content,"保存词条"));
                    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ArrangeWindow(w,575);SavePanel(root,"dictionary");w.Close();
                });
                Check(updated && options.CacheId!=key,"reader edit refreshes cache version");
                foreach(var doc in new[]{"pdf-a","web-b",""}) {
                    options.Document=doc;
                    Check(Lexicon.Find(options,"river bank").Primary.StartsWith("河岸") &&
                        Language.Prepare(options,"Near the river bank.",TranslationMode.Auto).Terms["river bank"]=="河岸",
                        "one user dictionary for reader, selections and phrases "+doc);
                }
                Panels.Terms(owner,"river bank",w=>{
                    Check(((TextBox)w.FindName("TermGloss")).Text=="河岸","reader opens existing user translation");
                    w.Close();
                });
            } finally {Lexicon.Close();Catalog.Data=prior;}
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
