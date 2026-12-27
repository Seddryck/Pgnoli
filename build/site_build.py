"""Build from fresh staged inputs. Only the validated web/Pgnoli tree is publishable."""
import argparse
from snippets import expand
from messages import render_messages
from diagrams import render_exchanges
from api_reference import generate
from compatibility import matrices, resolve
from html.parser import HTMLParser
from pathlib import Path
import shutil
import subprocess
from urllib.parse import unquote, urljoin, urlsplit

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "artifacts/site"
BASE = "/Pgnoli/"


class Page(HTMLParser):
    def __init__(self, path):
        super().__init__()
        self.ids = set()
        self.links = []
        self.feed(path.read_text(encoding="utf-8-sig"))
        self.close()

    def handle_starttag(self, tag, attrs):
        for key, value in attrs:
            if key == "id" or (tag == "a" and key == "name"):
                self.ids.add(value)
            if value and key in ("href", "src", "poster", "data-src"):
                self.links.append(value)


def check_links(root):
    pages = {p.relative_to(root).as_posix(): Page(p) for p in root.rglob("*.html")}
    if not {"index.html", "design.html", "toc.html"} <= pages.keys():
        raise ValueError("Missing landing page, navigation or design.html")
    errors = []
    for name, page in pages.items():
        for link in page.links:
            target = urlsplit(urljoin(BASE + name, link))
            if target.scheme or target.netloc:
                continue
            path = unquote(target.path)
            dest = path.removeprefix(BASE)
            if dest.endswith("/") or not dest:
                dest += "index.html"
            if (not path.startswith(BASE) or ".." in Path(dest).parts
                    or not (root / dest).is_file()
                    or (target.fragment and dest in pages
                        and unquote(target.fragment) not in pages[dest].ids)):
                errors.append(f"{name}: broken link {link}")
    if errors:
        raise ValueError("\n".join(errors))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--serve", action="store_true")
    parser.add_argument("--archive", type=Path)
    parser.add_argument("--checksum", type=Path)
    args = parser.parse_args()
    (manifest, data), download = resolve(args.archive, args.checksum)
    if OUT.exists():
        shutil.rmtree(OUT)
    stage = OUT / "docs"
    shutil.copytree(ROOT / "docs", stage)
    page = stage / "quickstart.md"
    page.write_text(page.read_text(encoding="utf-8").replace("{{version}}", manifest["version"]), encoding="utf-8")
    matrices(stage, manifest, data)
    anchors = render_messages(stage, manifest, data)
    render_exchanges(stage, anchors)
    expand(stage, ROOT / "Pgnoli.ConsumerTests")
    generate(stage, manifest, data, args.archive, download)
    subprocess.run(["dotnet", "docfx", "build", str(stage / "docfx.json"),
                    "--warningsAsErrors"], cwd=ROOT, check=True)
    site = OUT / "web/Pgnoli"
    tutorial = site / "tutorials.html"
    html = tutorial.read_text(encoding="utf-8")
    # DocFX can leave links in raw HTML lists in their original Markdown form.
    html = html.replace('href="messages.md#', 'href="messages.html#')
    tutorial.write_text(html.replace("</head>", '<link rel="stylesheet" href="assets/sequence.css"></head>'),
                        encoding="utf-8")
    check_links(site)
    for matrix in ("messages", "types", "authentication", "frameworks"):
        body = (site / f"{matrix}-matrix.html").read_text(encoding="utf-8")
        if manifest["version"] not in body or manifest["commit"] not in body or "<table" not in body:
            raise ValueError(f"{matrix}: missing release attribution or table")
    if args.serve:
        import http.server
        import os
        os.chdir(site.parent)
        print("Open http://localhost:8080/Pgnoli/", flush=True)
        http.server.ThreadingHTTPServer(("127.0.0.1", 8080),
                                        http.server.SimpleHTTPRequestHandler).serve_forever()


if __name__ == "__main__":
    main()
