from io import BytesIO
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from bundle import ARCHIVE, FILES, digest, encode
from compatibility import matrices, validate
from messages import render_messages
from api_reference import inputs, signatures, namespace_indexes, PARSE, BACKEND_PARSE


class ImportTest(unittest.TestCase):
    def setUp(self):
        message = dict(name="Ok", direction="Backend", symbol="Pgnoli.Messages.Backend.Authentication.Ok",
                       code="R/0", hex="520000000800000000", parse="public", write="public", evidence="wire fixture")
        ops = {"read": True, "write": True, "evidence": "round trip"}
        self.data = {
            "messages.json": [message],
            "authentication.json": [dict(method="Ok", direction="Backend", code="R/0",
                                         parse="public", write="public", evidence="wire fixture")],
            "types.json": [
                dict(name="interval", oid=1186, clr="Pgnoli.Types.PgInterval", size=16, modifier=-1,
                     isDefault=True, limitation="Calendar months preserved", text=ops, binary=ops),
                dict(name="bytea", oid=17, clr="System.Byte[]", size=-1, modifier=-1,
                     isDefault=True, limitation="", text=ops, binary=ops),
                dict(name="custom", oid=51000, clr="Example.Custom", size=4, modifier=-1,
                     isDefault=True, limitation="", binary=ops,
                     text={"read": False, "write": False, "evidence": "rejected"})],
            "frameworks.json": [dict(target="net8.0", runtime=None, unit="missing", consumer="missing")]
        }

    def pack(self, omit=None, extra=None, **changes):
        entries = {name: encode(self.data[name]) for name in FILES}
        manifest = dict(format=1, version="1.2.3", commit="a" * 40, packageSha256="a" * 64,
                        files={k: digest(v) for k, v in entries.items()})
        manifest.update(changes)
        entries["manifest.json"] = encode(manifest)
        buf = BytesIO()
        with ZipFile(buf, "w") as z:
            for name, value in entries.items():
                if name != omit:
                    z.writestr(name, value)
            if extra:
                z.writestr(extra, b"")
        raw = buf.getvalue()
        return raw, f"{digest(raw)}  {ARCHIVE}"

    def test_attribution_partial_and_unknown(self):
        manifest, data = validate(*self.pack(), "v1.2.3", "a" * 40)
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            matrices(root, manifest, data)
            self.assertEqual(len(list(root.glob("*.md"))), 4)
            for page in root.glob("*.md"):
                self.assertIn("1.2.3", page.read_text(encoding="utf-8"))
            types = (root / "types-matrix.md").read_text(encoding="utf-8")
            self.assertIn("Calendar months preserved", types)
            self.assertIn("System.Byte[]", types)
            self.assertIn("rejected", types.lower())
            self.assertIn("Unknown", (root / "frameworks-matrix.md").read_text(encoding="utf-8"))

    def test_message_coverage(self):
        manifest, data = validate(*self.pack())
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            page = root / "messages.md"
            entry = "{{message:Backend R/0 Ok Authentication}}"
            for bad in ("", entry * 2, entry.replace("Backend", "Frontend")):
                page.write_text(bad)
                with self.assertRaisesRegex(ValueError, "messages.md"):
                    render_messages(root, manifest, data)
            page.write_text(entry)
            self.assertEqual(render_messages(root, manifest, data), {"Ok": "backend-ok"})
            self.assertIn("BackendParser.Parse or TryParse", page.read_text())

    def test_public_reply_names_the_backend_parser(self):
        self.data["messages.json"][0]["parse"] = "public"
        self.data["authentication.json"][0]["parse"] = "public"
        manifest, data = validate(*self.pack())
        with TemporaryDirectory() as tmp:
            page = Path(tmp) / "messages.md"
            page.write_text("{{message:Backend R/0 Ok Authentication}}")
            render_messages(page.parent, manifest, data)
            self.assertIn("BackendParser.Parse", page.read_text(encoding="utf-8"))

    def test_reject_api_drift(self):
        manifest, data = validate(*self.pack())
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            package = root / "wrong.nupkg"
            package.write_bytes(b"mismatch")
            with self.assertRaisesRegex(ValueError, "API package hash"):
                inputs(package, manifest, data, root)
            (root / "parser.yml").write_text(f"items:\n- uid: {PARSE}\nreferences:\n- uid: other")
            self.assertEqual(list(signatures(root, False)), [PARSE])
            (root / "private.yml").write_text("items:\n- uid: Pgnoli.Messages.Backend.BackendParser")
            with self.assertRaisesRegex(ValueError, "internal parser"):
                signatures(root, False)
            with self.assertRaisesRegex(ValueError, "missing"):
                signatures(root, True)
            (root / "backend.yml").write_text(f"items:\n- uid: {BACKEND_PARSE}")
            self.assertIn(BACKEND_PARSE, signatures(root, True))

    def test_namespace_breadcrumbs_without_public_types(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "Pgnoli.Messages.Backend.Query.yml").write_text("items:\n- uid: Pgnoli.Messages.Backend.Query\n  type: Namespace\n")
            namespace_indexes(root)
            self.assertIn("<xref:Pgnoli.Messages.Backend.Query>", (root / "Pgnoli.Messages.Backend.md").read_text())

    def test_bad_inputs(self):
        raw, checksum = self.pack()
        for args in [(raw, "bad"), (raw, checksum, "v2.0.0"), (raw, checksum, None, "b" * 40),
                     self.pack(format=2), self.pack(files={}), self.pack(omit=FILES[0]),
                     self.pack(extra="../escape"), self.pack(extra="bad.json")]:
            with self.assertRaises(ValueError):
                validate(*args)
        with self.assertWarns(UserWarning):
            duplicate = self.pack(extra=FILES[1])
        with self.assertRaises(ValueError):
            validate(*duplicate)
        self.data["messages.json"] *= 2
        with self.assertRaises(ValueError):
            validate(*self.pack())
