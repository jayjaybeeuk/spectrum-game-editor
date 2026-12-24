#!/bin/bash
# Makes dist/SpectrumStudio, a folder that runs on a Windows PC with nothing else installed.
# usage: package-windows.sh [sjasmplus-1.24.1.win.zip]
# The zip is the official one from https://github.com/z00m128/sjasmplus/releases/tag/v1.24.1
# Without it the package lacks its assembler, and cannot build games until sjasmplus.exe is put beside the app.
# STUDIO_VERSION=0.8 sets the version that the app says it is.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -d /opt/homebrew/opt/dotnet@10 ] && . ./env.sh       # only a Mac with Homebrew needs it
SJASMPLUS_SHA256=00e8daabdc27903229d9cfe894e3efed371190cbf0348de0553ba291fdbcc2e4
OUT=dist/SpectrumStudio
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
sha256() { if command -v sha256sum >/dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }
unpack() { # zip, folder. Git Bash on Windows has no unzip, but Windows has its own tar, which reads zips
  mkdir -p "$2"
  if command -v unzip >/dev/null; then unzip -q "$1" -d "$2"; else "${SYSTEMROOT:-C:/Windows}/System32/tar.exe" -xf "$1" -C "$2"; fi
}

if [ $# -gt 0 ]; then
  [ "$(sha256 "$1")" = $SJASMPLUS_SHA256 ] || { echo "$1 is not the official sjasmplus 1.24.1 zip: its checksum is wrong." >&2; exit 1; }
  unpack "$1" "$WORK/sjasmplus"
fi

dotnet publish src/Studio.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none ${STUDIO_VERSION:+-p:Version="$STUDIO_VERSION"} -o "$WORK/app" -v q
rm -rf "$OUT"                                   # only ever holds what this script puts there
mkdir -p "$OUT/samples/music" "$OUT/licences" "$OUT/docs/images"
cp "$WORK"/app/*.exe "$WORK"/app/*.dll "$OUT"   # leaves out the debug symbols
cp packaging/START-HERE.txt THIRD-PARTY.md README.md "$OUT"
cp docs/images/* "$OUT/docs/images"           # README.md shows them
cp samples/test-room.json "$OUT/samples"
cp samples/music/*.ym "$OUT/samples/music"
cp packaging/licences/* "$OUT/licences"

# Notices that come with the packages, at the versions this build used.
PACKAGES=$(dotnet nuget locals global-packages --list | sed 's/^[^:]*: *//' | tr -d '\r')
PACKAGES=${PACKAGES//\\//}
notice() { # package, file in it, name here
  local version; version=$(tr -d '\r' < src/Studio.App/obj/project.assets.json | sed -nE "s/.*\"$1\/([0-9][^\"]*)\".*/\1/p" | head -1)
  [ -n "$version" ] || version=$(ls "$PACKAGES/$(tr '[:upper:]' '[:lower:]' <<<"$1")" | sort -V | tail -1)
  cp "$PACKAGES/$(tr '[:upper:]' '[:lower:]' <<<"$1")/$version/$2" "$OUT/licences/$3"
}
notice Avalonia.Angle.Windows.Natives LICENSE ANGLE.txt
notice SkiaSharp LICENSE.txt SkiaSharp.txt
notice SkiaSharp.NativeAssets.Win32 THIRD-PARTY-NOTICES.txt SkiaSharp-third-party.txt
notice HarfBuzzSharp LICENSE.txt HarfBuzzSharp.txt
notice Microsoft.NETCore.App.Runtime.win-x64 LICENSE.TXT dotnet.txt
notice Microsoft.NETCore.App.Runtime.win-x64 THIRD-PARTY-NOTICES.TXT dotnet-third-party.txt

if [ $# -gt 0 ]; then
  cp "$(find "$WORK/sjasmplus" -name sjasmplus.exe | head -1)" "$OUT"
else
  echo "WARNING: no sjasmplus zip was given, so this package cannot build games yet. See the top of this script." >&2
fi
if command -v zip >/dev/null; then (cd dist && rm -f SpectrumStudio-win-x64.zip && zip -qr SpectrumStudio-win-x64.zip SpectrumStudio); fi
du -sh dist/* | sed 's/^/  /'
