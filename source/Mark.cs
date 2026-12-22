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
        using(var tile=Round(1,1,62,62,38))
        using(var orange=new LinearGradientBrush(new Point(0,0),new Point(62,62),Color.FromArgb(255,155,44),Color.FromArgb(235,73,11)))
        using(var pen=new Pen(Color.White,4.2f))
        using(var buf=new MemoryStream()) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(n/64f,n/64f);
            g.FillPath(orange,tile);
            pen.LineJoin=LineJoin.Round; pen.StartCap=pen.EndCap=LineCap.Round;
            g.DrawLine(pen,23,11,25,15); g.DrawLine(pen,10,19,38,19);
            g.DrawBezier(pen,31,20,30,30,21,37,11,40);
            g.DrawBezier(pen,17,25,20,31,24,35,31,37);
            pen.Color=Color.FromArgb(255,246,221);
            g.DrawLines(pen,new Point[]{new Point(30,51),new Point(41,25),new Point(43,25),new Point(54,51)});
            g.DrawLine(pen,35,43,49,43);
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
            File.WriteAllBytes(args[1],all[8]);
        }
    }
}
