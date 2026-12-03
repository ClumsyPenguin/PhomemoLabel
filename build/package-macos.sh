#!/usr/bin/env bash
# Builds "Label Studio.app" and a .dmg. Usage: build/package-macos.sh <version> [rid]
# Needs: dotnet SDK, Xcode command line tools (swiftc), Homebrew libusb.
set -euo pipefail

VERSION="${1:?usage: package-macos.sh <version> [osx-arm64|osx-x64]}"
RID="${2:-osx-arm64}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
APP="$OUT/Label Studio.app"
ARCH="${RID#osx-}"

rm -rf "$OUT/publish" "$APP" "$OUT/dmg"
mkdir -p "$OUT"

dotnet publish "$ROOT/PhomemoLabel.csproj" -c Release -r "$RID" --self-contained \
  -p:Version="$VERSION" -o "$OUT/publish"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$OUT/publish/." "$APP/Contents/MacOS/"
# Bluetooth helper: built straight into the bundle (publish does not carry it).
swiftc -O "$ROOT/Native/btbridge.swift" -o "$APP/Contents/MacOS/btbridge"
test -f "$APP/Contents/MacOS/libusb-1.0.dylib" || { echo "libusb missing: brew install libusb"; exit 1; }

cp "$ROOT/assets/icon.icns" "$APP/Contents/Resources/AppIcon.icns"

BUILD="${VERSION%%-*}"
sed -e "s/__VERSION__/$VERSION/g" -e "s/__BUILD__/$BUILD/g" "$ROOT/build/Info.plist" > "$APP/Contents/Info.plist"

# Ad-hoc signature (no Apple Developer ID yet): users must right-click > Open on first launch.
codesign --force --deep --sign - "$APP"

mkdir -p "$OUT/dmg"
cp -R "$APP" "$OUT/dmg/"
ln -s /Applications "$OUT/dmg/Applications"
DMG="$OUT/LabelStudio-$VERSION-macos-$ARCH.dmg"
rm -f "$DMG"
hdiutil create -volname "Label Studio $VERSION" -srcfolder "$OUT/dmg" -ov -format UDZO "$DMG" >/dev/null
echo "$DMG"
