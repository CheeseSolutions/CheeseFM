# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). It is generated from `changes/unreleased/` at each
release (`dotnet cheese changes release`).

## [0.5.1] - 2026-12-13

### Fixed
- Closing the main window with its close button no longer crashes CheeseFM, and the window now reopens where you left it.
- Importing a YouTube Music album no longer cuts song titles short in the preview. A title with a dash inside it, like "Crossfire (2015 - Remaster)", was split into an artist and a title, and the album's artist was missing from the heading.

## [0.5.0] - 2026-12-11

### Changed
- The app icon is larger: it now fills its square like the other CheeseSolutions apps' icons, instead of looking smaller next to them.

### Fixed
- The .deb package installs on Ubuntu 26.04 and 25.10 (it asked for an older ICU library than they ship).

## [0.4.0] - 2026-12-10

### Added
- **Light and High contrast themes**, under Sources → Appearance: System (the default) follows your desktop, including its high-contrast setting. Colours follow the shared CheeseSolutions palette, so the dark theme is a little different. Cover colours now keep the tint readable in every theme: in Light, a bright cover gives a deeper shade of its colour.
- **Nightly builds** on Sources → Updates: an installed copy can switch to the daily pre-releases, or back to regular releases (from the next start; going back waits for a release newer than the nightly).
- On Windows 11, hovering the maximize button shows the snap layouts, as it does for other windows.
- CheeseFM reopens where you left it: the window keeps its size, position and maximized state between starts.

### Changed
- `CHEESEFM_HOME` now holds CheeseFM's folders rather than being the data folder: the library is in `$CHEESEFM_HOME/data`. Only matters if you set it yourself; move the folder's contents into `data/` to keep that library.
- New icons and title bar, shared with the other CheeseSolutions apps: the icons come from the Lucide set (a few look a little different), the title bar shows the CheeseFM app icon, and on macOS the system's window buttons stay at the top left.
- The log is now one file per day (`cheesefm-YYYYMMDD.log`, the newest 10 kept, 8 MB each at most) instead of one per session. On macOS it moved to `~/Library/Logs/CheeseHub/CheeseFM`; older session logs stay where they were.

## [0.3.0] - 2026-12-08

### Added
- Nightly builds: every day that `main` changed, a build of every desktop platform is published as a pre-release on the releases page. A nightly install updates to newer nightlies; regular installs never see them.

### Changed
- CheeseFM now runs on .NET 11 (previously .NET 10), with Avalonia 12.2.
- CheeseFM is now licensed under the GNU General Public License v3.0 or later (previously MIT).

  Versions up to 0.2.0 stay available under MIT. Every build now includes CheeseFM's licence and a list of the
  bundled third-party components with their licences (`THIRD-PARTY-NOTICES.md`).

- CheeseFM has a new icon: a cheese wedge with a play button, in the CheeseSolutions suite's style.
- LocalFM is now CheeseFM, part of the CheeseSolutions app suite.

  Updates continue as before. On first start your library moves from the old `LocalFM` data folder to
  `CheeseHub/CheeseFM` (`~/.local/share/CheeseHub/CheeseFM`, `%LOCALAPPDATA%\CheeseHub\CheeseFM`, or
  `~/Library/Application Support/CheeseHub/CheeseFM/Data`). Knowledge base files exported by LocalFM (`.localfm-kb`)
  still import. The deb, rpm and AUR packages are now named `cheesefm` and replace `localfm` on upgrade.

### Fixed
- When the host ends a vibe, listeners now see "The host ended the vibe." instead of sometimes "Lost the connection to the host" (mostly on Windows).
