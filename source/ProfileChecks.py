"""Run old / new / old profile round trips against local QuickGloss builds.

Use only the trusted QuickGloss release ZIPs that you have built or reviewed.
The helper loads each program as a library in a separate process. It calls only
the data-layer routines. No tray, physical clipboard, registry edits, existing
settings, personal vocabulary, live keys or service connections are used.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
from zipfile import ZipFile
from Compact import r15_sha,src

def digest(p):
    with p.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()

def verify(old,current,folder):
    if digest(old)!=r15_sha:raise ValueError("Use the pinned 1.30.1 r15 Windows ZIP")
    key=digest(current)
    if key!=Path(str(current)+".sha256").read_text("ascii").split()[0]:
        raise ValueError("Use the original local release ZIP with its own digest")
    source=src/"Setup"/"ProfileChecks.cs"
    info=dict(baseline=r15_sha,archive=key,test=digest(source),profiles=36,checks=[])
    with tempfile.TemporaryDirectory(prefix="QG-Profile-") as temp:
        root=Path(temp)
        flags=dict(cwd=root,check=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=120)
        for name,path in [("prior",old),("current",current)]:
            with ZipFile(path) as z:
                if z.namelist().count("QuickGloss.exe")!=1:raise ValueError("Unexpected executable list")
                dest=root/(name+".exe")
                dest.write_bytes(z.read("QuickGloss.exe"))
                info[name]=digest(dest)
        csc=Path(os.environ["WINDIR"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(csc),"/nologo","/optimize+","/platform:x64","/out:ProfileChecks.exe",
                        "/r:System.Web.Extensions.dll",str(source)],**flags)
        def current_digests():
            return {f.relative_to(root).as_posix():digest(f) for f in (root/"synthetic").glob("*/preferences.dat")
                    if f.parent.name.startswith("用户 ")}
        before={}
        for phase in ("write","upgrade","rollback"):
            result=subprocess.run([str(root/"ProfileChecks.exe"),phase],stdout=subprocess.PIPE,**flags)
            rows=result.stdout.decode("ascii").splitlines()
            if len(rows)!=(7 if phase=="upgrade" else 6) or not all(s.startswith("PASS "+phase+" ") for s in rows):
                raise RuntimeError("Missing "+phase+" assertions")
            if phase=="write":
                before=current_digests()
                if len(before)!=36:raise ValueError("incomplete migration fixtures")
            if before!=current_digests():raise ValueError("legacy profiles changed")
            info["checks"].extend(rows)
            print(*rows,sep="\n")
        data=root/"synthetic"
        info.update(unchanged_originals=len(before),imported_copies=len(list(data.glob("*/preferences-v2.dat"))),
                    legacy_reread=True,invalid_refused=True,fresh_offline=True)
        if info["imported_copies"]!=36:raise ValueError("missing new profiles")
        if len(list(data.glob("*.dat")))!=36 or not (data/"Terms.db").is_file() or len(list((data/"Saved").glob("*.qgf")))!=1:
            raise ValueError("Expected synthetic storage only")
    (folder/"profile-roundtrip.json").write_text(json.dumps(info,indent=2)+"\n",encoding="utf8")

def prepare_roundtrip(root,prior,updated):
    flags=dict(cwd=root,check=True,creationflags=subprocess.CREATE_NO_WINDOW,timeout=120)
    for name,path in [("prior",prior),("current",updated)]:
        with ZipFile(path) as z:
            if z.namelist().count("QuickGloss.exe")!=1:raise ValueError("Unexpected executable list")
            (root/(name+".exe")).write_bytes(z.read("QuickGloss.exe"))
    csc=Path(os.environ["WINDIR"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    subprocess.run([str(csc),"/nologo","/optimize+","/platform:x64","/out:ProfileChecks.exe",
                    "/r:System.Web.Extensions.dll",str(src/"Setup"/"ProfileChecks.cs")],**flags)
    return flags

def stable_check(prior,updated,folder):
    """Migrate encrypted profiles saved by the last published 1.x release."""
    legacy="c71b62465db17166756b424c3d0c8357aa13027bf1687b1beed98d9dab185411"
    if digest(prior)!=legacy:raise ValueError("Expected the original v1.20.2 Windows archive")
    result=dict(original=legacy,archive=digest(updated),profiles=6,checks=[])
    with tempfile.TemporaryDirectory(prefix="QG-StableProfile-") as temp:
        root=Path(temp)
        flags=prepare_roundtrip(root,prior,updated)
        for phase in ("stable-write","stable-upgrade","stable-rollback"):
            test=subprocess.run([str(root/"ProfileChecks.exe"),phase],stdout=subprocess.PIPE,**flags)
            line=test.stdout.decode("ascii").strip()
            if not line.startswith("PASS "+phase+" 6 "):raise RuntimeError("Missing stable profile verification")
            result["checks"].append(line)
            print(line)
            profiles={f.relative_to(root).as_posix():digest(f) for f in (root/"stable").glob("*/*.dat")}
            if phase=="stable-write":
                original=profiles
                if len(original)!=6:raise ValueError("Missing synthetic 1.x profiles")
            else:
                if len(profiles)!=12 or not original.items()<=profiles.items():raise ValueError("1.x profiles changed")
                if phase=="stable-upgrade":upgraded=profiles
                elif profiles!=upgraded:raise ValueError("Rollback changed profiles")
    (folder/"stable-roundtrip.json").write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")

def beta_check(prior,updated,folder,revision2=False,published=False):
    """Verify v2 coexistence within the same Windows user using dummy data."""
    legacy="c8a994c67208782f8652f1bf9e962b5fde95d8be05ac0816bd7e9c8d5899e398"
    if revision2:legacy="dfb9ef1b23bfc36a3b01ff0b0771702fed3b3bbf2549cefe33302f7835d533a8"
    if published:
        versions={"c89448859825680452f5a1ec6b9fe2b91db125731dc5ab68134024b8d7bc9e3f":"beta1",
                  "c3b0bf84822dc1fa7d4d59f07d31cb517fb5534816f08166c8bdbf09e190dbb3":"beta2",
                  "c7bb78330bb9902bd3cabfdf038e7dd02787544b28712127d352d90f56d51fc2":"beta3",
                  "a250eff6512fb3f9b4976bab06cab268928e1800bcded5a884d59f09001aacf2":"beta4"}
        legacy=digest(prior)
        if legacy not in versions:raise ValueError("Expected a published Beta 1 through Beta 4 ZIP")
    elif digest(prior)!=legacy:raise ValueError("Expected the pinned prior beta1 ZIP")
    result=dict(original=legacy,archive=digest(updated),profiles=12,checks=[])
    with tempfile.TemporaryDirectory(prefix="QG-BetaProfile-") as temp:
        root=Path(temp)
        flags=prepare_roundtrip(root,prior,updated)
        for phase in ("beta-write","beta-upgrade","beta-rollback"):
            test=subprocess.run([str(root/"ProfileChecks.exe"),phase]+(["r2"] if revision2 or published else []),stdout=subprocess.PIPE,**flags)
            line=test.stdout.decode("ascii").strip()
            if not line.startswith("PASS "+phase+" 12 "):raise RuntimeError("Missing beta profile verification")
            result["checks"].append(line)
            print(line)
            originals={f.parent.name:digest(f) for f in (root/"beta").glob("*/preferences.dat")}
            settings={f.parent.name:digest(f) for f in (root/"beta").glob("*/preferences-v2.dat")}
            if len(originals)!=12 or len(settings)!=12:raise RuntimeError("missing v2 profiles")
            if phase=="beta-write":old=originals
            if originals!=old:raise RuntimeError("v1 file changed in beta test")
            if phase=="beta-upgrade":fresh=settings
            if phase=="beta-rollback" and fresh!=settings:raise RuntimeError("v2 file changed during read")
    name="published-"+versions[legacy] if published else "revision2" if revision2 else "beta"
    (folder/(name+"-roundtrip.json")).write_text(json.dumps(result,indent=2)+"\n",encoding="utf8")

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("old",type=Path)
    parser.add_argument("current",type=Path)
    parser.add_argument("--round",required=True)
    parser.add_argument("--stable-from",type=Path,help="Original published v1.20.2 Windows archive")
    parser.add_argument("--beta-from",type=Path,help="Optional original beta1 Windows archive")
    parser.add_argument("--revision2-from",type=Path,help="Optional beta1 revision 2 Windows archive")
    parser.add_argument("--published-beta-from",type=Path,action="append",default=[],help="Published Beta 1 through Beta 4 Windows archive (repeatable)")
    args=parser.parse_args()
    if not re.fullmatch("[A-Za-z0-9_-]+",args.round):parser.error("invalid round name")
    path=src/"lib"/"140"/args.round
    path.mkdir()
    verify(args.old,args.current,path)
    if args.stable_from:stable_check(args.stable_from,args.current,path)
    if args.beta_from:beta_check(args.beta_from,args.current,path)
    if args.revision2_from:beta_check(args.revision2_from,args.current,path,True)
    for prior in args.published_beta_from:beta_check(prior,args.current,path,published=True)
