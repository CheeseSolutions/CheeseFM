#!/usr/bin/env bash
# Screenshots every screen of LocalFM in the states a review needs, without touching the screen or speakers.
#   snapshot-all.sh <LOCALFM_HOME> <out-dir> [binary]
# binary defaults to the Debug build; pass the AOT binary to check the release build.
# Output: <out-dir>/<name>.png, one line per shot. Silent output (LOCALFM_OUTPUT=null) still runs the
# audio clock, so playback position, lyrics and visualizers move as in real use.
set -uo pipefail
home=${1:?usage: snapshot-all.sh <LOCALFM_HOME> <out-dir> [binary]}
out=${2:?usage: snapshot-all.sh <LOCALFM_HOME> <out-dir> [binary]}
repo=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
bin=${3:-$repo/src/LocalFM.UI/bin/Debug/net10.0/LocalFM}
mkdir -p "$out"

shot() { # name, then extra env assignments
  local name=$1; shift
  env LOCALFM_OUTPUT=null LOCALFM_HOME="$home" LOCALFM_SNAPSHOT="$out/$name.png" "$@" timeout 90 "$bin" >/dev/null 2>&1
  [ -f "$out/$name.png" ] && echo "$out/$name.png" || echo "FAILED $name"
}

# Every page, idle.
for p in albums artists tracks playlists queue stats tidy sound sources album edit match; do
  shot "$p" LOCALFM_SNAPSHOT_PAGE=$p
done
# Playing: player bar, now-playing view in each visualizer mode, lyrics panel, miniplayer.
shot playing      LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 LOCALFM_SNAPSHOT_WAIT=3000
for m in Spectrum Mirror Wave Off; do
  shot "np-$m"    LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 LOCALFM_SNAPSHOT_NOWPLAYING=$m LOCALFM_SNAPSHOT_WAIT=3000
done
# Kinetic lyrics (experimental): two moments of the song, with the timing aids on the second.
# (Songs from make-kinetic-songs.py. _KINETIC_AT jumps into the song; the shot is taken about 4 s later.)
kin() { local name=$1 album=$2; shift 2; shot "$name" LOCALFM_SNAPSHOT_PAGE=albums "LOCALFM_SNAPSHOT_PLAY=$album" LOCALFM_SNAPSHOT_NOWPLAYING=Lyrics LOCALFM_SNAPSHOT_WAIT=4500 "$@"; }
kin np-Lyrics-title  "Word Timed" LOCALFM_SNAPSHOT_KINETIC_AT=0
kin np-Lyrics-word   "Word Timed" LOCALFM_SNAPSHOT_KINETIC_AT=18 LOCALFM_SNAPSHOT_KINETIC_DEBUG=1
kin np-Lyrics-line   "Line Timed" LOCALFM_SNAPSHOT_KINETIC_AT=33
kin np-Lyrics-none   "No Lyrics"  LOCALFM_SNAPSHOT_KINETIC_AT=25
kin np-Lyrics-outro  "Word Timed" LOCALFM_SNAPSHOT_KINETIC_AT=47
kin narrow-np-Lyrics "Line Timed" LOCALFM_SNAPSHOT_KINETIC_AT=18 LOCALFM_SNAPSHOT_WIDTH=820 LOCALFM_SNAPSHOT_HEIGHT=520
kin narrow-np-Lyrics-panel "Line Timed" LOCALFM_SNAPSHOT_KINETIC_AT=18 LOCALFM_SNAPSHOT_LYRICS=1 LOCALFM_SNAPSHOT_WIDTH=820 LOCALFM_SNAPSHOT_HEIGHT=520
for look in Poster Heavy Grotesk Marquee Editorial Marker Terminal Soft; do
  kin "np-Lyrics-$look" "Word Timed" LOCALFM_SNAPSHOT_KINETIC_AT=26 LOCALFM_KINETIC_STYLE=$look
