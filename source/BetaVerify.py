"""Check a complete local beta delivery using Python 3.11+, with no network or writes."""
import argparse
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import urlsplit, unquote
from zipfile import ZipFile

from BetaReport import check, files, render, replay, start, stem, verified_file
from SourceBundle import repo, source_files
from VerifyDelivery import match_zip


class Guide(HTMLParser):
    def __init__(self):
        super().__init__()
        self.ids = set()
        self.links = []

    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        if "id" in fields:
            check(fields["id"] not in self.ids, "duplicate id")
            self.ids.add(fields["id"])
        if tag == "a":
            self.links.append(fields["href"])
        if "src" in fields:
            check(fields["src"].startswith("data:image/png;base64,"), "nonlocal resource")
        check(tag not in ("script", "frame", "iframe", "form", "object", "embed"), "active guide")


def verify(directory):
    directory = directory.resolve()
    inventory = {k: verified_file(directory, suffix) for k, suffix in
                 dict(files, guide="-Start.html", report="-Validation.html", data="-TestData.zip").items()}

    def path(k):
        p = directory / inventory[k]["name"]
        check(p.resolve().is_relative_to(directory), p.name)
        return p

    check(match_zip(path("portable"), directory / (stem + "-Windows")) == 42, "portable folder")
    with ZipFile(path("source")) as source:
        expected = {p.relative_to(repo).as_posix(): p for p in source_files()}
        check(len(source.namelist()) == len(expected) and set(source.namelist()) == set(expected), "source list")
        for key, local in expected.items():
            check(source.read(key) == local.read_bytes(), key)
        with ZipFile(path("portable")) as package:
            for name in ("LICENSE", "ThirdParty.txt", "README.txt", "RELEASE-2.0.0-beta1.md"):
                check(source.read(name) == package.read(name), name)
    print("PASS portable, source and notice files", len(expected))
    data = replay(path("data"))
    for key in files:
        check(data["downloads"][key] == inventory[key], key)
    check(render(data) == path("report").read_bytes(), "offline report")
    guide = start(data, directory)
    check(guide == path("guide").read_bytes(), "start page")
    parsed = Guide()
    parsed.feed(guide.decode("utf-8"))
    linked = set()
    for href in parsed.links:
        u = urlsplit(href)
        if u.scheme == "https":
            check(u.netloc in {"developers.openai.com", "chatgpt.com"}, "unexpected web link")
        elif u.path:
            p = (directory / unquote(u.path)).resolve()
            check(not u.netloc and not u.scheme and p.is_relative_to(directory) and p.is_file(), href)
            linked.add(p.name)
        else:
            check(u.fragment in parsed.ids, href)
    check({inventory[k]["name"] for k in (*files, "report", "data")} <= linked, "missing guide link")
    print("PASS checksums, evidence, offline report, start page and links", len(inventory), data["archive"]["entries"])


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("directory", type=Path)
    verify(cli.parse_args().directory)
