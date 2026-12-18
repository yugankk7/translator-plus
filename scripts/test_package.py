import json
import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

from package import ARCHIVE, package


class PackageTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        with ZipFile(ARCHIVE) as z:
            self.version = json.loads(z.read("TLPlus.json"))["AssemblyVersion"].removesuffix(".0")

    def test_routes(self):
        for testing in (True, False):
            package(ARCHIVE, self.version, self.root, testing)
            manifest, = json.loads((self.root / "repo.json").read_text())
            base = "tlplus-testing" if testing else "releases/download"
            link = manifest["DownloadLinkInstall"]
            self.assertTrue(link.endswith(f"/{base}/v{self.version}/latest.zip"))
            self.assertEqual(link, manifest["DownloadLinkUpdate"])
            self.assertEqual(ARCHIVE.read_bytes(), (self.root / "latest.zip").read_bytes())

    def test_reject_wrong_tag(self):
        with self.assertRaises(ValueError):
            package(ARCHIVE, self.version, self.root, tag="v999")

    def test_reject_missing_or_unexpected_files(self):
        for omit in ("ECommons.dll", "RebornMaterial.dll", "TLPlus.Core.dll", None):
            path = self.root / "bad.zip"
            with ZipFile(ARCHIVE) as src, ZipFile(path, "w") as dst:
                for name in src.namelist():
                    if name != omit:
                        dst.writestr(name, src.read(name))
                if not omit:
                    dst.writestr("config.json", "{}")
            with self.assertRaises(ValueError):
                package(path, self.version, self.root)


if __name__ == "__main__":
    unittest.main()
