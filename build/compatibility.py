"""Validate all release inputs in memory before staging anything."""
import io
import json
from pathlib import Path
import re
import subprocess
from zipfile import ZipFile, ZIP_STORED, ZIP_DEFLATED

from bundle import ARCHIVE, FILES, SHA, VERSION, digest
from release import tag_commit

PROJECT = "https://github.com/Seddryck/Pgnoli"
HEX = r"[0-9a-f]{64}"
NAME = r"[A-Za-z][A-Za-z0-9]*"
ACCESS = ("public", "internal", "unregistered")
RESULTS = ("passed", "failed", "incomplete", "missing")


def require(ok, label):
    if not ok:
        raise ValueError(f"Invalid compatibility data: {label}")


def unique(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, f"duplicate JSON key {key}")
        result[key] = value
    return result


def matches(pattern, value):
    return isinstance(value, str) and re.fullmatch(pattern, value)


def check_rows(data):
    for name in FILES:
        rows = data[name]
        require(isinstance(rows, list) and rows and all(type(r) is dict for r in rows), name)
    seen = set()
    variants = []
    for m in data["messages.json"]:
        direction, code, name = m["direction"], m["code"], m["name"]
        identity = (direction, code, name) if (direction, code) == ("Frontend", "p") else (direction, code)
        require(direction in ("Frontend", "Backend") and identity not in seen
                and matches(r"[a-zA-Z0-9]|R/[0-9]+|[0-9A-F]{8}", code), identity)
        seen.add(identity)
        require(matches(NAME, name) and matches(rf"Pgnoli\.Messages\.{direction}\.\w+\.{name}", m["symbol"])
                and m["parse"] in ACCESS and m["write"] in ACCESS
                and m["evidence"] in ("wire fixture", "missing")
                and matches(r"(?:[0-9A-F]{2}){4,}", m["hex"]), name)
        frame = bytes.fromhex(m["hex"])
        prefix = int(len(code) != 8)
        require(len(frame) == prefix + int.from_bytes(frame[prefix:prefix+4], "big")
                and (frame[0] == ord(code[0]) if prefix else m["hex"][8:16] == code), name)
        if code.startswith("R/"):
            require(len(frame) >= 9 and int.from_bytes(frame[5:9], "big") == int(code[2:]), name)
        if ".Authentication." in m["symbol"]:
            variants.append(dict(method=name, **{k: m[k] for k in ("code", "direction", "parse", "write", "evidence")}))
    require(variants == data["authentication.json"], "authentication variants disagree with messages")
    for t in data["types.json"]:
        oid = t["oid"]
        require(type(oid) is int and oid > 0 and oid not in seen and matches(NAME + r"(?:\[\])?", t["name"])
                and matches(r"[\w.]+(?:\[\])?", t["clr"]) and type(t["isDefault"]) is bool
                and type(t["size"]) is int and type(t["modifier"]) is int
                and matches(r"[\w ,().-]*", t["limitation"]), f"OID {oid}")
        seen.add(oid)
        for key in ("text", "binary"):
            ops = t[key]
            require(type(ops) is dict and type(ops["read"]) is bool and type(ops["write"]) is bool
                    and ops["evidence"] in ("round trip", "rejected", "missing"), f"{oid} {key}")
    for f in data["frameworks.json"]:
        require(matches(r"net\d+\.0", f["target"]) and f["target"] not in seen
                and (f["runtime"] is None or type(f["runtime"]) is int and f["runtime"] > 0)
                and f["unit"] in RESULTS and f["consumer"] in RESULTS, "framework evidence")
        seen.add(f["target"])


