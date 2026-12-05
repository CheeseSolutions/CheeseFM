# CheeseFM

A local-first music player and music knowledge base: Native AOT .NET 10 + Avalonia, FFmpeg decoding, miniaudio output.

## Layout

| Path | What |
|---|---|
| `native/cheesefm_native` | C shim: lock-free output ring + miniaudio device (pause/volume/seek fades on the audio thread), FFmpeg decoder/prober |
| `src/CheeseFM.Core` | ULID ids, logging, data paths |
| `src/CheeseFM.Native` | `[LibraryImport]` bindings + safe wrappers (`AudioOutput`, `Decoder`, `MediaProbe`) |
| `src/CheeseFM.Playback` | Gapless engine: engine thread decodes into the ring, splices the next track sample-exactly |
| `src/CheeseFM.Library` | SQLite knowledge base (MusicBrainz-shaped schema in `Migrations/`), scanner, importer, watcher, queries |
| `src/CheeseFM.Metadata` | Provider contract (implementations are the next phase) |
| `src/CheeseFM.App` | Play queue, player service (history, ReplayGain, resume) |
| `src/CheeseFM.Vibe` | "Vibe together": host shares playback, listeners follow in sync (TLS, invite codes, remote file streaming); the library share for TVs and browsers (`Library/`, `Web/`, docs/lg-tv.md) |
| `src/CheeseFM.UI.Shared` | The UI every app head shares: `App` (styles), `MainView` and the pages, view models, controls, `AppHost` (composition root) |
| `src/CheeseFM.UI` | Desktop app (`CheeseFM` executable): window chrome, tray, miniplayer, MPRIS, Velopack; `--vibe-host` / `--vibe-join CODE` |
| `src/CheeseFM.Android` | Android app: the shared UI in its phone layout, background playback with a media notification, vibes (docs/android.md; needs the android workload, so not in `CheeseFM.slnx`) |
| `packaging/webos` | The TV client as an LG webOS app (`build.sh` → .ipk for Developer Mode; docs/lg-tv.md) |
| `tools/CheeseFM.VibeCli` | Headless vibe harness: `host [--null] a.flac b.mp3` prints an invite, `join [--null] [--debug] CODE` follows it |
| `tools/CheeseFM.EngineCli` | Headless engine harness: `dotnet run --project tools/CheeseFM.EngineCli -- a.flac b.mp3` |

## Build

Needs the .NET 10 SDK, CMake, a C compiler and FFmpeg 8.x shared libraries (`libavformat.so.62`…; runtime
packages are enough, the FFmpeg headers and miniaudio are vendored under `native/third_party`).

```sh
dotnet build                               # on Linux also builds native/out/linux-x64/libcheesefm_native.so via CMake
dotnet test                                # needs the ffmpeg CLI for fixtures (tests skip without it)
dotnet run --project src/CheeseFM.UI        # or: -- --add-folder ~/Music
dotnet publish src/CheeseFM.UI -r linux-x64 -c Release   # Native AOT
```

Bundled FFmpeg (what packages ship, on any OS; Windows runs these in MSYS2 / Git Bash):

```sh
native/ffmpeg/build.sh linux-x64 /tmp/ffmpeg   # audio-only LGPL FFmpeg 8.1.3
native/build.sh linux-x64 /tmp/ffmpeg          # cheesefm_native + FFmpeg's libraries into native/out/linux-x64/
```

## Install and release

Releases are on [GitHub](https://github.com/CheeseSolutions/CheeseFM/releases): Windows `Setup.exe`/portable zip, macOS
`.pkg`/`.dmg`, Linux AppImage (these update themselves), and `.deb`, `.rpm`, a tarball plus Flatpak, AUR and winget
manifests (the package manager updates those). `./package.sh <version>` (`package.ps1` on Windows) builds them
locally; [docs/release.md](docs/release.md) has the whole flow, CI and how to make a release.

## Environment

- `CHEESEFM_HOME` — data folder (default: `~/.local/share/CheeseHub/CheeseFM`; data from LocalFM is moved there on first start): `library.db`, `images/`, `logs/`
- `CHEESEFM_LOG=debug|info|warning|error` — how much goes into the session log (default `info`)
- `CHEESEFM_OUTPUT=null` — silent real-time output (headless runs)
- `CHEESEFM_UPDATE_SOURCE=<folder or URL>` — read updates from vpk output instead of GitHub (docs/release.md)
- `CHEESEFM_SNAPSHOT=out.png` (+ `CHEESEFM_SNAPSHOT_PAGE=albums|album|artists|tracks|playlists|queue|sources`, `CHEESEFM_SNAPSHOT_PLAY=1`) — render the window to PNG and exit

## Session logs

Every run writes `<data folder>/logs/cheesefm-<date>-<time>-<pid>.log` (the newest 10 are kept; on Windows the data
folder is `%LOCALAPPDATA%\CheeseHub\CheeseFM`, on macOS `~/Library/Application Support/CheeseHub/CheeseFM/Data`). It starts with the version, OS,
audio device and sound settings, then records every play, pause, seek and skip with who asked (`app`, `key Space`,
`seek bar`, `tray`, `MPRIS :1.42`, `vibe`, …; `busctl --user status :1.42` names an MPRIS client's process), and
anything that could be heard as a dropout: underruns, audio gaps where the system ran the audio thread late,
engine-thread stalls, and the device stopping or moving. Logging only queues the line; a background thread writes it.

## Licence

CheeseFM is free software under the [GNU General Public License v3.0 or later](LICENSE) (`GPL-3.0-or-later`).
Versions up to 0.2.0 were released under the MIT licence.
The bundled components and their licences are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Packages ship an audio-only build of
[FFmpeg](https://ffmpeg.org), licensed under the LGPL 2.1 or later, as separate shared libraries next to the app with their licence
(`FFmpeg-COPYING.LGPLv2.1.txt`). `native/ffmpeg/build.sh` rebuilds them from the pinned FFmpeg source.
