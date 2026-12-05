#!/usr/bin/env bash
# Screenshots every screen of CheeseFM in the states a review needs, without touching the screen or speakers.
#   snapshot-all.sh <CHEESEFM_HOME> <out-dir> [binary]
# binary defaults to the Debug build; pass the AOT binary to check the release build.
# Output: <out-dir>/<name>.png, one line per shot. Silent output (CHEESEFM_OUTPUT=null) still runs the
# audio clock, so playback position, lyrics and visualizers move as in real use.
set -uo pipefail
home=${1:?usage: snapshot-all.sh <CHEESEFM_HOME> <out-dir> [binary]}
out=${2:?usage: snapshot-all.sh <CHEESEFM_HOME> <out-dir> [binary]}
repo=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
bin=${3:-$repo/src/CheeseFM.UI/bin/Debug/net10.0/CheeseFM}
mkdir -p "$out"

shot() { # name, then extra env assignments
  local name=$1; shift
  env CHEESEFM_OUTPUT=null CHEESEFM_HOME="$home" CHEESEFM_SNAPSHOT="$out/$name.png" "$@" timeout 90 "$bin" >/dev/null 2>&1
  [ -f "$out/$name.png" ] && echo "$out/$name.png" || echo "FAILED $name"
}

# Every page, idle.
for p in albums artists tracks playlists queue stats tidy sound sources album edit match; do
  shot "$p" CHEESEFM_SNAPSHOT_PAGE=$p
done
# Playing: player bar, now-playing view in each visualizer mode, lyrics panel, miniplayer.
shot playing      CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_WAIT=3000
for m in Spectrum Mirror Wave Off; do
  shot "np-$m"    CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_NOWPLAYING=$m CHEESEFM_SNAPSHOT_WAIT=3000
done
shot lyrics       CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_LYRICS=1 CHEESEFM_SNAPSHOT_WAIT=4000
shot mini         CHEESEFM_SNAPSHOT_PAGE=mini CHEESEFM_SNAPSHOT_PLAY=1
shot sources-share CHEESEFM_SNAPSHOT_PAGE=sources CHEESEFM_SNAPSHOT_SHARE=1 CHEESEFM_SNAPSHOT_SCROLL=500
# Smallest allowed window (MinWidth 820 x MinHeight 520): truncation, wrapping, overlap.
for p in albums queue sound stats; do
  shot "narrow-$p" CHEESEFM_SNAPSHOT_PAGE=$p CHEESEFM_SNAPSHOT_WIDTH=820 CHEESEFM_SNAPSHOT_HEIGHT=520
done
shot narrow-lyrics CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_LYRICS=1 CHEESEFM_SNAPSHOT_WIDTH=820 CHEESEFM_SNAPSHOT_HEIGHT=520
# Long pages scrolled down.
shot stats-scrolled CHEESEFM_SNAPSHOT_PAGE=stats CHEESEFM_SNAPSHOT_SCROLL=600
shot sound-scrolled CHEESEFM_SNAPSHOT_PAGE=sound CHEESEFM_SNAPSHOT_SCROLL=600
# Phone-sized (the compact layout Android uses; snapshot-android.sh shoots the real thing).
phone=(CHEESEFM_SNAPSHOT_WIDTH=412 CHEESEFM_SNAPSHOT_HEIGHT=860)
for p in albums artists tracks playlists queue stats sound sources album more; do
  shot "phone-$p" CHEESEFM_SNAPSHOT_PAGE=$p "${phone[@]}"
done
shot phone-playing CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 "${phone[@]}"
shot phone-np      CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_NOWPLAYING=Spectrum CHEESEFM_SNAPSHOT_WAIT=3000 "${phone[@]}"
shot phone-lyrics  CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_LYRICS=1 CHEESEFM_SNAPSHOT_WAIT=4000 "${phone[@]}"
shot phone-vibe    CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_VIBE=1 "${phone[@]}"
shot phone-artist  "CHEESEFM_SNAPSHOT_PAGE=artist:Example Band" "${phone[@]}"
