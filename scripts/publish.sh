#!/usr/bin/env bash
# Builds the native binary for this computer: publish.sh <runtime, such as osx-arm64> <version> <output folder>
#
# Native code can only be built on the system it is for. On macOS, Xcode's clang has to come before Nix's.
set -euo pipefail
runtime=$1 version=$2
mkdir -p "$3"
output=$(cd "$3" && pwd)
project=$(cd "$(dirname "$0")/../src/Diffodil" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

if [[ $runtime == osx-* ]]; then
  unset SDKROOT DEVELOPER_DIR NIX_LDFLAGS NIX_CFLAGS_COMPILE
  export PATH="/usr/bin:$PATH"
fi

# The libraries' warnings about trimming are known. The smoke test runs the code that they are about.
dotnet publish "$project" --disable-build-servers -c Release -r "$runtime" -o "$work/out" \
  -p:Version="$version" -p:PackAsTool=false -p:PublishAot=true -p:StripSymbols=true \
  -p:DebugType=none -p:TreatWarningsAsErrors=false

name="diffodil-$runtime"
mkdir "$work/$name"
if [[ $runtime == win-* ]]; then
  cp "$work/out/Diffodil.exe" "$work/$name/diffodil.exe"
  cp "$work/out/"*.dll "$work/$name/"
else
  cp "$work/out/Diffodil" "$work/$name/diffodil"
  cp "$work/out/"libe_sqlite3.* "$work/$name/"
fi
cp "$project/../../LICENSE" "$project/../../THIRD-PARTY-NOTICES.txt" "$work/$name/"
rm -rf "${output:?}/$name"
cp -R "$work/$name" "$output/"
if [[ $runtime == win-* ]]; then
  (cd "$output" && 7z a -bso0 "$name.zip" "$name")
else
  tar -C "$output" -czf "$output/$name.tar.gz" "$name"
fi
