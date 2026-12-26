"""Build the self-contained guide and the small plain-text help from docs/guide.md."""
from base64 import b64encode
from html import escape
from pathlib import Path
from urllib.parse import urlsplit
import argparse
import re

repo = Path(__file__).resolve().parent.parent
docs = repo / "docs"
title = "QuickGloss 2.0 Beta"
slogan = "🎉Read more. Translate less."
image_tag = re.compile(r'<img src="(images/[^"]+\.png)" alt="([^"]+)" width="(\d+)">')
inline = re.compile(r'\[([^\]]+)\]\(([^)]+)\)|\*\*([^*]+)\*\*|`([^`]+)`')


def guide_files():
    """The published guide is the allowlist for all screenshots in the release."""
    yield docs / "guide.md"
    yield docs / "images/logo.png"
    for file, _, _ in image_tag.findall((docs / "guide.md").read_text(encoding="utf-8")):
        if not re.fullmatch(r"images/(?:v2/)?[a-z0-9-]+\.png", file):
            raise ValueError("Unexpected screenshot name")
        yield docs / file


def convert(line, html=True):
    chunks = []
    pos = 0
    safe = escape if html else str
    for m in inline.finditer(line):
        chunks.append(safe(line[pos:m.start()]))
        label, link, strong, code = m.groups()
        if link:
            if link != "#english" and urlsplit(link).scheme != "https":
                raise ValueError("Unapproved guide URL")
            chunks.append(f'<a href="{escape(link)}">{escape(label)}</a>' if html
                          else label + (" (" + link + ")" if not link.startswith("#") else ""))
        elif strong:
            chunks.append(f"<strong>{escape(strong)}</strong>" if html else strong)
        else:
            chunks.append(f"<code>{escape(code)}</code>" if html else code)
        pos = m.end()
    chunks.append(safe(line[pos:]))
    return "".join(chunks)


def picture(name):
    path = docs / name
    if path.is_symlink() or not path.resolve().is_relative_to((docs / "images").resolve()):
        raise ValueError("Unexpected picture location")
    data = path.read_bytes()
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise ValueError("Not a PNG")
    return "data:image/png;base64," + b64encode(data).decode("ascii")


def build(destination, text=None):
    lines = (docs / "guide.md").read_text(encoding="utf-8").splitlines()
    if lines[0] != "# " + title or lines[2] != slogan:
        raise ValueError("Check guide title")
    body, nav, plain = [], [], [title, slogan, ""]
    block = ""
    section = 0
    for line in lines[4:]:
        line = line.strip()
        li = re.match(r"^(\d+\. |- )(.*)", line)
        mode = ("ul" if li[1] == "- " else "ol") if li else ""
        if block != mode:
            if block:
                body.append(f"</{block}>")
            if mode:
                body.append(f"<{mode}>")
            block = mode
        if not line:
            if plain[-1]:
                plain.append("")
            continue
        if line.startswith("<img"):
            if image_tag.sub("", line).strip():
                raise ValueError("Unrecognized picture markup")
            photos = image_tag.findall(line)
            body.append('<div class="pictures">')
            for path, alt, width in photos:
                body.append(f'<figure style="width:{int(width)}px"><img loading="lazy" src="{picture(path)}" alt="{escape(alt)}">'
                            f'<figcaption>{escape(alt)}</figcaption></figure>')
            body.append('</div>')
            continue
        plain.append(convert(line.lstrip("# "), False))
        if line.startswith("## "):
            if section:
                body.append('</section>')
            section += 1
            label = escape(line[3:])
            key = "english" if label == "English" else "p" + str(section)
            nav.append(f'<a href="#{key}">{label}</a>')
            lang = ' lang="en"' if key == "english" else ""
            body.append(f'<section id="{key}"{lang}><h2>{label}</h2>')
        elif line.startswith("### "):
            body.append("<h3>" + convert(line[4:]) + "</h3>")
        elif li:
            body.append("<li>" + convert(li[2]) + "</li>")
        else:
            body.append("<p>" + convert(line) + "</p>")
    if block:
        body.append(f"</{block}>")
    if section:
        body.append('</section>')
    page = (docs / "guide-template.html").read_text(encoding="utf-8")
    for key, value in {"TITLE": title, "TAGLINE": slogan, "LOGO": picture("images/logo.png"),
                       "TOC": "\n".join(nav), "BODY": "\n".join(body)}.items():
        if page.count("{{" + key + "}}") != 1:
            raise ValueError("Unexpected template marker: " + key)
        page = page.replace("{{" + key + "}}", value)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(page, encoding="utf-8", newline="\n")
    if text:
        text.write_text("\n".join(plain).strip() + "\n", encoding="utf-8-sig", newline="\r\n")
    print(destination.name, section, "sections,", len(list(guide_files())) - 2, "screenshots")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("html", type=Path)
    parser.add_argument("--text", type=Path)
    args = parser.parse_args()
    build(args.html, args.text)
