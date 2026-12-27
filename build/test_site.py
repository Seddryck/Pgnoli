from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from site_build import check_links
from snippets import expand
from diagrams import diagram, render_exchanges


class SampleTest(unittest.TestCase):
    def test_require_exactly_one_nonempty_sample(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            page = root / "guide.md"
            body = "// sample:answer\n    return 42;\n// end-sample\n"
            for value in ("", body * 2, body.replace("return 42;", "")):
                (root / "Example.cs").write_text(value)
                page.write_text("{{sample:answer}}")
                with self.assertRaisesRegex(ValueError, "guide.md.*answer"):
                    expand(root, root)
            (root / "Example.cs").write_text(body)
            expand(root, root)
            self.assertIn("```csharp\nreturn 42;\n```", page.read_text())


class DiagramTest(unittest.TestCase):
    def test_preview_uses_handwritten_directions_without_release_links(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "messages.md").write_text("{{message:Backend Z ReadyForQuery Startup}}")
            page = root / "queries.md"
            page.write_text("{{sequence:ReadyForQuery}}")
            self.assertEqual(render_exchanges(root, link=False), ["queries"])
            self.assertIn("Pgnoli server → Client", page.read_text(encoding="utf-8"))
            self.assertNotIn("href", page.read_text(encoding="utf-8"))

    def test_simple_exchange_order_and_keyboard_links(self):
        names = "Query RowDescription DataRow CommandComplete ReadyForQuery"
        anchors = {n: ("frontend-" if n == "Query" else "backend-") + n.lower() for n in names.split()}
        html = diagram(names, anchors)
        self.assertIn("<ol ", html)
        self.assertEqual(html.count('<a href="messages.md#'), 5)
        self.assertEqual(html.count("Pgnoli server → Client"), 4)
        offsets = [html.index("#" + a) for a in anchors.values()]
        self.assertEqual(offsets, sorted(offsets))
        with self.assertRaisesRegex(ValueError, "Unknown"):
            diagram("Query Unknown", anchors)


class LinkTest(unittest.TestCase):
    def test_project_base_and_fragments(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "design.html").write_text('<h1 id="ok">Design</h1>')
            (root / "toc.html").write_text('<a href="design.html">Design</a>')
            for url in ("design.html#ok", "/Pgnoli/design.html#ok"):
                (root / "index.html").write_text(f'<a href="{url}">Read</a>')
                check_links(root)
            for url in ("design.html#typo", "/design.html", "missing.png", "../bad.html"):
                (root / "index.html").write_text(f'<a href="{url}">Read</a>')
                with self.assertRaisesRegex(ValueError, "index.html"):
                    check_links(root)
