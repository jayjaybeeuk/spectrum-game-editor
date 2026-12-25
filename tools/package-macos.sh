#!/bin/bash
# Makes dist/SpectrumStudio, a folder with Spectrum Studio.app that runs on a Mac with nothing else installed.
# usage: package-macos.sh [osx-arm64|osx-x64] [path/to/sjasmplus]
# On a Mac, sjasmplus is downloaded and built automatically when no binary is given.
# STUDIO_VERSION=0.8 sets the version that the app says it is.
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
  # Built afresh: one made for this Mac alone would need its version of macOS, not the oldest that Info.plist allows.
  MACOSX_DEPLOYMENT_TARGET=$(plutil -extract LSMinimumSystemVersion raw packaging/Info.plist) \
    tools/get-sjasmplus.sh "$WORK/sjasmplus" CC="cc -arch $ARCH" CXX="c++ -arch $ARCH"
  ASM="$WORK/sjasmplus/sjasmplus"
fi

# Homebrew's own .NET runtime needs Homebrew's libraries, so an empty pack folder makes this use Microsoft's, from NuGet.
# A single file leaves only programs and libraries in Contents/MacOS. A signature on anything else there is easily lost.
mkdir "$WORK/no-packs"
dotnet publish src/Studio.App -c Release -r "$RID" --self-contained -p:PublishSingleFile=true -p:DebugType=none \
  -p:NetCoreTargetingPackRoot="$WORK/no-packs" -p:AllowMissingPrunePackageData=true \
  ${STUDIO_VERSION:+-p:Version="$STUDIO_VERSION"} -o "$WORK/app" -v q
rm -rf "$OUT"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" "$OUT/samples/music" "$OUT/licences" "$OUT/docs/images"
cp packaging/Info.plist "$APP/Contents/Info.plist"
cp packaging/AppIcon.icns "$APP/Contents/Resources"
if [ -n "${STUDIO_VERSION:-}" ] && command -v plutil >/dev/null; then
  for key in CFBundleShortVersionString CFBundleVersion; do # numbers only, so 0.8-beta1 is 0.8 here
    plutil -replace $key -string "${STUDIO_VERSION%%-*}" "$APP/Contents/Info.plist"
  done
fi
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

if [ "$(uname -s)" = Darwin ]; then
  for program in "$APP"/Contents/MacOS/*; do
    lipo "$program" -verify_arch "$ARCH" || { echo "$program is not for $ARCH." >&2; exit 1; }
    # The first line is the file's name, and a library's second is its own.
    if otool -arch "$ARCH" -L "$program" | tail -n +2 | grep -vF "$(otool -arch "$ARCH" -D "$program" | tail -n +2 | grep . || echo "$program")" |
        grep -vE '^[[:space:]]+(/usr/lib/|/System/|@rpath/)'; then
      echo "$program needs the libraries above, which other Macs may not have." >&2; exit 1
    fi
    [ "$program" = "$APP/Contents/MacOS/SpectrumStudio" ] || codesign --force --sign - "$program"
  done
  codesign --force --sign - "$APP" # signs the main program too, so it comes after all that it covers
  codesign --verify --deep --strict "$APP"
fi

ZIP="dist/SpectrumStudio-$RID.zip"
rm -f "$ZIP"
if command -v ditto >/dev/null; then
  ditto -c -k --norsrc --noextattr --keepParent "$OUT" "$ZIP"
elif command -v zip >/dev/null; then
  (cd dist && zip -qry "$(basename "$ZIP")" SpectrumStudio)
fi
du -sh dist/* | sed 's/^/  /'
