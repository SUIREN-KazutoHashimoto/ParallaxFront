#!/usr/bin/env bash
# Capture the production viewport on a Linux desktop, always in an unused evidence directory.
set -euo pipefail
cd "$(dirname "$0")/.."
dest=$(realpath -m "${1:?Specify a new output folder}")
mode=${2:---check-exercise}
case "$mode" in --check-exercise|--exercise-stills|--exercise-film) ;; *) exit 2;; esac
test ! -e "$dest" || { echo "Output already exists" >&2; exit 2; }
client=client/Parallax.Godot
dotnet build "$client/Parallax.Godot.csproj" -c Debug
"${GODOT_BIN:-godot}" --headless --path "$client" --import
bash tools/checked-godot.sh --path "$client" --audio-driver Dummy -- "$mode" "$dest"
if [[ "$mode" = --check-exercise ]]; then
    dotnet build src/Parallax.Cli -c Release
elif [[ "$mode" = --exercise-film ]]; then
    bash tools/encode-exercise.sh "$dest"
fi
python3 -B tools/check-exercise-render.py "$dest"
