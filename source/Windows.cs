using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace QuickGloss
{
    internal static class Native
    {
        internal static readonly uint Self = (uint)Process.GetCurrentProcess().Id;
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr w, uint flag);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int v);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder buf, int size);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr w, IntPtr insert, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr w, int index);
        [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr w, int index, int val);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr w, out Box rect);
        [StructLayout(LayoutKind.Sequential)] internal struct Box { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct GuiInfo {
            public int cbSize, flags;
            public IntPtr active, focus, capture, menuOwner, moveSize, caret;
            public Box rect;
        }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint threadId, ref GuiInfo info);
        internal static IntPtr FocusOf(IntPtr window) {
            uint pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            var g = new GuiInfo { cbSize = Marshal.SizeOf(typeof(GuiInfo)) };
            return thread != 0 && GetGUIThreadInfo(thread, ref g) ? g.focus : IntPtr.Zero;
        }
        internal static uint Pid(IntPtr w) {
            uint id; GetWindowThreadProcessId(w, out id); return id;
        }
        internal static bool Down(int key) { return GetAsyncKeyState(key) < 0; }
        internal static string Class(IntPtr w) {
            var b = new StringBuilder(180); GetClassName(w, b, b.Capacity); return b.ToString();
        }
        internal static bool PasswordEdit(IntPtr w) {
            return w != IntPtr.Zero && Class(w).IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0
                && (GetWindowLong(w, -16) & 0x20) != 0;
        }
        internal static bool IsActive(IntPtr w) {
            return w != IntPtr.Zero && w == GetForegroundWindow() && Pid(w) != Self;
        }
    }

    internal sealed class Candidate
    {
        internal Point Start, End;
        internal Point? OverText;
        internal bool Browser, BrowserDrag, Adobe, Multiple;
        internal volatile bool PdfPage;
        internal uint? CopiedPdf;
        // A timed-out probe can finish on an accessibility worker during a retry.
        // This flag is only ever promoted after hit-testing actual text on the drag.
        internal volatile bool CrossedWebText;
        internal bool TextGesture { get { return IBeam || PdfPage || (BrowserDrag && CrossedWebText); } }
        internal bool Reverse { get { return End.X<Start.X; } }
        internal bool WideDrag { get { return !Keyboard && (Math.Abs(Start.X-End.X)>=24 || Math.Abs(Start.Y-End.Y)>=24); } }
        internal Point Interior {
            get {
                if (OverText.HasValue) return OverText.Value;
                int dx=Start.X-End.X;
                // The middle of a whole-line drag can be on text even when both
                // endpoints are many pixels outside it. Sample on the release line.
                return new Point(End.X+dx/2,Math.Abs(dx)<24?End.Y+(Start.Y-End.Y)/2:End.Y);
            }
        }
        internal static bool IsChromium(string windowClass, string focusClass) {
            // The focused child in an embedded WebView2 can itself be a widget.
            return windowClass.StartsWith("Chrome_WidgetWin",StringComparison.Ordinal) ||
                   focusClass.StartsWith("Chrome_WidgetWin",StringComparison.Ordinal) ||
                   focusClass.StartsWith("Chrome_RenderWidgetHost",StringComparison.Ordinal);
        }
        internal void CheckBrowser() {
            Browser=IsChromium(Native.Class(Window),Native.Class(Focus));
            if (!Browser || !WideDrag) return;
            IntPtr from=Native.WindowFromPoint(Start);
            IntPtr to=Native.WindowFromPoint(End);
            if (Native.GetAncestor(from,2)!=Window || Native.GetAncestor(to,2)!=Window) return;
            // Text can start and end just outside a paragraph. Constrain speculative
            // drags to the web renderer, never a title bar, browser tab or desktop.
            BrowserDrag=Native.Class(from).StartsWith("Chrome_RenderWidgetHost",StringComparison.Ordinal) &&
                Native.Class(to).StartsWith("Chrome_RenderWidgetHost",StringComparison.Ordinal);
        }
        internal IntPtr Window, Focus;
        internal bool Keyboard, IBeam;
        internal bool WordPane, LineClick;
        internal bool InWordPane() {
            if(Keyboard || Adobe || Browser || Native.Class(Window)!="OpusApp") return false;
            var here=Native.WindowFromPoint(End);
            return Native.GetAncestor(here,2)==Window && Native.Class(here)=="_WwG" &&
                (Start==End || Native.WindowFromPoint(Start)==here);
        }
        // Retain an accessibility provider, never text, while the icon is visible.
        internal Hit Probe;
        Rectangle? pdfBounds;
        bool copiedReverse;
        internal int InheritPdfGeometry(Candidate previous) {
            // Acrobat replaces the drag candidate with a clipboard generation.
            // Keep only position and direction for the same visible document.
            if(!PdfPage || !CopiedPdf.HasValue || Window==IntPtr.Zero || previous==null ||
                previous.Window!=Window || !previous.PdfPage || previous.Keyboard ||
                (Focus!=previous.Focus && Focus!=IntPtr.Zero && previous.Focus!=IntPtr.Zero)) return 1;
            pdfBounds=previous.SelectionBounds;
            copiedReverse=previous.CopiedPdf.HasValue?previous.copiedReverse:previous.Reverse;
            return copiedReverse?-1:1;
        }
        internal Rectangle? SelectionBounds {
            get {
                if(Probe!=null && Probe.Bounds.HasValue) return Probe.Bounds;
                if(PdfPage && pdfBounds.HasValue) return pdfBounds;
                if(Keyboard || CopiedPdf.HasValue || !WideDrag) return null;
                // Providers without accessible line geometry still have the
                // actual drag endpoints. Cover both lines, in either order.
                return Rectangle.FromLTRB(Math.Min(Start.X,End.X),Math.Min(Start.Y,End.Y)-12,
                    Math.Max(Start.X,End.X)+1,Math.Max(Start.Y,End.Y)+12);
            }
        }
        internal bool Confirmed { get { return Probe!=null && Probe.Kind==State.Found; } }
        internal bool Valid {
            get {
                if (!Native.IsActive(Window)) return false;
                IntPtr current = Native.FocusOf(Window);
                if (Native.PasswordEdit(current)) return false;
                if (CopiedPdf.HasValue && !Selection.IsCurrentCopy(CopiedPdf.Value)) return false;
                return Focus==IntPtr.Zero || current==Focus || (PdfPage && Acrobat.SameDocumentFocus(Window,current));
            }
        }
    }

    // No mouse events are suppressed. The hook only posts gestures; UI Automation,
    // network work and rendering are never done on the hook thread.
    internal sealed class Listener : IDisposable
    {
        delegate IntPtr MouseProc(int n, IntPtr msg, IntPtr data);
        delegate void WinProc(IntPtr hook, uint ev, IntPtr w, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll", SetLastError=true)] static extern IntPtr SetWindowsHookEx(int kind, MouseProc callback, IntPtr h, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int n,IntPtr m,IntPtr d);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint lo, uint hi, IntPtr module, WinProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorState ci);
        [StructLayout(LayoutKind.Sequential)] struct CursorState { public int Size, Flags; public IntPtr Handle; public Point Position; }
        readonly Dispatcher ui;
        readonly Action cancel, scroll, changed;
        readonly Action<Candidate> select;
        readonly MouseProc mouse;
        readonly WinProc evt;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        Dispatcher worker;
        IntPtr hook, selections, foreground, ibeam;
        Point start, lastStart;
        Point? overText;
        bool pressed, textCursor, multi;
        int lastTime, upTime, doubleTime;
        Size doubleSize, dragSize;
        volatile bool disposed;
        internal Listener(Action cancel, Action<Candidate> select, Action scroll=null, Action changed=null)
        {
            this.ui = Dispatcher.CurrentDispatcher; this.cancel = cancel; this.select = select; this.scroll=scroll; this.changed=changed??cancel;
            mouse = HandleMouse; evt = SystemEvent;
            var t = new Thread(Loop) { IsBackground = true, Name = "QuickGloss gestures" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            if (!ready.WaitOne(2500) || hook == IntPtr.Zero) {
                Dispose(); throw new InvalidOperationException("Mouse monitoring unavailable.");
            }
        }
        void Loop()
        {
            worker = Dispatcher.CurrentDispatcher;
            try {
                ibeam = Forms.Cursors.IBeam.Handle;
                doubleTime = Forms.SystemInformation.DoubleClickTime;
                doubleSize = Forms.SystemInformation.DoubleClickSize;
                dragSize = Forms.SystemInformation.DragSize;
                hook = SetWindowsHookEx(14, mouse, GetModuleHandle(null), 0);
                selections = SetWinEventHook(0x8014, 0x8014, IntPtr.Zero, evt, 0, 0, 2);
                foreground = SetWinEventHook(3, 3, IntPtr.Zero, evt, 0, 0, 2);
                ready.Set();
                if (hook != IntPtr.Zero && !disposed) Dispatcher.Run();
            } finally {
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                if (selections != IntPtr.Zero) UnhookWinEvent(selections);
                if (foreground != IntPtr.Zero) UnhookWinEvent(foreground);
                ready.Set();
            }
        }
        void Post(Action a) {
            if (!disposed) ui.BeginInvoke(new Action(delegate { if (!disposed) a(); }));
        }
        bool IBeam() {
            CursorState state = new CursorState { Size = Marshal.SizeOf(typeof(CursorState)) };
            return GetCursorInfo(ref state) && state.Handle == ibeam;
        }
        void SystemEvent(IntPtr ignored, uint ev, IntPtr w, int obj, int child, uint thread, uint time) {
            try {
                if (disposed || w == IntPtr.Zero) return;
                if (ev == 3) { Post(changed); return; }
                if (pressed || Native.Down(1) || unchecked((uint)(Environment.TickCount - upTime)) < 220) return;
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero || Native.Pid(fg) != Native.Pid(w) || Native.Pid(fg) == Native.Self) return;
                Point p = Forms.Cursor.Position;
                var c = new Candidate { Window = fg, Start = p, End = p, Keyboard = true };
                Post(() => select(c));
            } catch { }
        }
        IntPtr HandleMouse(int n, IntPtr msg, IntPtr data)
        {
            try {
                int m = (int)msg;
                if (n>=0 && !disposed && m==0x200 && pressed && IBeam()) {
                    // Only retain the latest I-beam position during a held left drag.
                    overText=new Point(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4));
                }
                if (n >= 0 && !disposed && (m == 0x201 || m == 0x202 || m == 0x204 || m == 0x207 || m == 0x20A || m == 0x20E))
                {
                    Point pt = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
                    IntPtr under=Native.WindowFromPoint(pt);
                    bool own = Native.Pid(under) == Native.Self;
                    if (m == 0x201) {
                        pressed = !own;
                        if (!own) {
                            Post(cancel);
                            int now = Environment.TickCount;
                            multi = unchecked((uint)(now - lastTime)) <= doubleTime &&
                                Math.Abs(pt.X-lastStart.X) <= doubleSize.Width && Math.Abs(pt.Y-lastStart.Y) <= doubleSize.Height;
                            start = lastStart = pt; lastTime = now; textCursor = IBeam(); overText=null;
                        }
                    } else if (m == 0x202) {
                        upTime = Environment.TickCount;
                        bool gesture=multi || Native.Down(0x10) ||
                            Math.Abs(pt.X-start.X)>=dragSize.Width || Math.Abs(pt.Y-start.Y)>=dragSize.Height;
                        // In Word's selection bar one click selects a line. A
                        // caret click elsewhere must not start a clipboard probe.
                        if (pressed && !own && (gesture || (!textCursor && !overText.HasValue && !IBeam() && Native.Class(under)=="_WwG"))) {
                            IntPtr fg = Native.GetForegroundWindow();
                            if (fg != IntPtr.Zero && Native.Pid(fg) != Native.Self) {
                                var c = new Candidate { Start=start, End=pt, Window=fg, LineClick=!gesture, Multiple=multi, IBeam=textCursor || IBeam() || overText.HasValue, OverText=overText };
                                Post(() => select(c));
                            }
                        }
                        pressed = false; overText=null;
                    } else if (m==0x20A || m==0x20E) {
                        if (!own && scroll!=null) Post(scroll);
                    } else if (!own) { Post(cancel); }
                }
            } catch { }
            return CallNextHookEx(IntPtr.Zero,n,msg,data);
        }
        public void Dispose() {
            if (disposed) return;
            disposed = true;
            if (worker != null) worker.BeginInvokeShutdown(DispatcherPriority.Send);
        }
    }
}
