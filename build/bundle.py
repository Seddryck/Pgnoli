"""Turn the pack and NUnit outputs from one build into a reproducible release."""
import hashlib
import json
from pathlib import Path
import re
import sys
from zipfile import ZipFile, ZipInfo

ARCHIVE = "pgnoli-compatibility.zip"
FILES = ("messages.json", "types.json", "authentication.json", "frameworks.json")
VERSION = r"[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?"
SHA = r"[0-9a-f]{40}"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def encode(value):
    return (json.dumps(value, sort_keys=True, indent=2, ensure_ascii=False) + "\n").encode()


def read_xml(stream):
    # The release job only imports archive constants and hashing helpers.
    from defusedxml.ElementTree import parse
    return parse(stream, forbid_dtd=True).getroot()


def package_info(path):
    with ZipFile(path) as package:
        with package.open("Pgnoli.nuspec") as stream:
            spec = read_xml(stream)
        version = spec.findtext(".//{*}version")
        targets = {p.split("/")[1] for p in package.namelist()
                   if re.fullmatch(r"lib/net\d+\.0/Pgnoli\.dll", p)}
        if not targets or spec.findtext(".//{*}id") != "Pgnoli":
            raise ValueError(f"{path}: expected Pgnoli package targets")
        for tfm in targets:
            package.getinfo(f"lib/{tfm}/Pgnoli.xml")
    return version, sorted(targets, key=lambda x: int(x[3:-2]))


def test_result(reports, suite, target):
    paths = list(reports.glob(f"{suite}_{target}_*.trx"))
    if not paths:
        return "missing"
    if len(paths) != 1:
        raise ValueError(f"Ambiguous reports for {suite} {target}")
    with paths[0].open("rb") as stream:
        counts = read_xml(stream).find(".//{*}Counters").attrib
    if int(counts["failed"]):
        return "failed"
    if int(counts["passed"]) and counts["passed"] == counts["total"]:
        return "passed"
    return "incomplete"


def collect(root, targets):
    frameworks = []
    baseline = None
    for target in targets:
        evidence = root / "evidence" / f"{target}.json"
        data = json.loads(evidence.read_bytes()) if evidence.exists() else {}
        runtime = data.pop("runtime", None)
        frameworks.append(dict(target=target, runtime=runtime,
                               **{s: test_result(root / "tests", s, target)
                                  for s in ("unit", "consumer")}))
        if data:
            if baseline and baseline != data:
                raise ValueError(f"{target}: capability inventory differs across targets")
            baseline = data
    if not baseline:
        raise ValueError("Missing CompatibilityTest evidence. Set PGNOLI_EVIDENCE before testing.")
    messages = baseline["messages"]
    auth = [dict(method=m["name"], code=m["code"], direction=m["direction"],
                 parse=m["parse"], write=m["write"], evidence=m["evidence"])
            for m in messages if ".Authentication." in m["symbol"]]
    return dict(zip(FILES, (messages, baseline["types"], auth, frameworks)))


def write_bundle(path, version, commit, package_hash, data):
    if not re.fullmatch(VERSION, version) or not re.fullmatch(SHA, commit):
        raise ValueError("Expected NuGet version and full Git commit")
    if set(data) != set(FILES) or not all(data.values()):
        raise ValueError("Incomplete compatibility inventory")
    contents = {name: encode(data[name]) for name in FILES}
    manifest = dict(format=1, version=version, commit=commit, packageSha256=package_hash,
                    files={k: digest(v) for k, v in contents.items()})
    contents["manifest.json"] = encode(manifest)
    path.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(path, "w") as archive:
        for name, value in contents.items():
            entry = ZipInfo(name)
            entry.create_system = 3
            entry.external_attr = 0o100644 << 16
            archive.writestr(entry, value)
    path.with_suffix(".zip.sha256").write_bytes(f"{digest(path.read_bytes())}  {ARCHIVE}\n".encode())


def generate(root, version, commit):
    package = root / "packages" / f"Pgnoli.{version}.nupkg"
    actual, targets = package_info(package)
    if actual != version:
        raise ValueError(f"Package version {actual} differs from {version}")
    inventory = collect(root, targets)
    path = root / "compatibility" / ARCHIVE
    write_bundle(path, version, commit, digest(package.read_bytes()), inventory)
    with ZipFile(path) as archive:
        if archive.testzip() or set(archive.namelist()) != {*FILES, "manifest.json"}:
            raise ValueError("Incomplete release archive")


if __name__ == "__main__":
    generate(Path("artifacts"), *sys.argv[1:])
