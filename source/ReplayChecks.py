"""Integrity and privacy tests for Replay537.py. No model or API required."""
import argparse
import json
from pathlib import Path
import tempfile

import Replay537 as replay
from Report import read, ensure, sha

def rejected(name, method, reason):
    try:
        method()
    except ValueError as why:
        if reason not in str(why):
            raise
        print("PASS",name)
    else:
        raise AssertionError("Accepted "+name)

def tests(name):
    original=replay.folder(name)
    sample=replay.plain(original/"input.txt")
    digest=replay.identity(sample)
    data=replay.inspect_run(original,digest)
    ensure(data["info"]["sha256"]==digest,"bad original")
    print("PASS recorded input, file digests, both engines, warm-ups and raw replies")
    rejected("different 537-word input",lambda:replay.inspect_run(original,replay.identity(sample+"!")),"same passage")
    rejected("invalid round folder",lambda:replay.folder("../round"),"Use 1 to 40")
    with tempfile.TemporaryDirectory() as temp:
        work=Path(temp)
        text=work/"input.txt"
        short=" ".join(sample.split()[:-1])
        for label,s,why in [
            ("536 words",short,"537 whitespace"),
            ("538 words",sample+" end","537 whitespace"),
            ("embedded NUL",sample+"\0","537 whitespace"),
            ("email address",short+" operator@example.invalid","private field"),
            ("oversized input","A"*120001,"small UTF-8"),
        ]:
            text.write_bytes(s.encode("utf-8"))
            rejected(label,lambda:replay.plain(text),why)
        text.write_bytes(("\ufeff"+sample.replace("\n","\r\n")+"\r\n").encode("utf-8"))
        ensure(replay.plain(text)==sample,"BOM/line endings")
        ensure("&lt;script&gt;" in replay.panel("<script>") and "</script>" not in replay.panel("</script>"),"escaped report")
        print("PASS BOM, CRLF, escaped results")
        for file in ("input.txt","run.json",*data["info"]["files"]):
            (work/file).write_bytes((original/file).read_bytes())
        for file in data["info"]["files"]:
            target=work/file
            raw=target.read_bytes()
            target.write_bytes(raw+b"\n")
            rejected("changed "+file,lambda:replay.inspect_run(work,digest),"recorded file")
            target.write_bytes(raw)
        output=work/"replay537.jsonl"
        meta=work/"run.json"
        def mutate(which,reason,change):
            rows=[json.loads(s) for s in read(original/output.name).split("\n") if s]
            change(rows)
            output.write_bytes(("\n".join(replay.dump(o) for o in rows)+"\n").encode("utf-8"))
            altered=json.loads(read(original/meta.name))
            altered["files"][output.name]=sha(output)
            meta.write_bytes(replay.dump(altered).encode("utf-8"))
            rejected(which,lambda:replay.inspect_run(work,digest),reason)
        mutate("missing record","Missing fixed",lambda r:r.pop())
        mutate("mixed input","Unexpected passage",lambda r:r[1].update(source=sample+"!"))
        mutate("zero raw responses","Unexpected passage",lambda r:r[1].update(model_outputs=[]))
        mutate("invalid timing","Unexpected passage",lambda r:r[1].update(first_ms=r[1]["ms"]+1))
        mutate("missing warm-up","Missing separate",lambda r:r[0].update(cold=False))
    replay.inspect_run(original,digest)
    print("PASS unchanged original")

if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--round",required=True)
    tests(cli.parse_args().round)
