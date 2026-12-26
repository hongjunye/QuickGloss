"""Read consented selection trials. Strict grammar excludes window titles and user text."""
from datetime import datetime
from pathlib import Path
import hashlib
import json
import re

root=Path(__file__).resolve().parent
event=re.compile(r"(?P<timestamp>\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7}Z) (?P<id>\d{1,4}) "
                 r"(?P<host>chrome|msedge|firefox|WINWORD|AcroRd32|Acrobat) (?P<name>.+)",re.I)
gesture=re.compile(r"gesture (left|right) lines=(True|False)(?: action=(single|multi|drag))?")
icon=re.compile(r"badge (Unsupported|Empty|Found|Protected|Oversize) keyboard=(True|False) browser=(True|False) pdf=(True|False)(?: copied=(True))?")
activate=re.compile(r"activate(?: overlap=(unknown|yes|no))?")
result=re.compile(r"result (word|sentence|second|both|unmatched) completed=(True|False) chars=(\d{1,7}) "
                  r"term=(True|False) number=(True|False)(?: overlap=(unknown|yes|no))?")
lengths={"word":8,"sentence":26,"second":37,"both":64}
stages={"probe","earlier","current","pdf-off","pdf-once","pdf-ready","margin-before","margin-first",
        "margin-final","browser-before","browser-final","word-repeat","word-extend","pdf-initial","pdf-clear","word-last"}

def check(test,text):
    if not test:raise ValueError("Desktop trial: "+text)

def digest(f):
    return hashlib.sha256(f.read_bytes()).hexdigest()

def parse(lines):
    rows=[]
    for line in lines:
        m=event.fullmatch(line)
        check(m,"not a recognised event")
        host,num,what=m["host"],int(m["id"]),m["name"]
        when=datetime.fromisoformat(m["timestamp"])
        if g:=gesture.fullmatch(what):
            check(not rows or num>rows[-1]["gesture"],"gesture order")
            start=when
            row=dict(host=host,gesture=num,left=g[1]=="left",vertical=g[2]=="True",events=[])
            if g[3]:row["action"]=g[3]
            rows.append(row)
            continue
        check(rows and num==row["gesture"] and host==row["host"],"unpaired event")
        # Preserve additional probes for the same gesture, e.g. a keyboard
        # notification. They must not change an already recorded result.
        seen=row["events"]
        at=round((when-start).total_seconds()*1000,2)
        check(at>=0 and (not seen or at>=seen[-1]["ms"]),"event order")
        if b:=icon.fullmatch(what):
            e=dict(name="icon",state=b[1],key=b[2]=="True",browser=b[3]=="True",pdf=b[4]=="True")
            if b[5]:
                check(e["pdf"] and host.lower() in ("acrord32","acrobat") and
                      any(p["name"]=="icon" and p["pdf"] for p in seen),"manual PDF copy requires prior badge")
                e["copied"]=True
        elif what in ("callback","skip fixture"):
            check(seen and seen[-1]["name"]=="icon","callback out of order")
            e=dict(name=what)
        elif a:=activate.fullmatch(what):
            check(seen and seen[-1]["name"] in ("icon","callback"),"activation out of order")
            e=dict(name="activate",callback=seen[-1]["name"]=="callback",overlap=a[1])
        elif t:=result.fullmatch(what):
            check(seen and seen[-1]["name"]=="activate","result without an action")
            kind,valid,size,term,number,overlap=t.groups()
            success=valid=="True"
            if kind in lengths:check(int(size)==lengths[kind],"incorrect fixture size")
            if success:
                check(kind in lengths,"unknown text cannot match")
                if kind=="word":check(term=="True","missing term")
                if kind in ("sentence","both"):check(number=="True","missing number")
            e=dict(name="result",kind=kind,matched=success,chars=int(size),term=term=="True",
                   number=number=="True",overlap=overlap)
        else:
            raise ValueError("Desktop trial: unrecognised payload")
        seen.append(dict(e,ms=at))
    check(rows,"empty log")
    return rows

def collect(archive=None):
    path=root/"DesktopRecords.json"
    plan=json.loads(path.read_text("utf-8-sig"))
    field=root/"lib"/"140"/"field"
    check(set(plan["fixtures"])=={"html","rtf","pdf"},"three fixtures required")
    for ext,expected in plan["fixtures"].items():
        f=field/("QuickGloss-Field-140."+ext)
        check(digest(f)==expected,"changed fixture")
    sessions=[]
    for entry in plan["sessions"]:
        name=entry["file"]
        check(re.fullmatch(r"run-\d{8}-\d{6}\.txt",name) and entry["stage"] in stages,"log descriptor")
        f=field/name
        check(digest(f)==entry["sha256"],"unexpected file digest")
        rows=parse(f.read_text("utf-8-sig").splitlines())
        check(len(rows)==entry["total"],"count differs from index")
        sessions.append(dict(entry,rows=rows))
        if archive:archive.add("desktop/"+f.name,f)
    check(len(sessions)==len({s["file"] for s in sessions})>=2,"repeated session")
    data=dict(fixtures=plan["fixtures"],sessions=sessions)
    if archive:
        archive.add("desktop/plan.json",path)
        archive.write("checks/desktop.json",json.dumps(data,ensure_ascii=False,separators=(",",":")))
    return data

def replay(zipfile,reported):
    """Rebuild every displayed row from the archived events, without desktop access."""
    index=zipfile.read("desktop/plan.json")
    check(index==(root/"DesktopRecords.json").read_bytes(),"unexpected desktop plan")
    expected=json.loads(index.decode("utf-8-sig"))
    for s in expected["sessions"]:
        raw=zipfile.read("desktop/"+s["file"])
        check(hashlib.sha256(raw).hexdigest()==s["sha256"],"log differs")
        s["rows"]=parse(raw.decode("utf-8-sig").splitlines())
        check(len(s["rows"])==s["total"],"unexpected gesture count")
    check(expected==json.loads(zipfile.read("checks/desktop.json"))==reported,"event replay differs")
    return sum(s["total"] for s in expected["sessions"])

if __name__=="__main__":
    data=collect()
    for s in data["sessions"]:
        print(s["file"],len(s["rows"]),sum(e["name"]=="result" and e["matched"] for r in s["rows"] for e in r["events"]))
