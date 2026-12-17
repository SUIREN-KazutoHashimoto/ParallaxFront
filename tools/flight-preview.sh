#!/usr/bin/env bash
# Optional developer-only capture. Requires a graphical desktop and ffmpeg.
set -euo pipefail
cd "$(dirname "$0")/.."
out=$(realpath -m "${1:?Specify a new output directory}")
test ! -e "$out" || exit 2
client=client/Parallax.Godot
godot_bin="${GODOT_BIN:-godot}"
"$godot_bin" --path "$client" --headless --import
dotnet build "$client/Parallax.Godot.csproj" -c Debug
"$godot_bin" --path "$client" --audio-driver Dummy -- --flight-preview "$out"
ffmpeg -nostdin -n -loglevel warning -framerate 30 -i "$out/flight-%04d.png" \
  -vf 'crop=trunc(iw/2)*2:trunc(ih/2)*2' -an -c:v libx264 -crf 17 -pix_fmt yuv420p -movflags +faststart "$out/ParallaxFront-flight.mp4"
ffprobe -v error -show_entries stream=width,height,nb_frames,duration,codec_name "$out/ParallaxFront-flight.mp4"
