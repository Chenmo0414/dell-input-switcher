#!/bin/bash
# Generate both Windows ICO resources from the same assets used by macOS.
set -euo pipefail
cd "$(dirname "$0")/.."
tmp="$(mktemp -d)"
trap 'rm -f "$tmp/main.swift"; rmdir "$tmp"' EXIT
mkdir -p windows/assets
{
    echo 'import AppKit'
    sed -n '/private static func menuIcon()/,/^    }$/p' mac/DisplaySwitch.swift | sed 's/private static func/func/'
    cat ci/ico.swift
} > "$tmp/main.swift"
xcrun swift "$tmp/main.swift"
