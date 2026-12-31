#!/bin/sh
# Installs Diffodil for this user: curl -fsSL https://diffodil.glockyco.com/install.sh | sh
#
# It downloads the newest release from GitHub, checks its SHA-256, unpacks it to ~/.local/share/diffodil and links it as
# ~/.local/bin/diffodil. To remove it, delete both.
set -eu

main() {
  releases=${DIFFODIL_RELEASES:-https://github.com/glockyco/diffodil/releases/latest/download}
  case "$(uname -s) $(uname -m)" in
    "Darwin arm64") runtime=osx-arm64 ;;
    "Linux x86_64") runtime=linux-x64 ;;
    *)
      echo "There is no ready program for $(uname -s) on $(uname -m)." >&2
      echo "With the .NET 10 SDK, run: dotnet tool install --global Diffodil" >&2
      exit 1
      ;;
  esac

  name=diffodil-$runtime
  work=$(mktemp -d)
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
    echo "The download is damaged: its SHA-256 does not match. Nothing was installed." >&2
    exit 1
  fi

  tar -C "$work" -xzf "$work/$name.tar.gz"
  target=$HOME/.local/share/diffodil
  mkdir -p "$HOME/.local/share" "$HOME/.local/bin"
  rm -rf "$target"
  mv "$work/$name" "$target"
  ln -sf "$target/diffodil" "$HOME/.local/bin/diffodil"
  echo "Installed Diffodil $("$target/diffodil" --version) as $HOME/.local/bin/diffodil"
  case ":$PATH:" in
    *":$HOME/.local/bin:"*) ;;
    *) echo "Add $HOME/.local/bin to your PATH to run it as diffodil." ;;
  esac
}

# Called last, so that a download that breaks off runs nothing.
main
