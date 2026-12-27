"""Generate DocFX metadata from exactly the assemblies paired with the archive."""
import json
from pathlib import Path
import re
import shutil
import subprocess
from zipfile import ZipFile

from bundle import digest, package_info
from compatibility import attribution, require

PARSER = "Pgnoli.Messages.Frontend.FrontendParser"
BACKEND = "Pgnoli.Messages.Backend.BackendParser"
BACKEND_PARSE = BACKEND + ".Parse(System.Byte[],System.Int32,System.Int32@)"
PARSE = PARSER + ".Parse(System.Byte[],System.Int32,System.Int32@)"


def inputs(package, manifest, data, folder):
    require(digest(package.read_bytes()) == manifest["packageSha256"], "API package hash")
    version, targets = package_info(package)
    require(version == manifest["version"], "API package version")
    require(set(targets) == {f["target"] for f in data["frameworks.json"]}, "API package targets")
    with ZipFile(package) as z:
        for tfm in targets:
            path = folder / tfm
            path.mkdir(parents=True)
            for ext in ("dll", "xml"):
                name = f"lib/{tfm}/Pgnoli.{ext}"
                require(z.namelist().count(name) == 1, name)
                (path / f"Pgnoli.{ext}").write_bytes(z.read(name))
    return targets


def signatures(folder, public_backend):
    # ManagedReference lists declarations under items and external UIDs under references.
    members = {}
    for path in folder.glob("*.yml"):
        text = path.read_text(encoding="utf-8-sig").split("\nreferences:", 1)[0]
        for block in re.split(r"(?m)^\s*-\s+uid: ", text)[1:]:
            uid = block.splitlines()[0].strip("'\"")
            signature = re.search(r"(?m)^ +content: (.+)$", block)
            members[uid] = signature[1] if signature else uid
    require(PARSE in members, f"missing {PARSE} in {folder}")
    if public_backend:
        require(BACKEND_PARSE in members, f"missing {BACKEND_PARSE} in {folder}")
    else:
        require(BACKEND not in members, "internal parser in API")
    return members


def namespace_indexes(folder):
    # DocFX breadcrumbs also link to intermediate namespaces with no public types.
    namespaces = {path.stem for path in folder.glob("Pgnoli*.yml")
                  if re.search(r"(?m)^ +type: Namespace$", path.read_text(encoding="utf-8-sig"))}
    parents = {ns.rsplit(".", 1)[0] for ns in namespaces if "." in ns}
    require(namespaces, "DocFX did not produce namespace metadata")
    for parent in sorted(parents - namespaces):
        links = [f"* <xref:{child}>" for child in sorted(namespaces)
                 if child.startswith(parent + ".")]
        (folder / f"{parent}.md").write_text(
            f"# {parent} namespaces\n\n" + "\n".join(links) + "\n", encoding="utf-8")


def generate(stage, manifest, data, archive, download):
    root = stage.parent / "metadata"
    root.mkdir()
    name = "Pgnoli." + manifest["version"] + ".nupkg"
    if archive:
        package = archive.parent / name
    else:
        package = root / name
        package.write_bytes(download(name))
    targets = inputs(package, manifest, data, root)
    config = {"metadata": [
        {"src": [{"files": [f"{tfm}/Pgnoli.dll"]}], "dest": f"output/{tfm}",
         "disableGitFeatures": True, "shouldSkipMarkup": False}
        for tfm in targets]}
    config_path = root / "docfx.json"
    config_path.write_text(json.dumps(config), encoding="utf-8")
    subprocess.run(["dotnet", "docfx", "metadata", str(config_path)], check=True)
    public_backend = any(m["direction"] == "Backend" and m["parse"] == "public"
                         for m in data["messages.json"])
    symbols = {tfm: signatures(root / "output" / tfm, public_backend) for tfm in targets}
    primary = max(targets, key=lambda tfm: len(symbols[tfm]))
    shutil.copytree(root / "output" / primary, stage / "api")
    namespace_indexes(stage / "api")
    lines = ["# Public .NET API", "", attribution(manifest), "",
             f"Shared symbols appear once. The linked reference uses {primary}. "
             "Use search or the namespace tree to find a type and its overloads.", "",
             f"* [Parse a complete request](xref:{PARSE}) with <xref:{PARSER}>.",
             "* Copy bytes from <xref:Pgnoli.Messages.Message>.",
             "* Describe fields with <xref:Pgnoli.Messages.Backend.Query.RowDescription>.",
             "* Encode rows with <xref:Pgnoli.Messages.Backend.Query.DataRowSerializer>.",
             "* Resolve types with <xref:Pgnoli.Types.PgTypeRegistry>.", "",
             "## Framework differences", "", "Compared " + ", ".join(targets) + ".", ""]
    if public_backend:
        lines.insert(lines.index("## Framework differences") - 1,
                     f"* [Read a server reply](xref:{BACKEND_PARSE}) with <xref:{BACKEND}>.")
    differences = []
    for uid in sorted(set().union(*symbols.values())):
        groups = {}
        for tfm in targets:
            signature = symbols[tfm].get(uid, "absent")
            groups.setdefault(signature, []).append(tfm)
        if len(groups) > 1:
            differences.extend([f"### `{uid}`", ""])
            for signature, frameworks in groups.items():
                differences.append(f"* {', '.join(frameworks)} · `{signature}`")
            differences.append("")
    lines.extend(differences or ["All packaged targets expose the same documented signatures."])
    (stage / "reference.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
