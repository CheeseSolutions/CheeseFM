# Packaging, updates and releases

The flow is CheeseGit's (`~/Development/CheeseGit/docs/release.md`), adapted to CheeseFM's native code and to
"nothing stops the music unasked".

## Decisions

- **Releases live on GitHub** (`github.com/CheeseSolutions/CheeseFM`, public): the in-app updater reads them with no token,
  and GitHub Actions has runners for every RID. GitHub is the only remote; `main` is the default branch.
- **The Velopack channel is the RID** (`win-x64`, `osx-arm64`, `linux-x64`, …): every architecture shares one release
  without file name clashes, and an installed copy keeps updating from its own channel.
- **App id `io.github.CheeseSolutions.CheeseFM`** for the desktop file, metainfo, Flatpak, icons, the X11 WM_CLASS, the
  MPRIS `DesktopEntry` and the macOS bundle id.
- **FFmpeg is our own audio-only LGPL build** (`native/ffmpeg/build.sh`, FFmpeg 8.1.3, sha256-pinned): shared
  avformat, avcodec, avutil and swresample with only the demuxers, decoders and parsers for the formats the scanner
  accepts; no programs, network, devices, filters, video or external libraries. Every package carries it next to the
  app (`$ORIGIN` / `@rpath`), with its licence (`FFmpeg-COPYING.LGPLv2.1.txt`). Ubuntu 22.04, the glibc floor, ships
  FFmpeg 4.4, so the system's is never used by packages. A Linux dev build without `native/out/<rid>/` still builds
  against the system's FFmpeg (`native/build-linux.sh`).
- **ICU stays** (no invariant globalization): sorting is culture-aware. The deb/rpm depend on libicu.
- **The AOT compiler has a security floor** (`Directory.Build.targets`, from CheeseGit): an SDK older than a fix for an
  advisory on ILCompiler gets the patched version instead of failing restore (NU1903).

## Native code

| Step | Script | Output |
|---|---|---|
| FFmpeg | `native/ffmpeg/build.sh <rid> <prefix>` | shared libraries in `<prefix>` (Windows: MSYS2 with the MSVC environment, `--toolchain=msvc`) |
| cheesefm_native | `native/build.sh <rid> <prefix>` | `native/out/<rid>/`: the library, FFmpeg's libraries and licence |

