#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"
test "$(uname -m)" = arm64
temp="$(mktemp -d)"
mount="$temp/mount"
cleanup() {
    if [[ -d "$mount/Playlist Audio Downloader.app" ]]; then
        hdiutil detach "$mount" -force -quiet || return
    fi
    rm -rf "$temp"
}
trap cleanup EXIT

app="$temp/stage/Playlist Audio Downloader.app"
contents="$app/Contents"
resources="$contents/Resources"
mkdir -p "$contents/MacOS" "$resources" "$mount" dist
dotnet publish PlaylistAudioDownloader.Mac.csproj -c Release -r osx-arm64 --self-contained true -o "$contents/MacOS"

cat > "$contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleExecutable</key><string>PlaylistAudioDownloader</string>
    <key>CFBundleIdentifier</key><string>dev.dac.playlist-audio-downloader</string>
    <key>CFBundleName</key><string>Playlist Audio Downloader</string>
    <key>CFBundleDisplayName</key><string>Playlist Audio Downloader</string>
    <key>CFBundleShortVersionString</key><string>1.3.0</string>
    <key>CFBundleVersion</key><string>1.3.2</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleIconFile</key><string>PlaylistAudioDownloader.icns</string>
    <key>LSMinimumSystemVersion</key><string>14.0</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
plutil -lint "$contents/Info.plist"

iconset="$temp/PlaylistAudioDownloader.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" mac-icon.png --out "$iconset/icon_${size}x${size}.png" >/dev/null
    double=$((size * 2))
    sips -z "$double" "$double" mac-icon.png --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$resources/PlaylistAudioDownloader.icns"
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"

dmg="Playlist-Audio-Downloader-1.3.0-preview.2-macos-arm64.dmg"
ln -s /Applications "$temp/stage/Applications"
hdiutil create -ov -quiet -volname "Playlist Audio Downloader" -srcfolder "$temp/stage" -format UDZO "dist/$dmg"
hdiutil verify "dist/$dmg"
hdiutil attach -quiet -readonly -nobrowse -mountpoint "$mount" "dist/$dmg"

mounted="$mount/Playlist Audio Downloader.app"
exe="$mounted/Contents/MacOS/PlaylistAudioDownloader"
test "$(lipo -archs "$exe")" = arm64
test "$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$mounted/Contents/Info.plist")" = 1.3.0
test -s "$mounted/Contents/Resources/PlaylistAudioDownloader.icns"
codesign --verify --deep --strict "$mounted"
python3 - "$exe" "$temp/test-home" <<'PY'
import os
import subprocess
import sys

exe, home = sys.argv[1:]
os.makedirs(home)
subprocess.run([exe, "--smoke-test"], check=True, timeout=60)
subprocess.run([exe, "--verify-dependencies", home], check=True, timeout=230)
subprocess.run([exe, "--verify-download-workflow", home + "-offline"], check=True, timeout=40)
PY
hdiutil detach -quiet "$mount" || hdiutil detach -force "$mount"

# Test audio encoding and decoding with the FFmpeg prepared by the app.
ffmpeg="$temp/test-home/.spotdl/ffmpeg"
test "$(lipo -archs "$ffmpeg")" = arm64
"$ffmpeg" -v error -f lavfi -i "sine=frequency=440:duration=1" -c:a libmp3lame -b:a 320k "$temp/sample.mp3"
"$ffmpeg" -v error -xerror -i "$temp/sample.mp3" -f null -
echo "FFmpeg arm64: MP3 generado y decodificado correctamente."

# Run the provider-dependent test from the staging copy after ejecting the DMG.
if ! "$contents/MacOS/PlaylistAudioDownloader" --verify-live-download "$temp/test-home"; then
    echo "::notice title=Prueba en vivo pendiente::El proveedor de audio no devolvió un resultado verificable."
fi

(
    cd dist
    shasum -a 256 "$dmg" > "$dmg.sha256"
    shasum -a 256 -c "$dmg.sha256"
)
