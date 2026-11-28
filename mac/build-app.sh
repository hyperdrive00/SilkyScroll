#!/bin/bash
# Builds SilkyScroll.app (universal: Apple silicon + Intel), signs it ad hoc and zips it.
#   bash mac/build-app.sh                 version 1.0.9
#   VERSION=1.2.3 bash mac/build-app.sh   another version (a leading "v" is dropped)
# Output: mac/build/SilkyScroll.app and mac/build/SilkyScroll-mac.zip
set -euo pipefail
cd "$(dirname "$0")"

VERSION="${VERSION:-1.0.9}"
VERSION="${VERSION#v}"
BUILD_NUMBER="${BUILD_NUMBER:-1}"
OUT=build
APP="$OUT/SilkyScroll.app"
ZIP="$OUT/SilkyScroll-mac.zip"

swift build -c release --arch arm64 --arch x86_64
BIN_DIR="$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)"

rm -rf "$APP" "$ZIP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN_DIR/SilkyScroll" "$APP/Contents/MacOS/SilkyScroll"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key>
    <string>en</string>
    <key>CFBundleLocalizations</key>
    <array>
        <string>en</string>
        <string>zh-Hans</string>
    </array>
    <key>CFBundleExecutable</key>
    <string>SilkyScroll</string>
    <key>CFBundleIdentifier</key>
    <string>io.github.silkyscroll</string>
    <key>CFBundleInfoDictionaryVersion</key>
    <string>6.0</string>
    <key>CFBundleName</key>
    <string>SilkyScroll</string>
    <key>CFBundleDisplayName</key>
    <string>SilkyScroll</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>${VERSION}</string>
    <key>CFBundleVersion</key>
    <string>${BUILD_NUMBER}</string>
    <key>LSMinimumSystemVersion</key>
    <string>13.0</string>
    <key>LSUIElement</key>
    <true/>
    <key>LSApplicationCategoryType</key>
    <string>public.app-category.utilities</string>
    <key>NSHighResolutionCapable</key>
    <true/>
    <key>NSPrincipalClass</key>
    <string>NSApplication</string>
    <key>NSHumanReadableCopyright</key>
    <string>Copyright © 2026 the SilkyScroll contributors. Open source.</string>
</dict>
</plist>
PLIST
printf 'APPL????' > "$APP/Contents/PkgInfo"
plutil -lint "$APP/Contents/Info.plist"

codesign --force --deep -s - "$APP"
codesign --verify --verbose "$APP"
lipo -info "$APP/Contents/MacOS/SilkyScroll"

ditto -c -k --keepParent "$APP" "$ZIP"
echo "Built $ZIP"
