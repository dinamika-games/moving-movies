#!/bin/bash
# Make the GIF of the README from two recordings of record_screen.py, started together:
# the feedback screen (the laptop) and the movie screen, each 1280 x 720. The bits given in
# seconds are cut out of both and joined, put side by side (feedback left, movie right),
# 800 wide (WIDTH), 8 frames a second, no dithering.
#
#     FEEDBACK_CROP=920:610:24:24 BLUR_FACES=1 \
#       dev/recording/make_gif.sh feedback.mkv movie.mkv docs/moving-movies.gif "11 23" "58 67" "76 88"
#
# Run the app with --bright-feedback for the recording: the feedback is very dark on purpose,
# too dark for a GIF. Play a free "movie" on the movie screen, e.g. an animated Mandelbrot:
#     ffplay -f lavfi -i "mandelbrot=s=384x216:rate=15:maxiter=256:end_scale=0.002:end_pts=3600" -fs
#
# FEEDBACK_CROP (w:h:x:y in the recording) cuts the feedback window out of the laptop screen
# when it is not maximized. GAMMA (default 1) brightens the feedback. BLUR_FACES=1 blurs the
# faces in the camera image a little (SIGMA, default 7 px), found with the pose model by the
# developer CLI (blur-faces). About 22 s give 6-7 MB.
set -euo pipefail
cd "$(dirname "$0")/../.."
feedback=$1
movie=$2
out=$3
shift 3
gamma=${GAMMA:-1}
crop=${FEEDBACK_CROP:+crop=$FEEDBACK_CROP,}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

cut() { # the bits of one recording, joined, as frames at 8 fps
  local in=$1 extra=$2 dir=$3 filters="" inputs="" n=0
  for bit in "${bits[@]}"; do
    read -r from to <<<"$bit"
    filters="$filters[0:v]trim=$from:$to,setpts=PTS-STARTPTS[s$n];"
    inputs="$inputs[s$n]"
    n=$((n + 1))
  done
  mkdir -p "$dir"
  ffmpeg -v error -y -i "$in" -filter_complex "$filters${inputs}concat=n=$n:v=1:a=0,${extra}fps=8,scale=-2:540" "$dir/%05d.png"
}

bits=("$@")
cut "$feedback" "${crop}eq=gamma=$gamma," "$tmp/feedback"
cut "$movie" "" "$tmp/movie"
if [ "${BLUR_FACES:-0}" = 1 ]; then
  dotnet run --project src/MovingMovies.Cli -c Release -- blur-faces "$tmp/feedback" "${SIGMA:-7}"
fi

filters="[0][1]hstack=inputs=2,scale=${WIDTH:-800}:-2:flags=lanczos,split[gif][stats];"
filters="$filters[stats]palettegen=max_colors=128:stats_mode=diff[palette];"
filters="$filters[gif][palette]paletteuse=dither=none:diff_mode=rectangle"
ffmpeg -v error -y -framerate 8 -i "$tmp/feedback/%05d.png" -framerate 8 -i "$tmp/movie/%05d.png" \
  -filter_complex "$filters" -shortest "$out"
ls -l "$out"
