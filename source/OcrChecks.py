"""Verify the standalone installer's lossless Tesseract word graph transform."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import tempfile

from Compact import compressed, pack
from OcrAssets import FILES
from PackFilters import word_graph

src=Path(__file__).resolve().parent
cache=src/"lib"/"140"

program="""using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using QuickGloss.Distribution;
class Checks {
    static void Main() {
        using(var input=new BinaryReader(File.OpenRead("pairs.bin"))) {
            while(input.BaseStream.Position<input.BaseStream.Length) {
                int mode=input.ReadByte();
                byte[] plain=input.ReadBytes(input.ReadInt32()),data=input.ReadBytes(input.ReadInt32());
                using(var stream=new MemoryStream(plain.Length)) {
                    var clock=Stopwatch.StartNew();
                    try {
                        RestoreData.WordGraph(data,stream,plain.Length,new CancellationToken(mode==2));
                    } catch(InvalidDataException) {
                        if(mode!=1) throw;
                        Console.WriteLine("rejected"); continue;
                    } catch(OperationCanceledException) {
                        if(mode!=2) throw;
                        Console.WriteLine("canceled"); continue;
                    }
                    clock.Stop();
                    if(mode!=0 || stream.Length!=plain.Length) throw new InvalidDataException();
                    var result=stream.GetBuffer();
                    for(int i=0;i<plain.Length;i++)
                        if(plain[i]!=result[i]) throw new InvalidDataException("offset "+i);
                    Console.WriteLine(clock.ElapsedMilliseconds);
                }
            }
        }
    }
}"""


def example(alphabet,count=600):
    # Every node has a mix of children including shared suffixes, terminal
    # symbols, future links and gaps that cross byte boundaries.
    words=bytearray()
    for i in range(count):
        links=(0, i+1 if i+1<count else 1, count-1, max(1,i-1))
        for k,target in enumerate(links):
            char=(i*17+k*3)%alphabet
            flags=int(k==3) | (4 if k==0 or i%2 else 0)
            value=char | ((flags+((4*target)<<3))<<alphabet.bit_length())
            words+=struct.pack("<Q",value)
    offsets=[-1]*24
    offsets[19]=196
    offsets[20]=206+len(words)
    return (struct.pack("<I24qHII",24,*offsets,42,alphabet,len(words)//8)+words+b"tail")


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--round",required=True)
    name=parser.parse_args().round
    if not re.fullmatch("[a-z0-9-]{1,60}",name):
        raise ValueError("invalid run name")
    target=cache/name
    target.mkdir(parents=True)
    compiler=Path(os.environ["WINDIR"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    records=[]
    jobs=[]
    with tempfile.TemporaryDirectory(prefix="ocr-",dir=target) as tmp:
        folder=Path(tmp)
        opts=dict(check=True,cwd=folder,timeout=90,creationflags=subprocess.CREATE_NO_WINDOW)
        (folder/"Checks.cs").write_text(program,encoding="ascii")
        subprocess.run([str(compiler),"/nologo","/optimize+","/platform:x64","/out:Checks.exe",
                        "Checks.cs",str(src/"Setup"/"RestoreData.cs")],**opts)
        with (folder/"pairs.bin").open("wb") as f:
            def pair(label,data,reduced,mode=0):
                jobs.append((label,mode))
                f.write(struct.pack("<BI",mode,len(data)))
                f.write(data)
                f.write(struct.pack("<I",len(reduced)))
                f.write(reduced)
            for item in ("chi_sim.traineddata","eng.traineddata"):
                data=(src.parent/"Resources"/"Ocr"/item).read_bytes()
                sha=hashlib.sha256(data).hexdigest()
                if sha!=FILES[item][1]:
                    raise ValueError("unverified OCR source")
                reduced=word_graph(data)
                transform,n,stream=pack(item,data)
                before=len(compressed(data))
                if transform!="word_graph" or n!=len(reduced) or stream!=compressed(reduced,columnar=True) or len(stream)>=before:
                    raise ValueError("unexpected compression")
                records.append(dict(name=item,original=len(data),sha=sha,before=before,after=len(stream),saved=before-len(stream)))
                pair(item,data,reduced)
                pair(item+" cancellation",data,reduced,2)
            for n in (7,128,255,256,4096,65535):
                data=example(n)
                pair(f"alphabet {n}",data,word_graph(data))
            data=example(127)
            small=word_graph(data)
            edges=2400
            seen=210+edges
            letters=seen+600
            old=letters+edges
            ahead=old+2*sum(6<=v<10 for v in small[210:seen])
            changes=[("bad prefix",0,b"\xff"*4),("bad table version",4,b"\0"),("offset",8+19*8,b"\0"),
                     ("word type",200,b"\0"),("alphabet",202,bytes(4)),("count",206,b"\xff"*4),
                     ("bad final marker",seen-1,b"\0"),("invalid mode",210,b"\xff"),("invalid map",seen+1,b"\x02"),
                     ("letter",letters,b"\xff"),("past",old,b"\xff"),("past reference",210,b"\x06"),
                     ("ahead",ahead,bytes(len(small)-ahead))]
            for label,offset,value in changes:
                pair("reject "+label,data,small[:offset]+value+small[offset+len(value):],1)
            for n in (5,210,seen,letters,old,ahead,len(small)-1):
                pair("reject cut "+str(n),data,small[:n],1)
            pair("reject extra byte",data,small+b"x",1)
            for bad in (data[:100],data[:206],data[:206]+b"\xff"*8+data[214:],
                        data[:200]+bytes(4)+data[204:],data[:206]+bytes(8)+data[214:]):
                if word_graph(bad) is not None:
                    raise ValueError("unsupported graph must use ordinary packing")
        result=subprocess.run([str(folder/"Checks.exe")],stdout=subprocess.PIPE,text=True,**opts)
    checks=[]
    for (label,mode),raw in zip(jobs,result.stdout.splitlines(),strict=True):
        if (mode==0 and not raw.isdigit()) or (mode==1 and raw!="rejected") or (mode==2 and raw!="canceled"):
            raise ValueError("failed "+label)
        if label.endswith(".traineddata"):
            next(r for r in records if r["name"]==label)["restore_ms"]=int(raw)
        checks.append("PASS "+label)
    checks.append("PASS unsupported graph uses ordinary packing")
    print(len(checks),"checks,",sum(r["saved"] for r in records),"bytes saved")
    report=dict(tests=checks,files=records,decoder=hashlib.sha256((src/"Setup"/"RestoreData.cs").read_bytes()).hexdigest())
    (target/"ocr-storage.json").write_text(json.dumps(report,indent=2)+"\n",encoding="ascii")


if __name__=="__main__":
    main()
