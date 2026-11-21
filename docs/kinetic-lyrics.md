# Kinetic lyrics: state of the work and how to continue

Hand-over notes for the experimental "Lyrics" visualizer (branch `experimental-kinematic-lyrics`). Written
2026-11-20, after milestone 7. Everything needed to pick the work up on another machine is in this file and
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
| 5. Sheet shift, a better sung-start curve, an honest probe | done | not committed yet |
| 6. What milestone 3 skipped; line correction (off); scripts run end to end | done | not committed yet |
| 7. Twists: word effects, keyword type, symbols, transitions, refrain flood, textures | done, seen only in stills | not committed yet |

Last verified state (2026-11-20, Linux, after milestone 7): the full suite passes (69 kinetic tests); AOT
publish for linux-x64 has no trim warnings and is 56 MB against a 60 MB budget; `make-test-library.sh`
and `snapshot-all.sh` ran end to end (every shot produced) and the new arrangements and the glow were looked
at in stills. Before milestone 5, on Windows: one unrelated failure
(`LogTests.Session_file_gets_every_line_with_exceptions_indented`, a file lock on Windows), win-x64 publish
63 MB against 70 MB. Milestones 5 and 6 were not built on Windows.

## Open work

### 1. Word timing from the audio (most important)

What milestone 5 found, on 18 line-timed rock tracks of the owner's library:

