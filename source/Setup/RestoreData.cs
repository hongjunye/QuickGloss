using System;
using System.IO;
using System.Threading;

namespace QuickGloss.Distribution {
    // Inverse of PackFilters.py. These lossless transforms exist only in the
    // installer. They do not change the model, SQL schema or lookup code.
    internal static class RestoreData {
        static void Require(bool valid) {if(!valid) throw new InvalidDataException();}

        // Only the word graph is transformed. Validate the traineddata offsets,
        // the independent stream sizes and every ordinal before using them.
        internal static void WordGraph(byte[] data,Stream output,int bytes,CancellationToken stop) {
            Require(data.Length>=210 && data.Length<=32000000 && bytes<=16000000);
            int start=BitConverter.ToInt32(data,0),tags=4+start;
            Require(start>=206 && start<=bytes && tags<=data.Length && BitConverter.ToUInt32(data,4)==24 &&
                    BitConverter.ToInt64(data,8+19*8)==start-10 && BitConverter.ToUInt16(data,tags-10)==42);
            int alphabet=BitConverter.ToInt32(data,tags-8),n=BitConverter.ToInt32(data,tags-4);
            Require(alphabet>0 && alphabet<65536 && n>0 && n<=1000000 && start+8*n<=bytes &&
                    BitConverter.ToInt64(data,8+20*8)==start+8*n && tags+n<=data.Length);
            int bits=1;
            while((1<<bits)<=alphabet) bits++;
            int[] positions=new int[n];
            int count=1,past=0,ahead=0;
            for(int i=0;i<n;i++) {
                if((i&4095)==0) stop.ThrowIfCancellationRequested();
                int tag=data[tags+i];
                Require(tag<14);
                if(i+1<n && (tag&1)!=0) positions[count++]=i+1;
                if(tag>=10) ahead++;
                else if(tag>=6) past++;
            }
            int seen=tags+n,letters=seen+count,old=letters+n*(bits<=8?1:2);
            int next=old+2*past,tail=next+3*ahead;
            Require((data[seen-1]&1)!=0 && tail+bytes-start-8*n==data.Length);
            int[] shared=new int[Math.Min(count,65536)];
            int used=0;
            for(int i=0;i<count;i++) {
                if(data[seen+i]==0) continue;
                Require(i>0 && data[seen+i]==1 && used<shared.Length);
                shared[used++]=i;
            }
            output.Write(data,4,start);
            using(var writer=new BinaryWriter(output,System.Text.Encoding.UTF8,true)) {
                int here=0;
                for(int i=0;i<n;i++) {
                    if((i&4095)==0) stop.ThrowIfCancellationRequested();
                    int tag=data[tags+i],code=data[letters+i],node=0;
                    if(bits>8) code+=data[letters+n+i]<<8;
                    Require(code<alphabet);
                    int flags=(tag&1) | (tag<2?4:((tag-2)&2)<<1);
                    if(tag>=10) {
                        int gap=data[next]+(data[next+ahead]<<8)+(data[next+2*ahead]<<16);
                        Require(gap>1);
                        node=here+gap;
                        next++;
                    } else if(tag>=6) {
                        int index=data[old]+(data[old+past]<<8);
                        Require(index<used && shared[index]<=here);
                        node=shared[index];
                        old++;
                    } else if(tag>=2) node=here+1;
                    Require(node<count);
                    writer.Write((long)code | ((long)flags<<bits) | ((long)positions[node]<<(bits+3)));
                    here+=tag&1;
                }
            }
            output.Write(data,tail,data.Length-tail);
        }

