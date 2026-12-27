#!/bin/bash
# Rebuild v4 artwork, including both README previews, using Xcode 26 or later.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p windows/assets mac/Resources assets
xcrun swift ci/ico.swift
python3 - <<'PY'
from pathlib import Path
from tempfile import TemporaryDirectory
import shutil
import subprocess

with TemporaryDirectory() as temp:
    root = Path(temp)
    subprocess.run(["bash", "ci/mac-icon.sh", temp, str(root / "partial.plist")], check=True)
    subprocess.run(["iconutil", "-c", "iconset", str(root / "AppIcon.icns")], check=True)
    shutil.copyfile(root / "AppIcon.iconset/icon_128x128@2x.png", "assets/AppIcon.png")
PY
