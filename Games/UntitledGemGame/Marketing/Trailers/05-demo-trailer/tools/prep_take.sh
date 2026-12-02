#!/usr/bin/env bash
# prep_take.sh TAKE.mp4 OUT.mov
#
# A capture mode take as footage Resolve reads the way it reads the recording. Capture mode
# writes its picture with BT.601 colour and no tag; Resolve reads untagged 4K as BT.709, which
# shifts the greens and reds. This converts the picture to tagged BT.709 with an exact 60 fps
# time base, and copies the take's game sound (TAKE.sfx.wav) beside it as OUT.sfx.wav.
# Put OUT under ~/Videos (Resolve's media storage) and name it in trailer.py's CLIPS.
set -euo pipefail
take="$1"; out="$2"
mkdir -p "$(dirname "$out")"
ffmpeg -v error -stats -nostdin -n -i "$take" -an \
  -vf "scale=in_color_matrix=bt601:out_color_matrix=bt709:in_range=tv:out_range=tv:flags=accurate_rnd+full_chroma_int,format=yuv420p" \
  -c:v libx264 -preset medium -crf 12 \
  -colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv \
  -video_track_timescale 60 "$out"
cp -n "${take%.mp4}.sfx.wav" "${out%.mov}.sfx.wav"
ffprobe -v error -select_streams v:0 -show_entries stream=codec_name,width,height,r_frame_rate,time_base,nb_frames,color_space,color_range \
  -of default=nw=1 "$out"