        internal static void Vocabulary(byte[] data,byte[] previous,Stream file,int bytes,CancellationToken stop) {
            Require(data.Length>12 && bytes<=8000000);
            int prefix=BitConverter.ToInt32(data,0),count=BitConverter.ToInt32(data,4),shared=BitConverter.ToInt32(data,8);
            Require(prefix>=0 && prefix<=bytes && count>1000 && count<=200000 && shared>=0 &&
                    (shared==0 || previous!=null && shared<=previous.Length) && data.Length+shared-12+4*count==bytes);
            int lengths=12+prefix,scores=lengths+count,text=scores+4*count;
            Require(text<=data.Length);
            using(var writer=new BinaryWriter(file,System.Text.Encoding.UTF8,true)) {
                writer.Write(data,12,prefix);
                uint bits=0;
                for(int i=0;i<count;i++) {
                    if((i&1023)==0) stop.ThrowIfCancellationRequested();
                    int size=data[lengths+i];
                    Require(size<=120 && text+size<=data.Length);
                    writer.Write((byte)10);writer.Write((byte)(size+7));
                    writer.Write((byte)10);writer.Write((byte)size);
                    writer.Write(data,text,size);text+=size;
                    for(int j=0;j<4;j++) bits=unchecked(bits+((uint)data[scores+i+count*j]<<(8*j)));
                    writer.Write((byte)21);writer.Write(bits);
                }
                writer.Write(data,text,data.Length-text);
                if(shared>0) writer.Write(previous,previous.Length-shared,shared);
            }
        }

        internal static void Branches(byte[] data,Stream file,int bytes,CancellationToken stop) {
            Require(data.Length==bytes && bytes>1 && data[0]=='M' && data[1]=='Z');
            for(int i=0;i+5<=data.Length;i++) {
                if((i&0xffff)==0) stop.ThrowIfCancellationRequested();
                if(data[i]!=232 && data[i]!=233) continue;
                // A skipped operand reserves all four bytes on both sides.
                if(data[i+4]!=0 && data[i+4]!=255) {i+=4;continue;}
                int value=data[i+1]+(data[i+2]<<8)+(data[i+3]<<16);
                int n=(value-i-5)&0xffffff;
                data[i+1]=(byte)n;data[i+2]=(byte)(n>>8);data[i+3]=(byte)(n>>16);
                if(((n^value)&0x800000)!=0) data[i+4]^=255;
                i+=4;
            }
            file.Write(data,0,bytes);
        }

        internal static void Lexical(byte[] input,Stream output,int bytes,CancellationToken stop) {
            Require(input.Length>=120);
            long rows=BitConverter.ToInt64(input,32),count=BitConverter.ToInt64(input,40);
            int size=BitConverter.ToInt32(input,48);
            Require(rows>1 && rows<500000 && count>0 && count<25000000 && size>0 && size<=65536 &&
                bytes==48+8*rows+4*count && input.Length==120+size*2+rows-1+2*count);
            int[] next=new int[17],end=new int[17],values=new int[255];
            int start=120+size*2,low=start+(int)rows-1,high=low+(int)count;
            for(int k=0;k<next.Length;k++) {
                next[k]=k==0?0:end[k-1];
                int n=BitConverter.ToInt32(input,52+4*k);
                Require(n>=0 && n<=count-next[k]);
                end[k]=next[k]+n;
            }
            Require(end[end.Length-1]==count);
            using(var writer=new BinaryWriter(output,System.Text.Encoding.UTF8,true)) {
                writer.Write(input,0,48);
                long sum=0;
                writer.Write(sum);
                for(int i=start;i<low;i++) {
                    sum+=input[i];Require(sum<=count);
                    writer.Write(sum);
                }
                Require(sum==count);
                for(int i=start;i<low;i++) {
                    if(i%512==0) stop.ThrowIfCancellationRequested();
                    int from=0,band=0,n=input[i];
                    for(int j=0;j<n;j++) {
                        while(from>=(1<<band)) band++;
                        Require(band<next.Length && next[band]<end[band]);
                        int slot=next[band]++;
                        int rank=from+input[low+slot]+256*input[high+slot];
                        Require(rank<size);
                        values[j]=BitConverter.ToUInt16(input,120+2*rank);
                        from=rank+1;
                    }
                    Array.Sort(values,0,n);
                    for(int j=0;j<n;j++) writer.Write(values[j]);
                }
                for(int j=0;j<end.Length;j++) Require(next[j]==end[j]);
            }
        }

        // Six UTF-8 fields. Fold only ASCII case, always preserve the original
        // spelling and SQLite serial types. Do not execute SQL during extraction.
        sealed class Columns {
            const int Streams=21;
            readonly byte[] data;
            readonly int[] pos=new int[Streams],end=new int[Streams];
            readonly byte[] page=new byte[4096];
            readonly int[] widths=new int[6],cells=new int[4096];
            readonly int[] fields=new int[6];
            readonly byte[] lastWord=new byte[1002];
            int lastLength;
            readonly int[] gloss,phonetic;

