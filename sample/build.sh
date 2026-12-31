#!/usr/bin/env bash
# Builds the sample in a folder: build.sh <folder> [100|200]
#
# The folder gets a Steam library with the invented game "Bulb & Barrow" in the given build, and a project with two mods,
# docs, a wiki and exported data that fit build 100. Set DIFFODIL_STEAM to <folder>/steam. Run it again with 200 to update
# the game, as Steam would.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
target=$1
build=${2:-100}
game="$target/steam/steamapps/common/Bulb & Barrow"
managed="$game/BulbAndBarrow_Data/Managed"
mkdir -p "$managed" "$game/BepInEx/core" "$target/project/exports"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
compile() { # <project file> <output folder> <property>
  dotnet build "$1" --disable-build-servers -c Release -v q --nologo -o "$2" "$3" -p:BaseIntermediateOutputPath="$work/obj-$(basename "$1" .csproj)-$build/" >&2
}

compile "$here/game/Game.csproj" "$work/game" "-p:Build=$build"
cp "$work/game/Assembly-CSharp.dll" "$managed/"
cat > "$target/steam/steamapps/appmanifest_100200.acf" <<EOF
"AppState"
{
	"appid"		"100200"
	"name"		"Bulb & Barrow"
	"installdir"		"Bulb & Barrow"
	"StateFlags"		"4"
	"buildid"		"$build"
}
EOF

if [[ $build == 100 ]]; then
  cp -R "$here/project/docs" "$here/project/wiki" "$target/project/"
  for mod in PriceBoard SalesLog; do
    compile "$here/project/mods/$mod/$mod.csproj" "$work/$mod" "-p:GameManaged=$managed"
    mkdir -p "$target/project/mods/$mod/dist"
    cp "$here/project/mods/$mod/$mod.cs" "$target/project/mods/$mod/"
    cp "$work/$mod/$mod.dll" "$target/project/mods/$mod/dist/"
    cp "$work/$mod/0Harmony.dll" "$game/BepInEx/core/"
  done
fi
cp -R "$here/exports/$build" "$target/project/exports/"
