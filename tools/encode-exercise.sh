#!/usr/bin/env bash
# Finalise a captured exercise without changing the source frames or the original sound.
set -euo pipefail
dest="${1:?Specify the output from --exercise-film}"
test -s "$dest/take-0599.jpg"
test -s "$dest/shots.json"
test -s "$dest/stereo.pcm"
ffmpeg -nostdin -n -hide_banner -loglevel error -framerate 30 -i "$dest/take-%04d.jpg" \
  -f s16le -ar 48000 -ac 2 -channel_layout stereo -i "$dest/stereo.pcm" \
  -vf 'scale=in_color_matrix=bt601:out_color_matrix=bt709:in_range=full:out_range=limited,format=yuv420p' \
  -colorspace bt709 -color_primaries bt709 -color_trc iec61966-2-1 \
  -c:v libx264 -threads 4 -crf 16 -preset medium -pix_fmt yuv420p -force_key_frames 'expr:gte(t,n_forced*4)' \
  -c:a aac -b:a 192k -af 'volume=12dB,afade=t=in:st=0:d=0.18,afade=t=out:st=19.6:d=0.4' \
  -movflags +faststart "$dest/ParallaxFront-exercise.mp4"
