"""Idempotently attach the tested data to the matching GitHub Release."""
import json
from pathlib import Path
import subprocess
import sys
from zipfile import ZipFile

from bundle import ARCHIVE, digest


def gh(*args):
    return subprocess.check_output(["gh", *args], text=True).strip()


def existing(endpoint):
    result = subprocess.run(["gh", "api", f"repos/{{owner}}/{{repo}}/{endpoint}"],
                            text=True, capture_output=True)
    if not result.returncode:
        return json.loads(result.stdout)
    if "HTTP 404" not in result.stderr:
        raise RuntimeError(result.stderr)
    return None


def tag_commit(api, tag):
    # A branch with the same name must not satisfy the tag check.
    ref = api(f"git/ref/tags/{tag}")
    if not ref:
        return None
    target = ref["object"]
    while target["type"] == "tag":
        target = api("git/tags/" + target["sha"])["object"]
    if target["type"] != "commit":
        raise ValueError(f"{tag} does not point to a commit")
    return target["sha"]


def publish(folder, commit, check_only=False):
    bundle = folder / ARCHIVE
    with ZipFile(bundle) as z:
        manifest = json.loads(z.read("manifest.json"))
    version = manifest["version"]
    if manifest["commit"] != commit:
        raise ValueError("The archive belongs to a different commit")
    tag = "v" + version
    target = tag_commit(existing, tag)
    if target and target != commit:
        raise ValueError(f"Conflicting release tag {tag}")
    release = existing(f"releases/tags/{tag}")
    if release and not target:
        raise ValueError(f"Missing tag for existing release {tag}")
    assets = [bundle, folder / (ARCHIVE + ".sha256"), folder / f"Pgnoli.{version}.nupkg"]
    if digest(assets[-1].read_bytes()) != manifest["packageSha256"]:
        raise ValueError("Package checksum mismatch")
    if assets[1].read_text().strip() != f"{digest(bundle.read_bytes())}  {ARCHIVE}":
        raise ValueError("Archive checksum mismatch")
    uploaded = {a["name"]: a["digest"] for a in release["assets"]} if release else {}
    for path in assets:
        if path.name in uploaded and uploaded[path.name] != "sha256:" + digest(path.read_bytes()):
            raise ValueError(f"Refusing to replace {tag}/{path.name}")
    if check_only:
        return
    if not release:
        options = ["--prerelease"] if "-" in version else ["--latest"]
        gh("release", "create", tag, "--target", commit, "--title", f"Pgnoli {version}",
           "--generate-notes", *options, *map(str, assets))
    else:
        for path in assets:
            if path.name not in uploaded:
                gh("release", "upload", tag, str(path))


if __name__ == "__main__":
    publish(Path("release"), sys.argv[1], "--check" in sys.argv)
