"""Round-trip both model files through the Windows installer decoder.

Requires Windows x64, restored resources, and NumPy at build time only.
Results are written to a fresh folder in source/lib/140. No network calls.
"""
import argparse
import hashlib
import json
import lzma
import os
from pathlib import Path
import re
import struct
import subprocess
import tempfile
from Compact import matrices,weights,repo,setup,src

check=r"""using System;
using System.IO;
using System.Threading;
using QuickGloss.Distribution;

class Check {
    static byte[] meta,original,packed;
    static int start,table;
    static void Test(string name,bool invalid=false,bool cancel=false) {
        bool ok=false;
        using(var output=new MemoryStream(original.Length)) {
            try {
                Weights.Restore(meta,packed,start,output,original.Length,new CancellationToken(cancel));
                if(output.Length!=original.Length) throw new Exception("size");
                var b=output.GetBuffer();
                for(int i=0;i<b.Length;i++) if(original[i]!=b[i]) throw new Exception("byte "+i);
                ok=!invalid && !cancel;
            } catch(InvalidDataException) {ok=invalid;}
              catch(EndOfStreamException) {ok=invalid;}
              catch(OperationCanceledException) {ok=cancel;}
        }
        if(!ok) throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static void Main(string[] args) {
        original=File.ReadAllBytes(args[0]);
        meta=File.ReadAllBytes("meta.bin");
        packed=File.ReadAllBytes("stream.bin");
        start=BitConverter.ToInt32(packed,packed.Length-4);
        table=Int32.Parse(args[1]);
        bool grouped=meta[table]!=0;
        Test(grouped?"byte-exact grouped":"byte-exact ordinary");
        if(!grouped) return;
        Test("cancel grouped decode",false,true);
        var saved=meta;
        meta=(byte[])saved.Clone();
        meta[table]=4;
        Test("invalid table count",true);
        meta=(byte[])saved.Clone();
        meta[table+1]=1;meta[table+2]=1;
        Test("oversized table",true);
        meta=(byte[])saved.Clone();
        meta[table+1]=0;meta[table+2]=0;
        Test("empty table",true);
        int width=BitConverter.ToInt32(saved,24588);
        int height=BitConverter.ToInt32(saved,24584);
        int second=table+3+width*BitConverter.ToUInt16(saved,table+1)+height;
        int labels=second+2+width*BitConverter.ToUInt16(saved,second);
        meta=(byte[])saved.Clone();
        if(BitConverter.ToUInt16(saved,second)==256) {
            // All byte values are valid at 256. Remove exactly one row
            // from the table while retaining all indices and the suffix.
            meta=new byte[saved.Length-width];
            Buffer.BlockCopy(saved,0,meta,0,labels-width);
            Buffer.BlockCopy(saved,labels,meta,labels-width,saved.Length-labels);
            meta[second]=255;meta[second+1]=0;
            meta[labels-width]=255;
        } else meta[labels]=255;
        Test("invalid row index",true);
        meta=new byte[labels+height-1];
        Buffer.BlockCopy(saved,0,meta,0,meta.Length);
        Test("truncated row list",true);
        meta=saved;
        Array.Resize(ref packed,start+8);
        Test("truncated encoded symbols",true);
    }
}"""

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--round",required=True)
    args=parser.parse_args()
    if not re.fullmatch("[a-zA-Z0-9_-]+",args.round):parser.error("Invalid run identifier")
    target=src/"lib"/"140"/args.round
    target.mkdir()
    result=[]
    with tempfile.TemporaryDirectory(prefix="QG-Weights-") as scratch:
        path=Path(scratch)
        (path/"Check.cs").write_text(check,encoding="ascii")
        compiler=Path(os.environ["WINDIR"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        flags=dict(cwd=path,check=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=120)
        subprocess.run([str(compiler),"/nologo","/optimize+","/platform:x64","/out:Check.exe","Check.cs",str(setup/"Weights.cs")],**flags)
        for lang in ("en-zh","zh-en"):
            f=repo/"Resources"/"Mozilla"/(lang+"-model.bin")
            b=f.read_bytes()
            offset,h,w=matrices(b)[0]
            row=dict(language=lang,original=len(b),sha=hashlib.sha256(b).hexdigest(),checks=[])
            for grouped in (False,True):
                size,packed=weights(b,grouped)
                start=struct.unpack_from("<I",packed,len(packed)-4)[0]
                header=lzma.decompress(packed[:start],format=lzma.FORMAT_ALONE)
                table=48*256*2+4+12+offset
                if len(header)!=size or struct.unpack_from("<III",header,24580)!=(offset,h,w) or bool(header[table])!=grouped:
                    raise ValueError("unrecognized model header")
                (path/"stream.bin").write_bytes(packed)
                (path/"meta.bin").write_bytes(header)
                proc=subprocess.run([str(path/"Check.exe"),str(f),str(table)],stdout=subprocess.PIPE,text=True,**flags)
                checks=proc.stdout.splitlines()
                if len(checks)!=(8 if grouped else 1) or not all(s.startswith("PASS ") for s in checks):
                    raise RuntimeError("missing check")
                row["checks"].extend(checks)
                row["grouped" if grouped else "ordinary"]=len(packed)
            row["saved"]=row["ordinary"]-row["grouped"]
            if row["saved"]<1:raise RuntimeError("no size improvement")
            result.append(row)
            print(lang,len(row["checks"]),"checks,",row["saved"],"bytes saved",flush=True)
    (target/"model-storage.json").write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")
if __name__=="__main__":main()
