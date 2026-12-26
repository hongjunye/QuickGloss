"""Check folded SQLite columns against the Windows installer, without SQL rebuilds."""

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import sqlite3
import struct
import subprocess
import tempfile
from zipfile import ZipFile
from Compact import compressed, repo, setup, src
from PackFilters import columns

check = r"""using System;
using System.IO;
using System.Threading;
using QuickGloss.Distribution;

class Check {
    static byte[] db,packed;
    static void Run(string name,byte[] data,bool invalid=false,bool cancel=false) {
        bool ok=false;
        using(var result=new MemoryStream(db.Length)) {
            try {
                RestoreData.Database(data,result,db.Length,new CancellationToken(cancel));
                if(result.Length!=db.Length) throw new Exception("size");
                byte[] actual=result.GetBuffer();
                for(int i=0;i<db.Length;i++) if(actual[i]!=db[i])throw new Exception("mismatch at "+i);
                ok=!invalid && !cancel;
            } catch(InvalidDataException) {ok=invalid;}
              catch(OperationCanceledException) {ok=cancel;}
        }
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static int Count(int stream) {return BitConverter.ToInt32(packed,stream*4);}
    static int Start(int stream) {
        int at=84;
        for(int i=0;i<stream;i++)at+=Count(i);
        return at;
    }
    static void Bad(string name,int stream,byte mark) {
        int pos=Start(stream);
        byte saved=packed[pos];
        packed[pos]=mark;
        Run(name,packed,true);
        packed[pos]=saved;
    }
    static void Main() {
        db=File.ReadAllBytes("dictionary.db");
        packed=File.ReadAllBytes("encoded.bin");
        Run("all bytes identical",packed);
        Run("cancel",packed,false,true);
        Run("missing header",new byte[83],true);
        var copy=packed;
        Array.Resize(ref copy,copy.Length-1);
        Run("truncated stream",copy,true);
        Bad("invalid page flag",0,2);
        if(Count(15)>0) {
            Bad("first prefix cannot refer to an earlier headword",15,1);
            Bad("invalid ASCII case",16,254);
            Bad("oversized suffix",3,255);
            var saved=packed[Start(11)+1];
            packed[Start(11)+1]=255;
            Run("unknown alphabet length",packed,true);
            packed[Start(11)+1]=saved;
        }
        if(Count(17)>0)Bad("invalid stem",17,255);
        if(Count(18)>0) {
            Bad("destination past last page",20,255);
            copy=packed;
            int index=Start(18),n=Count(18);
            for(int j=0;j<3;j++)copy[index+j*n]=(byte)(j==1?16:0);
            Run("cannot patch a page header",copy,true);
        }
    }
}"""


def synthetic(path):
    # Include pages with overflow, very long adjacent prefixes, case masks,
    # non-ASCII bytes and long lemmas entirely unrelated to the headword.
    db = sqlite3.connect(path)
    try:
        db.execute("PRAGMA page_size=4096")
        db.execute(
            "CREATE TABLE d(w TEXT, s TEXT, g TEXT, p TEXT, l TEXT, t TEXT, PRIMARY KEY(w,s,g)) WITHOUT ROWID"
        )
        for j, token in enumerate(
            ["A", "SNAP", "tEsT", "Ångström", "CAFÉ", "preRNA", "a" * 273, "UPPER" + "b" * 150, ""] * 25
        ):
            head = token + str(j)
            db.execute(
                "INSERT INTO d VALUES(?,?,?,?,?,?)",
                (
                    head,
                    "test",
                    "示例" * (1200 if j % 29 == 0 else 3),
                    "ɑː",
                    head.lower() if j % 2 else "z" * 160,
                    "ß",
                ),
            )
        db.commit()
    finally:
        db.close()
    return path.read_bytes()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--round", required=True)
    args = p.parse_args()
    if not re.fullmatch(r"[a-zA-Z0-9_-]+", args.round):
        p.error("Invalid test name")
    target = src / "lib" / "140" / args.round
    target.mkdir()
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    rows = []
    with tempfile.TemporaryDirectory(prefix="QG-Columns-") as temp:
        work = Path(temp)
        (work / "Check.cs").write_text(check, encoding="ascii")
        params = dict(cwd=work, check=True, creationflags=subprocess.CREATE_NO_WINDOW, timeout=120)
        subprocess.run(
            [
                str(compiler),
                "/nologo",
                "/optimize+",
                "/platform:x64",
                "/out:Check.exe",
                "Check.cs",
                str(setup / "RestoreData.cs"),
            ],
            **params,
        )
        for archive in [None, *sorted((repo / "Resources" / "Packs").glob("QuickGloss-*.zip"))]:
            if archive:
                with ZipFile(archive) as db:
                    (name,) = db.namelist()
                    source = db.read(name)
            else:
                name = "synthetic"
                source = synthetic(work / "edge.db")
            before = columns(source, fold=False)
            filtered = columns(source)
            lengths = struct.unpack_from("<21I", filtered)
            n = lengths[18]
            planes = [
                memoryview(filtered)[len(filtered) - (3 - i) * n : len(filtered) - (2 - i) * n]
                for i in range(3)
            ]
            counted = sum(bool(x or y or z) for x, y, z in zip(*planes))
            if not lengths[15]:
                raise ValueError("No folded records")
            (work / "dictionary.db").write_bytes(source)
            (work / "encoded.bin").write_bytes(filtered)
            command = subprocess.run([str(work / "Check.exe")], stdout=subprocess.PIPE, text=True, **params)
            checks = command.stdout.splitlines()
            if len(checks) != 9 + bool(lengths[17]) + 2 * bool(lengths[18]) or any(
                not x.startswith("PASS ") for x in checks
            ):
                raise ValueError("Missing decoder checks")
            data = dict(
                name=name,
                original=len(source),
                sha=sha256(source).hexdigest(),
                encoded=sha256(filtered).hexdigest(),
                primary=lengths[15],
                reverse=counted,
                checks=checks,
            )
            if archive:
                plain = len(compressed(source))
                old = min(plain, len(compressed(before, columnar=True))) if len(source) > 1_000_000 else plain
                new = min(plain, len(compressed(filtered, columnar=True)))
                data.update(before=old, after=new, saved=old - new)
            rows.append(data)
            print(
                name, len(checks), "checks", counted, "reverse rows", data.get("saved", 0), "saved", flush=True
            )
    if len(rows) != 8 or sum(r.get("saved", 0) for r in rows) <= 0:
        raise ValueError("Missing dictionary or no savings")
    (target / "dictionary-storage.json").write_text(json.dumps(rows, indent=2) + "\n", encoding="utf8")


if __name__ == "__main__":
    main()
