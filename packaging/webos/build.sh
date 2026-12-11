#!/usr/bin/env bash
# Builds the CheeseFM TV app for LG webOS: packaging/webos/build.sh [out-dir]
# The app is the same web client CheeseFM serves (src/CheeseFM.Vibe/Web/client); packaged, it asks once for the
# computer's address. Needs Node.js: ares-package comes from @webos-tools/cli via npx. Install it on a TV in
# Developer Mode (docs/lg-tv.md).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
out=${1:-${OUT:-${TMPDIR:-/tmp}/cheesefm-package}/webos}
# The version: VERSION, else the newest stable tag (webOS wants x.y.z, so no nightly tags).
version=${VERSION:-$(git -C "$repo" describe --tags --abbrev=0 --match 'v[0-9]*' --exclude '*-*' 2>/dev/null | sed 's/^v//')}
version=${version:-0.0.0}

stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
cp -r "$repo/src/CheeseFM.Vibe/Web/client/." "$stage/"
cp "$repo/src/CheeseFM.UI/Assets/icon.svg" "$stage/icon.svg"
cp "$here/icon.png" "$here/largeIcon.png" "$stage/"
sed "s/@VERSION@/$version/" "$here/appinfo.json.template" > "$stage/appinfo.json"

mkdir -p "$out"
npx --yes -p @webos-tools/cli@3.2.6 ares-package --no-minify "$stage" -o "$out" > /dev/null
ls "$out"/io.github.cheesesolutions.cheesefm.tv_"$version"_all.ipk
