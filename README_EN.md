[English](README_EN.md) | [简体中文](README.md)

**Website & docs:** [itsdapples.github.io/Mourningstar-Launcher](https://itsdapples.github.io/Mourningstar-Launcher/)

# Mourningstar Launcher

**Mourningstar-Launcher** — a Windows launcher and Mod manager for *Warhammer 40,000: Darktide*.

[![Release](https://img.shields.io/github/v/release/ItsDApples/Mourningstar-Launcher?style=flat-square&label=release)](https://github.com/ItsDApples/Mourningstar-Launcher/releases)
[![Downloads](https://img.shields.io/github/downloads/ItsDApples/Mourningstar-Launcher/total?style=flat-square&label=downloads)](https://github.com/ItsDApples/Mourningstar-Launcher/releases)
[![Stars](https://img.shields.io/github/stars/ItsDApples/Mourningstar-Launcher?style=flat-square&label=stars)](https://github.com/ItsDApples/Mourningstar-Launcher/stargazers)
[![Forks](https://img.shields.io/github/forks/ItsDApples/Mourningstar-Launcher?style=flat-square&label=forks)](https://github.com/ItsDApples/Mourningstar-Launcher/forks)
[![Issues](https://img.shields.io/github/issues/ItsDApples/Mourningstar-Launcher?style=flat-square&label=issues)](https://github.com/ItsDApples/Mourningstar-Launcher/issues)
[![License](https://img.shields.io/badge/license-PolyForm%20Noncommercial%201.0.0-blue?style=flat-square)](LICENSE)

![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=flat-square&logo=windows&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET%208-512BD4?style=flat-square&logo=csharp&logoColor=white)
![Tauri](https://img.shields.io/badge/Tauri-2-24C8DB?style=flat-square&logo=tauri&logoColor=white)
![Rust](https://img.shields.io/badge/Rust-stable-000000?style=flat-square&logo=rust&logoColor=white)
![WebView2](https://img.shields.io/badge/WebView2-Runtime-0A84FF?style=flat-square&logo=microsoftedge&logoColor=white)

## Overview

Mourningstar Launcher is a desktop tool for *Warhammer 40,000: Darktide* on Windows. It manages enabled/disabled states, load order, notes and profiles for game Mods, supports full-featured Mod pack import/export, backup and restore, DMF component installation and shader cache building, and integrates Nexus Mods search, official REST downloads and update checks.

The project uses **Tauri 2 + Rust** as the desktop shell and a **C# / .NET 8** single-file sidecar for all business logic. The frontend is plain HTML / CSS / JavaScript with no runtime build step.

## Tech Stack

| Layer | Technology |
| --- | --- |
| Desktop app | Tauri 2, WebView2, Windows NSIS installer |
| Shell | Rust, `tauri-plugin-single-instance`, `nxm://` protocol registration |
| Business backend | C# / .NET 8, trimmed single-file publish, JSON-RPC over stdin/stdout |
| Frontend | Plain HTML / CSS / JavaScript (no build step) |
| Data | `System.Text.Json`, Windows DPAPI credential encryption, NDJSON / ZIP |
| Networking | Nexus Mods GraphQL v2, REST v1, NXM download authorization, HTTP/hosts relay compatibility |
| Tests / CI | xUnit, GitHub Actions (Windows), headless UI Preview screenshots and assertions |
| Packaging | NSIS, LZMA, `gh release`, SHA-256 checksums |

## Project Statistics

| Latest Release | Total Downloads | Stars | Forks | Open Issues |
| --- | --- | --- | --- | --- |
| [![Release](https://img.shields.io/github/v/release/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/releases) | [![Downloads](https://img.shields.io/github/downloads/ItsDApples/Mourningstar-Launcher/total?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/releases) | [![Stars](https://img.shields.io/github/stars/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/stargazers) | [![Forks](https://img.shields.io/github/forks/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/forks) | [![Issues](https://img.shields.io/github/issues/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/issues) |

> Statistics are rendered live by GitHub / Shields.io. Download counts are based on GitHub Releases asset downloads.

## Authors & Upstream

- **Maintainer**: ItsDApples (display name DApples_) — [GitHub](https://github.com/ItsDApples)
- **Upstream project**: [CiJhuiDi/DarktideModManager](https://github.com/CiJhuiDi/DarktideModManager) (formerly "Darktide Mod Manager")
- **Upstream author**: CiJhuiDi (display name CiJhuiDi7788) — [GitHub](https://github.com/CiJhuiDi)
- **Repository**: [ItsDApples/Mourningstar-Launcher](https://github.com/ItsDApples/Mourningstar-Launcher)

Mourningstar Launcher references the feature design of the upstream Darktide Mod Manager project, with the UI and core rewritten in Tauri 2 + C# / .NET 8. The upstream license and `Required Notice` are preserved in [LICENSE](LICENSE). The upstream project, Mod authors and game companies are independent third parties.

## Feature Highlights

- **Mod management**: three-pane enabled/disabled/detail view, search, drag-and-drop ordering, profiles, dirty-state save/undo, and write locks while the game is running.
- **Dedicated note store**: notes live in `mod_notes.json`; enabled lines contain only the Mod name, while only disabled `--ModName` lines may carry inline notes, avoiding Mod Loader parse errors.
- **Import / export**: archives and single Mods; the load order and Mods folder independently use replace / merge / keep; packs preserve the full load order and enabled/disabled states; merge keeps the local existing order and only appends new Mods, while dependency/order checks prompt the user to adjust order manually; automatic backups before replacement; notes are imported and exported.
- **Backup & cleanup**: all backups are centralized under the launcher's `backups/` folder; the settings page offers manual or scheduled cleanup of old backups, downloads cache and shader cache.
- **DMF & launch**: install, enable, disable and fully uninstall DMF; full uninstall restores the game patch and removes DMF components and tools while keeping other Mods; launch/kill the game, runtime write lock, pre-launch shader cache validation.
- **Nexus Mods**: public GraphQL search/details; personal API Key + official REST `download_link.json`; Premium downloads directly, free accounts continue through the `nxm://` callback from the browser's "Mod Manager Download" button; update checks cover all installed Mods with selectable batch updates.
- **Logs & diagnostics**: log levels/search, Mod error ranking, crash analysis, diagnostic ZIP export and one-click reveal in Explorer.
- **Task Center**: a persistent bottom-right entry opens a dedicated task page. Launcher update downloads, Nexus downloads / batch updates, import/export, backups, cleanup, DMF and performance tools appear as tiles with percentage progress, status and elapsed time. Download tasks show real byte progress and can be cancelled; finished tasks can be cleared.
- **Treasure Box**: sidebar entry with vertical navigation for "Useful Docs & Links" and "Handy Tools". Documents are external-link cards to the original author's page without reposting content; Handy Tools includes "Launch via Original Launcher", **Frame Generation Unlock** (backs up and replaces `binaries\dbghelp.dll`, with restore), and **Memory / Streaming Texture Optimization** (backs up and edits `Launcher.exe.config`, `settings_common.ini` and `win32_settings.ini`, with one-click restore).
- **Launcher auto-update**: choose Stable or Beta under Settings → About; each option reads its own channel from the official update API and releases are published separately. Checks automatically at startup and every 6 hours for the selected channel, or manually; shows release notes; before every download it speed-tests the direct GitHub URL, gh-proxy.com and gh.api.99988866.xyz and uses the fastest reachable route, with automatic fallback to the others; verifies file size and SHA-256, then launches the installer.
- **UI & settings**: light luminous glass interface, six themes, new emblem and custom in-app logo color; settings tabs "General / Appearance / Backup & Cache / About / Developer (hidden)".

> See **[Detailed Features](docs/FEATURES.md)** for the complete documentation.

## Download & Install

Go to **[GitHub Releases](https://github.com/ItsDApples/Mourningstar-Launcher/releases/latest)** and download the latest:

```text
Mourningstar_v<version>_x64-setup.exe
```

### Requirements

- Windows 10 / 11 x64
- WebView2 Runtime (usually included on Windows 11; may need installation on some Windows 10 systems)
- No separate .NET runtime installation is required (the sidecar is self-contained and bundled with the installer)

### Steps

1. Download `Mourningstar_v<version>_x64-setup.exe` from Releases; each Release also provides `SHA256SUMS.txt` for installer verification.
2. Run the installer and follow the prompts.
3. On first launch, choose the Darktide folder containing `bundle` or `Mods` under **Settings → General**, then install/enable DMF as needed.
4. To use Nexus integration, enter and verify your personal API Key on the **Nexus** page. For free accounts, click **Mod Manager Download** on the browser Mod page when downloading.

> Back up your game directory, Mods and important configuration before installing or updating. Legacy data from the previous application identifier is copied automatically on first launch.

## Documentation

| Document | Description |
| --- | --- |
| [Detailed Features](docs/FEATURES.md) | Complete feature documentation and behavior details |
| [Architecture](docs/ARCHITECTURE.md) | Layers, module responsibilities, write safety, load-order format and release size |
| [Nexus Integration](docs/NEXUS.md) | API Key, official REST, NXM, update checks, networking and hosts relay |
| [Building & Releasing](docs/BUILDING.md) | Local build, dependencies, CI / Release flow and versioning steps |
| [Legal & Disclaimer](docs/LEGAL.md) | Unofficial notice, usage risks, disclaimer, upstream and third-party attribution |
| [Third-Party Licenses](THIRD_PARTY_LICENSES.md) | Licenses for DMF, dtkit-patch, dt-mod-autopatch and other components |

## Building

Requires Windows 10/11, .NET 8 SDK, Node.js 22, Rust stable (MSVC toolchain) and WebView2 Runtime:

```powershell
./scripts/build.ps1
```

See [Building & Releasing](docs/BUILDING.md) for build dependencies, output paths and release steps.

## License & Risk Notice

This project is licensed under **PolyForm Noncommercial License 1.0.0**. **Commercial use is prohibited.** Redistribution must include the license and Required Notice; see [LICENSE](LICENSE).

This is an unofficial community tool and is not affiliated with, endorsed by or sponsored by Fatshark, Games Workshop, Nexus Mods or their affiliates. It modifies the game directory, Mod load order, DMF components and related caches. Back up your data before use and read the **[Legal Notice, Risk Warning & Disclaimer](docs/LEGAL.md)**.
