from pathlib import Path
import os
import subprocess
import sys
import tempfile
import unittest

SCRIPT = Path(__file__).with_name("check_version.py").resolve()


class VersionGuardTest(unittest.TestCase):
    def setUp(self):
        repo = tempfile.TemporaryDirectory()
        self.addCleanup(repo.cleanup)
        self.root = repo.name
        self.git("init", "-q")
        self.commit("fix!: already released")
        self.git("tag", "v0.1.33")

    def git(self, *args):
        subprocess.run(["git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid",
                        "-c", "commit.gpgsign=false", *args], cwd=self.root, check=True)

    def commit(self, subject):
        self.git("commit", "-q", "--allow-empty", "-m", subject)

    def guard(self, title=""):
        return subprocess.run([sys.executable, SCRIPT], cwd=self.root, capture_output=True,
                              text=True, env={**os.environ, "PR_TITLE": title})

    def test_checks_every_unreleased_commit(self):
        self.commit("fix!: changed behavior")
        self.commit("fix: follow-up")
        self.assertIn("blocked before v1.0.0", self.guard().stderr)

    def test_prerelease_does_not_unlock_scoped_fixes(self):
        self.git("tag", "v1.0.0-beta.1")
        self.commit("Fix(parser)!: changed behavior")
        self.assertIn("blocked before v1.0.0", self.guard().stderr)

    def test_allows_other_subjects_and_ignores_released_history(self):
        self.commit("fix: ordinary fix")
        self.commit("feat!: intentional major release")
        self.assertEqual(self.guard().returncode, 0)

    def test_checks_squash_title(self):
        self.assertIn("pull request title", self.guard("fix!: change").stderr)

    def test_stable_major_unlocks_fixes(self):
        self.git("tag", "v1.0.0")
        self.commit("fix!: changed behavior")
        self.assertEqual(self.guard("fix(api)!: change").returncode, 0)
