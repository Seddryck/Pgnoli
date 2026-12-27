from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from site_build import check_links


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
