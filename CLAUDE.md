# CheeseFM: guidance for AI sessions

CheeseFM is a local-first music player and music knowledge base: Native AOT .NET 11 + Avalonia 12 for the desktop
(Linux, Windows, macOS) and Android, FFmpeg for decoding, and miniaudio for output through a small C layer
(`native/cheesefm_native`). The library is a SQLite knowledge base. "Vibe together" syncs playback between machines.

This app follows the CheeseSolutions suite standards in [CheeseHub](https://github.com/CheeseSolutions/CheeseHub)
(`docs/standards/requirements.md`). Suite-wide work happens in the hub. The hub's checklist for this app is
`work/migrations/cheesefm.md` there.

## Commands
```sh
dotnet build                                  # Linux: also builds the native library via CMake if missing
dotnet test                                   # needs the ffmpeg CLI (fixture tests skip without it)
dotnet run --project src/CheeseFM.UI          # the desktop app
dotnet publish src/CheeseFM.UI -r linux-x64 -c Release    # Native AOT
dotnet cheese package -r linux-x64 --version <v>   # every package for this OS (needs native/out/<rid>/, docs/release.md)
CHEESEFM_HOME=/tmp/cfm CHEESEFM_OUTPUT=null CHEESEFM_SNAPSHOT=out.png dotnet run --project src/CheeseFM.UI   # screenshot and exit
```
For UI changes, use the `ui-review` skill: a synthetic test library plus headless snapshots of every screen.

## Project map
- `src/CheeseFM.Core`: ids (ULID), logging, data paths (`AppPaths`), app identity (`AppInfo`)
- `src/CheeseFM.Native`: `[LibraryImport]` bindings to `cheesefm_native` (output ring, decoder, prober)
- `src/CheeseFM.Playback`: gapless engine (decode thread → native ring → audio callback)
- `src/CheeseFM.Library`: SQLite knowledge base, scanner, importer, watcher, queries, `Migrations/*.sql`
- `src/CheeseFM.Metadata`: online metadata providers (covers, lyrics, profiles)
- `src/CheeseFM.Ingest`: importing music from folders, zips and links
- `src/CheeseFM.App`: play queue, `PlayerService`, sound settings, visuals
- `src/CheeseFM.Vibe`: vibe together (TLS host/client), the library protocol, the TV/browser client (`Web/`)
- `src/CheeseFM.Desktop`: MPRIS, sleep guard
- `src/CheeseFM.UI.Shared`: every view, view model and control; `AppHost` is the composition root
- `src/CheeseFM.UI`: the desktop head (window chrome, tray, miniplayer, Velopack updates)
- `src/CheeseFM.Android`: the Android head (not in `CheeseFM.slnx`; needs the android workload)
- `tools/`: VibeCli and EngineCli (headless harnesses)
- Build settings and shared package versions come from `CheeseSolutions.Sdk` (`global.json` → `msbuild-sdks`; CheeseHub
  `docs/guides/sdk.md`). It also renders the app icons from `Assets/icon.svg`. Overrides in `Directory.Build.props` are
  recorded exceptions.
- `native/`: the C layer, the pinned FFmpeg build (`native/ffmpeg/build.sh`), vendored headers

## Rules and gotchas
- **Native AOT everywhere** (`IsAotCompatible` is on for all non-test projects): no reflection-based JSON (use the
  `[JsonSerializable]` source-generated contexts) and no runtime code generation.
- **The audio thread never waits on managed code.** Pause, volume and seek fades run in `cheesefm_native`. Keep
  locks, allocation and I/O out of the engine's hot path. Logging only queues the line.
- **Database migrations are append-only.** They are numbered `Migrations/NNNN_*.sql` and tracked by
  `PRAGMA user_version`; never edit one that has shipped.
- **Data lives under `AppPaths`** (`CheeseHub/CheeseFM`); never build user paths by hand. `CHEESEFM_HOME` overrides
  it for tests and reviews (data then lives in `$CHEESEFM_HOME/data`); never point tests or reviews at the real library.
- **Names from before the LocalFM → CheeseFM rename are kept on purpose**: the Velopack `packId` (`LocalFM`, the
  update identity of released builds), `AppInfo.Legacy`, `KnowledgeBundle.LegacyFormat`, and the packages'
  `replaces`. Don't rename them.
- **Commits** need a DCO sign-off (`git commit -s`). User-visible changes add `changes/unreleased/<slug>.md`. PRs are
  squash-merged.
- The Vibe session tests depend on network timing and sometimes fail on macOS CI (tracked in the hub).

## Docs
- `docs/architecture.md`: dependency direction, project table, key flows
- `docs/development.md`: prerequisites per OS, build, environment variables, session logs
- `docs/release.md`: packages, CI and releases
- `docs/android.md`, `docs/lg-tv.md`: the Android app and the LG webOS TV client
- `THIRD-PARTY-NOTICES.md`: bundled components and their licences
