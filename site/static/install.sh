#!/bin/sh
# Installs or updates Diffodil for this user: curl -fsSL https://diffodil.glockyco.com/install.sh | sh
#
# It downloads the newest release from GitHub, checks its SHA-256, unpacks it to ~/.local/lib/diffodil and links it as
# ~/.local/bin/diffodil. To remove it, delete both. Saved builds of games are in another folder, which this script never
# touches.
set -eu

main() {
  releases=${DIFFODIL_RELEASES:-https://github.com/glockyco/diffodil/releases/latest/download}
  case "$(uname -s) $(uname -m)" in
    "Darwin arm64") runtime=osx-arm64 ;;
    "Linux x86_64") runtime=linux-x64 ;;
    MINGW*x86_64 | MSYS*x86_64 | CYGWIN*x86_64)
      echo "This script is for macOS and Linux. On Windows, run this instead:" >&2
      echo '  powershell -NoProfile -Command "irm https://diffodil.glockyco.com/install.ps1 | iex"' >&2
      exit 1
      ;;
    *)
      echo "There is no ready program for $(uname -s) on $(uname -m)." >&2
      echo "With the .NET 10 SDK, run: dotnet tool install --global Diffodil" >&2
      exit 1
      ;;
  esac

  name=diffodil-$runtime
  lib=$HOME/.local/lib
  bin=$HOME/.local/bin
  mkdir -p "$lib" "$bin"
  # Beside the target, so that the new version is complete before it replaces the old one.
  work=$(mktemp -d "$lib/.diffodil-XXXXXX")
  trap 'rm -rf "$work"' EXIT
  curl -fsSL "$releases/$name.tar.gz" -o "$work/$name.tar.gz"
  curl -fsSL "$releases/SHA256SUMS" -o "$work/SHA256SUMS"
  expected=$(awk -v file="$name.tar.gz" '$2 == file { print $1 }' "$work/SHA256SUMS")
  if command -v sha256sum >/dev/null; then
    actual=$(sha256sum "$work/$name.tar.gz" | cut -d ' ' -f 1)
  else
    actual=$(shasum -a 256 "$work/$name.tar.gz" | cut -d ' ' -f 1)
  fi
  if [ -z "$expected" ] || [ "$expected" != "$actual" ]; then
    echo "The download is damaged: its SHA-256 does not match. Nothing was changed." >&2
    exit 1
  fi

  tar -C "$work" -xzf "$work/$name.tar.gz"
  if ! version=$("$work/$name/diffodil" --version); then
    echo "The program does not start on this computer, so nothing was changed." >&2
    echo "With the .NET 10 SDK, run: dotnet tool install --global Diffodil" >&2
    exit 1
  fi

  target=$lib/diffodil
  if [ -e "$target" ]; then
    mv "$target" "$work/old"
  fi
  if ! mv "$work/$name" "$target"; then
    if [ -e "$work/old" ]; then mv "$work/old" "$target"; fi
    echo "The program could not be moved to $target, so nothing was changed." >&2
    exit 1
  fi
  ln -sf "$target/diffodil" "$bin/diffodil"
  remove_old_place
  echo "Installed Diffodil $version as $bin/diffodil"
  case ":$PATH:" in
    *":$bin:"*) ;;
    *) explain_path ;;
  esac
}

# Until version 0.4.1, the program was in ~/.local/share/diffodil. On Linux, the saved builds are there too and have to stay.
remove_old_place() {
  old=$HOME/.local/share/diffodil
  if [ -f "$old/diffodil" ]; then
    rm -f "$old/diffodil" "$old/libe_sqlite3.so" "$old/libe_sqlite3.dylib" "$old/LICENSE" "$old/THIRD-PARTY-NOTICES.txt"
    rmdir "$old" 2>/dev/null || true
  fi
}

explain_path() {
  case "${SHELL:-}" in
    */zsh) profile='~/.zshrc' ;;
    */bash) profile='~/.bashrc' ;;
    *) profile= ;;
  esac
  echo "Your shell does not look for programs in $bin yet."
  if [ -n "$profile" ]; then
    echo "To run it as diffodil, run this line and open a new terminal:"
    echo "  echo 'export PATH=\"\$HOME/.local/bin:\$PATH\"' >> $profile"
  else
    echo "To run it as diffodil, add that folder to your PATH."
  fi
  echo "Until then, use the full path: $bin/diffodil"
}

# Called last, so that a download that breaks off runs nothing.
main
