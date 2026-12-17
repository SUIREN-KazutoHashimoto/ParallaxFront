#!/usr/bin/env bash
# Encode real 10 Hz gameplay with a half-tick render step, including the stereo event mix.
set -euo pipefail
input="${1:?Provide an unused capture directory from --operation <path> film}"
output="${2:?Provide a new .mp4 file}"
ffmpeg -loglevel error -n -framerate 20 -i "$input/frame-%05d.jpg" -f s16le -ar 48000 -ac 2 -i "$input/audio.pcm" \
  -vf 'scale=in_range=full:out_range=tv:out_color_matrix=bt709,format=yuv420p' -colorspace bt709 \
  -color_primaries bt709 -color_trc bt709 -c:v libx264 -threads 3 -crf 16 -preset fast -c:a aac -b:a 192k -movflags +faststart "$output"
