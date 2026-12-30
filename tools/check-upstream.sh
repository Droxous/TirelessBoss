#!/usr/bin/env bash
# Lists what the original Boss Mod published since the commit in tools/upstream-merged.txt.
# Prints nothing when there is nothing new. Update that file after merging.
set -euo pipefail

url=${UPSTREAM_URL:-https://github.com/awgil/ffxiv_bossmod}
merged=$(tr -d '[:space:]' < "$(dirname "$0")/upstream-merged.txt")
newest=$(git ls-remote "$url" HEAD | cut -f1)
[ -n "$newest" ] || { echo "Could not read $url" >&2; exit 1; }
if [ "$newest" = "$merged" ]; then exit 0; fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
git clone -q --bare --filter=blob:none "$url" "$work/original"
echo "The original has new changes, up to commit $newest."
echo
# The commit is gone when the original rewrote its history. The newest ones are still worth a look then.
if git -C "$work/original" merge-base --is-ancestor "$merged" "$newest" 2>/dev/null; then range="$merged..$newest"; else range="$newest"; fi
git -C "$work/original" log -n 50 --date=short --format='- %cd %h %s' "$range"
echo
echo "To take them over: get the changes of these commits, apply them here, and put the commit into tools/upstream-merged.txt."
