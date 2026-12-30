#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
test "$(uname -m)" = arm64
app="out/Event Horizon.app"
bin="$app/Contents/MacOS"
lib="$app/Contents/Frameworks"
mkdir -p "$bin" "$lib" "$app/Contents/Resources"
cp mac/Info.plist "$app/Contents/"
plutil -lint "$app/Contents/Info.plist"
sips -s format icns horizon.ico --out "$app/Contents/Resources/Horizon.icns" || true
dotnet publish mac/Engine.csproj -c Release -r osx-arm64 -o out/engine
cp out/engine/Engine.dylib "$lib/"
install_name_tool -id @executable_path/../Frameworks/Engine.dylib "$lib/Engine.dylib"
codesign --force -s - "$lib/Engine.dylib"
xcrun clang -arch arm64 -mmacosx-version-min=14.0 -O2 -fobjc-arc mac/main.m "$lib/Engine.dylib" -framework Cocoa -framework CoreGraphics -framework ScreenCaptureKit -framework CoreMedia -framework CoreVideo -o "$bin/EventHorizon"
codesign --force --sign - "$app"
cd out
mkdir -p package
cp ../mac/README.md "package/使用说明.txt"
ditto "Event Horizon.app" "package/Event Horizon.app"
ditto -c -k --sequesterRsrc package EventHorizon-macOS-arm64.zip
ditto -x -k EventHorizon-macOS-arm64.zip unpacked
app="unpacked/Event Horizon.app"
codesign --verify --strict --deep --verbose=2 "$app"
exe="$app/Contents/MacOS/EventHorizon"
file "$exe" | tee test.txt
otool -L "$exe" | tee -a test.txt
"$exe" --test | tee -a test.txt
"$exe" --window-check | tee -a test.txt
shasum -a 256 EventHorizon-macOS-arm64.zip | tee -a test.txt
