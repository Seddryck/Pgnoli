from pathlib import Path
from tempfile import TemporaryDirectory
import json
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from defusedxml.common import DTDForbidden

from bundle import ARCHIVE, FILES, digest, package_info, test_result, write_bundle
from release import publish


class ReleaseTest(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.archive = self.root / ARCHIVE
        self.package = self.root / "Pgnoli.1.2.3.nupkg"
        self.package.write_bytes(b"fixture")
        self.commit = "a" * 40
        self.make()

    def make(self):
        write_bundle(self.archive, "1.2.3", self.commit, digest(self.package.read_bytes()),
                     {file: [{"fixture": True}] for file in FILES})

    def test_reject_dtd_in_package_and_results(self):
        xml = '<!DOCTYPE root [<!ENTITY item "ignored">]><root>&item;</root>'
        with ZipFile(self.package, "w") as package:
            package.writestr("Pgnoli.nuspec", xml)
        with self.assertRaises(DTDForbidden):
            package_info(self.package)
        (self.root / "unit_net8.0_run.trx").write_bytes(xml.encode("utf-16"))
        with self.assertRaises(DTDForbidden):
            test_result(self.root, "unit", "net8.0")

    def test_deterministic_and_complete(self):
        expected = self.archive.read_bytes()
        self.make()
        self.assertEqual(expected, self.archive.read_bytes())
        with ZipFile(self.archive) as z:
            hashes = json.loads(z.read("manifest.json"))["files"]
            self.assertEqual(set(hashes), set(FILES))
            for path, value in hashes.items():
                self.assertEqual(digest(z.read(path)), value)
        self.assertEqual(test_result(self.root, "unit", "net8.0"), "missing")

    @patch("release.gh")
    @patch("release.existing")
    def test_preflight_retry_and_conflicts(self, existing, gh):
        tag = {"object": {"type": "commit", "sha": self.commit}}
        assets = [{"name": p.name, "digest": "sha256:" + digest(p.read_bytes())}
                  for p in self.root.iterdir()]
        existing.side_effect = [None, None, tag, {"assets": assets}]
        publish(self.root, self.commit, check_only=True)
        publish(self.root, self.commit)
        gh.assert_not_called()
        existing.side_effect = [tag, {"assets": assets[1:]}, {"object": {"type": "commit", "sha": "b" * 40}}]
        publish(self.root, self.commit)
        gh.assert_called_once_with("release", "upload", "v1.2.3", str(self.root / assets[0]["name"]))
        with self.assertRaisesRegex(ValueError, "Conflicting"):
            publish(self.root, self.commit)
        assets[0]["digest"] = "changed"
        existing.side_effect = [tag, {"assets": assets}]
        with self.assertRaisesRegex(ValueError, "Refusing"):
            publish(self.root, self.commit)

    def test_release_refreshes_pages_only_after_publish(self):
        pages = Path(".github/workflows/pages.yml").read_text()
        self.assertIn("  workflow_call:", pages)
        self.assertNotIn("  workflow_run:", pages)
        refresh = Path(".github/workflows/ci.yml").read_text().split("\n  refresh-site:\n")[1]
        self.assertIn("needs: publish", refresh)
        self.assertIn("uses: ./.github/workflows/pages.yml", refresh)
        self.assertNotIn("contents: write", refresh)

    @patch("release.gh")
    @patch("release.existing")
    def test_new_release_and_annotated_tag(self, existing, gh):
        existing.side_effect = [None, None]
        publish(self.root, self.commit)
        self.assertEqual(existing.call_args_list[0].args[0], "git/ref/tags/v1.2.3")
        self.assertEqual(gh.call_args.args[:5], ("release", "create", "v1.2.3", "--target", self.commit))
        self.assertIn("--latest", gh.call_args.args)
        existing.side_effect = [{"object": {"type": "tag", "sha": "c" * 40}},
                                {"object": {"type": "commit", "sha": self.commit}}, None]
        publish(self.root, self.commit, check_only=True)
        self.assertEqual(gh.call_count, 1)

    def test_only_main_push_can_publish(self):
        ci = Path(".github/workflows/ci.yml").read_text()
        build, release = ci.split("\n  publish:\n")
        self.assertNotIn("contents: write", build)
        for condition in ("github.event_name == 'push'", "github.ref == 'refs/heads/main'",
                          "github.repository == 'Seddryck/Pgnoli'", "vars.NUGET_USER != ''"):
            self.assertIn(condition, release.split("runs-on:")[0])
        self.assertLess(release.index("dotnet nuget push"), release.rindex("python build/release.py"))
