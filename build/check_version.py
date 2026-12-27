"""Reject breaking fix subjects before the first stable major release."""

import os
import re
import subprocess
import sys


BREAKING_FIX = re.compile(r"^fix(?:\([\w\s-]*\))?!:", re.IGNORECASE)


def git(*args):
    return subprocess.check_output(["git", *args], encoding="utf-8").splitlines()


def check(pr_title=""):
    tags = git("tag", "--merged", "HEAD", "--sort=-version:refname")
    latest = next((tag for tag in tags if re.fullmatch(r"v\d+\.\d+\.\d+", tag)), None)
    if latest and not latest.startswith("v0."):
        return

    revisions = f"{latest}..HEAD" if latest else "HEAD"
    for line in git("log", "--format=%h %s", revisions):
        commit, _, subject = line.partition(" ")
        if BREAKING_FIX.match(subject):
            sys.exit(f"Commit {commit} uses a breaking fix (!), which is blocked before v1.0.0.")
    if BREAKING_FIX.match(pr_title):
        sys.exit("The pull request title uses a breaking fix (!), which is blocked before v1.0.0.")


if __name__ == "__main__":
    check(os.environ.get("PR_TITLE", ""))
