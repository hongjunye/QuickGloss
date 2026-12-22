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
        // The white Q balloon and two ears form a single silhouette.
        using(var tile=Round(1,1,62,62,34))
        using(var orange=new LinearGradientBrush(new Point(0,0),new Point(64,64),Color.FromArgb(255,156,38),Color.FromArgb(234,69,6)))
        using(var balloon=new GraphicsPath())
        using(var face=new SolidBrush(Color.FromArgb(238,92,12)))
        using(var smile=new Pen(face,n<=24?3.9f:2.8f) {
            StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round
        })
        using(var mouth=new GraphicsPath())
        using(var buf=new MemoryStream()) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.ScaleTransform(n/64f,n/64f);
            g.FillPath(orange,tile);
            balloon.AddBezier(31,10,29,10,27,10.2f,25,10.6f);
            balloon.AddBezier(25,10.6f,21,8,16,5.4f,14,6.8f);
            balloon.AddBezier(14,6.8f,12,8.2f,12,14,12.5f,19);
            balloon.AddBezier(12.5f,19,10.2f,22,9,26,9,30);
            balloon.AddBezier(9,30,9,43,19,51,31,51);
            balloon.AddBezier(31,51,34,51,37,50.5f,39,49.5f);
            balloon.AddBezier(39,49.5f,43,52,49,54.5f,54,54);
            balloon.AddBezier(54,54,56,54,56,53,55,51.5f);
            balloon.AddLine(55,51.5f,49,43);
            balloon.AddBezier(49,43,52,40,54,35,54,30);
            balloon.AddBezier(54,30,54,26,52.8f,22,50.5f,19);
            balloon.AddBezier(50.5f,19,51,14,51,8.2f,49,6.8f);
            balloon.AddBezier(49,6.8f,47,5.4f,42,8,38,10.6f);
            balloon.AddBezier(38,10.6f,36,10.2f,33.5f,10,31,10);
            balloon.CloseFigure();
            g.FillPath(Brushes.White,balloon);

            float radius=n<=24?3.9f:3.1f;
            g.FillEllipse(face,20.5f-radius,29-radius,2*radius,2*radius);
            g.FillEllipse(face,42.5f-radius,29-radius,2*radius,2*radius);
            mouth.AddBezier(25.5f,34,25.5f,38.3f,31.5f,38.3f,31.5f,34);
            mouth.AddBezier(31.5f,34,31.5f,38.3f,37.5f,38.3f,37.5f,34);
            g.DrawPath(smile,mouth);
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
