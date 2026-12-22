using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// The icon is drawn at each resolution. No font or artwork files are required.
class Mark {
    static GraphicsPath Round(float x,float y,float w,float h,float d) {
        var path=new GraphicsPath();
        path.AddArc(x,y,d,d,180,90); path.AddArc(x+w-d,y,d,d,270,90);
        path.AddArc(x+w-d,y+h-d,d,d,0,90); path.AddArc(x,y+h-d,d,d,90,90);
        path.CloseFigure(); return path;
    }
    static byte[] Render(int n) {
        using(var b=new Bitmap(n,n,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(b))
        // The white Q doubles as a speech balloon. Two facing pages leave
        // a narrow white gutter, even at notification-area sizes.
        using(var tile=Round(1,1,62,62,34))
        using(var orange=new LinearGradientBrush(new Point(0,0),new Point(64,64),Color.FromArgb(255,156,38),Color.FromArgb(234,69,6)))
        using(var ink=new LinearGradientBrush(new Point(14,14),new Point(49,49),Color.FromArgb(255,135,11),Color.FromArgb(233,67,6)))
        using(var balloon=new GraphicsPath())
        using(var page=new GraphicsPath())
        using(var buf=new MemoryStream()) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.ScaleTransform(n/64f,n/64f);
            g.FillPath(orange,tile);
            balloon.AddBezier(31,10,18,10,9,18,9,30);
            balloon.AddBezier(9,30,9,43,19,51,31,51);
            balloon.AddBezier(31,51,34,51,37,50.5f,39,49.5f);
            balloon.AddBezier(39,49.5f,43,52,49,54.5f,54,54);
            balloon.AddBezier(54,54,56,54,56,53,55,51.5f);
            balloon.AddLine(55,51.5f,49,43);
            balloon.AddBezier(49,43,52,40,54,35,54,30);
            balloon.AddBezier(54,30,54,18,44,10,31,10);
            balloon.CloseFigure();
            g.FillPath(Brushes.White,balloon);
            float gutter=n<=24?2:1.45f;
            float edge=31.5f-gutter;
            page.AddBezier(17,23,17,21,18,20,20,20.5f);
            page.AddBezier(20,20.5f,24,21,edge-2,22,edge,24.5f);
            page.AddLine(edge,24.5f,edge,41);
            page.AddBezier(edge,41,26,38,22,37.5f,19,37);
            page.AddBezier(19,37,17,37,17,36,17,34);
            page.CloseFigure();
            g.FillPath(ink,page);
            using(var mirror=new Matrix(-1,0,0,1,63,0)) page.Transform(mirror);
            g.FillPath(ink,page);
            b.Save(buf, ImageFormat.Png);
            return buf.ToArray();
        }
    }
    public static void Main(string[] args) {
        int[] sizes={16,20,24,32,40,48,64,96,128,256};
        using(var w=new BinaryWriter(File.Create(args[0]))) {
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            var all=new byte[sizes.Length][];
            for(int i=0;i<sizes.Length;i++) {
                int n=sizes[i]; all[i]=Render(n);
                w.Write((byte)n);w.Write((byte)n);w.Write((short)0);w.Write((short)1);
                w.Write((short)32);w.Write(all[i].Length);w.Write(offset);
                offset+=all[i].Length;
            }
            foreach(byte[] bytes in all) w.Write(bytes);
            File.WriteAllBytes(args[1],all[9]);
        }
    }
}
