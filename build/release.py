"""Idempotently attach the tested data to the matching GitHub Release."""
import argparse
import json
from pathlib import Path
import subprocess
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


def reserve_tag(tag, commit):
    try:
        gh("api", "repos/{owner}/{repo}/git/refs", "-f", f"ref=refs/tags/{tag}", "-f", f"sha={commit}")
    except subprocess.CalledProcessError:
        # A concurrent creator is safe only if it reserved the same commit.
        if tag_commit(existing, tag) != commit:
            raise
        return
    if tag_commit(existing, tag) != commit:
        raise ValueError(f"Failed to verify reserved tag {tag}")


def verified_assets(folder, commit, reserve_version):
    bundle = folder / ARCHIVE
    with ZipFile(bundle) as z:
        manifest = json.loads(z.read("manifest.json"))
    version = manifest["version"]
    if reserve_version is not None and version != reserve_version:
        raise ValueError(f"Version changed after packaging: built {version}, calculated {reserve_version}")
    if manifest["commit"] != commit:
        raise ValueError("The archive belongs to a different commit")
    package = folder / f"Pgnoli.{version}.nupkg"
    checksum = folder / (ARCHIVE + ".sha256")
    if digest(package.read_bytes()) != manifest["packageSha256"]:
        raise ValueError("Package checksum mismatch")
    if checksum.read_text().strip() != f"{digest(bundle.read_bytes())}  {ARCHIVE}":
        raise ValueError("Archive checksum mismatch")
    if reserve_version is not None:
        expected = {f"{name}.{version}.nupkg" for name in ("Pgnoli", "Pgnoli.Server")}
        packages = {path.name for path in folder.glob("*.nupkg")}
        if packages != expected:
            raise ValueError(f"Expected {sorted(expected)}, found {sorted(packages)}")
    return version, [bundle, checksum, package]


def missing_assets(tag, release, assets):
    uploaded = {a["name"]: a["digest"] for a in release["assets"]}
    missing = []
    for path in assets:
        if path.name not in uploaded:
            missing.append(path)
        elif uploaded[path.name] != "sha256:" + digest(path.read_bytes()):
            raise ValueError(f"Refusing to replace {tag}/{path.name}")
    return missing


def release_state(tag, commit):
    target = tag_commit(existing, tag)
    if target and target != commit:
        raise ValueError(f"Conflicting release tag {tag}")
    release = existing(f"releases/tags/{tag}")
    if release and not target:
        raise ValueError(f"Missing tag for existing release {tag}")
    return target, release


def publish(folder, commit, reserve_version=None):
    version, assets = verified_assets(folder, commit, reserve_version)
    tag = "v" + version
    target, release = release_state(tag, commit)
    if release:
        assets = missing_assets(tag, release, assets)
    if reserve_version is not None:
        if not target:
            reserve_tag(tag, commit)
        return
    if not target:
        raise ValueError(f"Missing reserved tag {tag}")
    if not release:
        options = ["--prerelease"] if "-" in version else ["--latest"]
        gh("release", "create", tag, "--verify-tag", "--title", f"Pgnoli {version}",
           "--generate-notes", *options, *map(str, assets))
    else:
        for path in assets:
            gh("release", "upload", tag, str(path))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("commit")
    parser.add_argument("--reserve", metavar="VERSION")
    args = parser.parse_args()
    publish(Path("release"), args.commit, args.reserve)
