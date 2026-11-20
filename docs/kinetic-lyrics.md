# Kinetic lyrics: state of the work and how to continue

Hand-over notes for the experimental "Lyrics" visualizer (branch `experimental-kinematic-lyrics`). Written
2026-11-20, after milestone 4. Everything needed to pick the work up on another machine is in this file and
in the code; nothing depends on local notes.

## What it is

A fifth visualizer mode on the now-playing view. It plays the song's lyrics as a live lyric video: words
arrive in varied arrangements, follow tempo and loudness, and are styled (fonts, colours, motion) around the
song. Everything is deterministic signal processing and heuristics.

Decisions made by the owner, which still stand:

- **No AI.** No neural or learned models anywhere in this feature. Ask before proposing one.
- **Heavier processing is fine**: a whole-track background pass per song, cached per audio file, plus the live
  audio tap as fallback.
- **The stage takes over the whole now-playing view**; cover, title and artist shrink to a corner block.
- **Bundled open-licence (OFL) fonts**, licence text next to each font.
- **English only for now, but easily expandable** (`ILyricLanguage`).
- **Word-level timing is not given up.** The audio detector is too weak today (see "Open work"); it is to be
  improved, not removed.
- The owner's real library may be used for measuring, **read-only**. UI review must never point at it.
- Commit only when asked.

## Status

| Milestone | State | Commit |
|---|---|---|
| 1. Analysis, alignment, evaluation CLI | done; alignment from audio did **not** meet its goal | `1e88c90` |
| 2. Skia stage end to end | done | `1e88c90` |
| 3. Looks, cover palette, more arrangements | done, three items skipped | `02bd578` |
| 4. Polish: calm mode, timing correction, fallbacks | done | `37718cc` |

Last verified state (2026-11-20, Windows): 58 kinetic tests pass; the full suite has one unrelated failure
(`LogTests.Session_file_gets_every_line_with_exceptions_indented`, a file lock on Windows, there before this
work); AOT publish for win-x64 has no trim warnings and is 63 MB against a 70 MB budget.

## Open work

### 1. The vocal detector (most important)

Audio-based word timing does not work on real music yet.

- Measured on the owner's library (28 line-timed rock tracks, no word-timed lyrics) with
  `KineticCli eval --library <db> --held-out`: median error 520 ms, 10% of words within 100 ms.
- `KineticCli probe --library <db>` shows why: the "sung start" curve (`TrackFeatures.OnsetVocal`, built in
  `TrackAnalyzer`) is only about 1.25x its background level at known line starts. Guitars, bass and snare
  share the stereo centre and the voice range with the singer.
- Already tried: stereo-centre mask, median harmonic/percussive separation, removal of bar-repeating backing
  that follows the beat (REPET-like), swell-based onsets.
- The matching itself is fine: `WordAligner`'s dynamic program gets a 7 ms median on synthetic audio. Its
  per-line confidence does not discriminate on real music, so it cannot be used as a gate.

Consequence in the app today: line-timed lyrics are animated per line (words arrive softly in order, no
per-word hits, no holds). Only lyrics that carry real word times get per-word hits. This is controlled by
`AlignOptions.UseAudioForLineTimed` (default false; the tests and the CLI `eval` set it true).

When returning to this: improve the detector first, and judge every change with `probe` (the bump at line
starts) and `eval --held-out` before touching the aligner. There is a NOTE at the detector in
`TrackAnalyzer.cs`.

### 2. Skipped from milestone 3

- Rotated or vertical text arrangements.
- A camera move on section changes (the camera only drifts within a scene).
- A glow cache per scene and explicit quality tiers. Today glow is drawn with a blur mask filter each frame
  and is simply dropped after sustained slow frames.

### 3. Skipped or partial from milestone 4

- **Remote (vibe-follow) tracks**: analysis is skipped while following, and the stage falls back to the live
  pulse. This path was never looked at on screen.
- `make-test-library.sh` and `snapshot-all.sh` were updated but **not run end to end** (the machine had no
  ffmpeg). They pass `bash -n`; the same shots were taken by hand.
- The ui-review checklist wording about "render loops on any thread" was not revisited.

### 4. Never verified (stills cannot show it)

- Motion feel, and calm mode in motion.
- Sync by ear; seek and pause while the stage is up.
- Clicking and wheel on the timing stepper; wheel-scrolling the visualizer picker when it does not fit.
- Real output devices (Bluetooth delay), and the timing correction against them.
- Which look the resolver picks across the real library (only forced looks and synthetic songs were shot).
- Linux. All building, publishing and screenshots so far were on Windows.

