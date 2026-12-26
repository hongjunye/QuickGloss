"""Freeze the beta1 acceptance evidence or re-render it offline.

The collection path is an explicit allowlist. It reads existing synthetic
and public evidence only. No browser, model, shell, API key or app profile
is used while building or verifying the report.
"""
import argparse
import base64
import hashlib
from html import escape
import json
from pathlib import Path
import re
import tempfile
from zipfile import ZipFile

import ReadingStudy
from Report import Archive, dump, safe_text


root = Path(__file__).resolve().parent
repo = root.parent
cache = root / "lib" / "140"
version = "2.0.0-beta1"
stem = "QuickGloss-" + version
files = dict(compact="-Windows-Compact.exe", upgrade="-Windows-Upgrade.exe",
             portable="-Windows.zip", source="-Source.zip")
logs = {
    "compact": ("r3-pack/compact", "packaged", 26),
    "upgrade": ("r3-pack/upgrade", "packaged", 26),
    "portable": ("r3-pack/portable", "packaged", 26),
    "copy": ("r3-setup", "installer", 9),
    "delta": ("r3-upgrade", "installer", 15),
    "bundle": ("r3-update", "bundle", 13),
    "plan": ("r3-ready", "subscription", 207),
    "ui": ("r3-views", "surfaces", 585),
    "library": ("r3-library", "library", 419),
    "reading": ("r3-library", "reading", 54),
    "layouts": ("solo284", "scope-paired", 1),
    "captions": ("caption299", "scope-paired", 1),
}


def check(condition, what):
    if not condition:
        raise ValueError("Beta evidence: " + str(what))


