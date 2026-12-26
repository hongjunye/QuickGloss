using System;
using System.IO;
using System.Threading;

namespace QuickGloss.Distribution {
    // Lossless rANS coding of byte matrices in the two offline resources.
    // An offset per column and row/column scale classes improve entropy
    // estimates. Offsets use modular byte addition. The original bytes, even
    // outliers, always survive. This code is not part of the translation app.
    internal static class Weights {
        const int Classes=48, Bits=15, Full=1<<Bits, Min=1<<23;
        static void Require(bool ok) {if(!ok) throw new InvalidDataException();}
        static int Context(byte row,byte column) {
            int index=(row+(sbyte)column+1)>>1;
            return index<0?0:index>=Classes?Classes-1:index;
        }


        // Each selected row supplies a reversible offset for each column.
        // The decoder does no grouping or floating-point arithmetic.
        sealed class Offsets {
            byte[] bytes,rows;
            internal static Offsets[] Read(BinaryReader input,int height,int width,BinaryWriter archive=null) {
                int n=input.ReadByte();
                Require(n==0 || (n<=3 && height>=16000 && height<=100000 && width>=128 && width<=1024));
                if(archive!=null) archive.Write((byte)n);
                var tables=new Offsets[n];
                for(int j=0;j<n;j++) {
                    int count=input.ReadUInt16();
                    Require(count>0 && count<=256);
                    var t=tables[j]=new Offsets();
                    t.bytes=input.ReadBytes(count*width);
                    t.rows=input.ReadBytes(height);
                    Require(t.bytes.Length==count*width && t.rows.Length==height);
                    foreach(byte r in t.rows) Require(r<count);
                    if(archive!=null) {archive.Write((ushort)count);archive.Write(t.bytes);archive.Write(t.rows);}
                }
                return tables;
            }
            internal void Add(byte[] row,int i) {
                int at=rows[i]*row.Length;
                for(int j=0;j<row.Length;j++) row[j]=unchecked((byte)(row[j]+bytes[at+j]));
            }
#if QG_ENCODER
            internal void Subtract(byte[] plain,int start,int width) {
                foreach(byte index in rows) {
                    int at=index*width;
                    for(int j=0;j<width;j++,start++) plain[start]=unchecked((byte)(plain[start]-bytes[at+j]));
                }
            }
#endif
        }

        public static void Restore(byte[] meta,byte[] packed,int from,Stream output,int bytes,CancellationToken stop) {
            // The final four bytes give the length of the LZMA metadata.
            int end=packed.Length-4;
            Require(from>13 && from<=end-4);
            int[] freq=new int[Classes*256],cumul=new int[freq.Length];
            byte[] lookup=new byte[Classes*Full];
            using(var input=new BinaryReader(new MemoryStream(meta,false))) {
                for(int k=0;k<Classes;k++) {
                    int offset=0;
                    for(int s=0;s<256;s++) {
                        int f=input.ReadUInt16(),index=k*256+s;
                        cumul[index]=offset;freq[index]=f;
                        Require(offset+f<=Full);
                        for(int j=0;j<f;j++) lookup[k*Full+offset+j]=(byte)s;
                        offset+=f;
                    }
                    Require(offset==Full || offset==0);
                }
                int matrices=input.ReadInt32();
                Require(matrices>0 && matrices<=2000);
                uint state=BitConverter.ToUInt32(packed,from);
                from+=4;
                int position=0;
                for(int t=0;t<matrices;t++) {
                    int start=input.ReadInt32(),height=input.ReadInt32(),width=input.ReadInt32();
                    Require(start>=position && start<bytes && height>0 && width>0 && width<=65536 &&
                            height<=100000 && (long)width*height<=bytes-start);
                    Copy(input,output,start-position);
                    var offsets=Offsets.Read(input,height,width);
                    byte[] bias=input.ReadBytes(width),column=input.ReadBytes(width),row=new byte[width];
                    Require(column.Length==width);
                    for(int i=0;i<height;i++) {
                        if((i&127)==0) stop.ThrowIfCancellationRequested();
                        byte scale=input.ReadByte();
                        for(int j=0;j<width;j++) {
                            int k=Context(scale,column[j]),low=(int)(state&(Full-1));
                            byte symbol=lookup[k*Full+low];
                            int index=k*256+symbol;
                            Require(freq[index]!=0);
                            row[j]=unchecked((byte)(symbol+bias[j]));
                            state=(uint)((state>>Bits)*freq[index]+low-cumul[index]);
                            while(state<Min) {
                                Require(from<end);
                                state=(state<<8)|packed[from++];
                            }
                        }
                        foreach(var t0 in offsets) t0.Add(row,i);
                        output.Write(row,0,width);
                    }
                    position=start+height*width;
                }
                Copy(input,output,bytes-position);
                Require(state==Min && from==end && input.BaseStream.Position==meta.Length);
            }
        }

