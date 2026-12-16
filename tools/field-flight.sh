#!/usr/bin/env bash
# Capture actual Godot frames with the observer's stereo mix. Requires a Linux desktop.
set -euo pipefail
cd "$(dirname "$0")/.."
out=$(realpath -m "${1:?Provide a new output directory}")
test ! -e "$out" || { echo "Output already exists" >&2; exit 2; }
mode=${2:---field-flight}
case "$mode" in --field-stills|--field-flight) ;; *) exit 2;; esac
client=client/Parallax.Godot
godot_bin="${GODOT_BIN:-godot}"
dotnet build "$client/Parallax.Godot.csproj" -c Debug
"$godot_bin" --path "$client" --headless --import
bash tools/checked-godot.sh --path "$client" --audio-driver Dummy -- "$mode" "$out"
test -s "$out/camera.json"
if [[ "$mode" == "--field-stills" ]]; then
  python3 tools/check-flight.py "$out" --stills --out "$out/verification.json"
  exit
fi
test -s "$out/flight-0719.png"
# Preserve the sRGB transfer of the Godot frame. Label the HD luma matrix explicitly.
ffmpeg -nostdin -n -loglevel warning -framerate 30 -i "$out/flight-%04d.png" \
  -f s16le -ar 48000 -ac 2 -channel_layout stereo -i "$out/stereo.pcm" \
  -vf 'scale=out_color_matrix=bt709:in_range=full:out_range=limited,format=yuv420p' \
  -colorspace bt709 -color_primaries bt709 -color_trc iec61966-2-1 -c:v libx264 -crf 16 -pix_fmt yuv420p \
  -c:a aac -b:a 160k -af 'volume=9dB,afade=t=in:st=0:d=0.15,afade=t=out:st=23.6:d=0.4' \
  -movflags +faststart "$out/ParallaxFront-flight.mp4"
python3 tools/check-flight.py "$out" --out "$out/verification.json"
