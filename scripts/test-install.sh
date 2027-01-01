#!/usr/bin/env bash
# Tests site/static/install.sh in an empty home folder: test-install.sh <folder with the .tar.gz of this system>
set -euo pipefail
release=$(cd "$1" && pwd)
installer=$(cd "$(dirname "$0")/../site/static" && pwd)/install.sh
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
archive=$(basename "$(ls "$release"/diffodil-*.tar.gz)")
name=${archive%.tar.gz}
mkdir "$work/good" "$work/damaged" "$work/broken"

sums() { (cd "$1" && shasum -a 256 "$archive" >SHA256SUMS); }
cp "$release/$archive" "$work/good/" && sums "$work/good"
cp "$work/good/"* "$work/damaged/" && echo more >>"$work/damaged/$archive"
mkdir "$work/$name" && printf '#!/bin/sh\nexit 1\n' >"$work/$name/diffodil" && chmod +x "$work/$name/diffodil"
tar -C "$work" -czf "$work/broken/$archive" "$name" && sums "$work/broken"

export HOME="$work/home" SHELL=/bin/zsh
mkdir "$HOME"
program=$HOME/.local/bin/diffodil

install() { DIFFODIL_RELEASES="file://$work/$1" PATH=/usr/bin:/bin sh "$installer" 2>&1; }
fail() { echo "install.sh: $1" >&2 && exit 1; }
runs() { "$program" --version >/dev/null || fail "$1"; }

# Version 0.4.1 and older, with saved builds in the same folder, as on Linux.
old=$HOME/.local/share/diffodil
mkdir -p "$old/builds/42/100" "$HOME/.local/bin"
echo code >"$old/builds/42/100/Assembly-CSharp.dll"
touch "$old/LICENSE" "$old/THIRD-PARTY-NOTICES.txt" "$old/libe_sqlite3.so"
printf '#!/bin/sh\necho old\n' >"$old/diffodil" && chmod +x "$old/diffodil"
ln -s "$old/diffodil" "$program"

for bad in damaged broken; do
  if install "$bad" >/dev/null; then fail "a $bad download was installed"; fi
  [[ $("$program") == old ]] || fail "a $bad download replaced the old version"
done

answer=$(install good) || fail "the installation failed: $answer"
runs "the program does not run"
[[ $answer == *".zshrc"* ]] || fail "it does not say how to change the PATH"
[[ $(cat "$old/builds/42/100/Assembly-CSharp.dll") == code ]] || fail "a saved build is gone"
[[ $(ls "$old") == builds ]] || fail "files of the old version are left in $old: $(ls "$old")"

install good >/dev/null || fail "the update failed"
runs "the program does not run after an update"
if install broken >/dev/null; then fail "a broken update was installed"; fi
runs "a broken update replaced the program"
[[ $(ls -A "$HOME/.local/lib") == diffodil ]] || fail "temporary files are left in ~/.local/lib"
echo "The installer works."