def validate(raw, checksum, tag=None, commit=None):
    require(checksum.strip() == f"{digest(raw)}  {ARCHIVE}", "archive checksum")
    expected = {*FILES, "manifest.json"}
    with ZipFile(io.BytesIO(raw)) as z:
        require(len(z.infolist()) == len(expected) and set(z.namelist()) == expected,
                "missing, duplicate or unsafe archive entry")
        for entry in z.infolist():
            require(entry.orig_filename == entry.filename and entry.file_size <= 4_000_000
                    and entry.compress_type in (ZIP_STORED, ZIP_DEFLATED)
                    and (entry.external_attr >> 28) in (0, 8), entry.filename)
        contents = {key: z.read(key) for key in expected}
    manifest = json.loads(contents.pop("manifest.json"), object_pairs_hook=unique)
    require(type(manifest["format"]) is int and manifest["format"] == 1, "unsupported manifest format")
    require(matches(VERSION, manifest["version"]) and (tag is None or tag == "v" + manifest["version"]),
            "release tag / package version")
    require(matches(SHA, manifest["commit"]) and (commit is None or commit == manifest["commit"]),
            "source commit")
    require(matches(HEX, manifest["packageSha256"]) and
            manifest["files"] == {k: digest(v) for k, v in contents.items()}, "file digests")
    data = {k: json.loads(v, object_pairs_hook=unique) for k, v in contents.items()}
    check_rows(data)
    return manifest, data


def github(path, binary=False):
    output = subprocess.check_output(["gh", "api", "repos/Seddryck/Pgnoli/" + path,
                                     "-H", "Accept: application/octet-stream" if binary
                                     else "Accept: application/vnd.github+json"])
    return output if binary else json.loads(output)


def resolve(archive=None, checksum=None):
    if archive:
        sidecar = checksum or Path(str(archive) + ".sha256")
        return validate(archive.read_bytes(), sidecar.read_text()), None
    if checksum:
        raise ValueError("--checksum requires --archive")
    release = github("releases/latest")
    tag = release["tag_name"]
    require(matches(r"v\d+\.\d+\.\d+", tag), "expected stable vX.Y.Z release")
    commit = tag_commit(github, tag)
    require(commit, f"missing release tag {tag}")
    assets = {a["name"]: a["id"] for a in release["assets"]}

    def download(name):
        require(name in assets, f"{tag} has no {name}")
        return github(f"releases/assets/{assets[name]}", binary=True)

    validated = validate(download(ARCHIVE), download(ARCHIVE + ".sha256").decode(), tag, commit)
    return validated, download


def attribution(manifest):
    commit = manifest["commit"]
    return f"Pgnoli **{manifest['version']}** · [Source {commit[:8]}]({PROJECT}/commit/{commit})"


def table(stage, manifest, name, title, labels, rows):
    content = [f"# {title}", "", attribution(manifest), "", "| " + " | ".join(labels) + " |",
               "|" + " --- |" * len(labels)]
    for anchor, fields in rows:
        cells = " | ".join(str(f) for f in fields)
        content.append(f'| <a id="{anchor}"></a>{cells} |')
    (stage / f"{name}.md").write_text("\n".join(content) + "\n", encoding="utf-8")


def matrices(stage, manifest, data):
    for key, label in (("messages", "Protocol messages"), ("authentication", "Authentication")):
        field = "name" if key == "messages" else "method"
        table(stage, manifest, key + "-matrix", label,
              ["Message", "Direction", "Code", "Parser", "Write", "Evidence"],
              ((r["direction"].lower() + "-" + r[field].lower(),
                [f"[{r[field]}](messages.md#{r['direction'].lower()}-{r[field].lower()})", r["direction"], f"`{r['code']}`", r["parse"], r["write"], r["evidence"]])
               for r in data[key + ".json"]))

    def operations(ops):
        return ["Yes" if ops[k] else "No" for k in ("read", "write")] + [ops["evidence"]]

    table(stage, manifest, "types-matrix", "PostgreSQL types",
          ["Type", "OID", "CLR", "CLR default", "Text read", "Text write", "Text test",
           "Binary read", "Binary write", "Binary test", "Limits"],
          ((f"oid-{t['oid']}", [f"[{t['name']}](types.md#choose-a-family)", t["oid"], t["clr"], "Yes" if t["isDefault"] else "No",
                               *operations(t["text"]), *operations(t["binary"]), t["limitation"] or "—"])
           for t in data["types.json"]))
    table(stage, manifest, "frameworks-matrix", ".NET compatibility",
          ["Packaged target", "Observed runtime major", "Unit suite", "Consumer suite"],
          ((f["target"].replace(".", "-"), [f["target"], f["runtime"] or "Unknown",
                                           f["unit"], f["consumer"]]) for f in data["frameworks.json"]))
