using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickGloss {
    // Acrobat and Reader can draw selectable PDF text with a custom cursor and
    // expose either a document pane or several accessibility ranges for it.
    internal static class Acrobat {
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern int GetWindowText(IntPtr w, StringBuilder text, int max);
        static bool Equal(string a,string b) { return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
        internal static bool Host(string name) { return Equal(name,"Acrobat") || Equal(name,"AcroRd32"); }
        internal static bool FrameClass(string type) {
            return type.StartsWith("Acrobat",StringComparison.OrdinalIgnoreCase) ||
                   type.StartsWith("AcroRd",StringComparison.OrdinalIgnoreCase) ||
                   type.StartsWith("AVL_AV",StringComparison.OrdinalIgnoreCase);
        }
        internal static bool ReaderWindow(IntPtr root) {
            if (root==IntPtr.Zero) return false;
            try {
                using (var app=Process.GetProcessById((int)Native.Pid(root))) return Host(app.ProcessName);
            } catch { return false; }
        }
        internal static bool PageClass(string type) {
            return Equal(type,"AVL_AVView") || Equal(type,"AVPageView") || Equal(type,"AVScrolledPageView") ||
                   Equal(type,"AcroPDF") || Equal(type,"AcroPDFActiveX") || Equal(type,"AVDocumentView");
        }
        internal static bool PageLabel(string label) {
            return Equal(label,"AVPageView") || Equal(label,"AVScrolledPageView") ||
                Equal(label,"AVSplitationPageView") || Equal(label,"AVDocumentMainView");
        }
        internal static bool PageSurface(string type,string label,int width,int height) {
            if (!PageClass(type)) return false;
            if (PageLabel(label)) return true;
            // Generic AVL_AVView is also used for buttons. Restrict unnamed views
            // to document-sized panes, excluding named toolbars, tabs and sidebars.
            return (String.IsNullOrWhiteSpace(label) || !Equal(type,"AVL_AVView")) &&
                    width>=180 && height>=110;
        }
        internal static bool PageAt(IntPtr root,IntPtr hit) {
            if (hit==IntPtr.Zero || Native.GetAncestor(hit,2)!=root || Native.PasswordEdit(hit)) return false;
            for (int i=0;i<7 && hit!=IntPtr.Zero && hit!=root;i++,hit=Native.GetAncestor(hit,1)) {
                string type=Native.Class(hit);
                if (type.IndexOf("edit",StringComparison.OrdinalIgnoreCase)>=0 ||
                    type.IndexOf("scrollbar",StringComparison.OrdinalIgnoreCase)>=0) return false;
                Native.Box bounds;
                if (!PageClass(type) || !Native.GetWindowRect(hit,out bounds)) continue;
                var caption=new StringBuilder(80);
                GetWindowText(hit,caption,caption.Capacity);
                if (PageSurface(type,caption.ToString(),bounds.Right-bounds.Left,bounds.Bottom-bounds.Top)) return true;
                if (caption.Length>0) return false;
            }
            return false;
        }
        internal static bool PageGesture(Point from,Point to,bool multiple,bool textCursor) {
            // Ignore a vertical scrollbar/pan and a single click on blank content.
            return multiple || textCursor || Math.Abs(from.X-to.X)>=3;
        }
        internal static bool Check(Candidate c) {
            var root=c.Window;
            IntPtr end=Native.WindowFromPoint(c.End);
            bool atRoot=Native.GetAncestor(end,2)==root;
            if (c.Keyboard) return true;
            IntPtr start=Native.WindowFromPoint(c.Start);
            if (!FrameClass(Native.Class(root)) && !PageClass(Native.Class(start)) &&
                !PageClass(Native.Class(end)) && !PageClass(Native.Class(c.Focus))) return atRoot;
            if (!ReaderWindow(root)) return atRoot;
            if (Native.GetAncestor(start,2)!=root || Native.PasswordEdit(start)) return false;
            c.Adobe=true;
            if (PageGesture(c.Start,c.End,c.Multiple,c.IBeam)) {
                c.PdfPage=PageAt(root,start) || PageAt(root,end) ||
                    (c.WideDrag && PageAt(root,Native.WindowFromPoint(c.Interior)));
            }
            // Acrobat can place its own text toolbar over the release point.
            return atRoot || (c.PdfPage && Native.Pid(end)==Native.Pid(root));
        }
        internal static bool KeepFocus(IntPtr document,IntPtr badge,IntPtr current) {
            return document!=IntPtr.Zero && current!=IntPtr.Zero && (current==document || current==badge);
        }
        internal static bool SameDocumentFocus(IntPtr root,IntPtr current) {
            if (current==IntPtr.Zero || current==root) return true;
            return Native.GetAncestor(current,2)==root && PageClass(Native.Class(current));
        }
        internal static bool SameInstallation(string viewer,string other) {
            if (String.IsNullOrEmpty(viewer) || String.IsNullOrEmpty(other)) return false;
            if (!Host(Path.GetFileNameWithoutExtension(viewer))) return false;
            string directory=Path.GetDirectoryName(viewer);
            if (String.IsNullOrEmpty(directory)) return false;
            return Equal(viewer,other) || Equal(other,Path.Combine(directory,"AcroBroker.exe")) ||
                Equal(other,Path.Combine(directory,@"AcroCEF\AcroCEF.exe")) ||
                Equal(other,Path.Combine(directory,@"RdrCEF\RdrCEF.exe"));
        }
        // Some Acrobat installations put the clipboard on a separate broker.
        // Permit only the viewer itself or its known companion in the same install.
        internal static bool RelatedOwner(uint viewer,uint owner) {
            if (viewer==0 || owner==0 || owner==Native.Self) return false;
            try {
                using (var a=Process.GetProcessById((int)viewer))
                using (var b=Process.GetProcessById((int)owner))
                    return a.SessionId==b.SessionId && SameInstallation(a.MainModule.FileName,b.MainModule.FileName);
            } catch {return false;}
        }
    }
}
