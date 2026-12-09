#!/usr/bin/env bash
# Rebuilds Assets/goldtech-mark.png and Assets/goldtech.ico from the supplied raster logo (ImageMagick 6 `convert`).
# Raster crops of the supplied artwork: not a vector file and not an official icon.
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
source=$root/apps/web/public/brand/goldtech-logo.png
assets=$root/apps/desktop/Goldtech.Desktop/Assets
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# The dot mark spans x 436..869, y 339..716 on an already transparent background. The 446 px square is 8 dot pitches wide,
# so a dot column lands on whole pixels at 16, 24, 32, 40, 48... px. -level only drops the near-invisible alpha noise.
convert "$source" -crop 446x446+430+305 +repage -channel A -level 2%,98% +channel PNG32:"$work/master.png"

# size:alpha white point. Below 40 px the dots cover only part of each pixel and fade out, so alpha (not colour) is raised.
frames=()
for spec in 16:50 20:70 24:75 32:85 40:100 48:100 64:100 128:100 256:100; do
  size=${spec%:*}
  filter=Box
  [ "$size" = 256 ] && filter=Lanczos
  convert "$work/master.png" -filter "$filter" -resize "${size}x${size}" -channel A -level "0%,${spec#*:}%" +channel \
    -strip -define png:exclude-chunks=date,time PNG32:"$work/$size.png"
  frames+=("$work/$size.png")
done

convert "${frames[@]}" "$assets/goldtech.ico"
cp "$work/256.png" "$assets/goldtech-mark.png"
