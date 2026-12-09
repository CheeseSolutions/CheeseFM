# Development

## Prerequisites

| OS | Needed |
|---|---|
| All | .NET 11 SDK (`global.json`: 11.0.100 or a later feature band); nuget.org reachable for `CheeseSolutions.Sdk`; the `ffmpeg` CLI for test fixtures (tests that need it skip without it) |
| Linux | CMake, a C compiler (Ninja optional), FFmpeg 8.x shared libraries (`libavformat.so.62`…; runtime packages are enough) |
| macOS | Xcode command line tools, CMake; build the bundled FFmpeg and the native library with the scripts below |
| Windows | Visual Studio with the C++ workload, CMake, Git Bash for `native/build.sh`, MSYS2 for `native/ffmpeg/build.sh` |
| Android | The `android` workload (`dotnet workload install android`), JDK 21 and the NDK; see [android.md](android.md) |

The FFmpeg headers and miniaudio are vendored under `native/third_party`.

## Build, run, test

```sh
dotnet build                                # on Linux also builds native/out/linux-x64/libcheesefm_native.so via CMake
dotnet test                                 # needs the ffmpeg CLI for fixtures
dotnet test --project tests/CheeseFM.Vibe.Tests --filter-method "*reconnects*"   # one suite, some tests
dotnet run --project src/CheeseFM.UI        # or: -- --add-folder ~/Music
dotnet publish src/CheeseFM.UI -r linux-x64 -c Release   # Native AOT
dotnet format CheeseFM.slnx --severity warn  # fix code style (CI checks it with --verify-no-changes)
```

Code style comes from `.editorconfig`, which CheeseHub manages: change it there, not here. Style breaks are build
errors. `dotnet format` fixes them; the Android project is outside the solution, so format it on its own
(`dotnet format src/CheeseFM.Android/CheeseFM.Android.csproj --severity warn`, needs the Android workload).

`dotnet tool restore` then `dotnet cheese doctor` checks the repo against the CheeseHub standards (CI runs it with `--strict`: any warning fails the build). An
accepted deviation goes in `cheese.json` with its reason (and a comment at the override in `Directory.Build.props`).

On macOS and Windows (and to use the bundled FFmpeg on Linux), build the native folder first:

```sh
native/ffmpeg/build.sh <rid> /tmp/ffmpeg    # audio-only LGPL FFmpeg 8.1.3
native/build.sh <rid> /tmp/ffmpeg           # cheesefm_native + FFmpeg's libraries into native/out/<rid>/
```

## Package and release
`dotnet cheese package -r <rid> --version <version>` builds every package for this OS locally (after `native/out/<rid>/`). [release.md](release.md) has the
whole flow, CI and how to make a release.

## Environment variables

- `CHEESEFM_HOME` — moves CheeseFM's folders for tests and reviews: data in `$CHEESEFM_HOME/data` (`library.db`, `images/`,
  `logs/`), also `config/` and `cache/` (CheeseHub's config-paths standard). Default data folder: `~/.local/share/CheeseHub/CheeseFM`,
  `%LOCALAPPDATA%\CheeseHub\CheeseFM`, `~/Library/Application Support/CheeseHub/CheeseFM/Data` (logs: `~/Library/Logs/CheeseHub/CheeseFM`);
  data from LocalFM is moved there on first start
- `CHEESEFM_LOG=debug|info|warning|error` — how much goes into the log (default `info`). The log is CheeseSolutions.Platform's
  `AppLog` (Serilog): daily files `cheesefm-YYYYMMDD.log`, 8 MB each at most, the newest 10 kept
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

## Screenshots and UI review
The `ui-review` skill (`.claude/skills/ui-review`) builds a synthetic test library
(`scripts/make-test-library.sh <dir>`) and renders every screen headlessly (`scripts/snapshot-all.sh`), using
`CHEESEFM_SNAPSHOT`.
