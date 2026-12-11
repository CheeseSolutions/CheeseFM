<div align="center">
  <img src="src/CheeseFM.UI/Assets/icon.svg" width="128" alt="CheeseFM icon">

  # CheeseFM

  **A music player for the music you own, with a knowledge base about all of it.**

  <!-- cheese:badges -->
  [![CI](https://img.shields.io/github/actions/workflow/status/CheeseSolutions/CheeseFM/ci.yml?branch=main&label=CI)](https://github.com/CheeseSolutions/CheeseFM/actions/workflows/ci.yml)
  [![Latest release](https://img.shields.io/github/v/release/CheeseSolutions/CheeseFM?label=release)](https://github.com/CheeseSolutions/CheeseFM/releases/latest)
  [![Nightly](https://img.shields.io/github/v/release/CheeseSolutions/CheeseFM?include_prereleases&label=nightly)](https://github.com/CheeseSolutions/CheeseFM/releases)
  [![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)
  ![Platforms: Linux | Windows | macOS](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-lightgrey)
  <!-- /cheese:badges -->
</div>

CheeseFM plays your own music files and builds a rich, local knowledge base around them: album details, covers,
synced lyrics, artist profiles and your listening history. It works fully offline, needs no account, and keeps
everything on your computer.

## Features
- Gapless playback, crossfade, a 10-band equalizer and ReplayGain
- Album and track details, covers, synced lyrics (highlighted word by word) and artist profiles from free online services, stored locally
- Tidy up messy names and albums, or edit everything by hand
- Files are recognised by their audio, so moved or renamed files keep their history
- Listening statistics
- Vibe together: friends listen to the same music at the same time, each with their own volume
- Play your library on a smart TV or in any browser at home
- A miniplayer and a tray icon; media keys and "now playing" on Linux (MPRIS)

## Screenshots
| Dark | Light |
|---|---|
| ![Albums](docs/screenshots/main-dark.png) | Not yet (CheeseFM has a dark theme only) |
| ![Now playing](docs/screenshots/nowplaying-dark.png) | |

## Install
<!-- cheese:install -->
**[Download the latest release](https://github.com/CheeseSolutions/CheeseFM/releases/latest)**

| OS | Recommended | Also available |
|---|---|---|
| Windows | Setup.exe (per user, no admin) | Portable zip. winget: not yet |
| macOS | .dmg | .pkg, zip. Homebrew: not yet |
| Linux | [Flatpak](https://cheesesolutions.github.io/flatpak/io.github.CheeseSolutions.CheeseFM.flatpakref) (`io.github.CheeseSolutions.CheeseFM`) or AppImage | [apt/dnf repo](https://cheesesolutions.github.io/packages/) (`cheesefm`), .deb, .rpm, tar.gz. AUR: not yet |

Nightly builds: the pre-releases on the [releases page](https://github.com/CheeseSolutions/CheeseFM/releases); a nightly install updates to newer nightlies.
<!-- /cheese:install -->

## Updating
Setup.exe, portable, AppImage and macOS installs update themselves from inside the app. For .deb, .rpm and tar.gz
installs, the app tells you when a new version is out; install the new package. From the apt/dnf repo, your package
manager updates it (`apt upgrade`, `dnf upgrade`), and the Flatpak with `flatpak update`. A nightly install updates only to newer nightlies; a regular
install never gets a nightly.

## Development
You need the .NET 11 SDK, CMake and a C compiler. On Linux, FFmpeg 8.x shared libraries are also needed.

```sh
dotnet build
dotnet test
dotnet run --project src/CheeseFM.UI
```

[docs/development.md](docs/development.md) covers prerequisites per OS, packaging, environment variables and logs.
[docs/architecture.md](docs/architecture.md) explains how the code is organised.

## Contributing
PRs welcome. Sign off commits (`git commit -s`, DCO) and add a changelog fragment (`changes/unreleased/`). See
[CONTRIBUTING.md](CONTRIBUTING.md).

## License
<!-- cheese:footer -->
[GPL-3.0-or-later](LICENSE). Part of the [CheeseHub](https://github.com/CheeseSolutions/CheeseHub) suite.
<!-- /cheese:footer -->

Versions up to 0.2.0 were released under the MIT licence. Builds include an audio-only, LGPL-2.1-or-later build of
[FFmpeg](https://ffmpeg.org) as separate shared libraries; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists
every bundled component and its licence.
