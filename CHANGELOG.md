# Changelog

All notable changes to this project are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). It is generated from `changes/unreleased/` at each
release (`dotnet cheese changes release`).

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
