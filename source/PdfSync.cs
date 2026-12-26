using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickGloss {
    internal sealed partial class DocumentReader {
        CheckBox sync;
        SmoothWheel pdfWheel;
        Canvas pages,textPages;
        bool Linked { get { return facsimile && sync.IsChecked==true; } }
        internal readonly Dictionary<int,PdfSheet> sheets=new Dictionary<int,PdfSheet>();
        readonly SemaphoreSlim renderSlots=new SemaphoreSlim(2);
        double[] tops,heights,ratios;
        bool queued;
        int jump=-1,jumpPasses;
        double requestedLeft=Double.NaN,requestedRight=Double.NaN;
        ScrollViewer leader;
        Func<double> resizeLeft,resizeRight;
        int visibleFirst=-1,visibleLast=-1,otherFirst=-1,otherLast=-1;

        bool PdfPending {
            get {
                PdfSheet sheet;
                return tops!=null && (!sheets.TryGetValue(index,out sheet) || sheet.Lines==null);
            }
        }
        void InitPdfSync() {
            sync=Find<CheckBox>("Sync");
            pages=Find<Canvas>("PdfPages"); textPages=Find<Canvas>("PdfText");
            pdfWheel=new SmoothWheel(original,()=>WheelPane(original),MoveFrame);
            original.ScrollChanged+=ScrollPdf;
            scroll.ScrollChanged+=ScrollPdf;
            original.PreviewMouseWheel+=delegate { if(Linked) wheel.Stop(); };
            scroll.PreviewMouseWheel+=delegate { if(Linked) pdfWheel.Stop(); };
            original.PreviewMouseDown+=delegate { if(Linked) wheel.Stop(); };
            scroll.PreviewMouseDown+=delegate { if(Linked) pdfWheel.Stop(); };
            sync.Checked+=delegate {
                if(!Linked) return;
                wheel.Stop(); pdfWheel.Stop();
                leader=original;
                SetOffset(scroll,original.VerticalOffset);
                TrackPage(original);
                QueuePdfLayout();
            };
            sync.Unchecked+=delegate { wheel.Stop(); pdfWheel.Stop(); };
        }
        void StartPdf() {
            ratios=new double[book.Count];
            textPages.Visibility=Visibility.Visible;
            SwitchPdfView(true);
        }
        void EndPdf() {
            if(tops==null) return;
            foreach(var s in sheets.Values) s.Release();
            sheets.Clear();
            tops=heights=ratios=null;
            jump=-1;
            facsimile=false;
            resizeLeft=resizeRight=null;
            requestedLeft=requestedRight=Double.NaN;
            original.Visibility=Visibility.Collapsed;
            scroll.Margin=new Thickness();
            textPages.Visibility=Visibility.Collapsed;
            pages.Height=textPages.Height=0;
            Grid.SetColumn(scroll,0); Grid.SetColumnSpan(scroll,2);
            visibleFirst=visibleLast=otherFirst=otherLast=-1;
        }
        void SwitchPdfView(bool show) {
            facsimile=show;
            Grid.SetRowSpan(divider,show?2:1);
            view.Content=show?"分段对照":"查看原版";
            original.Visibility=Visible(show);
            scroll.Margin=new Thickness(show?7:0,0,0,0);
            Grid.SetColumn(scroll,show?1:0); Grid.SetColumnSpan(scroll,show?1:2);
            foreach(var s in sheets.Values) s.ChangeView();
            heights=Enumerable.Repeat(show?740.0:550.0,book.Count).ToArray();
            tops=new double[book.Count+1];
            PrefixHeights();
            JumpPdf(index);
        }
        internal void JumpPdf(int number) {
            wheel.Stop(); pdfWheel.Stop();
            resizeLeft=resizeRight=null;
            jump=number; jumpPasses=0;
            leader=scroll;
            var sheet=EnsurePage(number);
            SelectSheet(sheet);
            page.Text=(number+1).ToString();
            QueuePdfLayout();
        }
        void SelectSheet(PdfSheet sheet) {
            bool changed=index!=sheet.Number;
            index=sheet.Number;
            if(changed && prefetchOn) Pretranslate();
            rows=sheet.Lines??new List<Passage>();
            Update();
            if(translation==null && loading==null && accessAddress==null) Note(Hint());
        }
        PdfSheet EnsurePage(int number) {
            PdfSheet s;
            if(sheets.TryGetValue(number,out s)) return s;
            s=new PdfSheet(this,number);
            sheets.Add(number,s);
            s.Load();
            return s;
        }
        internal ScrollViewer WheelPane(ScrollViewer local) { return Linked?scroll:local; }
        internal void MoveFrame(ScrollViewer from,double offset) {
            leader=from;
            from.ScrollToVerticalOffset(offset);
            if(Linked) SetOffset(from==original?scroll:original,offset);
        }
        void SetOffset(ScrollViewer pane,double value) {
            value=Math.Max(0,Math.Min(value,tops[book.Count]-pane.ViewportHeight));
            if(pane==original) requestedLeft=value; else requestedRight=value;
            pane.ScrollToVerticalOffset(value);
        }
        internal double PageTop(int number) { return tops[number]; }
        int At(double offset) {
            int i=Array.BinarySearch(tops,Math.Max(0,offset));
            return Math.Min(book.Count-1,i>=0?i:~i-1);
        }
        int PageAt(ScrollViewer pane) {
            if(pane.VerticalOffset>0 && pane.VerticalOffset>=pane.ScrollableHeight-.5) return book.Count-1;
            return At(pane.VerticalOffset+Math.Min(195,pane.ViewportHeight*.4));
        }
        void TrackPage(ScrollViewer pane) {
            int number=PageAt(pane);
            if(number!=index) SelectSheet(EnsurePage(number));
        }
        void ScrollPdf(object sender,ScrollChangedEventArgs e) {
            if(tops==null || e.OriginalSource!=sender) return;
            var pane=(ScrollViewer)sender;
            if(!facsimile && pane==original) return;
            if(e.ViewportWidthChange!=0 || e.ViewportHeightChange!=0 || e.ExtentHeightChange!=0)
                QueuePdfLayout();
            if(e.VerticalChange==0 || jump>=0) return;
            if(pane==original) PositionPaper();
            double requested=pane==original?requestedLeft:requestedRight;
            if(pane==original) requestedLeft=Double.NaN; else requestedRight=Double.NaN;
            // WPF raises ScrollChanged asynchronously. Do not send an offset
            // written by the other pane straight back into the scrolling gesture.
            if(Double.IsNaN(requested) || Math.Abs(requested-pane.VerticalOffset)>1) {
                leader=pane;
                if(Linked) SetOffset(pane==original?scroll:original,pane.VerticalOffset);
                TrackPage(pane);
            }
            if(visibleFirst!=At(scroll.VerticalOffset) || visibleLast!=At(scroll.VerticalOffset+scroll.ViewportHeight) ||
               (facsimile && (otherFirst!=At(original.VerticalOffset) || otherLast!=At(original.VerticalOffset+original.ViewportHeight))))
                QueuePdfLayout();
        }
        void QueuePdfLayout() {
            if(queued || tops==null) return;
            queued=true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                queued=false;
                if(tops!=null) LayoutPdf();
            }));
        }
        // A column resize changes the image, text wrapping and alignment gaps
        // in separate layout passes. Hold the same point until they all settle.
        void RememberPdfPosition() {
            if(tops==null || jump>=0 || resizeRight!=null) return;
            resizeRight=PdfPosition(scroll);
            resizeLeft=Linked?resizeRight:facsimile?PdfPosition(original):null;
            var saved=resizeRight;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                if(saved==resizeRight) resizeLeft=resizeRight=null;
            }));
        }
        Func<double> PdfPosition(ScrollViewer pane) {
            double y=pane.VerticalOffset;
            if(y<=0) return ()=>0;
            if(y>=pane.ScrollableHeight-.5) return ()=>Math.Max(0,tops[book.Count]-pane.ViewportHeight);
            int pageAtTop=At(y);
            if(y-tops[pageAtTop]<2) return ()=>tops[pageAtTop];
            double focus=Math.Min(195,pane.ViewportHeight*.4);
            int number=At(y+focus);
            double part=(y+focus-tops[number])/heights[number];
            return ()=>Math.Max(0,tops[number]+part*heights[number]-focus);
        }
        void PrefixHeights() {
            for(int i=0;i<heights.Length;i++) tops[i+1]=tops[i]+heights[i];
            pages.Height=textPages.Height=tops[book.Count];
        }
        // Both canvases use the same page boundaries. Keep only the viewport and
        // its neighbours alive, including both ranges when scrolling independently.
        void IncludeRange(HashSet<int> keep,double top,double viewport,out int first,out int last) {
            first=At(top); last=At(top+viewport);
            for(int i=Math.Max(0,first-1);i<=Math.Min(book.Count-1,last+1);i++) keep.Add(i);
        }
        void LayoutPdf() {
            if(scroll.ViewportWidth<=0 || scroll.ViewportHeight<=0 || (facsimile && original.ViewportWidth<=0)) return;
            // A hidden or detached visual can momentarily report the whole
            // document as its viewport. Do not create thousands of sheets.
            if(scroll.ViewportHeight>Math.Max(8192,Window.ActualHeight+100)) return;
            int target=jump;
            double right=target>=0?tops[target]:resizeRight!=null?resizeRight():Linked?leader.VerticalOffset:scroll.VerticalOffset;
            double left=target>=0 || Linked?right:resizeLeft!=null?resizeLeft():original.VerticalOffset;
            var keep=new HashSet<int>();
            IncludeRange(keep,right,scroll.ViewportHeight,out visibleFirst,out visibleLast);
            if(facsimile) IncludeRange(keep,left,original.ViewportHeight,out otherFirst,out otherLast);
            foreach(int number in sheets.Keys.Where(n=>!keep.Contains(n)).ToArray()) {
                sheets[number].Release();
                sheets.Remove(number);
            }
            foreach(int number in keep.OrderBy(n=>Math.Abs(n-index))) EnsurePage(number);
            int anchorRight=target>=0?target:At(right);
            int anchorLeft=target>=0?target:At(left);
            double beforeRight=tops[anchorRight],beforeLeft=tops[anchorLeft];
            bool changed=false;
            foreach(var sheet in sheets.Values) {
                double height=sheet.Measure();
                if(height!=heights[sheet.Number]) {
                    heights[sheet.Number]=height;
                    changed=true;
                }
            }
            if(changed) PrefixHeights();
            foreach(var sheet in sheets.Values) sheet.Place(tops[sheet.Number]);
            // If a preloaded page above the viewport changed size, retain the
            // visible page and its local offset, including ongoing wheel motion.
            // ScrollToVerticalOffset is deferred. Releasing the target before the
            // next measure evicts it if a newly loaded page above it grew taller.
            if(target>=0) {
                double at=tops[target];
                bool settled=Math.Abs(scroll.VerticalOffset-Math.Min(at,Math.Max(0,tops[book.Count]-scroll.ViewportHeight)))<1;
                if(facsimile) settled&=Math.Abs(original.VerticalOffset-Math.Min(at,Math.Max(0,tops[book.Count]-original.ViewportHeight)))<1;
                if((settled && !changed) || ++jumpPasses>=8) jump=-1;
                else {
                    SetOffset(scroll,at);
                    if(facsimile) SetOffset(original,at);
                }
            } else {
                RestoreOffset(scroll,right,resizeRight!=null?resizeRight()-right:tops[anchorRight]-beforeRight,Math.Abs(scroll.VerticalOffset-right)>1);
                if(facsimile) RestoreOffset(original,left,resizeLeft!=null?resizeLeft()-left:tops[anchorLeft]-beforeLeft,Math.Abs(original.VerticalOffset-left)>1);
            }
            PositionPaper();
            if(jump>=0) Window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(QueuePdfLayout));
            else if(changed) QueuePdfLayout();
        }
        void RestoreOffset(ScrollViewer pane,double position,double delta,bool force) {
            if(!force && delta==0) return;
            wheel.Shift(pane,delta); pdfWheel.Shift(pane,delta);
            SetOffset(pane,position+delta);
        }
        void PositionPaper() {
            if(!facsimile) return;
            foreach(var s in sheets.Values)
                s.Position(original.VerticalOffset-tops[s.Number],heights[s.Number],original.ViewportHeight);
        }
    }
}
