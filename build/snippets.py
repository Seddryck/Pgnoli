"""Copy named regions verbatim, removing only the test's common indentation."""
from collections import defaultdict
import re
from textwrap import dedent


def read_regions(path, project):
    active = None
    lines = path.read_text(encoding="utf-8-sig").splitlines()
    for i, line in enumerate(lines):
        marker = line.strip()
        if marker.startswith("// sample:"):
            name = marker.removeprefix("// sample:")
            if active or not re.fullmatch("[a-z][a-z0-9-]*", name):
                raise ValueError(f"{path}:{i+1}: invalid sample {name!r}")
            active, start = name, i + 1
        if marker == "// end-sample":
            if not active:
                raise ValueError(f"{path}:{i+1}: unexpected end-sample")
            code = dedent("\n".join(lines[start:i])).strip()
            source = f"{path.relative_to(project.parent).as_posix()}#L{start+1}-L{i}"
            yield active, (code, source)
            active = None
    if active:
        raise ValueError(f"{path}: unclosed sample {active}")


def expand(stage, project):
    regions = defaultdict(list)
    for path in sorted(project.rglob("*.cs")):
        if {"obj", "bin"}.intersection(path.parts):
            continue
        for name, region in read_regions(path, project):
            regions[name].append(region)

    def validate(name, page):
        if len(regions[name]) != 1 or not regions[name][0][0]:
            raise ValueError(f"{page}: missing, duplicate or empty sample {name!r} {regions[name] and [s for _, s in regions[name]]}")

    def include(match):
        names = match[1].split()
        if not names:
            raise ValueError(f"{page}: empty sample identifier")
        for name in names:
            validate(name, page)
        code = "\n\n".join(regions[name][0][0] for name in names)
        links = [f"[{name}](https://github.com/Seddryck/Pgnoli/blob/main/{regions[name][0][1]})"
                 for name in names]
        return "```csharp\n" + code + "\n```\n\nTest source · " + " · ".join(links)

    for page in stage.rglob("*.md"):
        text = re.sub(r"\{\{sample:([^}\n]*)}}", include, page.read_text(encoding="utf-8"))
        if "{{sample" in text:
            raise ValueError(f"{page}: malformed sample reference")
        page.write_text(text, encoding="utf-8")
    for name in regions:
        validate(name, project)