- **Most lyric sheets are off by a constant.** At least 10 of 18 by 90 to 850 ms, eight of them early (the voice
  comes after the sheet's time), two late by 350 and 700 ms. Several independent curves agree on the shift
  to within a few hundredths. All earlier measurements compared against unmoved sheets, so the figures in
  the older notes (0.5 s median error, a 1.25x bump) described the sheets as much as the detector.
- **The aligner now finds this shift and moves the sheet** (`WordAligner.FindOffset`,
  `AlignOptions.FindSheetShift`, on by default, also when words are not timed from the audio). It uses a new
  curve, `TrackFeatures.CentreLevel` (plain level of the stereo centre in the voice range), and asks where
  that level rises: a line start is the voice coming back in. Four estimates must agree and the result must
  be well above chance for the number of lines. On the 18 tracks it moves 10, each within 40 ms of the
  reference found by hand with more curves, and leaves 8 alone (2 are on time, 6 are unclear).
- **The sung-start curve was replaced** by a simpler one: the stereo centre on a linear scale, each of 24
  bands compared 100 ms apart. With sheets moved, `probe` reads 1.76x (line start against just before) and
  1.37x (against inside the line); the old curve read 1.28x and 1.01x. Tried and not better: log or square
  root compression, a harmonic/percussive split, removing what repeats by bar, removing what sounds like
  other moments of the track (REPET-SIM), shorter swells.
- Words of line-timed lyrics are still **not** timed from the audio in the app
  (`AlignOptions.UseAudioForLineTimed`, default false): the curve is better but still weak, and there is
  nothing to prove word times against.

What is missing, in order:

1. **Word-timed lyrics for real music.** The library has none. `eval --held-out` is not a substitute: it
   joins two lines and asks where the second starts, which mostly tests the aligner's guess of the pause
   between them (its numbers barely move when the detector changes). A handful of enhanced LRC sheets for
   tracks in the library would make `eval --library` work and give the first real number.
2. Sheets are also tapped unevenly from line to line (the bump at line starts is about 0.3 s wide). A
   per-line correction exists (`AlignOptions.CorrectLines`, `WordAligner.CorrectLines`) and is **off**: it
   moves a line onto the clearest rise of the centre level within 0.3 s. `probe --lines` tries it and also
   runs the same rule at moments 1.7 s away from every line start, where nothing should be found. At the
   settings kept it moves 22% of the lines and fires at 10% of those other moments; looser settings give
   35% against 20%, stricter ones 11% against 4%. So up to half of its moves may be onto something that only
   happens to be there. It needs a better "voice comes in" signal, or word-timed data, before it is switched
   on. (The sung-start figures of `probe` rise with it, to about 2.2x and 1.7x, but that is circular: the
   lines were moved onto rises.)
3. The detector itself. Not tried yet: following pitch (a voice glides and wobbles, fretted and keyed
   instruments do not), which needs a finer frequency resolution than the present 1024-point spectrum.

Judge detector changes with `probe` (the two "sung starts" figures). There is a NOTE at the detector in
`TrackAnalyzer.cs`.

Heard by the owner (2026-11-20), all five on sheets the aligner had left unmoved:

- Bad Medicine: random. The sheet ran to 5:07 on a 4:19 file, so it was timed for another version. Such
  timing is now refused (`Lrclib.RunsPast`: at lookup, for stored lyrics, and on the stage, which then shows
  "These lyrics are timed for another version").
- Smoke on the Water and The House of the Rising Sun: off throughout. The files are video versions, longer
  or shorter than the record. `KineticCli shift` (fit at shifts up to 30 s) hints at +7.4 s and +9.8 s but
  not clearly (3.9 and 2.3 spreads; the sheets that are certainly right reach 5.5 or more). Not acted on.
  Open question: is a search beyond 1.2 s worth having, and how sure must it be.
- Livin' on a Prayer, Paradise City: good overall; fast or repeated words inside a line slip, which is the
  per-word estimate, not the line times.

### 2. Milestone 3's skipped items (done in milestone 6, seen only in stills)

- **Words on their side**: two arrangements, Spine (one word turned as a tall column beside a poster block)
  and Pillars (two to four short words, each turned, side by side). `Placement.Rotation`.
- **A camera move when a new part of the song opens** (`Scene.Move`, `Motion.Camera` now returns a
  `CameraPose`): a push in, a pull back or a short sideways travel over 0.7 s. Calm: a third of the zoom and
  no travel.
- **Glow cache and tiers**: the glow of each coloured word is blurred once per scene into a small picture
  (`KineticRenderer.MakeGlow`) and only drawn each frame. `KineticQuality`: Full, Plain (no glow), Light (no
  glow, every other frame). A song starts at Full and steps down one tier after sustained slow frames.

Not seen in motion: how the camera moves and the turned words feel, and whether the tiers step down sensibly
on a slow machine.

### 2b. The twists (milestone 7, seen only in stills)

The owner asked for all of these, at a moderate rate, to be tuned by feel. Nothing here was seen in motion.

- **Words that act out what they mean** (`WordEffect`, word lists in `EnglishLyricLanguage`): Fire, Frost,
  Rain, Night, Float, Fall, Shatter, Heartbeat, Streak, Shout, Whisper, and Echo for a word said twice in a
  line. One acting word a scene; a refrain always, other lines half the time (`Director.Dress`). Gentle
  looks (Editorial, Terminal, Soft) leave out Shatter, Streak and Shout. A word that names a colour takes it.
- **Keyword type** (`KeywordType`): Outline (hollow until sung), SecondFace, Slant, Underline, Box; each look
  has its own few (`StylePack.Types`).
- **Symbols** (`Symbol`, outlines in `KineticSymbols`, twenty). The owner's rule after watching: **one
  picture on stage at a time**. The refrain's picture (`Scene.Backdrop`) is large and faint behind the words
  only on the scene that opens a refrain, and only for `BackdropStay` (2.4 s); that scene has no picture by
  a word. Pictures by a word are for verses and bridges (three lines in four that have a picturable word;
  refrain lines three in ten): beside the word when the renderer finds free room next to it
  (`KineticRenderer.PlaceSymbol`), otherwise large and faint behind it. A look draws them solid or as lines
  (`StylePack.Symbols`), never both in one song.
- **Backing vocals** (words in brackets) leave the line. When they sing the line's own words again, or the
  title ("I'm wanted (wanted)"), they stand behind it as a large outline that spreads and dies away
  (`Placement.Behind`, `SceneLayout.Echoes`); the owner likes this one. When they say something else
  (`WordFlags.Aside`, decided in `Director.Asides`), they are set small and slanted in a strip under the
  line and swim up into place (`Placement.Aside`, `Motion.Swim`).
- **Song colours**: a song that keeps naming a colour (three times; in the title counts as three) is staged
  in it, with a second colour named twice (`Timeline.Colours`, `StagePalette.Named`, applied in
  `KineticViewModel`). Black among them all but puts the wash out, and the word "black" is drawn black with
  a light edge. The owner's example was "Paint It Black": red and black.
- **Transitions** (`SceneExit`, `Motion.Transition`): Twist, Flip, Sink, Scatter, Slide, ZoomThrough besides
  the plain fade; the scene straight after arrives the way the last one left.
- **Refrain**: the backdrop floods with the song's colour (`Timeline.Floods`), rings widen once a bar in
  two looks (`StylePack.Rings`), and when the whole title is sung the camera gives one push (`Scene.Hit`).
- **Textures** (`Texture`): halftone, grain, scan lines, light leaks, per look.
- Calm mode keeps the colours and leaves the movement, the specks and the special exits out. The Light tier
  leaves the specks out.

Known weak spots, from the stills: a backing vocal behind a busy line makes it harder to read; Underline on
a word turned on its side becomes a bar beside it; typed (Typewriter) lines get no twists at all.
Room beside a word is rare in the fuller arrangements, so most word pictures still end up behind the word.
To look at them: the test songs "Heart of Fire" (album "Effects") and "Black and Red" (album "Colours"),
`LOCALFM_KINETIC_TWISTS=1`, and the `fx` and `col` shots in `snapshot-all.sh`.

### 3. Skipped or partial from milestone 4

- **Remote (vibe-follow) tracks**: analysis is skipped while following, and the stage falls back to the live
  pulse. This path was never looked at on screen.
- The ui-review checklist wording about "render loops on any thread" was not revisited.

### 4. Never verified (stills cannot show it)

- Motion feel, and calm mode in motion.
- Sync by ear; seek and pause while the stage is up.
- Clicking and wheel on the timing stepper; wheel-scrolling the visualizer picker when it does not fit.
- Real output devices (Bluetooth delay), and the timing correction against them.
- Which look the resolver picks across the real library (only forced looks and synthetic songs were shot).
- Linux on screen. Tests, the CLI and the AOT publish run there; the stage has not been looked at.
- The sheet shift on screen and by ear (does a moved sheet feel right; does it combine well with the
  listener's timing correction).

### 4b. On TVs and browsers (branch `tv-kinetic`, 2026-11-21)

The stage also runs in the library share's web client (docs/lg-tv.md, "Moving lyrics"). The computer builds the
song exactly as for its own stage (`KineticPrep`, shared with `KineticViewModel`), lays it out with `KineticFonts`
for the device's stage size and sends JSON (`KineticExport`, through `IKineticStage` in LocalFM.Vibe);
`Web/client/kinetic.js` is a Canvas 2D port of `Motion` and `KineticRenderer` and must be kept in step with them.
Differences from the computer: the device's own small random choices (`unit`) are not the computer's numbers (still
steady per scene); Fold is foreshortened, not in perspective; the glow is a canvas shadow; there is no live audio
tap, so an unanalysed song has no beat; words are stretched to the computer's measured width. Symbol placement moved
from the renderer to `SceneLayout.PlaceSymbol` so both use it. Seen in desktop Chrome (60 fps, tiers stepping down
under CPU throttling); not yet seen on a TV.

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
- **A line-timed sheet may be moved as a whole** by the shift the aligner finds (`AlignedLyrics.Offset`);
  the aligned lines already carry it. Word-timed sheets are not moved.
- **Only audio features are cached.** Aligning and directing take milliseconds and are redone. Bump
  `TrackFeatures.Version` when the analysis changes (now 2).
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

The twelve templates: Stack, Punch, Cascade, Contrast, Tilt, Typewriter, Split, Fold, Spine, Pillars (the ten
a lyric line can get), Title, Ambient. The eight looks: Poster, Heavy, Grotesk, Marquee, Editorial, Marker, Terminal, Soft.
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
- `LOCALFM_KINETIC_TEMPLATE=<template>` gives every line the same arrangement.
- `LOCALFM_KINETIC_QUALITY=<Full|Plain|Light>` fixes the drawing tier.
- `LOCALFM_KINETIC_TWISTS=1` gives every line its twists (normally about half of the lines outside a refrain).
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

Test songs: `.claude/skills/ui-review/scripts/make-kinetic-songs.py <folder>` writes five WAV files with
tags, needing only Python: album "Effects" ("Heart of Fire", a word for every twist; the script prints its
line times), "Word Timed" (song "Neon Words", word-timed lyrics, a cover), "Line Timed"
("Endless Highway", line-timed), "No Lyrics" ("Quiet Hours"). Add the folder to a test library with
`LocalFM --add-folder <folder>` under a scratch `LOCALFM_HOME`. To shoot calm mode or an offset without
touching a shared test home, copy the home and set the two `kv` rows in the copy's `library.db`.

The CLI (`dotnet run --project tools/LocalFM.KineticCli -- ...`):

```
analyze <file> [--bpm N]                      tempo, confidences, analysis time
eval <file> <lyrics.lrc>                      word-timing error on one word-timed song
eval --library <library.db> [--limit N]       the same over a library's word-timed songs
eval --library <library.db> --held-out        works with line-timed lyrics, but see "Open work" 1
shift --library <library.db>                  how well each sheet fits at shifts up to 30 s: finds sheets
                                              made for another version of the song
probe --library <library.db> [--no-shift] [--lines]
                                              each sheet's shift, and how much the sung-start curve rises
                                              at the (moved) line starts; the number to watch. --lines
                                              also tries the correction of single lines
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
