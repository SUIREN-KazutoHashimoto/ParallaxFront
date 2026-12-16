#!/usr/bin/env bash
# Runs the graphical checks on a real desktop with isolated data, then verifies the recordings in a separate process.
set -euo pipefail
cd "$(dirname "$0")/.."
dest="$(realpath -m "${1:?Provide an unused output directory}")"
test ! -e "$dest" || { echo "Output already exists" >&2; exit 2; }
godot_bin="${GODOT_BIN:-godot}"
client=client/Parallax.Godot
dotnet build "$client/Parallax.Godot.csproj" -c Debug
"$godot_bin" --headless --path "$client" --import
"$godot_bin" --path "$client" --audio-driver Dummy -- --check-fields "$dest"
test -s "$dest/fields.json"
dotnet build src/Parallax.Cli -c Release
for dir in "$dest"/user/fields/*; do
  if [ -s "$dir/match.json" ]; then
    dotnet src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll field replay "$dir" --verify
  fi
done
