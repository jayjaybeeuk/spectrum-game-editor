#!/bin/bash
# Builds the assembler where the studio and the checks look for it, unless it is there already. For macOS and Linux.
# usage: get-sjasmplus.sh [folder [make options]]
set -euo pipefail
cd "$(dirname "$0")/.."
TO=${1:-.toolchain/sjasmplus-src}
[ $# -gt 0 ] && shift
[ -x "$TO/sjasmplus" ] && exit
git clone -q --depth 1 --branch v1.24.1 --recurse-submodules --shallow-submodules https://github.com/z00m128/sjasmplus "$TO"
[ "$(git -C "$TO" rev-parse HEAD)" = ccc7c1747cead633fe82ae9a0922254683e5bc90 ] || { echo "sjasmplus v1.24.1 is not the version it was." >&2; exit 1; }
make -C "$TO" -j 4 "$@" >/dev/null
