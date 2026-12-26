"""Check Python prefilters against the actual Windows setup decoders.

Run after restoring Resources. No app profile, network or administrator access.
"""
import os
import random
import struct
import subprocess
import tempfile
from pathlib import Path
from PackFilters import branches, index_delta

src=Path(__file__).resolve().parent
base=src.parent/"Resources"
decoder="""using System;
using System.IO;
using System.Threading;
using QuickGloss.Distribution;
class Test {
    static void Main() {
        using(var input=new BinaryReader(File.OpenRead("test.bin"))) {
            while(input.BaseStream.Position<input.BaseStream.Length) {
                byte kind=input.ReadByte();
                byte[] original=input.ReadBytes(input.ReadInt32());
                byte[] encoded=input.ReadBytes(input.ReadInt32());
                using(var output=new MemoryStream()) {
                    bool failed=false;
                    try {
                        if(kind==1) RestoreData.Branches(encoded,output,original.Length,CancellationToken.None);
                        else RestoreData.Lexical(encoded,output,original.Length,CancellationToken.None);
                    } catch(InvalidDataException) { failed=true; }
                    if(kind==3) {
                        if(!failed) throw new InvalidDataException("corruption accepted");
                        continue;
                    }
                    if(failed || original.Length!=output.Length) throw new InvalidDataException("length");
                    byte[] b=output.GetBuffer();
                    for(int i=0;i<original.Length;i++)
                        if(original[i]!=b[i]) throw new InvalidDataException("offset "+i);
                }
            }
        }
    }
}"""

def shortlist(rows):
    at=[0]
    data=bytearray()
    for row in rows:
        data.extend(struct.pack("<"+"I"*len(row),*row))
        at.append(at[-1]+len(row))
    return bytes(32)+struct.pack("<QQ",len(at),at[-1])+struct.pack("<"+"Q"*len(at),*at)+data

def test():
    rng=random.Random(140)
    compiler=Path(os.environ["WINDIR"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with tempfile.TemporaryDirectory(prefix="qg-filter-") as tmp:
        folder=Path(tmp)
        flags=dict(cwd=folder,check=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=90)
        (folder/"Test.cs").write_text(decoder,encoding="ascii")
        subprocess.run([str(compiler),"/nologo","/optimize+","/platform:x64","/out:Test.exe","Test.cs",str(src/"Setup/RestoreData.cs")],**flags)
        names=[]
        with (folder/"test.bin").open("wb") as f:
            def emit(label,source,encoded,kind):
                if not encoded:raise ValueError(label)
                f.write(struct.pack("<BI",kind,len(source)))
                f.write(source)
                f.write(struct.pack("<I",len(encoded)))
                f.write(encoded)
                names.append(label)
            for p in sorted((base/"Mozilla").glob("*.dll"))+sorted((base/"Ocr").glob("*.dll")):
                b=p.read_bytes()
                emit(p.name,b,branches(b),1)
            for p in sorted((base/"Mozilla").glob("*-lexicalShortlist")):
                b=p.read_bytes()
                emit(p.name,b,index_delta(b),2)
            if len(names)!=5:raise RuntimeError("Restore the native resources before testing.")
            for n in range(11):
                b=b"MZ"+b"\xe8\xe9"*n+b"\xff\0"*(n%4)+b"\xe9"*(n%5)
                emit("partial instruction "+str(n),b,branches(b),1)
            b=bytearray(b"MZ")
            for offset in range(1,5):
                for end in (0,1,127,128,254,255):
                    for value in range(256):
                        b.extend(b"\xe8"+bytes([value])*(offset-1)+bytes([233,value,end,255-value,end])+rng.randbytes(17))
            b+=rng.randbytes(262144)
            emit("overlapping operands and arbitrary bytes",b,branches(b),1)
            rows=[[],[0,256,65535],list(range(255)),[],[65535]]
            rows.extend(sorted(rng.sample(range(65536),rng.randrange(1,75))) for _ in range(2800))
            b=shortlist(rows)
            data=index_delta(b)
            emit("empty, maximum, sparse and generated lexical rows",b,data,2)
            emit("reject missing byte",b,data[:-1],3)
            emit("reject invalid symbol count",b,data[:48]+bytes(4)+data[52:],3)
            emit("reject invalid stream size",b,data[:52]+b"\xff"*4+data[56:],3)
            for bad in ([[1,1]],[[3,2]],[[65536]],[range(256)]):
                if index_delta(shortlist(bad)) is not None:raise ValueError("unsafe transform")
        subprocess.run([str(folder/"Test.exe")],**flags)
        for name in names:print("PASS",name)
        print("PASS unsupported input falls back to plain compression")

if __name__=="__main__":test()