def hashfile(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def commit(tmp, dest):
    if dest.exists():
        check(hashfile(dest) == hashfile(tmp), "Use an empty output folder for a new build")
    else:
        tmp.rename(dest)
    digest = hashfile(dest)
    side = dest.with_name(dest.name + ".sha256")
    data = (digest + "  " + dest.name + "\n").encode("ascii")
    if side.exists():
        check(side.read_bytes() == data, side.name)
    else:
        side.write_bytes(data)
    print(dest.name, dest.stat().st_size, digest, flush=True)


def verified_file(folder, suffix):
    path = folder / (stem + suffix)
    digest = hashfile(path)
    line = Path(str(path) + ".sha256").read_text("utf-8-sig").split()
    check(line == [digest, path.name], path.name)
    return dict(bytes=path.stat().st_size, sha256=digest, name=path.name)


def collect(dest, packages):
    a = Archive(dest)
    try:
        ReadingStudy.collect(a)
        binaries = {k: verified_file(packages, ext) for k, ext in files.items()}
        a.write("beta/files.json", dump(binaries))
        a.add("beta/artifacts.json", cache / "r3-pack/artifacts.json")
        a.add("beta/profiles.json", cache / "r3-profiles/profile-roundtrip.json")
        a.add("beta/previous.json", cache / "r3-profiles/beta-roundtrip.json")
        a.add("beta/revision2.json", cache / "r3-profiles/revision2-roundtrip.json")
        a.add("beta/binding.json", cache / "audit331.json")
        for key, (folder, suite, _) in logs.items():
            a.add("beta/" + key + ".log", cache / folder / (suite + ".log"))
            a.add("beta/" + key + ".jsonl", cache / folder / "suite.jsonl")
        # Retain only verification verdicts. The compiler writes private
        # filesystem names into its surrounding diagnostics.
        for key in ("install", "source"):
            raw = (cache / ("r3-" + key + ".log")).read_bytes()
            text = raw.decode("utf-16" if raw.startswith(b"\xff\xfe") else "utf-8-sig")
            lines = [s for s in text.splitlines() if s.startswith("PASS ")]
            check(not any(re.search(r"[A-Za-z]:[\\/]", s) for s in lines), key)
            a.write("beta/" + key + "-checks.txt", "\n".join(lines) + "\n")
        a.add("LICENSE", repo / "LICENSE")
        a.add("ThirdParty.txt", repo / "ThirdParty.txt")
        a.add("RELEASE.md", repo / ("RELEASE-" + version + ".md"))
        a.write("README.txt", """QuickGloss 2.0.0-beta1 修订 3  本机验收记录

在同版源码目录运行 python source/BetaReport.py --from-zip <本文件> --output <新目录>。
核对外部 .sha256 后再复算。校验值用于检查文件损坏，不能证明发布者身份。

beta 中保留打包、隔离配置、基础设置和订阅模拟结果。previous.json 与 revision2.json 分别记录首份 beta1、修订 2 升至修订 3 后的加密设置回读，每版 12 组。价格查询仅使用两家官方公开价目表。阅读和翻译质量记录来自上轮封存数据。install-checks 和 source-checks 只收录成功判定行。
binding 记录已保存的原文与位置核对、按字母取样的遗漏及低匹配段落索引。索引从零开始。
reading 中的 ReadingRuns.json 对应各批次。raw 是历史实测回复，inputs 按哈希去重。
输入只保留送翻片段和邻段摘要值。before、after 为两次读取记录。formatted 为排版复核。
layout 与 replay 为窗口子集。captions 为续页图注。profiles 为本地模拟请求。
layers 为开发阶段选区计时。未执行的全量窗口复查和文件转换计时没有算入结果。

论文摘录、翻译及计算指标用于对照验证。按 PMCID 映射到 reading/ReadingCredits.json 和
reading/ReadingPapers.json 中的原作者、原文链接及许可。译文含机器错误。部分片段有截短、
断词恢复、格式清理和自动翻译。CC BY 4.0 见 https://creativecommons.org/licenses/by/4.0/ 。
第三方材料保留各自许可。MITNC-1.0 的额外限制仅适用于 QuickGloss 自有作品。
""")
    finally:
        a.close()


def audit_bindings(summary, after, digest):
    check(summary["after"] == digest, "parse snapshot")
    links = summary["binding"]
    check(links["pairs"] == 880 and links["parsed"] == links["sent"]
          and re.fullmatch("[a-f0-9]{64}", links["parsed"]), "excerpts")
    refs = {(d["key"], d["kind"]): d for d in after}
    gaps, thin, by_site = [], [], []
    for row in summary["rows"]:
        key, kind = row["key"], row["kind"]
        doc = refs.pop((key, kind))
        check(len(row["missing"]) == doc["lost"] and re.fullmatch("[a-f0-9]{64}", row["sha256"]), key)
        for item in row["missing"] + row["weak"]:
            x = dict(item, key=key, kind=kind)
            if "matches" in x:
                check(x["letters"] >= 100 and 0 < x["matches"] * 2 < x["samples"], key)
                thin.append(x)
            else:
                gaps.append(x)
            if kind in ("rendered", "exposed") and x["letters"] >= 500:
                by_site.append(x)
    check(not refs and len(gaps) == 65 and len(thin) == 37, "gap inventory")
    largest = max(v["letters"] for v in gaps if v["kind"] in ("article", "archive", "original"))
    check(largest == 67 and len(by_site) == 10 and len({v["key"] for v in by_site}) == 5, "disclosures")
    return dict(links=links, max_letters=largest, gaps=gaps, weak=thin, sites=by_site)


def evidence(read):
    def raw(name):
        return read("beta/" + name)

    def obj(name):
        return json.loads(raw(name + ".json"))

    def text(name):
        return raw(name).decode("utf-8-sig").splitlines()

    study = ReadingStudy.replay(read)
    check(len(study["runs"]) == 92 and study["performance"] is None, "frozen round")
    check(read("reading/ReadingRuns.json") == (root / "ReadingRuns.json").read_bytes(), "different run manifest")
    binding = audit_bindings(obj("binding"), study["after"], ReadingStudy.sha(read("reading/after.json")))
    bundle, packages, profile = obj("artifacts"), obj("files"), obj("profiles")
    check(set(packages) == set(files), "files")
    for key, ext in files.items():
        info = packages[key]
        check(info["name"] == stem + ext and re.fullmatch("[a-f0-9]{64}", info["sha256"]), key)
        if key != "source":
            check(bundle[key]["entries"] == 42 and info["sha256"] == bundle[key]["sha256"]
                  and info["bytes"] == bundle[key]["bytes"], key)
    upgrade = bundle["upgrade"]
    check(bundle["protected_existing"] and bundle["rejected_changed_model"] and upgrade["nested_full_rejected"]
          and upgrade["failures_checked"] == 10 and upgrade["legacy_files_preserved"] == 38
          and upgrade["reused"] == 29 and upgrade["patches"] == 4, "upgrade")
    check(profile["baseline"] == upgrade["baseline_sha256"] and profile["archive"] == packages["portable"]["sha256"]
          and profile["unchanged_originals"] == profile["imported_copies"] == profile["profiles"] == 36
          and profile["legacy_reread"] and profile["invalid_refused"] and profile["fresh_offline"]
          and profile["checks"] and all(s.startswith("PASS ") for s in profile["checks"]), "1.30.1 profiles")
    def prior_profiles(key, expected_hash):
        record = obj(key)
        check(record["archive"] == packages["portable"]["sha256"] and record["profiles"] == 12 and
              record["original"] == expected_hash and len(record["checks"]) == 3 and
              all(s.startswith("PASS beta-" + phase + " 12 ")
                  for phase, s in zip(("write", "upgrade", "rollback"), record["checks"])), key + " settings")
        return record

    previous = prior_profiles("previous", "c8a994c67208782f8652f1bf9e962b5fde95d8be05ac0816bd7e9c8d5899e398")
    revision2 = prior_profiles("revision2", "dfb9ef1b23bfc36a3b01ff0b0771702fed3b3bbf2549cefe33302f7835d533a8")
    install = text("install-checks.txt")
    rebuild = text("source-checks.txt")
    check(len(install) >= 16 and "PASS existing folder protected" in install and
          "PASS corrupted model rejected, temporary directory removed" in install, "extract")
    check("PASS clean build, ZIP payloads and both offline directions 42 files" in rebuild
          and any(re.fullmatch(r"PASS normalized executable SHA-256 [a-f0-9]{64}", s) for s in rebuild), "source")
    suites = {}
    for key, (_, name, total) in logs.items():
        items = [r for r in map(json.loads, text(key + ".jsonl")) if r["name"] == name]
        record = text(key + ".log")
        check(len(items) == 1 and items[0]["code"] == 0 and items[0]["checks"] == total, key)
        check(not any(s.startswith("FAIL") for s in record), key)
        passed = [s[5:] for s in record if s.startswith("PASS ") and not s.startswith(("PASS isolated desktop", "PASS input desktop"))]
        check(len(passed) == total, key + " verdicts")
        entry = dict(items[0], verdicts=passed)
        if name == "packaged":
            workers = [json.loads(s[7:]) for s in record if s.startswith("WORKER ")]
            check([v["direction"] for v in workers] == ["en-zh", "zh-en"]
                  and all(len(v["output"]) == 2 and all(v["output"]) for v in workers), key)
            entry["workers"] = workers
        suites[key] = entry
    quotes = [s.split() for s in text("plan.log") if s.startswith("PUBLIC_PRICE ")]
    check(len(quotes) == 2 and {r[1] for r in quotes} == {"OpenAI", "DeepSeek"}
          and all(len(r) == 4 and int(r[2]) >= 2 and r[3].endswith("Z") for r in quotes), "public price checks")
    fast = [s.split() for s in text("plan.log") if s.startswith("PUBLIC_FAST ")]
    check(len(fast) == 1 and len(fast[0]) == 2 and int(fast[0][1]) >= 10, "public Fast price checks")
    return dict(version=version, reading_study=study, binding=binding, build=bundle,
                revision2=revision2, fastCount=int(fast[0][1]),
                previous=previous, quotes=[dict(service=r[1], count=int(r[2]), utc=r[3]) for r in quotes],
                downloads=packages, profile=profile, suites=suites, install=install, rebuild=rebuild)


def replay(path):
    with ZipFile(path) as z:
        names = z.namelist()
        check(len(names) == len(set(names)) < 240, "duplicate records")
        check(sum(item.file_size for item in z.infolist()) < 160_000_000, "archive size")
        verify = z.read("SHA256SUMS.txt").decode("ascii").splitlines()
        check(len(verify) == len(names) - 1, "inventory length")
        expected = set(names) - {"SHA256SUMS.txt"}
        for line in verify:
            d, name = line.split("  ", 1)
            check(name in expected and re.fullmatch(r"[a-zA-Z0-9._/-]+", name)
                  and ".." not in name and not name.startswith("/"), "unexpected file")
            expected.remove(name)
            data = z.read(name)
            check(ReadingStudy.sha(data) == d, name)
            safe_text(data.decode("utf-8-sig"))
        check(not expected, "inventory incomplete")
        result = evidence(z.read)
        result["archive"] = dict(entries=len(verify), bytes=path.stat().st_size, sha256=hashfile(path))
        return result


def template(name):
    return (root / name).read_text("utf-8-sig")


def brand():
    return base64.b64encode((repo / "docs/images/logo.png").read_bytes()).decode("ascii")


def render(data):
    # Only use shared DOM/formatting helpers from the previous report.
    helpers, sep, _ = template("Report.js").partition("function journal(){")
    check(sep and "function group(" in helpers, "missing JS helpers")
    helpers = helpers.replace("h==='翻译质量与性能验收'?tag('1.40.0','warn'):null", "null")
    js = helpers + "\n" + template("ReadingReport.js") + "\n" + template("BetaReport.js")
    check("</script" not in js.lower(), "script terminator")
    body = template("Report.html").replace("1.40.0", version).replace("翻译质量与性能验收", "本机验收记录")
    body = body.replace("<!--STYLE-->", template("Report.css") + "\n" + template("BetaReport.css"))
    body = body.replace("<!--LOGO-->", brand()).replace("<!--SCRIPT-->", js)
    payload = safe_text(dump(data)).replace("<", "\\u003c").replace("&", "\\u0026")
    return body.replace("<!--DATA-->", payload).encode("utf-8")


def start(data, result):
    links = dict(data["downloads"])
    for key, ext in (("archive", "-TestData.zip"), ("report", "-Validation.html")):
        links[key] = verified_file(result, ext)
    body = template("BetaStart.html").replace("<!--LOGO-->", brand()).replace("<!--VER-->", version)
    for key, f in links.items():
        body = body.replace("<!--" + key + "-->", escape(f["name"]))
        n = f["bytes"]
        size = f"{n / 1048576:.2f} MiB" if n >= 1048576 else f"{n / 1024:.0f} KiB"
        body = body.replace("<!--" + key + "-size-->", size)
    table = "".join("<tr><th scope=\"row\">" + escape(f["name"]) + "</th><td><code>" +
                    f["sha256"] + "</code></td></tr>" for f in links.values())
    body = body.replace("<!--CHECKS-->", table)
    check("<!--" not in body and body.count("href=") >= 8, "guide links")
    return body.encode("utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--from-zip", type=Path, metavar="TESTDATA")
    action.add_argument("--build", action="store_true")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--packages", type=Path, default=repo.parent)
    args = parser.parse_args()
    out = args.output.resolve()
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out, prefix=".evidence-") as directory:
        tmp = Path(directory)
        if args.build:
            z = tmp / (stem + "-TestData.zip")
            collect(z, args.packages)
        else:
            z = args.from_zip.resolve()
            side = Path(str(z) + ".sha256")
            if side.is_file():
                check(side.read_text("utf-8-sig").split()[0] == hashfile(z), "external SHA-256")
        data = replay(z)
        html = tmp / (stem + "-Validation.html")
        html.write_bytes(render(data))
        if args.build:
            commit(z, out / z.name)
        commit(html, out / html.name)
        if args.build:
            guide = tmp / (stem + "-Start.html")
            guide.write_bytes(start(data, out))
            commit(guide, out / guide.name)


if __name__ == "__main__":
    main()
