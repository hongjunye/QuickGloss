using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace QuickGloss
{
    internal enum State { Unsupported, Empty, Found, Protected, Oversize }
    internal sealed class Hit
    {
        internal State Kind;
        internal string Text;
        internal Point? Position;
        internal AutomationElement Provider;
        internal uint EmbeddedProcess;
        internal Hit(State kind) { Kind = kind; }
    }
    internal static class Selection
    {
        // Bound concurrency if an external accessibility provider becomes unresponsive.
        static readonly SemaphoreSlim slots = new SemaphoreSlim(3);
        internal static async Task<Hit> Look(Candidate c, bool read, int timeout)
        {
            if (!slots.Wait(0)) return new Hit(State.Unsupported);
            Task<Hit> work = Task.Run(delegate {
                try { return Inspect(c, read); }
                catch { return new Hit(State.Unsupported); }
                finally { slots.Release(); }
            });
            if (await Task.WhenAny(work, Task.Delay(timeout)) != work) return new Hit(State.Unsupported);
            return await work;
        }
        internal static bool Touches(Candidate c,System.Windows.Rect rect) {
            if (rect.IsEmpty || rect.Width<1 || rect.Height<1) return false;
            rect.Inflate(24,18);
            if (rect.Contains(c.Start.X,c.Start.Y) || rect.Contains(c.End.X,c.End.Y)) return true;
            if (c.OverText.HasValue && rect.Contains(c.OverText.Value.X,c.OverText.Value.Y)) return true;
            // Segment/slab intersection is direction independent. Both ends may be
            // in the empty gutters while the entire line lies between the endpoints.
            if (!c.WideDrag) return false;
            double enter=0, exit=1;
            return IntersectAxis(c.Start.X,c.End.X,rect.Left,rect.Right,ref enter,ref exit) &&
                   IntersectAxis(c.Start.Y,c.End.Y,rect.Top,rect.Bottom,ref enter,ref exit);
        }
        static bool IntersectAxis(double a,double b,double lo,double hi,ref double enter,ref double exit) {
            if (a==b) return a>=lo && a<=hi;
            double first=(lo-a)/(b-a), last=(hi-a)/(b-a);
            enter=Math.Max(enter,Math.Min(first,last)); exit=Math.Min(exit,Math.Max(first,last));
            return enter<=exit;
        }
        static Hit TryElement(AutomationElement el, Candidate c, bool read)
        {
            if (el == null || el.Current.ProcessId == Native.Self) return new Hit(State.Unsupported);
            if (el.Current.IsPassword) return new Hit(State.Protected);
            object pattern;
            if (!el.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return new Hit(State.Unsupported);
            var tp = (TextPattern)pattern;
            if (tp.SupportedTextSelection == SupportedTextSelection.None) return new Hit(State.Unsupported);
            var ranges = tp.GetSelection();
            if (ranges == null || ranges.Length == 0) return new Hit(State.Empty);
            if (ranges.Length > 1) {
                // Use the viewer's own Copy to serialize multi-column or multi-line
                // PDF ranges. Never silently take only the first range.
                return new Hit(SplitRange(c));
            }
            var range = ranges[0];
            if (range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) == 0)
                return new Hit(State.Empty);
            var hit = new Hit(State.Found) { Provider=el };
            try {
                // For a confirmed selection, the provider is still re-queried but geometry was
                // checked at mouse-up. Avoid a second layout round-trip for long browser pages.
                var rectangles = (read && c.Confirmed && Object.ReferenceEquals(el,c.Probe.Provider))
                    ? null : range.GetBoundingRectangles();
                if (rectangles != null && rectangles.Length > 0) {
                    var box = rectangles[rectangles.Length-1];
                    if (!box.IsEmpty && box.Width > 0 && box.Height > 0) {
                        hit.Position = new Point((int)box.Right, (int)box.Bottom);
                        if (!c.Keyboard) {
                            bool near = false;
                            foreach (var r in rectangles) {
                                if (r.IsEmpty || r.Width < 1 || r.Height < 1) continue;
                                if (Touches(c,r)) { near=true; break; }
                            }
                            if (!near) return new Hit(State.Empty);
                        }
                    }
                }
            } catch { }
            // Only a click on the icon reaches GetText.
            if (read) {
                string s = range.GetText(TextRules.Limit + 1);
                if (s != null && s.Length > TextRules.Limit) return new Hit(State.Oversize);
                if (String.IsNullOrWhiteSpace(s)) return new Hit(State.Empty);
                hit.Text = s;
            }
            return hit;
        }
        static bool TextAt(AutomationElement el,Point point) {
            if (el==null || el.Current.IsPassword) return false;
            var role=el.Current.ControlType;
            return (role==ControlType.Text || role==ControlType.Hyperlink) &&
                   el.Current.BoundingRectangle.Contains(point.X,point.Y);
        }
        internal static Hit Inspect(Candidate c, bool read)
        {
            if (!c.Valid) return new Hit(State.Protected);
            Hit result = new Hit(State.Unsupported);
            if (read && c.Confirmed && c.Probe.Provider!=null) {
                try {
                    var fast=TryElement(c.Probe.Provider,c,true);
                    if (fast.Kind==State.Found || fast.Kind==State.Protected || fast.Kind==State.Oversize)
                        return c.Valid?fast:new Hit(State.Protected);
                } catch { }
            }
            AutomationElement focus = null, at = null, inside = null;
            try {
                focus = AutomationElement.FocusedElement;
                if (focus != null && focus.Current.IsPassword) return new Hit(State.Protected);
            } catch { focus = null; }
            if (!c.Keyboard) {
                try {
                    if (Native.GetAncestor(Native.WindowFromPoint(c.End), 2) == c.Window)
                        at = AutomationElement.FromPoint(new System.Windows.Point(c.End.X, c.End.Y));
                    if (at != null && at.Current.IsPassword) return new Hit(State.Protected);
                    // Record only the process belonging to this hit-tested accessibility element.
                    if (at!=null && at.Current.ProcessId>0) result.EmbeddedProcess=(uint)at.Current.ProcessId;
                } catch { at = null; }
            }
            // Resolve the inner point once and retain only the role as evidence
            // for the optional copy fallback. A renderer drag alone may be all blank.
            if (c.WideDrag && !c.IBeam && c.BrowserDrag && !read) {
                var point=c.Interior;
                if (Native.GetAncestor(Native.WindowFromPoint(point),2)==c.Window) {
                    try {
                        inside=AutomationElement.FromPoint(new System.Windows.Point(point.X,point.Y));
                        if (inside!=null && inside.Current.IsPassword) return new Hit(State.Protected);
                        if (TextAt(inside,point) || TextAt(at,c.End)) c.CrossedWebText=true;
                    } catch { }
                }
            }
            for (int pass=0; pass<(c.Keyboard?1:4); pass++) {
                // A drag can end in a different paragraph, code block or inline link.
                AutomationElement current=pass==0?focus:at;
                if (pass==1 && c.WideDrag) {
                    Point point=c.Interior;
                    if (Native.GetAncestor(Native.WindowFromPoint(point),2)!=c.Window) continue;
                    try {
                        current=inside??AutomationElement.FromPoint(new System.Windows.Point(point.X,point.Y));
                        if (current!=null && current.Current.IsPassword) return new Hit(State.Protected);
                    } catch { continue; }
                }
                if (pass==2 && !c.WideDrag) continue;
                if (pass==3) {
                    if (c.Start==c.End || Native.GetAncestor(Native.WindowFromPoint(c.Start),2)!=c.Window) break;
                    try {
                        current=AutomationElement.FromPoint(new System.Windows.Point(c.Start.X,c.Start.Y));
                        if (!read && c.BrowserDrag && !c.IBeam && TextAt(current,c.Start)) c.CrossedWebText=true;
                    }
                    catch { break; }
                }
                if (pass!=0 && Object.ReferenceEquals(current,focus)) continue;
                for (int i=0; current != null && i<9; i++) {
                    try {
                        if (current.Current.ProcessId <= 0 || current.Current.ProcessId == Native.Self) break;
                        if (c.Adobe && !c.PdfPage && !current.Current.IsPassword &&
                            (current.Current.ControlType==ControlType.Document ||
                             (current.Current.ControlType==ControlType.Pane && Acrobat.PageLabel(current.Current.Name))) &&
                            Acrobat.PageGesture(c.Start,c.End,c.Multiple,c.IBeam) &&
                            current.Current.BoundingRectangle.Contains(c.Start.X,c.Start.Y))
                            c.PdfPage=true;
                        Hit hit = TryElement(current, c, read);
                        if (hit.Kind == State.Found || hit.Kind == State.Protected || hit.Kind == State.Oversize)
                            { hit.EmbeddedProcess=result.EmbeddedProcess; return c.Valid ? hit : new Hit(State.Protected); }
                        if (hit.Kind==State.Empty) result.Kind=State.Empty;
                        if (current.Current.NativeWindowHandle == c.Window.ToInt64()) break;
                        current = TreeWalker.RawViewWalker.GetParent(current);
                    } catch { break; }
                }
            }
            return result;
        }

        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] internal static extern bool AddClipboardFormatListener(IntPtr handle);
        [DllImport("user32.dll")] internal static extern bool RemoveClipboardFormatListener(IntPtr handle);
        internal static bool IsCurrentCopy(uint id) { return id!=0 && GetClipboardSequenceNumber()==id; }
        // WM_CLIPBOARDUPDATE only supplies a signal. A manual PDF copy can
        // offer a badge even if Acrobat exposes no selection to UI Automation.
        // Record only its generation here. Read text only on badge activation.
        internal static Candidate PdfCopyCandidate(IntPtr window) {
            if (!Native.IsActive(window) || !IsClipboardFormatAvailable(13)) return null;
            var focus=Native.FocusOf(window);
            var p=System.Windows.Forms.Cursor.Position;
            var at=Native.WindowFromPoint(p);
            if (Native.PasswordEdit(focus) || Native.PasswordEdit(at)) return null;
            if (!Acrobat.SameDocumentFocus(window,focus) && !Acrobat.PageAt(window,at) &&
                !Acrobat.PageAt(window,focus)) return null;
            uint sequence=GetClipboardSequenceNumber();
            uint root=Native.Pid(window), owner=Native.Pid(GetClipboardOwner());
            if (sequence==0 || (owner!=0 && !MatchesOwner(owner,root,Related(window,focus),Related(window,at)) &&
                 !Acrobat.RelatedOwner(root,owner))) return null;
            var c=new Candidate { Window=window, Focus=focus, Adobe=true, PdfPage=true,
                Start=p,End=p,CopiedPdf=sequence,Probe=new Hit(State.Unsupported) };
            return c.Valid ? c : null;
        }
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr w);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr mem);
        [StructLayout(LayoutKind.Sequential)] struct Input {
            public uint Type; public KeyUnion Body;
        }
        [StructLayout(LayoutKind.Explicit)] struct KeyUnion {
            [FieldOffset(0)] public Key Key;
            [FieldOffset(0)] public Mouse Padding;
        }
        [StructLayout(LayoutKind.Sequential)] struct Key {
            public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)] struct Mouse {
            public int X,Y; public uint Data, Flags, Time; public IntPtr Extra;
        }
        [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] items,int size);
        static Input Press(ushort vk, bool up) {
            return new Input { Type=1, Body=new KeyUnion { Key=new Key { Vk=vk, Flags=(uint)((up?2:0) | (vk==45?1:0)) } } };
        }
        internal static State SplitRange(Candidate c) {
            return (c.PdfPage || (c.Browser && c.WideDrag)) ? State.Unsupported:State.Protected;
        }
        internal static bool Eligible(Candidate c,State kind) {
            return kind==State.Unsupported || (kind==State.Empty && (c.Confirmed || c.Browser || c.PdfPage));
        }
        internal static bool MayFallback(Candidate c,State kind) {
            return Eligible(c,kind) && AllowCopy(c);
        }
        static bool AllowCopy(Candidate c)
        {
            if (!c.Valid || (!c.Confirmed && (c.Keyboard || !c.TextGesture))) return false;
            string type = Native.Class(c.Window).ToLowerInvariant();
            if (type.Contains("console") || type.Contains("terminal") || type.Contains("mintty")
                || type.Contains("putty") || type.Contains("shell_traywnd") || type == "progman" || type == "workerw") return false;
            return !Native.PasswordEdit(c.Focus) && (c.Keyboard || !Native.PasswordEdit(Native.WindowFromPoint(c.End)));
        }
        // Embedded web views can own the new copy from a different process than the host.
        // Only trust processes tied to the original foreground window or its actual controls.
        internal static bool MatchesOwner(uint owner,uint root,uint focus,uint at) {
            return owner!=0 && owner!=Native.Self && root!=0 && (owner==root || owner==focus || owner==at);
        }
        static uint Related(IntPtr root,IntPtr child) {
            return child!=IntPtr.Zero && Native.GetAncestor(child,2)==root ? Native.Pid(child) : 0;
        }
        sealed class Clip {
            internal string Text;
            internal bool Ownerless;
        }
        // Unattributed PDF text is tentative until a fresh copy confirms it.
        static Clip NewCopy(uint expected,uint pid,uint focus,uint at,uint embedded,bool adobe)
        {
            if (!IsCurrentCopy(expected) || !OpenClipboard(IntPtr.Zero)) return null;
            try {
                if (!IsCurrentCopy(expected)) return null;
                IntPtr handle=GetClipboardOwner();
                bool ownerless=adobe && handle==IntPtr.Zero;
                uint owner=Native.Pid(handle);
                if (!ownerless && !MatchesOwner(owner,pid,focus,at) && !MatchesOwner(owner,pid,0,embedded) &&
                    !(adobe && Acrobat.RelatedOwner(pid,owner))) return null;
                IntPtr mem = GetClipboardData(13);
                if (mem == IntPtr.Zero) return null;
                int count = (int)Math.Min((ulong)TextRules.Limit+1, GlobalSize(mem).ToUInt64()/2);
                IntPtr p = GlobalLock(mem);
                if (p == IntPtr.Zero) return null;
                try {
                    string data = Marshal.PtrToStringUni(p, count);
                    int n = data.IndexOf('\0');
                    return new Clip {Text=n<0?data:data.Substring(0,n), Ownerless=ownerless};
                } finally { GlobalUnlock(mem); }
            } finally { CloseClipboard(); }
        }
        internal static bool SamePdfCopy(uint first,uint next,string expected,string actual) {
            return first!=0 && next!=0 && first!=next && !String.IsNullOrWhiteSpace(expected) &&
                expected.Length<=TextRules.Limit && String.Equals(expected,actual,StringComparison.Ordinal);
        }
        internal static async Task<string> FromPdfCopy(Candidate c,CancellationToken stop) {
            if (!c.Adobe || !c.PdfPage || !c.CopiedPdf.HasValue || !c.Valid || !Acrobat.ReaderWindow(c.Window)) return null;
            uint expected=c.CopiedPdf.Value, pid=Native.Pid(c.Window), focus=Related(c.Window,c.Focus);
            uint at=Related(c.Window,Native.WindowFromPoint(c.End));
            for (int attempt=0;attempt<12;attempt++) {
                stop.ThrowIfCancellationRequested();
                if (!c.Valid) return null;
                var data=await Task.Run(()=>NewCopy(expected,pid,focus,at,0,true),stop);
                if (data!=null && !String.IsNullOrWhiteSpace(data.Text)) {
                    if (!c.Valid) return null;
                    if (!data.Ownerless) return data.Text;
                    // Stop tracking this generation only for the fresh confirmation copy.
                    c.CopiedPdf=null;
                    return await CopyCore(c,stop,data.Text,expected);
                }
                await Task.Delay(22,stop);
            }
            return null;
        }
        internal static int Polls(bool pdf,ushort key) {
            // Keep the fast path for all applications. Allow Acrobat more time
            // to render a delayed clipboard format without issuing another Copy.
            return pdf?(key==67?67:42):(key==67?14:22);
        }
        internal static Task<string> Copy(Candidate c, CancellationToken stop) {
            return CopyCore(c,stop,null,0);
        }
        static async Task<string> CopyCore(Candidate c,CancellationToken stop,string check,uint previous)
        {
            if (!AllowCopy(c)) return null;
            if (Native.Down(16) || Native.Down(17) || Native.Down(18) || Native.Down(91) || Native.Down(92)) return null;
            uint before = GetClipboardSequenceNumber(), pid = Native.Pid(c.Window);
            bool adobe=c.Adobe && c.PdfPage && Acrobat.ReaderWindow(c.Window);
            if (before==0 || (check!=null && (!adobe || previous!=before))) return null;
            uint focus=Related(c.Window,c.Focus);
            uint at=c.Keyboard?0:Related(c.Window,Native.WindowFromPoint(c.End));
            uint embedded=c.Probe==null || at==0?0:c.Probe.EmbeddedProcess;
            foreach(ushort key in new ushort[]{67,45}) {
                stop.ThrowIfCancellationRequested();
                if (pid==0 || !c.Valid || Native.Down(16) || Native.Down(17) || Native.Down(18) || Native.Down(91) || Native.Down(92)) return null;
                // Some desktop web views intercept Ctrl+C. Try Ctrl+Insert only if the
                // clipboard has not changed, never reuse the old clipboard.
                if (GetClipboardSequenceNumber()!=before || (check!=null && key!=67)) break;
                var keys=new[]{Press(17,false),Press(key,false),Press(key,true),Press(17,true)};
                if (SendInput(4,keys,Marshal.SizeOf(typeof(Input)))!=4) return null;
                for (int i=0;i<Polls(c.PdfPage,key);i++) {
                    await Task.Delay(i<6?8:20,stop);
                    if (!c.Valid) return null;
                    uint generation=GetClipboardSequenceNumber();
                    if (generation==before || generation==0) continue;
                    var data=await Task.Run(()=>NewCopy(generation,pid,focus,at,embedded,adobe),stop);
                    if (data==null || String.IsNullOrWhiteSpace(data.Text)) continue;
                    if (!c.Valid) return null;
                    if (!data.Ownerless && check==null) return data.Text;
                    // Acrobat can publish multiple formats in one copy. Wait for
                    // its last update, then require another copy of the same text.
                    await Task.Delay(48,stop);
                    if (!c.Valid) return null;
                    if (!IsCurrentCopy(generation)) continue;
                    if (check!=null)
                        return SamePdfCopy(previous,generation,check,data.Text)?data.Text:null;
                    if (data.Text.Length>TextRules.Limit) throw new Problem(TextRules.TooLong);
                    return await CopyCore(c,stop,data.Text,generation);
                }
            }
            return null;
        }
    }
}