### 5. Known rough edges

- A seek in snapshot mode logs one "Underrun" on the null output device. It happens in Spectrum mode too, so
  it is not from this feature. Analysing a track from cold logs none.
- Two files with identical audio are merged into one recording by the library. Test songs therefore need
  different audio (the generator varies pitch and level).
- Downbeats and key are not detected; motion follows beats, not bars.

## How it is built

```
LocalFM.App/Kinetic                  (no UI, unit-tested)
  TrackAnalyzer -> TrackFeatures -> FeatureCache   (files under cache/kinetic, keyed by audio hash)
  lyrics + TrackFeatures? -> WordAligner -> AlignedLyrics
  AlignedLyrics + features + StylePack + seed -> Director -> Timeline (Scenes)
  Scene + stage size + ITextMeasurer -> SceneLayout -> Placements
  Motion: Pose / Camera / Shake / Pulse, pure functions of time
  StylePack + StyleResolver: eight looks, chosen from genre, year, sound and lyric moods
  KineticAnalysisService: one below-normal thread; current track, then PlayerService.Upcoming

LocalFM.App/Visuals/CoverPalette.cs  Palette(rgba) -> StagePalette (Ink, Primary, Secondary, Wash)

LocalFM.UI
  Controls/KineticFonts.cs     font assets -> Skia typefaces, HarfBuzz shaping, ITextMeasurer
  Controls/KineticLyrics.cs    the control; hosts a composition custom visual
  Controls/KineticRenderer.cs  all drawing, on the render thread
  ViewModels/KineticViewModel.cs  builds the timeline off-thread, hands over a KineticSnapshot
  Views/MainWindow.axaml(.cs)  stage, corner block, stage settings, snapshot hooks

tools/LocalFM.KineticCli       analyze, eval, probe, dump, timeline
tests/LocalFM.App.Tests        KineticTests.cs, KineticStageTests.cs
```

Rules the code relies on:

- **The timeline is a pure function of time.** Seek, pause and snapshots need no special handling.
- **Same song, same video.** Seed is FNV-1a of `artist|title` (`Director.Seed`), mixed with SplitMix64
  (`Director.Mix`, `Director.Unit(seed, purpose)`). Never `Random.Shared` or `string.GetHashCode`.
- **A returning line (chorus) reuses its arrangement and its small random choices.** Chorus = a normalised
  line that occurs at least twice.
- **Only audio features are cached.** Aligning and directing take milliseconds and are redone.
  The cache is trimmed to 300 MB once per run (`FeatureCache.Trim`).
- **Analysis runs only while the Lyrics mode is on screen** (`KineticAnalysisService.Enabled`).
- **The render thread may only call the lock-free `PlayerService.Position` and `ReadVisualization`.**
  Everything else reaches it as immutable messages (`Look`, `Song`, `Release`). A new snapshot is swapped in
  at a scene boundary, never mid-line.
- **Clock**: `Position − snapshot.DelaySeconds (output latency) − Look.OffsetSeconds (the listener's
  correction)`.
- **Per-frame code does not allocate.**
- **Calm** is a property of the scene (`Scene.Calm`): motion style forced to Smooth, shake 0, tilt halved,
  pulse ignored in `Motion.Pose` and `Camera`, wash without the beat term.

The ten templates: Stack, Punch, Cascade, Contrast, Tilt, Typewriter, Split, Fold (the eight a lyric line can
get), Title, Ambient. The eight looks: Poster, Heavy, Grotesk, Marquee, Editorial, Marker, Terminal, Soft.
The seven fonts (`KineticFont` order): Anton, Archivo Black, Bebas Neue, DM Serif Display, Caveat Brush,
Space Mono Bold, Barlow SemiBold (Barlow is also the fallback for missing glyphs).

Settings (the `kv` table, via `History.Get` / `SetAsync`): `kinetic.offsetMs` (±1000, 25 ms steps),
`kinetic.calm` (`"1"`/`"0"`). The visualizer mode is saved by name (`Lyrics`).

### Avalonia and Skia facts that cost time to find

- Avalonia 12.1.6: `CompositionCustomVisualHandler` (`OnMessage`, `OnAnimationFrameUpdate`, `OnRender`),
  `compositor.CreateCustomVisual`, `ElementComposition.SetElementChildVisual`, `SendHandlerMessage`.
- The Skia canvas: `context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature`,
  then `Lease()` and `lease.SkCanvas`. There is no generic `TryGetFeature<T>`.
- SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3 are referenced explicitly (both already ship with Avalonia).
  Text is shaped with HarfBuzz directly, because plain `SKFont` advances do not kern.
- Fold uses a perspective `SKMatrix` through `canvas.Concat`.

## Working on it

Using the stage: play a song, open now playing, pick **Lyrics**. `D` toggles the timing aids (beats,
loudness, word starts, look name, palette). Bottom right: "Calmer motion" and the timing stepper (wheel
steps it, clicking the number resets).

Environment variables:

- `LOCALFM_KINETIC_STYLE=<look>` forces a look.
- Snapshot mode (see `.claude/skills/ui-review/SKILL.md`): `LOCALFM_SNAPSHOT_NOWPLAYING=Lyrics`,
  `LOCALFM_SNAPSHOT_PLAY=<album title>` (or `1` for the first album),
  `LOCALFM_SNAPSHOT_KINETIC_AT=<seconds>` (seek first; the shot is taken about 4 s later with `_WAIT=4500`),
  `LOCALFM_SNAPSHOT_KINETIC_DEBUG=1`.

Example shot (Git Bash; go through `env`, because the album title has a space):

```
env LOCALFM_OUTPUT=null LOCALFM_HOME=<test home> LOCALFM_SNAPSHOT=<out.png> LOCALFM_SNAPSHOT_PAGE=albums \
    "LOCALFM_SNAPSHOT_PLAY=Word Timed" LOCALFM_SNAPSHOT_NOWPLAYING=Lyrics LOCALFM_SNAPSHOT_KINETIC_AT=18 \
    LOCALFM_SNAPSHOT_WAIT=4500 LocalFM.exe
```

Test songs: `.claude/skills/ui-review/scripts/make-kinetic-songs.py <folder>` writes three WAV files with
tags, needing only Python: album "Word Timed" (song "Neon Words", word-timed lyrics, a cover), "Line Timed"
("Endless Highway", line-timed), "No Lyrics" ("Quiet Hours"). Add the folder to a test library with
`LocalFM --add-folder <folder>` under a scratch `LOCALFM_HOME`. To shoot calm mode or an offset without
touching a shared test home, copy the home and set the two `kv` rows in the copy's `library.db`.

The CLI (`dotnet run --project tools/LocalFM.KineticCli -- ...`):

```
analyze <file> [--bpm N]                      tempo, confidences, analysis time
eval <file> <lyrics.lrc>                      word-timing error on one word-timed song
eval --library <library.db> [--limit N]       the same over a library's word-timed songs
eval --library <library.db> --held-out        works with line-timed lyrics; the number to watch
probe --library <library.db>                  how much the sung-start curve rises at line starts
dump <file> [--csv]                           the analysed curves, one row per 10 ms
timeline <file> <lyrics.lrc> [title] [--genre G]   the look and the scenes for a song
```

Checks before calling a change done: `dotnet test LocalFM.slnx`; the AOT publish
(`dotnet publish src/LocalFM.UI -r <rid> -c Release -p:PublishAot=true`, no IL warnings, size under 70 MB);
the `ui-review` skill for anything visible. The stage is the documented exception to the app's "one strong
effect per screen" rule; the controls around it are not.

Windows notes: if the app or Visual Studio is running, `bin/Debug` is locked, so build elsewhere
(`dotnet build src/LocalFM.UI -o <scratch folder>`). The AOT link needs `vswhere.exe` on `PATH`
(`C:\Program Files (x86)\Microsoft Visual Studio\Installer`).

## The original plan, for reference

Concerns accepted at the start, still true:

1. Word alignment without source separation or phoneme models was unproven, and so far it has not worked.
2. Measuring needs real music; the synthetic test songs only prove the plumbing.
3. The stage deliberately breaks the app's restrained-UI rule; it is opt-in.
4. Procedural choreography can look random. Containment: chorus reuse, per-song seed, a limited vocabulary
   per look.
5. Flashing: no strobing or inversion cuts, shake is capped (`Motion.MaxShake`), plus calm mode.
6. Latency: output latency plus a manual correction, because Bluetooth delay is not reported reliably.

Three timing stages, each a complete experience: (1) no or untimed lyrics: title card, then the title
drifting, and a line in the corner block saying why; (2) timed lyrics before analysis finishes, or a remote
track: line timing plus the live pulse; (3) features ready: beat grid, loudness and the cover palette drive
the motion.

Ideas not started, beyond the plan: other languages (`ILyricLanguage`), using sections from the audio
rather than only from lyric structure, bar-level (downbeat) motion.
