#!/usr/bin/env python3
"""Makes the files and the text of a release from the built latest.zip and CHANGELOG.md.

Usage: tools/release-files.py latest.zip folder notes.md
"""
import hashlib
import json
import re
import shutil
import sys
import zipfile
from pathlib import Path
from time import time

REPOSITORY = "https://github.com/Droxous/TirelessBoss"
# Always the newest release, so the address in Dalamud's settings never changes.
DOWNLOAD = f"{REPOSITORY}/releases/latest/download/latest.zip"

TEXT = """{notes}

## Installation

1. Type `/xlsettings` in the game and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this address, click **+**, then save:
   `{repository}/releases/latest/download/repo.json`
3. Type `/xlplugins`, disable **Boss Mod**, then search for **Tireless Boss** and install it.

Based on [Boss Mod](https://github.com/awgil/ffxiv_bossmod) by veyn, xan and contributors. Licensed under BSD-3-Clause. The [source of this version]({repository}/tree/v{version}) is public.
"""

if __name__ == "__main__":
    root = Path(__file__).parent.parent
    archive, folder, text = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
    folder.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(archive) as file:
        manifest = json.loads(file.read("TirelessBoss.json").decode("utf-8-sig"))
    version = manifest["AssemblyVersion"]
    section = re.search(rf"^## {re.escape(version)}\n(.*?)(?=^## |\Z)", (root / "CHANGELOG.md").read_text(encoding="utf-8"), re.M | re.S)
    if section is None:
        sys.exit(f"CHANGELOG.md has no section for {version}")
    notes = section[1].strip()
    text.write_text(TEXT.format(notes=notes, repository=REPOSITORY, version=version), encoding="utf-8")
    entry = {
        **manifest,
        "Changelog": notes,
        "LastUpdate": str(int(time())),
        "DownloadLinkInstall": DOWNLOAD,
        "DownloadLinkUpdate": DOWNLOAD,
        "DownloadLinkTesting": DOWNLOAD,
        "IsHide": False,
        "IsTestingExclusive": False,
        "DownloadCount": 0,
    }
    shutil.copyfile(archive, folder / "latest.zip")
    shutil.copyfile(root / "icon.png", folder / "icon.png")
    (folder / "latest.zip.sha256").write_text(f"{hashlib.sha256(archive.read_bytes()).hexdigest()}  latest.zip\n")
    (folder / "repo.json").write_text(json.dumps([entry], indent=2, ensure_ascii=False), encoding="utf-8")
