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
bash tools/checked-godot.sh --path "$client" --audio-driver Dummy -- --check-fields "$dest"
test -s "$dest/fields.json"
dotnet build src/Parallax.Cli -c Release
python3 tools/check-field-render.py "$dest" --out "$dest/replays.json"