        static void Copy(BinaryReader input,Stream output,int size) {
            Require(size>=0 && size<=input.BaseStream.Length-input.BaseStream.Position);
            output.Write(input.ReadBytes(size),0,size);
        }

#if QG_ENCODER
        // Build-time only. Input is a fixed set of approved matrix bounds
        // followed by the original Mozilla resource. Unrecognized formats are
        // handled by the ordinary LZMA packer.
        static byte Band(double ratio,bool signed) {
            int q=(int)Math.Round(12*Math.Log(Math.Max(0.03125,ratio),2));
            return unchecked((byte)Math.Max(signed?-64:0,Math.Min(96,q)));
        }
        static void Describe(byte[] plain,int start,int height,int width,BinaryWriter metadata,byte[] classes,int[] histogram) {
            byte[] bias=new byte[width],col=new byte[width];
            long[] sums=new long[width],row=new long[height];
            for(int i=0,p=start;i<height;i++) for(int j=0;j<width;j++) sums[j]+=(sbyte)plain[p++];
            for(int j=0;j<width;j++) bias[j]=unchecked((byte)(int)Math.Round(sums[j]/(double)height));
            Array.Clear(sums,0,width);
            long total=0;
            for(int i=0,p=start;i<height;i++) for(int j=0;j<width;j++,p++) {
                plain[p]=unchecked((byte)(plain[p]-bias[j]));
                int m=Math.Abs((int)(sbyte)plain[p]);
                row[i]+=m;sums[j]+=m;total+=m;
            }
            for(int j=0;j<width;j++) col[j]=Band((double)sums[j]*width/Math.Max(1,total),true);
            metadata.Write(bias);metadata.Write(col);
            for(int i=0,p=start;i<height;i++) {
                byte scale=Band((double)row[i]/width,false);
                metadata.Write(scale);
                for(int j=0;j<width;j++,p++) {
                    int k=Context(scale,col[j]);
                    classes[p]=(byte)(k+1);
                    histogram[k*256+plain[p]]++;
                }
            }
        }
        static void Normalize(int[] counts,int[] starts,BinaryWriter output) {
            for(int k=0;k<counts.Length;k+=256) {
                long total=0,assigned=0;
                for(int i=k;i<k+256;i++) total+=counts[i];
                long left=Full;
                for(int i=k;i<k+256;i++) {
                    starts[i]=(int)assigned;
                    int seen=counts[i];
                    if(seen>0) {
                        counts[i]=(int)Math.Max(1,((long)seen*Full+total/2)/total);
                        left-=counts[i];assigned+=counts[i];
                    }
                }
                // Sparse tails may require reserving one unit even for a
                // singleton. Adjust only the most common symbol.
                if(assigned>0) {
                    int mode=k;
                    for(int i=k+1;i<k+256;i++) if(counts[i]>counts[mode]) mode=i;
                    counts[mode]+=(int)left;
                    Require(counts[mode]>0);
                    for(int i=mode+1;i<k+256;i++) starts[i]+=(int)left;
                }
                for(int i=k;i<k+256;i++) output.Write((ushort)counts[i]);
            }
        }
        static void Main(string[] args) {
            using(var input=new BinaryReader(File.OpenRead(args[0])))
            using(var groups=new BinaryReader(File.OpenRead(args[3])))
            using(var header=new BinaryWriter(File.Create(args[1]))) {
                int n=input.ReadInt32();
                Require(n>0 && n<=2000);
                int[] dims=new int[n*3];
                for(int i=0;i<dims.Length;i++) dims[i]=input.ReadInt32();
                var bytes=input.ReadBytes(100000000);
                Require(input.BaseStream.Position==input.BaseStream.Length);
                var classes=new byte[bytes.Length];
                var counts=new int[Classes*256];
                var starts=new int[counts.Length];
                header.BaseStream.Position=counts.Length*2;
                header.Write(n);
                int last=0;
                for(int i=0;i<dims.Length;i+=3) {
                    int offset=dims[i],height=dims[i+1],width=dims[i+2];
                    Require(offset>=last && height>0 && width>0 && offset+(long)height*width<=bytes.Length);
                    header.Write(offset);header.Write(height);header.Write(width);
                    header.Write(bytes,last,offset-last);
                    foreach(var t in Offsets.Read(groups,height,width,header)) t.Subtract(bytes,offset,width);
                    Describe(bytes,offset,height,width,header,classes,counts);
                    last=offset+height*width;
                }
                Require(groups.BaseStream.Position==groups.BaseStream.Length);
                header.Write(bytes,last,bytes.Length-last);
                header.BaseStream.Position=0;
                Normalize(counts,starts,header);
                byte[] packed=new byte[bytes.Length+1048576];
                int at=packed.Length;
                uint state=Min;
                for(int i=bytes.Length-1;i>=0;i--) {
                    if(classes[i]==0) continue;
                    int index=(classes[i]-1)*256+bytes[i];
                    uint f=(uint)counts[index];
                    uint limit=((Min>>Bits)<<8)*f;
                    while(state>=limit) {
                        packed[--at]=(byte)state;
                        state>>=8;
                    }
                    state=((state/f)<<Bits)+(state%f)+(uint)starts[index];
                }
                using(var dest=new BinaryWriter(File.Create(args[2]))) {
                    dest.Write(state);
                    dest.Write(packed,at,packed.Length-at);
                }
            }
            // Round-trip before accepting any encoded stream.
            byte[] result=File.ReadAllBytes(args[2]);
            byte[] test=new byte[result.Length+18];
            Buffer.BlockCopy(result,0,test,14,result.Length);
            using(var original=new BinaryReader(File.OpenRead(args[0])))
            using(var decoded=new MemoryStream()) {
                original.BaseStream.Seek(12L*original.ReadInt32(),SeekOrigin.Current);
                byte[] bytes=original.ReadBytes(100000000);
                Restore(File.ReadAllBytes(args[1]),test,14,decoded,bytes.Length,CancellationToken.None);
                Require(decoded.Length==bytes.Length);
                byte[] restored=decoded.GetBuffer();
                for(int i=0;i<bytes.Length;i++) Require(bytes[i]==restored[i]);
            }
        }
#endif
    }
}
