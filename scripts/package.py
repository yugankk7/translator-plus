"""Validate DalamudPackager output and generate a single-plugin custom feed."""
import argparse
import hashlib
import json
import re
import shutil
import time
import xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import ZipFile

REPO = "yugankk7/translator-plus"
PROJECT = Path("src/TLPlus")
ARCHIVE = PROJECT / "bin/Release/TLPlus/latest.zip"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def inspect(archive, version):
    with ZipFile(archive) as z:
        names = set(z.namelist())
        require(len(names) == len(z.namelist()) and z.testzip() is None, "Invalid ZIP")
        manifest = json.loads(z.read("TLPlus.json"))
        require(manifest["InternalName"] == "TLPlus" and manifest["DalamudApiLevel"] == 15
                and manifest["AssemblyVersion"] == version + ".0", "Unexpected plugin, API or version")
        deps = json.loads(z.read("TLPlus.deps.json"))
        target = deps["targets"][deps["runtimeTarget"]["name"]]
        require("TLPlus/" + version in target, "Dependency manifest version mismatch")
        libraries = {Path(path).name for lib in target.values() for path in lib.get("runtime", {})}
        require({"TLPlus.dll", "TLPlus.Core.dll", "ECommons.dll", "RebornMaterial.dll",
                 "System.Security.Cryptography.ProtectedData.dll"} <= libraries, "Missing runtime entry")
        require(names == libraries | {"TLPlus.json", "TLPlus.deps.json"} | (names & {"TLPlus.Core.pdb"}),
                "Missing dependencies or unexpected files")
        for dll in libraries:
            require(z.read(dll).startswith(b"MZ"), f"Invalid DLL: {dll}")
        return manifest


def package(archive, version, output, testing=False, tag=None):
    require(re.fullmatch(r"\d+\.\d+\.\d+", version), "Expected a three-part version")
    require(not tag or tag == "v" + version, "Tag must match the project version")
    require(not (testing and tag), "Cannot release a testing feed")
    manifest = inspect(archive, version)
    base = (f"https://raw.githubusercontent.com/{REPO}/tlplus-testing/v{version}" if testing else
            f"https://github.com/{REPO}/releases/download/v{version}")
    url = base + "/latest.zip"
    manifest.update(DownloadLinkInstall=url, DownloadLinkUpdate=url, DownloadLinkTesting=url,
                    LastUpdate=int(time.time()), IsHide=False, IsTestingExclusive=False)
    output.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(archive, output / "latest.zip")
    (output / "repo.json").write_text(json.dumps([manifest], indent=2) + "\n", encoding="utf-8")
    hashes = [f"{hashlib.sha256((output / file).read_bytes()).hexdigest()}  {file}\n"
              for file in ("latest.zip", "repo.json")]
    (output / "SHA256SUMS").write_text("".join(hashes), encoding="utf-8")
    print(f"Validated TL+ {version} for {url}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--testing", action="store_true")
    parser.add_argument("--tag")
    parser.add_argument("--output", type=Path, default=Path("dist"))
    args = parser.parse_args()
    version = ET.parse(PROJECT / "TLPlus.csproj").findtext("PropertyGroup/Version")
    package(ARCHIVE, version, args.output, args.testing, args.tag)
