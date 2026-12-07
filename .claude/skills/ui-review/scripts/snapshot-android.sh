#!/usr/bin/env bash
# Screenshots CheeseFM on a running Android emulator or phone (adb), in the states snapshot-all.sh uses.
#   snapshot-android.sh <out-dir> [apk]
# The apk defaults to the Debug build (src/CheeseFM.Android). The device's Music folder is the library: push the
# test library first (adb push <dir>/music/. /sdcard/Music/, from make-test-library.sh).
# Each shot starts the app fresh with CHEESEFM_SNAPSHOT_* intent extras, waits for "snapshot ready" in logcat
# (SnapshotScript has put the app in that state), then takes the screen.
set -uo pipefail
out=${1:?usage: snapshot-android.sh <out-dir> [apk]}
repo=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
apk=${2:-$repo/src/CheeseFM.Android/bin/Debug/net11.0-android/io.github.cheesesolutions.cheesefm-Signed.apk}
adb=${ADB:-$HOME/Android/Sdk/platform-tools/adb}
pkg=io.github.cheesesolutions.cheesefm
mkdir -p "$out"

"$adb" install -r "$apk" > /dev/null || { echo "install failed"; exit 1; }
"$adb" shell pm grant $pkg android.permission.READ_MEDIA_AUDIO 2> /dev/null
"$adb" shell pm grant $pkg android.permission.POST_NOTIFICATIONS 2> /dev/null
activity=$("$adb" shell cmd package resolve-activity --brief $pkg | tail -1 | tr -d '\r')

shot() { # name, then KEY=value settings
  local name=$1; shift
  local extras=(--es CHEESEFM_SNAPSHOT 1)
  for kv in "$@"; do extras+=(--es "${kv%%=*}" "${kv#*=}"); done
  "$adb" shell am force-stop $pkg
  "$adb" logcat -c
  "$adb" shell am start -n "$activity" "${extras[@]}" > /dev/null
  for _ in $(seq 120); do
    "$adb" logcat -d -s CheeseFM:I | grep -q "snapshot ready" && break
    sleep 0.5
  done
  "$adb" exec-out screencap -p > "$out/$name.png"
  [ -s "$out/$name.png" ] && echo "$out/$name.png" || echo "FAILED $name"
}

for p in albums artists tracks playlists queue stats sound sources album more; do
  shot "phone-$p" CHEESEFM_SNAPSHOT_PAGE=$p
done
shot phone-playing CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_WAIT=3000
shot phone-np      CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_NOWPLAYING=Spectrum CHEESEFM_SNAPSHOT_WAIT=3000
shot phone-lyrics  CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_PLAY=1 CHEESEFM_SNAPSHOT_LYRICS=1 CHEESEFM_SNAPSHOT_WAIT=4000
shot phone-vibe    CHEESEFM_SNAPSHOT_PAGE=albums CHEESEFM_SNAPSHOT_VIBE=1
"$adb" shell am force-stop $pkg
