"""Render one semantic list as both a sequence diagram and its text alternative."""
from html import escape
import re


def diagram(text, anchors, link=True):
    steps = []
    for step in text.split():
        name, _, note = step.partition(":")
        if name not in anchors:
            raise ValueError(f"unknown sequence step {name}")
        anchor = anchors[name]
        direction, _ = anchor.split("-", 1)
        route = "Client → Pgnoli server" if direction == "frontend" else "Pgnoli server → Client"
        label = f' <small>{escape(note.replace("-", " "))}</small>' if note else ""
        title = f'<a href="messages.md#{anchor}">{name}</a>' if link else name
        steps.append(f'<li class="{direction}"><span>{route}</span> '
                     f'{title}{label}</li>')
    if not steps:
        raise ValueError("empty sequence")
    return ('<div class="exchange">\n'
            '<div class="peers" aria-hidden="true"><b>Client</b><b>Pgnoli server</b></div>\n'
            '<ol aria-label="Message sequence">\n' + "\n".join(steps) + '\n</ol>\n</div>')


def render_exchanges(stage, link=True):
    # Directions come from the handwritten catalogue, even for an offline preview.
    catalogue = (stage / "messages.md").read_text(encoding="utf-8")
    anchors = {name: f"{direction}-{name}".lower()
               for direction, name in re.findall(r"\{\{message:(Frontend|Backend) \S+ (\w+) ", catalogue)}
    pages = []
    for page in stage.glob("*.md"):
        content = page.read_text(encoding="utf-8")
        if "{{sequence:" not in content:
            continue
        content = re.sub(r"\{\{sequence:([^}]+)}}", lambda m: diagram(m[1], anchors, link), content)
        page.write_text(content, encoding="utf-8")
        pages.append(page.stem)
    return pages
