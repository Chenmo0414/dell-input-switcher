#!/bin/bash
# Verify the packaged binary, without starting the menu bar or enumerating devices.
set -euo pipefail
cd "$(dirname "$0")/.."
out=mac/dist
app="Input Tandem.app"
archive="$out/Input-Tandem-macOS-arm64-preview.zip"
test -s "$out/$app/Contents/Resources/m1ddc-LICENSE.txt"
ditto -c -k --keepParent "$out/$app" "$archive"
tmp="$(mktemp -d)"
trap 'rm -rf -- "$tmp"' EXIT
ditto -x -k "$archive" "$tmp"
codesign --verify --strict --deep "$tmp/$app"
binary="$tmp/$app/Contents/MacOS/DisplaySwitch"
"$binary" --self-test
python3 ci/config_contract.py "$binary"
(cd "$out" && shasum -a 256 "$(basename "$archive")" > SHA256SUMS)
