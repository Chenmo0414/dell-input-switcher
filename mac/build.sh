#!/bin/bash
set -euo pipefail

cd "$(dirname "$0")"

if [[ $# -gt 1 || ( $# -eq 1 && "$1" != --preview ) ]]; then
    echo "用法：bash build.sh [--preview]" >&2
    exit 2
fi

if [[ "$(uname -m)" != arm64 ]]; then
    echo "请在 Apple 芯片 Mac 上构建。" >&2
    exit 1
fi

identity="-"
if [[ "${1:-}" != --preview ]]; then
    if [[ ! "${SIGNING_IDENTITY:-}" =~ ^[A-Fa-f0-9]{40}$ || ! "${SIGNING_TEAM:-}" =~ ^[A-Z0-9]{10}$ ]]; then
        echo "正式构建需固定的 Developer ID 证书指纹和团队。仅生成独立测试包请用 bash build.sh --preview。" >&2
        exit 2
    fi
    identity="$SIGNING_IDENTITY"
fi

if [[ -n "${M1DDC_PREFIX:-}" ]]; then
    helper="$M1DDC_PREFIX"
elif ! command -v brew >/dev/null || ! brew list --versions m1ddc >/dev/null; then
    echo "请先运行 brew install m1ddc。" >&2
    exit 1
else
    helper="$(brew --prefix m1ddc)"
fi

mkdir -p dist
staging="$(mktemp -d dist/.build.XXXXXX)"
trap 'rm -rf -- "$staging"' EXIT
app="$staging/Input Tandem.app"
mkdir -p "$app/Contents/"{MacOS,Helpers,Resources}

xcrun swiftc -parse-as-library -swift-version 6 -O -target arm64-apple-macos26.0 \
    DisplaySwitch.swift EasySwitch.swift Profile.swift -o "$app/Contents/MacOS/DisplaySwitch"
cp Info.plist "$app/Contents/"
cp ../shared-config/profiles.xml ../LICENSE ../THIRD_PARTY.md "$app/Contents/Resources/"
icons="$staging/AppIcon.iconset"
mkdir "$icons"
for size in 16 32 128 256 512; do
    base="$icons/icon_${size}x${size}"
    sips -Z "$size" ../assets/AppIcon.png --out "$base.png" >/dev/null
    sips -Z "$((size * 2))" ../assets/AppIcon.png --out "$base@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/AppIcon.icns"
cp "$helper/bin/m1ddc" "$app/Contents/Helpers/"
cp "$helper/LICENSE" "$app/Contents/Resources/m1ddc-LICENSE.txt"
codesign --force --sign "$identity" "$app/Contents/Helpers/m1ddc"
codesign --force --sign "$identity" "$app"
codesign --verify --strict --deep "$app"
if [[ "$identity" != "-" ]]; then
    rule="anchor apple generic and certificate leaf[subject.OU] = \"$SIGNING_TEAM\" and certificate leaf[field.1.2.840.113635.100.6.1.13] exists"
    codesign --verify "-R=$rule" "$app/Contents/Helpers/m1ddc"
    codesign --verify "-R=$rule and identifier \"local.dell-input-switch\"" "$app"
fi
"$app/Contents/MacOS/DisplaySwitch" --self-test
"$app/Contents/MacOS/DisplaySwitch" --validate-config ../shared-config/profiles.xml

# This is a build output only. Do not touch the user's installation or launch items.
destination="dist/Input Tandem.app"
if [[ -e "$destination" ]]; then
    if [[ "$identity" != "-" ]]; then
        previous=$(codesign -dr - "$destination" 2>&1 | sed -n 's/.*designated => //p')
        next=$(codesign -dr - "$app" 2>&1 | sed -n 's/.*designated => //p')
        [[ -n "$previous" && -n "$next" ]]
        codesign --verify "-R=$previous" "$app"
        codesign --verify "-R=$next" "$destination"
    fi
    prior=$(mktemp -d dist/previous.XXXXXX)
    mv "$destination" "$prior/"
fi
if ! mv "$app" "$destination"; then
    if [[ -n "${prior:-}" ]]; then mv "$prior/Input Tandem.app" "$destination"; fi
    exit 1
fi
printf '%s\n' "$PWD/$destination"
