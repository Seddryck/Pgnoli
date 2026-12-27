"""Join the editorial reference to the inventory by direction and discriminator."""
import re

from compatibility import attribution, require


def anchor(direction, name):
    return f"{direction}-{name}".lower()


def render_messages(stage, manifest, data):
    path = stage / "messages.md"
    inventory = {(m["direction"], m["code"], m["name"]): m for m in data["messages.json"]}
    auth = {(m["direction"], m["code"]) for m in data["authentication.json"]}
    index = ["| Phase | Direction | Code | Message |", "| --- | --- | --- | --- |"]
    links = {}

    def entry(match):
        direction, code, name, phase = match.groups()
        key = direction, code
        m = inventory.pop((direction, code, name), None)
        require(m and m["name"] == name, f"messages.md duplicate or unknown entry {key} {name}")
        target = anchor(direction, name)
        require(re.fullmatch("[a-z]+-[a-z0-9]+", target) and target not in links.values(),
                f"messages.md invalid anchor {target}")
        links[name] = target
        index.append(f"| {phase} | {direction} | `{code}` | [{name}](#{target}) |")
        kind = "authentication" if key in auth else "messages"
        access = {"public": f"{direction}Parser.Parse or TryParse", "internal": "internal BackendParser",
                  "unregistered": "no general parser dispatch"}[m["parse"]]
        return (f"## {direction} {name}\n\n"
                f"`{code}` · [Parser and writer]({kind}-matrix.md#{target}) · {access} · "
                f"{m['write']} serialization\n\n"
                f"CLR type <xref:{m['symbol']}>\n\n"
                f"```text\n{m['hex']}\n```")

    body = re.sub(r"\{\{message:(\w+) (\S+) (\w+) ([^}\n]+)}}", entry, path.read_text(encoding="utf-8"))
    require(not inventory and "{{message:" not in body, f"messages.md missing reference for {list(inventory)}")
    path.write_text(body.replace("{{message-index}}", attribution(manifest) + "\n\n" + "\n".join(index)),
                    encoding="utf-8")
    return links