`CheeseFM.Native` copies everything in `native/out/<rid>/` beside the app (the RID, or the host's without one). In CI,
`.github/actions/cheese-native` runs both steps for a RID before every build (CheeseHub ADR 0015): FFmpeg comes from
the cache, or is built once per RID until `native/ffmpeg/build.sh` (or, for Android, the NDK in `.github/actions/ndk`)
changes.

## Packages

Packages come from CheeseHub's `cheese` tool (CheeseHub `docs/guides/cheese-tool.md`), configured in `cheese.json`
(app project, app id, Velopack packId `LocalFM`, categories, size budgets, the distro build's `CheeseUpdater=false`).
Build `native/out/<rid>/` first (above), then:

```sh
dotnet tool restore
dotnet cheese package -r <rid> --version x.y.z [--notes notes.md] [--previous <dir>]   # on the RID's OS
```

| OS | Output (`artifacts/package/<rid>/releases/`) |
|---|---|
| Windows | `LocalFM-<rid>-Setup.exe` (per user, no admin), `-Portable.zip`, `.nupkg` |
| macOS | Velopack `.pkg`, portable zip, `.nupkg`, and `LocalFM-<version>-<rid>.dmg` with an Applications link |
| Linux | AppImage + `.nupkg` (in-app updates); distro tarball `cheesefm-<version>-linux-<arch>.tar.gz`, `.deb`, `.rpm` (nfpm, or its container through podman/docker) |
| Android | `android.yml`, after a release (docs/android.md): `CheeseFM-<version>.apk` (arm64 and x64), signed with the release keystore |

- Native AOT does not cross-compile between operating systems; Windows needs the MSVC linker ("Desktop development
  with C++") and CMake.
- `--previous <dir>` (the channel's last release, from `vpk download github`) makes vpk build a delta.
- The distro tarball, `.deb`, `.rpm`, AUR and Flatpak are built with `-p:CheeseUpdater=false`, which compiles the
  updater out (`NO_UPDATER`). They install to `/usr/lib/cheesefm` with `/usr/bin/cheesefm` as a symlink.
  `desktop-file-validate` and `appstreamcli validate --pedantic` pass (one pedantic note: the app id has capitals).
- `dotnet cheese manifests --version x.y.z <dir>` fills `packaging/**/*.in` (Flatpak, AUR `PKGBUILD`, winget) with the
  version and the checksums of the files in `<dir>`. The webOS `appinfo.json.template` is not a `.in` on purpose.
- **Flatpak:** the distro tarball on `org.freedesktop.Platform` 26.08: PulseAudio, network (metadata, lyrics, vibes),
  the home folder and removable media, the MPRIS name and the tray. The system's yt-dlp cannot run inside it; the
  Import page says to locate yt-dlp's single-file `yt-dlp_linux` instead.
- **Size budget:** `dotnet cheese publish -r <rid>` checks the publish folder against `cheese.json` → `sizeBudgetMB`
  (measured 2026-11-15 with FFmpeg: linux-x64 55.6 MB, osx-arm64 54.9 MB, win-x64 ~63 MB once SkiaSharp's 100 MB of
  native .pdb files were dropped from the publish; budgets 60/60/70 MB) and lists the largest files, so a jump points
  at its cause. The APK's budget (50 MB) is in `android.yml`. The AppImage is 29 MB, the tarball 24 MB.
- **Icons:** `src/CheeseFM.UI/Assets/icon.svg` is the master. `icon.png` (512 px; the Linux packages install it as the
  512×512 icon) and the webOS `packaging/webos/*.png` (80 and 130 px) are rendered from it with resvg. The build renders
  `obj/CheeseFM.ico` and `obj/CheeseFM.icns` from the SVG (`CheeseAppIcon` in `CheeseFM.UI.csproj`, CheeseSolutions.Sdk).

## Updates

| Copy | Mode | Behaviour |
|---|---|---|
| Setup.exe, portable zip, AppImage, macOS package (Velopack) | In-app | Banner: **When I quit** (download now, install once CheeseFM quits; closing to the tray is not quitting), **Restart now** (pause, save the queue and position, install, and play on), **Skip** (remembered), × (ask again next start) |
| deb, rpm, AUR, Flatpak, Android APK | Notice | The banner says a version exists and links to its release page |
| Dev builds, publish folders | None | No checks |

- **Restart now is hidden in a vibe**: restarting would end it (for everyone, when hosting). "When I quit" stays.
- Restart now saves the player state and `update.resume=1` in the kv store before Velopack takes over; the next start
  restores the queue and position and, when music was playing, plays on.
- The updater reads GitHub releases with no token; drafts are not offered, and pre-releases only to a nightly install
  (below). Downgrades are not supported (database migrations only go forward).
- The startup check is silent on failure (offline, rate limits) and can be turned off on Sources → Updates, where
  "Check now" reports errors and "up to date".
- Release notes travel with the update (`vpk pack --releaseNotes`; the GitHub release body for the notice), and the
  new version shows them once as **What's new**. Notes for a version that never got installed are dropped.
- The AppImage asks once to add itself to the applications menu (Sources → Updates keeps the button).
- The updater is CheeseHub's (`CheeseSolutions.Updater`, `.Updater.Velopack`; ADR 0016): `Updates/AppUpdates.cs` holds
  CheeseFM's names. The banner, Sources → Updates and What's new are the suite's (`CheeseSolutions.Avalonia`,
  `UpdateBannerViewModel`, ADR 0018); `MainViewModel`'s `IUpdaterHost` adds the vibe and resume rules, and the state stays in the kv
  store (`update.check`, `update.skipped`, `update.notes`, `update.notesVersion`, `update.nightly`).
- `CHEESEFM_UPDATE_SOURCE=<folder or URL of vpk output>` replaces the GitHub feed, to try an update before publishing:

  ```sh
  dotnet cheese package -r linux-x64 --version 0.1.0 && mv artifacts/package/linux-x64 /tmp/u-v1   # the copy to update
  dotnet cheese package -r linux-x64 --version 0.1.1 --notes notes.md --previous /tmp/u-v1/releases
  CHEESEFM_UPDATE_SOURCE=$PWD/artifacts/package/linux-x64/releases /tmp/u-v1/releases/LocalFM-linux-x64.AppImage
  ```

  Verified 2026-11-15 on the Linux AppImage for both buttons, with music playing:
  `CHEESEFM_SNAPSHOT_UPDATE=quit|restart` (with a test `CHEESEFM_HOME`) presses them without a click. Velopack keeps
  downloads in `/var/tmp/velopack/LocalFM/packages`, shared by every copy; clear that folder between runs. CheeseFM
  turns off Velopack's apply-on-startup (`CheeseUpdates.RunStartupHooks` in `Program.cs`), so a pending package is only installed by the copy that
  downloaded it, never by another copy (a stable one picking up a nightly's download, or the reverse).
- Snapshots of the banner states: `CHEESEFM_SNAPSHOT_UPDATE=available|downloading|notice|whatsnew` (no network).

## Nightlies

- `.github/workflows/nightly.yml` calls CheeseHub's `app-release.yml` with `nightly: true` at 02:17 UTC (or by hand):
  when `main` changed since the last nightly, every desktop RID is built and published as the prerelease
  `vX.Y.Z-nightly.YYYYMMDD`, where X.Y.Z is the next stable version from `changes/unreleased/`. The newest 14 are kept.
  There is no nightly APK.
- Nightlies are packed on the Velopack channel `<rid>-nightly`. An installed nightly checks GitHub prereleases too, so it
  updates to newer nightlies; a stable install stays on `<rid>` and never sees them. **Nightly builds** on Sources →
  Updates switches an installed copy either way from the next start (`update.nightly`; untouched, it follows the
  install). A switch back to stable waits for a stable release newer than the nightly: no downgrades.

## CI

- `.github/workflows/ci.yml` calls CheeseHub's reusable `app-ci.yml`: checks (code style, `cheese doctor --strict`,
  a changelog fragment for changes under `src/`), the tests on Ubuntu 22.04, Windows and macOS (fixtures made with the
  ffmpeg CLI) and a real AOT publish per RID against its size budget. Each job that builds runs `cheese-native` first.
- `.github/workflows/extra.yml`: a screenshot of the published app playing a generated song on each OS (artifact
  `screenshot-<rid>`, the first look at each OS's UI), and the Release APK (trimmed, AOT, debug key) with its size
  check (`android.yml`; FFmpeg for `android-arm64`/`android-x64` is built with the NDK pinned in `.github/actions/ndk`).
- `.github/workflows/release.yml` calls CheeseHub's reusable `app-release.yml` (CheeseHub
  `docs/guides/release-process.md`): every desktop RID on its own runner, the manifests (kept as an artifact), the
  GitHub release with the notes from `CHANGELOG.md`, winget. Then `android.yml` attaches the signed APK. Optional
  secrets, listed in its header, enable macOS signing and notarization, Windows signing and winget updates. Without
  them, packages are unsigned: macOS Gatekeeper and Windows SmartScreen warn on first launch. The Android APK needs
  `ANDROID_KEYSTORE_B64` and `ANDROID_KEYSTORE_PASS`; **back up the keystore**: phones only update an app signed with
  the same key (docs/android.md).

## Making a release

1. Every user-visible change adds a fragment to `changes/unreleased/` (`dotnet cheese changes add`).
2. Actions → release → Run workflow (empty version: computed from the fragments). It opens a "Release vX.Y.Z" PR with
   `CHANGELOG.md`; edit the notes there if needed. A dry run builds every RID and releases nothing.
3. Merging that PR tags it, builds and publishes the release.
4. Updates only show up from the second release on. Install a release from GitHub and update it on each OS before
   relying on it.
5. winget: submit the first manifest by hand from the release's `manifests` artifact; with `WINGET_TOKEN`, later
   releases update it.