            internal Columns(byte[] content) {
                data=content;
                int start=4*Streams;
                Require(data.Length>=start);
                for(int i=0;i<Streams;i++) {
                    int size=BitConverter.ToInt32(data,i*4);
                    Require(size>=0 && size<=data.Length-start);
                    pos[i]=start;
                    start+=size;end[i]=start;
                }
                Require(start==data.Length && end[2]-pos[2]==2*(end[15]-pos[15]));
                for(int i=18;i<Streams;i++) Require(end[i]-pos[i]==end[18]-pos[18]);
                Require(end[18]==pos[18] || end[18]-pos[18]==end[15]-pos[15]);
                gloss=Alphabet(11);
                phonetic=Alphabet(12);
            }
            int[] Alphabet(int stream) {
                int count=Take(stream)+256*Take(stream);
                Require(count<=224+32*256);
                int[] symbols=new int[count];
                for(int i=0;i<count;i++) {
                    int n=Take(stream);
                    Require(n>=1 && n<=4 && pos[stream]+n<=end[stream]);
                    symbols[i]=pos[stream];
                    pos[stream]+=n;
                }
                return symbols;
            }
            void Copy(int stream,int offset,int size) {
                Require(size>=0 && pos[stream]+size<=end[stream] && offset+size<=page.Length);
                Buffer.BlockCopy(data,pos[stream],page,offset,size);
                pos[stream]+=size;
            }
            int Take(int stream) {
                Require(pos[stream]<end[stream]);
                return data[pos[stream]++];
            }
            int ReadLength(int stream) {
                int n=Take(stream);
                if(n<128)return n;
                int next=Take(stream);
                Require(n!=128 && next<128);
                return (n-128)*128+next;
            }
            void Text(int stream,int[] symbols,int position,int size) {
                if(symbols.Length==0) {Copy(stream,position,size);return;}
                int until=position+size;
                Require(until<=page.Length);
                while(position<until) {
                    int i=Take(stream);
                    if(i>=224) i=224+(i-224)*256+Take(stream);
                    Require(i<symbols.Length);
                    int start=symbols[i];
                    int n=data[start-1];
                    Require(position+n<=until);
                    for(int k=0;k<n;k++) page[position++]=data[start+k];
                }
            }
            void Word(int offset,int shared) {
                int size=widths[0];
                Require(shared<=lastLength && size<=lastWord.Length);
                Buffer.BlockCopy(lastWord,0,page,offset,shared);
                Copy(9,offset+shared,size-shared);
                // Lemmas and the next headword refer to the lower-case bytes.
                Buffer.BlockCopy(page,offset,lastWord,0,size);
                lastLength=size;
                int mode=Take(16);
                if(mode==0)return;
                Require(mode<=3 && size>0);
                int mask=0;
                for(int i=0;i<size;i++) {
                    if(mode==3 && (i&7)==0) mask=Take(16);
                    if(mode==2 && i>0)break;
                    if(mode==3 && (mask&(1<<(i&7)))==0)continue;
                    byte b=lastWord[i];
                    bool letter=b>='a' && b<='z';
                    Require(mode==1 || letter);
                    if(letter) page[offset+i]=(byte)(b-32);
                }
            }
            static int Size(int n) {return n>=128?2:1;}
            static void Add(byte[] buffer,ref int offset,int n) {
                if(n>=128) buffer[offset++]=(byte)(128+(n>>7));
                buffer[offset++]=(byte)(n&127);
            }
            // Only small dictionaries have a second index. Restore the
            // zeroed, byte-matched cells on preceding pages in memory.
            void Reverse(byte[] buffered,int current,int word) {
                int dest=Take(18)+(Take(19)<<8)+(Take(20)<<16);
                if(dest==0)return;
                int name=widths[0]+widths[1],body=widths[2];
                int h=1+Size(fields[2])+Size(fields[0])+Size(fields[1]);
                int size=h+name+body,total=size+Size(size);
                Require(size<=1002 && dest>=4096 && dest+total<=current &&
                    (dest%4096)+total<=4096 && buffered[dest&~4095]==10);
                for(int i=0;i<total;i++) Require(buffered[dest+i]==0);
                Add(buffered,ref dest,size);Add(buffered,ref dest,h);
                Add(buffered,ref dest,fields[2]);
                Add(buffered,ref dest,fields[0]);
                Add(buffered,ref dest,fields[1]);
                Buffer.BlockCopy(page,word+name,buffered,dest,body);
                Buffer.BlockCopy(page,word,buffered,dest+body,name);
            }
            void RestorePage(byte[] buffered,int current) {
                Copy(1,0,8);
                int n=page[3]*256+page[4],prefix=8+2*n;
                Require(page[0]==10 && n>0 && n<=410);
                Array.Clear(cells,0,cells.Length);
                int prior=4096;
                for(int i=0;i<n;i++) {
                    int h=1,size=0,shared=Take(15),stem=0;
                    for(int j=0;j<6;j++) {
                        int serial=ReadLength(j+3);
                        if(j==0) serial=13+2*(shared+serial);
                        if(j==4) {
                            if(serial>0) {
                                stem=widths[0]-ReadLength(17);
                                Require(stem>=0 && stem+serial>1);
                                serial=13+2*(stem+serial-1);
                            } else serial=13;
                        }
                        Require(serial>=13 && serial%2==1);
                        fields[j]=serial;h+=Size(serial);
                        widths[j]=(serial-13)/2;
                        size+=widths[j];
                    }
                    size+=h;
                    int delta=unchecked((short)(Take(2)+256*Take(2)));
                    int o=prior+delta-size-Size(size);
                    Require(size<=1002 && o>=prefix && o+size+Size(size)<=4096 && cells[o]==0);
                    prior=o;
                    page[8+2*i]=(byte)(o>>8);
                    page[9+2*i]=(byte)(o&255);
                    cells[o]=size+Size(size);
                    Add(page,ref o,size);Add(page,ref o,h);
                    for(int j=0;j<6;j++) Add(page,ref o,fields[j]);
                    int word=o;
                    Word(o,shared);
                    o+=widths[0];
                    for(int j=1;j<6;j++) {
                        if(j==2) Text(11,gloss,o,widths[j]);
                        else if(j==3) Text(12,phonetic,o,widths[j]);
                        else if(j==4) {
                            if(stem>0) Buffer.BlockCopy(lastWord,0,page,o,stem);
                            Copy(13,o+stem,widths[4]-stem);
                        } else Copy(j+9,o,widths[j]);
                        o+=widths[j];
                    }
                    if(buffered!=null) Reverse(buffered,current,word);
                }
                // Restore all free bytes, including previous cell fragments.
                // No SQL is executed and no database is regenerated.
                int restored=0;
                for(int i=prefix;i<4096;) {
                    if(cells[i]>0) {i+=cells[i];restored++;continue;}
                    int start=i++;
                    while(i<4096 && cells[i]==0) i++;
                    Copy(1,start,i-start);
                }
                Require(restored==n);
            }
            internal void Run(Stream output,int bytes,CancellationToken stop) {
                Require(bytes%4096==0 && bytes/4096==end[0]-pos[0]);
                bool reverse=end[18]>pos[18];
                Require(!reverse || bytes<=8388608);
                byte[] buffered=reverse?new byte[bytes]:null;
                for(int i=0;i<bytes;i+=4096) {
                    stop.ThrowIfCancellationRequested();
                    int tag=Take(0);
                    if(tag==0) Copy(1,0,4096);
                    else {Require(tag==1);RestorePage(buffered,i);}
                    if(reverse) Buffer.BlockCopy(page,0,buffered,i,4096);
                    else output.Write(page,0,4096);
                }
                for(int i=0;i<Streams;i++) Require(pos[i]==end[i]);
                if(reverse) output.Write(buffered,0,bytes);
            }
        }
        internal static void Database(byte[] data,Stream output,int bytes,CancellationToken stop) {
            new Columns(data).Run(output,bytes,stop);
        }
    }
}
