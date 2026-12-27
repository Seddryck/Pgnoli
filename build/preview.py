"""Use a tested CI artifact for PRs before the first release or for library changes."""
import json
from pathlib import Path
import subprocess
import sys
import time

from bundle import ARCHIVE


def runs(*selector):
    output = subprocess.check_output(["gh", "run", "list", "--workflow", "ci.yml",
                                      *selector, "--json", "databaseId,status,conclusion,event"])
    return json.loads(output)


def fixture(head):
    # A docs-only PR has no library run. Prefer the published site inputs there.
    candidates = runs("--commit", head)
    if not candidates:
        releases = subprocess.check_output(["gh", "api", "repos/{owner}/{repo}/releases"])
        if any(not (r["draft"] or r["prerelease"]) for r in json.loads(releases)):
            return None
        candidates = runs("--branch", "main", "--status", "success")
    if not candidates:
        raise RuntimeError("No tested preview fixture. Run CI first or supply a local archive.")
    run = str(candidates[0]["databaseId"])
    directory = Path("artifacts/fixture")
    for _ in range(90):
        artifacts = json.loads(subprocess.check_output(
            ["gh", "api", f"repos/{{owner}}/{{repo}}/actions/runs/{run}/artifacts"]))
        if {"compatibility", "packages"} <= {a["name"] for a in artifacts["artifacts"]}:
            for name in ("compatibility", "packages"):
                subprocess.run(["gh", "run", "download", run, "-n", name, "-D", str(directory)], check=True)
            return directory / ARCHIVE
        state = subprocess.check_output(["gh", "run", "view", run, "--json", "status", "-q", ".status"])
        if state.strip() == b"completed":
            break
        time.sleep(10)
    raise RuntimeError(f"No compatibility fixture in CI run {run}. Check the build and rerun Pages.")


if __name__ == "__main__":
    path = fixture(sys.argv[1])
    subprocess.run([sys.executable, "build/site_build.py", *(["--archive", str(path)] if path else [])],
                   check=True)
