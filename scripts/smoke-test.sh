#!/usr/bin/env bash
# Runs a binary through the sample's update: smoke-test.sh <binary>
set -euo pipefail
binary=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
sample=$(cd "$(dirname "$0")/../sample" && pwd)
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT
export DIFFODIL_STEAM="$folder/steam"

expect() { # <text> <command>...
  local text=$1 answer
  shift
  answer=$("$@")
  if [[ $answer != *"$text"* ]]; then
    printf 'Expected "%s" from %s, but got:\n%s\n' "$text" "$*" "$answer" >&2
    exit 1
  fi
}

"$sample/build.sh" "$folder" 100
cd "$folder/project"
expect "Data: exports/{build}." "$binary" init --store ../builds
expect "No problem: PriceBoard.dll, SalesLog.dll." "$binary" check
"$sample/build.sh" "$folder" 200
expect "15 open changes, 8 linked" "$binary" check
expect "SalesLog.dll no longer matches the game" "$binary" check
expect '+		Labels.Add(bulb.Price.ToString("N0"));' "$binary" show Stall.Refresh
expect "price: 4800" "$binary" show "Black Tulip"
expect "Every change up to build 200 is handled" "$binary" "done" --rest --note "Smoke test"
echo "The binary handles the sample."
