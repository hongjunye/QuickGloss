"""Restore the pinned offline English and Chinese recognizers at packaging time only."""
from hashlib import sha256
from io import BytesIO
from urllib.request import urlopen
from zipfile import ZipFile

NUGET = "https://api.nuget.org/v3-flatcontainer/tesseract/5.2.0/tesseract.5.2.0.nupkg"
PACKAGE_HASH = "202d82fc7c7d8384df7da57206d5e1f456ccdabd648c46e67cdfaa3a911d4795"
FILES = {
    "chi_sim.traineddata": ("https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/4.1.0/chi_sim.traineddata",
                            "a5fcb6f0db1e1d6d8522f39db4e848f05984669172e584e8d76b6b3141e1f730"),
    "eng.traineddata": ("https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/4.1.0/eng.traineddata",
                        "7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2"),
    "tesseract50.dll": (None, "de4d04ec75095374d98f5dd7a60d14d7e2e0f76589db693eccf7ae658be8cb2b"),
    "leptonica-1.82.0.dll": (None, "dfcb3e6ed0b16bc55bfdbcf53543cfe42a354b87c3e35bd3a95eebf005d73e76"),
    "LICENSE": ("https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/main/LICENSE",
                "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30"),
    "leptonica.txt": ("https://raw.githubusercontent.com/DanBloomberg/leptonica/1.82.0/leptonica-license.txt",
                      "87829abb5bbb00b55a107365da89e9a33f86c4250169e5a1e5588505be7d5806"),
}


def checked(path, digest, load):
    data = path.read_bytes() if path.exists() else load()
    if sha256(data).hexdigest() != digest:
        raise ValueError(f"Unexpected SHA-256 for {path}")
    if not path.exists():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    return data


def download(url):
    with urlopen(url, timeout=75) as response:
        return response.read(32 * 1024 * 1024)


def ocr_files(repo):
    def fetch(name, url):
        if url:
            return download(url)
        cache = repo / "source/lib/130/tesseract.5.2.0.nupkg"
        package = checked(cache, PACKAGE_HASH, lambda: download(NUGET))
        with ZipFile(BytesIO(package)) as archive:
            return archive.read("x64/" + name)

    for name, (url, digest) in FILES.items():
        path = repo / "Resources/Ocr" / name
        checked(path, digest, lambda: fetch(name, url))
        yield path


if __name__ == "__main__":
    from pathlib import Path
    for asset in ocr_files(Path(__file__).resolve().parents[1]):
        print(asset.name)
