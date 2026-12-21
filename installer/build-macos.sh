#!/bin/bash
# Builds walk.app and a disk image of it, on a Mac: installer/build-macos.sh [arm64|x64]
# The app is signed for this Mac only. To give it to others, sign it with a Developer ID and notarise it.
set -euo pipefail

architecture="${1:-arm64}"
repository="$(cd "$(dirname "$0")/.." && pwd)"
if ! command -v dotnet > /dev/null || ! dotnet --list-sdks | grep -Eq '^(1[0-9]|[2-9][0-9])\.'; then
    echo "walk needs the .NET 10 SDK or later to build. Install it from https://dotnet.microsoft.com/download and try again." >&2
    exit 1
fi
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repository/Directory.Build.props")"
output="$repository/artifacts/macos-$architecture"
app="$output/walk.app"

rm -rf "$output"
for project in Walk.App Walk.Cli; do
    dotnet publish "$repository/src/$project/$project.csproj" \
        --configuration Release \
        --runtime "osx-$architecture" \
        --self-contained \
        -p:Version="$version" \
        --output "$app/Contents/MacOS"
done

# The icon at every size macOS asks for.
iconset="$output/walk.iconset"
mkdir -p "$iconset" "$app/Contents/Resources"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$repository/assets/walk.png" --out "$iconset/icon_${size}x${size}.png" > /dev/null
    sips -z "$((size * 2))" "$((size * 2))" "$repository/assets/walk.png" --out "$iconset/icon_${size}x${size}@2x.png" > /dev/null
done
iconutil --convert icns "$iconset" --output "$app/Contents/Resources/walk.icns"
rm -rf "$iconset"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>walk</string>
    <key>CFBundleDisplayName</key><string>walk</string>
    <key>CFBundleIdentifier</key><string>com.joewittmer.walk</string>
    <key>CFBundleExecutable</key><string>walk</string>
    <key>CFBundleIconFile</key><string>walk</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>${version%.*}</string>
    <key>CFBundleVersion</key><string>$version</string>
    <key>LSMinimumSystemVersion</key><string>14.0</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

codesign --force --deep --sign - "$app"

# The disk image holds the app beside a link to Applications, to drag it there.
staging="$output/dmg"
mkdir -p "$staging"
cp -R "$app" "$staging/"
ln -s /Applications "$staging/Applications"
hdiutil create -volname walk -srcfolder "$staging" -ov -format UDZO "$output/walk-$version-macos-$architecture.dmg"
rm -rf "$staging"