done
# The arrangements that turn words on their side, each forced onto a line that suits it.
kin np-Lyrics-Spine   "Word Timed" LOCALFM_SNAPSHOT_KINETIC_AT=27.2 LOCALFM_KINETIC_STYLE=Poster LOCALFM_KINETIC_TEMPLATE=Spine
kin np-Lyrics-Pillars "Line Timed" LOCALFM_SNAPSHOT_KINETIC_AT=6.5 LOCALFM_KINETIC_STYLE=Heavy LOCALFM_KINETIC_TEMPLATE=Pillars
# The twists (song "Heart of Fire" from make-kinetic-songs.py, which prints its line times): a word acting out
# what it means, the refrain's flood and picture, backing vocals behind the line. _TWISTS=1 gives every line its twist.
fx() { local name=$1 at=$2 look=$3; shift 3; kin "np-Lyrics-fx-$name" "Effects" LOCALFM_SNAPSHOT_KINETIC_AT=$at LOCALFM_KINETIC_STYLE=$look LOCALFM_KINETIC_TWISTS=1 "$@"; }
fx fire 2.5 Poster;   fx frost 5.85 Marquee LOCALFM_KINETIC_TEMPLATE=Stack;  fx rain 8.8 Marquee;  fx night 12.0 Poster
fx fly 15.1 Heavy;    fx fall 16.75 Editorial;  fx broken 23.5 Heavy;  fx run 25.2 Poster LOCALFM_KINETIC_TEMPLATE=Stack
fx whisper 28.5 Soft; fx shout 30.25 Heavy;     fx echo 35.7 Marker;   fx terminal 20.0 Terminal
# A song that names colours: a picture beside a word, both kinds of backing vocals, "black" on a dark stage.
col() { local name=$1 at=$2 look=$3; shift 3; kin "np-Lyrics-col-$name" "Colours" LOCALFM_SNAPSHOT_KINETIC_AT=$at LOCALFM_KINETIC_STYLE=$look LOCALFM_KINETIC_TWISTS=1 "$@"; }
col door 2.5 Poster;  col echo 5.5 Grotesk;  col aside 9.8 Poster;  col black 12.9 Marquee;  col sun 15.8 Editorial;  col aside2 22.1 Heavy
# The refrain's picture as the refrain opens, and gone again a little later.
fx backdrop 1.6 Grotesk;  fx backdrop-gone 21.5 Grotesk
shot lyrics       LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 LOCALFM_SNAPSHOT_LYRICS=1 LOCALFM_SNAPSHOT_WAIT=4000
shot mini         LOCALFM_SNAPSHOT_PAGE=mini LOCALFM_SNAPSHOT_PLAY=1
shot sources-share LOCALFM_SNAPSHOT_PAGE=sources LOCALFM_SNAPSHOT_SHARE=1 LOCALFM_SNAPSHOT_SCROLL=500
# Smallest allowed window (MinWidth 820 x MinHeight 520): truncation, wrapping, overlap.
for p in albums queue sound stats; do
  shot "narrow-$p" LOCALFM_SNAPSHOT_PAGE=$p LOCALFM_SNAPSHOT_WIDTH=820 LOCALFM_SNAPSHOT_HEIGHT=520
done
shot narrow-lyrics LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 LOCALFM_SNAPSHOT_LYRICS=1 LOCALFM_SNAPSHOT_WIDTH=820 LOCALFM_SNAPSHOT_HEIGHT=520
# Long pages scrolled down.
shot stats-scrolled LOCALFM_SNAPSHOT_PAGE=stats LOCALFM_SNAPSHOT_SCROLL=600
shot sound-scrolled LOCALFM_SNAPSHOT_PAGE=sound LOCALFM_SNAPSHOT_SCROLL=600
# Phone-sized (the compact layout Android uses; snapshot-android.sh shoots the real thing).
phone=(LOCALFM_SNAPSHOT_WIDTH=412 LOCALFM_SNAPSHOT_HEIGHT=860)
for p in albums artists tracks playlists queue stats sound sources album more; do
  shot "phone-$p" LOCALFM_SNAPSHOT_PAGE=$p "${phone[@]}"
done
shot phone-playing LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 "${phone[@]}"
shot phone-np      LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 LOCALFM_SNAPSHOT_NOWPLAYING=Spectrum LOCALFM_SNAPSHOT_WAIT=3000 "${phone[@]}"
shot phone-lyrics  LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_PLAY=1 LOCALFM_SNAPSHOT_LYRICS=1 LOCALFM_SNAPSHOT_WAIT=4000 "${phone[@]}"
shot phone-vibe    LOCALFM_SNAPSHOT_PAGE=albums LOCALFM_SNAPSHOT_VIBE=1 "${phone[@]}"
shot phone-artist  "LOCALFM_SNAPSHOT_PAGE=artist:Example Band" "${phone[@]}"
