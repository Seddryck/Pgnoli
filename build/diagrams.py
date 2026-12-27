"""Render one semantic list as both a sequence diagram and its text alternative."""
from html import escape
import re


def diagram(text, anchors):
    steps = []
    for step in text.split():
        name, _, note = step.partition(":")
        if name not in anchors:
            raise ValueError(f"tutorials.md: unknown sequence step {name}")
        anchor = anchors[name]
        direction, _ = anchor.split("-", 1)
        route = "Client → Pgnoli server" if direction == "frontend" else "Pgnoli server → Client"
        label = f' <small>{escape(note.replace("-", " "))}</small>' if note else ""
        steps.append(f'<li class="{direction}"><span>{route}</span> '
                     f'<a href="messages.md#{anchor}">{name}</a>{label}</li>')
    if not steps:
        raise ValueError("tutorials.md: empty sequence")
    return ('<div class="exchange">\n'
            '<div class="peers" aria-hidden="true"><b>Client</b><b>Pgnoli server</b></div>\n'
            '<ol aria-label="Message sequence">\n' + "\n".join(steps) + '\n</ol>\n</div>')


def render_exchanges(stage, anchors):
    page = stage / "tutorials.md"
    content = re.sub(r"\{\{sequence:([^}]+)}}", lambda m: diagram(m[1], anchors),
                     page.read_text(encoding="utf-8"))
    page.write_text(content, encoding="utf-8")
