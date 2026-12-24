#!/bin/bash
# Prints the version for this commit: the one it is tagged with, or else the next after the newest tag.
# After v0.8 comes 0.8.1, and after v0.8-beta1 comes 0.8.0.
set -euo pipefail
cd "$(dirname "$0")/.."
newest() { # reads tags, and prints the newest or the one after it
  awk -v want="$1" '
    /^v[0-9]+\.[0-9]+(\.[0-9]+)?(-[0-9A-Za-z.]+)?$/ {
      version = substr($0, 2); numbers = version; sub(/-.*/, "", numbers); split(numbers, n, ".")
      finished = version == numbers                       # a pre-release comes before the version it is for
      rank = ((n[1] * 1000000 + n[2]) * 10000 + n[3]) * 2 + finished
      if (rank >= top) { top = rank; tag = version; next_one = (n[1] + 0) "." (n[2] + 0) "." (n[3] + finished) }
    }
    END {
      if (want == "tag") print tag
      else if (next_one != "") print next_one
      else print "0.0.1"
    }'
}
HERE=$(git tag --points-at HEAD | newest tag)
if [ -n "$HERE" ]; then echo "$HERE"; else git tag | newest next; fi
