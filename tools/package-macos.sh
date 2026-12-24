#!/bin/bash
# Makes dist/SpectrumStudio, a folder with Spectrum Studio.app that runs on a Mac with nothing else installed.
# usage: package-macos.sh [osx-arm64|osx-x64] [path/to/sjasmplus]
# On a Mac, sjasmplus is downloaded and built automatically when no binary is given.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -d /opt/homebrew/opt/dotnet@10 ] && . ./env.sh

RID=${1:-$([ "$(uname -s)-$(uname -m)" = Darwin-x86_64 ] && echo osx-x64 || echo osx-arm64)}
case "$RID" in
  osx-arm64) ARCH=arm64 ;;
  osx-x64)   ARCH=x86_64 ;;
  *) echo "usage: $0 [osx-arm64|osx-x64] [path/to/sjasmplus]" >&2; exit 1 ;;
esac

OUT=dist/SpectrumStudio
APP="$OUT/Spectrum Studio.app"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

ASM=""
if [ $# -ge 2 ]; then
  [ -f "$2" ] || { echo "$2 does not exist." >&2; exit 1; }
  ASM="$2"
elif [ "$(uname -s)" = Darwin ]; then
  if [ "$(uname -m)" = "$ARCH" ]; then
    tools/get-sjasmplus.sh
    ASM=.toolchain/sjasmplus-src/sjasmplus
  else
    git clone -q --depth 1 --branch v1.24.1 --recurse-submodules --shallow-submodules https://github.com/z00m128/sjasmplus "$WORK/sjasmplus"
    [ "$(git -C "$WORK/sjasmplus" rev-parse HEAD)" = ccc7c1747cead633fe82ae9a0922254683e5bc90 ] || { echo "sjasmplus v1.24.1 is not the version it was." >&2; exit 1; }
    make -C "$WORK/sjasmplus" -j 4 CC="cc -arch $ARCH" CXX="c++ -arch $ARCH" >/dev/null
    ASM="$WORK/sjasmplus/sjasmplus"
  fi
fi

dotnet publish src/Studio.App -c Release -r "$RID" --self-contained -p:DebugType=none -o "$WORK/app" -v q
rm -rf "$OUT"
mkdir -p "$APP/Contents/MacOS" "$OUT/samples/music" "$OUT/licences" "$OUT/docs/images"
cp packaging/Info.plist "$APP/Contents/Info.plist"
cp -R "$WORK"/app/* "$APP/Contents/MacOS"
chmod +x "$APP/Contents/MacOS/SpectrumStudio"

cp packaging/START-HERE-MAC.txt "$OUT/START-HERE.txt"
cp THIRD-PARTY.md README.md "$OUT"
cp docs/images/* "$OUT/docs/images"
cp samples/test-room.json "$OUT/samples"
cp samples/music/*.ym "$OUT/samples/music"
cp packaging/licences/* "$OUT/licences"

PACKAGES=$(dotnet nuget locals global-packages --list | sed 's/^[^:]*: *//' | tr -d '\r')
notice() { # package, file in it, name here
  local version; version=$(tr -d '\r' < src/Studio.App/obj/project.assets.json | sed -nE "s/.*\"$1\/([0-9][^\"]*)\".*/\1/p" | head -1)
  [ -n "$version" ] || version=$(ls "$PACKAGES/$(tr '[:upper:]' '[:lower:]' <<<"$1")" | sort -V | tail -1)
  cp "$PACKAGES/$(tr '[:upper:]' '[:lower:]' <<<"$1")/$version/$2" "$OUT/licences/$3"
}
notice SkiaSharp LICENSE.txt SkiaSharp.txt
notice SkiaSharp.NativeAssets.macOS THIRD-PARTY-NOTICES.txt SkiaSharp-third-party.txt
notice HarfBuzzSharp LICENSE.txt HarfBuzzSharp.txt
notice HarfBuzzSharp.NativeAssets.macOS THIRD-PARTY-NOTICES.txt HarfBuzzSharp-third-party.txt
notice "Microsoft.NETCore.App.Runtime.$RID" LICENSE.TXT dotnet.txt
notice "Microsoft.NETCore.App.Runtime.$RID" THIRD-PARTY-NOTICES.TXT dotnet-third-party.txt

if [ -n "$ASM" ]; then
  cp "$ASM" "$APP/Contents/MacOS/sjasmplus"
  chmod +x "$APP/Contents/MacOS/sjasmplus"
else
  echo "WARNING: no macOS sjasmplus binary was given, so this package cannot build games yet. Run this on a Mac or pass a binary." >&2
fi

if command -v codesign >/dev/null; then
  codesign --force --deep --sign - "$APP"
fi

ZIP="dist/SpectrumStudio-$RID.zip"
rm -f "$ZIP"
if command -v ditto >/dev/null; then
  ditto -c -k --keepParent "$OUT" "$ZIP"
elif command -v zip >/dev/null; then
  (cd dist && zip -qry "$(basename "$ZIP")" SpectrumStudio)
fi
du -sh dist/* | sed 's/^/  /'
