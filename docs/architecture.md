# Architecture

CheeseFM is a Native AOT .NET 11 + Avalonia app. FFmpeg decodes, and miniaudio drives the audio device through a
small C layer. Dependencies point downwards:

- `UI` (desktop) → `UI.Shared`, `Desktop`; `Android` → `UI.Shared`
- `UI.Shared` → `App`, `Vibe`, `Ingest`
- `Vibe`, `Desktop` → `App`
- `App` → `Playback`, `Library`, `Metadata`
- `Metadata`, `Ingest` → `Library`
- `Library`, `Playback` → `Native` → `Core` (no dependencies)

## Projects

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
| `src/CheeseFM.Desktop` | Desktop OS integration: MPRIS (media keys, "now playing") on Linux, and keeping the system awake while playing (`SleepGuard`) |
| `src/CheeseFM.UI` | Desktop app (`CheeseFM` executable): window chrome, tray, miniplayer, MPRIS, Velopack; `--vibe-host` / `--vibe-join CODE` |
| `src/CheeseFM.Android` | Android app: the shared UI in its phone layout, background playback with a media notification, vibes (docs/android.md; needs the android workload, so not in `CheeseFM.slnx`) |
| `packaging/webos` | The TV client as an LG webOS app (`build.sh` → .ipk for Developer Mode; docs/lg-tv.md) |
| `tools/CheeseFM.VibeCli` | Headless vibe harness: `host [--null] a.flac b.mp3` prints an invite, `join [--null] [--debug] CODE` follows it |
| `tools/CheeseFM.EngineCli` | Headless engine harness: `dotnet run --project tools/CheeseFM.EngineCli -- a.flac b.mp3` |

## Key flows
- **Playback:** `PlayerService` (App) keeps the queue and asks `PlaybackEngine` (Playback) to play. The engine thread
  decodes with FFmpeg into the native ring buffer, and miniaudio's callback drains it. Pause, volume and seek fades
  run on the audio thread, so a GC pause never reaches the speakers. The next track is spliced in sample-exactly
  (gapless).
- **Library:** `Scanner` (Library) identifies files by their audio content, so moved or renamed files keep their
  history. It writes them into the SQLite knowledge base (MusicBrainz-shaped schema, `Migrations/`).
  `MetadataService` fills in details from online services when allowed and keeps everything locally.
- **Vibe together:** `VibeHost` shares the queue and the playback clock over TLS. Listeners follow in sync and
  stream files they don't have. The same library protocol serves TVs and browsers (`Web/`, docs/lg-tv.md).
- **Startup:** `AppHost` (UI.Shared) is the composition root. It resolves the data folder (`AppPaths`), starts the
  session log and builds every service.
