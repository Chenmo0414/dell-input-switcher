#!/bin/bash
set -euo pipefail
source_dir="$(cd "$(dirname "$0")/../mac" && pwd)"
resources="$(cd "$1" && pwd)"
partial="$(cd "$(dirname "$2")" && pwd)/$(basename "$2")"
xcrun actool --compile "$resources" --platform macosx --target-device mac \
    --minimum-deployment-target 26.0 --app-icon AppIcon \
    --output-partial-info-plist "$partial" --output-format human-readable-text \
    --warnings --notices "$source_dir/AppIcon.icon"
for key in CFBundleIconName CFBundleIconFile; do
    test "$(plutil -extract "$key" raw "$partial")" = "$(plutil -extract "$key" raw "$source_dir/Info.plist")"
done
test -s "$resources/AppIcon.icns"
xcrun assetutil -Z "$resources/Assets.car"
