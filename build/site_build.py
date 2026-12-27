"""Build from fresh staged inputs. Only the validated web/Pgnoli tree is publishable."""
import argparse
from snippets import answer_programs, expand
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
    parser.add_argument("--guide-only", action="store_true", help="Preview without release assets")
    args = parser.parse_args()
    if args.guide_only and (args.archive or args.checksum):
        parser.error("--guide-only cannot be combined with release inputs")
    if OUT.exists():
        shutil.rmtree(OUT)
    stage = OUT / "docs"
    shutil.copytree(ROOT / "docs", stage)
    shutil.copyfile(ROOT / "assets/logo/Pgnoli-logo.png", stage / "assets/pgnoli.png")
    exchanges = render_exchanges(stage, link=not args.guide_only)
    expand(stage, ROOT / "Pgnoli.ConsumerTests")
    for name, program in answer_programs(stage).items():
        (stage / "assets" / f"{name}.cs.txt").write_text(program + "\n", encoding="utf-8")
    if args.guide_only:
        (stage / "messages.md").unlink()
        (stage / "compatibility.md").write_text(
            "# Reference\n\nBuild the full site to view the release reference.\n", encoding="utf-8")
        toc = stage / "toc.yml"
        before, reference = toc.read_text(encoding="utf-8").split("- name: Reference\n")
        _, after = reference.split("- name: Contributing\n")
        toc.write_text(before + "- name: Reference\n  href: compatibility.md\n- name: Contributing\n"
                       + after, encoding="utf-8")
    else:
        (manifest, data), download = resolve(args.archive, args.checksum)
        matrices(stage, manifest, data)
        render_messages(stage, manifest, data)
        generate(stage, manifest, data, args.archive, download)
    subprocess.run(["dotnet", "docfx", "build", str(stage / "docfx.json"),
                    "--warningsAsErrors"], cwd=ROOT, check=True)
    site = OUT / "web/Pgnoli"
    for name in exchanges:
        tutorial = site / f"{name}.html"
        html = tutorial.read_text(encoding="utf-8")
        # DocFX can leave links in raw HTML lists in their original Markdown form.
        html = html.replace('href="messages.md#', 'href="messages.html#')
        tutorial.write_text(html.replace("</head>", '<link rel="stylesheet" href="assets/sequence.css"></head>'),
                            encoding="utf-8")
    check_links(site)
    if not args.guide_only:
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
