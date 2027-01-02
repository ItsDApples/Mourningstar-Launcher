**English** | [简体中文](zh-CN/FEATURES.md)

# Detailed Features

This document is the complete feature reference for [README](../README.md). See [ARCHITECTURE.md](ARCHITECTURE.md) for architecture and data flow, and [NEXUS.md](NEXUS.md) for Nexus details.

## Mod Management

- Three-pane main view: **Disabled / Enabled / Details**.
- Search by Mod name, display name, author or note; double-click to toggle; drag to reorder; enable across panes.
- Local edits are kept in memory until **Save Changes** is clicked. Dirty state is shown and **Undo** restores the last saved order.
- Right-click menu: enable/disable and open the Mod's own folder. Library-related menu items are currently commented out.

## Dedicated Note Store (`mod_notes.json`)

- Notes are stored in `mod_notes.json` in the launcher data directory, never at the end of enabled load-order lines.
- Load-order format:
  - **Enabled line contains only the Mod name**: `ModName`
  - **Disabled line may carry a note**: `--ModName    note`
  - Darktide's Mod Loader parses trailing content on enabled lines and fails on Chinese remarks there, so the writer always strips enabled-line remarks.
- Editing notes, sorting and toggling preserve notes. When a disabled Mod is enabled, its inline remark is removed but the note stays in `mod_notes.json` and remains visible in the UI.
- On startup / game-directory setup, legacy `notes.json` and inline remarks from the load order are migrated into `mod_notes.json`, and old enabled lines are rewritten without remarks.
- Mod pack import reads inline remarks and `mod_notes.json`: replace-list uses pack notes; merge/keep fills only missing local notes.
- Mod pack export writes enabled lines without remarks and stores notes separately in `mod_notes.json` inside the ZIP.
- Backups include `mod_notes.json` and restore notes together.

## Load Order & Profiles

- Longest-prefix parsing for known Mod directory names, preserving standalone comments, `--` disabled lines and Mod names containing spaces.
- Slot-based ordering: the target enabled order fills existing Mod-line slots, disabled lines stay in place with `--`, comments and standalone notes are preserved, and new names are inserted relative to neighboring existing targets.
- Profiles save the current enabled set; applying shows a diff preview (added, removed, kept, reordered, missing) before applying; profiles can be deleted.
- Every load-order write first creates `backups/mod_load_order.<timestamp>.bak`, retaining at most 20 copies (also subject to the unified cleanup policy).

## Import / Export (Full Control)

Built-in support for zip / tar / tgz; 7z / rar require a system-installed 7-Zip or WinRAR.

The import dialog separates **Load Order** and **Mods Folder** into two independent choices, each with **Replace / Merge / Keep Existing**:

| Part | Replace | Merge | Keep Existing |
| --- | --- | --- | --- |
| Load order | Replace with pack list, preserving the pack's full order and enabled/disabled states | Overlapping Mods keep local enabled state, order and notes; only missing Mods are appended; dependency/order problems are reported for manual adjustment, never auto-reordered during import | Leave list untouched |
| Mods folder | Back up, then sync to pack Mods | Overwrite same-name files, keep other local Mods | Write nothing to the game |

- The two choices can be combined freely (for example, replace the list but not the folder, or replace the folder but keep the list).
- Folder replacement creates a full backup first; self-managed Mods are synced to the library before replacement.
- Missing folders for enabled entries produce warnings.
- Export modes: enabled Mods, all Mods, or list-only (`mod_load_order.txt`); the exported load order preserves the full Mod order (including disabled entries for "all Mods") instead of re-sorting by name; the ZIP also contains `mod_notes.json`. After import, dependency/order issues open a reminder modal asking the user to adjust order manually and save.
- Deleted Mods are not erased: they are moved to `backups/removed_<timestamp>/<name>` for recovery.

## Backup & Cache Cleanup

- All backups live under the launcher data directory's `backups/`:
  - Full pack / pre-import backups (`pack_backup_*`)
  - Manual snapshots (`snapshot_*`)
  - DMF backups (`dmf_backup_*`)
  - Automatic load-order backups (`mod_load_order.*.bak`)
  - Deletion recovery (`removed_*`)
  - Replaced old Mod versions (`replaced_mods_*`)
- Legacy `dmf_backups/` contents are migrated and merged into `backups/` on startup.
- **Settings → Backup & Cache** shows backup count and usage, Nexus downloads cache, shader cache, exports usage and last cleanup time.
- Supports **scheduled cleanup** (checked at startup and hourly while running) with:
  - cleanup interval, backup retention days, cache retention days, max backups per type, total backup size limit (MB);
  - manual actions: **Clean Backups**, **Clean Cache**, **Open Launcher Folder**.
- Backup cleanup keeps at least the newest backup and enforces age / count / size limits. Cache cleanup skips `.part` files and files active within the last 10 minutes.
- Game Mods, configuration and exports are never deleted.

## DMF, Launch & Shader Cache

- DMF detection and install / enable / disable: the bundled installer is the **Darktide Mod Loader 19 (2026-06-24)** package (`binaries/mod_loader`, `bundle/9ba626afa44a3aa3.patch_999`, `mods/base`, `tools/dtkit-patch.exe` and `toggle_darktide_mods.bat`). Existing users' `mod_load_order.txt` is never overwritten. The first button is **Install** before installation, then switches between **Enable** and **Disable** depending on state. Once installed, the second button becomes **Uninstall DMF**, which restores the game patch first, removes the loader, base files, patch tool, toggle script and leftover `.patch_999` files, and keeps the user's other Mods and load order.
- Launch / force-stop `Darktide.exe`; check the exit code and report a suspected crash on abnormal exit.
- Automatically build / validate the shader cache before launch; failure does not block the game from launching.
- Game directory can be auto-detected from Steam / Xbox candidates, or selected as the folder containing `bundle` / `Mods`.

## Logs & Diagnostics

- Reads the Darktide console log with info / warn / error filtering and keyword search.
- Summarizes Mod error rankings, crashify / native crash blocks and swallowed engine errors.
- **Export Diagnostics** creates `Mourningstar_diagnostics_<timestamp>.zip` containing status, load order, latest log and analysis results.
- The export result has a clickable **Open Containing Folder** link that reveals the ZIP in Explorer.

## Dependency Checks & Developer Mode

- Parses `required` / `self_after` / `self_before`, reporting missing, inactive, order and cyclic dependencies.
- Runs one automatic dependency check at every launch; results appear at the top of the Mods page and in details.
- Enable **Developer Mode** under **Settings → General** to reveal a hidden **Developer** tab after **About**:
  - Dependency check
  - Rebuild load order (from disk, with backup)
  - Test & simulate (simulate a running game / stop simulation for write-lock testing)
- Developer Mode state is stored locally.

## Nexus Mods Integration

- Enter and validate a personal **API Key** on the Nexus page; it is stored encrypted with Windows DPAPI in `nexus_api_key.dat`; `NEXUS_API_KEY` environment variable is also supported.
- Search, sorting, paging, details and file lists use public GraphQL without requiring an API Key.
- Downloads use the official Nexus REST endpoint `download_link.json`:
  - **Premium accounts**: API Key returns a CDN link directly, then download/extract/install.
  - **Free accounts**: when official REST returns 403, a dialog opens the default browser Mod file page (`?tab=files&file_id=...&nmm=1`); the user clicks **Mod Manager Download**;
  - The app registers a per-user `nxm://` protocol handler at startup; a single-instance plugin forwards `nxm://...?...key=&expires=` to the running instance; the frontend polls, then retries official REST with `key` / `expires` to continue automatically.
  - Expired authorization, invalid API Key and free-account prompts each show a dialog.
- **Check Updates** is on the Mods page and covers every installed Mod (tracked Mods by ModId, untracked Mods by normalized-name search).
- Automatic checks run only once per launcher start; default concurrency is 8 (adjustable with `DMM_NEXUS_CHECK_CONCURRENCY`, 1–16) with pooled HTTP connections.
- Checks run as a Host background job with frontend `jobId` polling, so the UI and other pages stay responsive.
- Available updates show a compact box at the top of the Mods page and an inline badge on matching rows; clicking opens a dialog with current → latest version, author, updated time and summary; all updates are selected by default and each is downloaded, backed up and replaced on confirmation.
- The Auto Update Settings dialog configures automatic checking and automatic download/install (off by default; auto-install needs an API Key and free accounts may still require clicking Mod Manager Download).
- See [NEXUS.md](NEXUS.md).

## Appearance, Themes & Settings

- Light luminous-glass interface with six accent themes: Abyss, Pleasure, Plague, Rage, Mystic and Emperor.
- New ark / star-wing emblem; in-app Logo color follows the theme or uses a custom color; software / window / taskbar / installer icons are fixed blue.
- Settings top tabs: **General / Appearance / Backup & Cache / About / Developer (hidden until Developer Mode is enabled)**.
  - General: Developer Mode switch and Game Directory
  - Appearance: themes and Logo color
  - Backup & Cache: Shader Cache validation/rebuild, usage statistics, scheduled cleanup settings, manual cleanup
  - About: project, maintainer, upstream repository and upstream author, data directory, version, tech stack, data/backup/export folder buttons, repository/upstream buttons and license summary
- Long-running actions (import/export, diagnostics export, Nexus downloads and NXM waiting, update checks and batch updates, backup create/restore, DMF install/toggle, shader cache, storage cleanup, save order / apply profile) show a global animated top progress bar with the current activity label; completion results still appear as bottom-right notifications.

## Task Center

- The floating button at the bottom-right corner opens a dedicated task page; its badge shows the number of running tasks and its progress ring reflects the average progress.
- Every operation that previously used the top global progress bar now appears as a glass tile: launcher update downloads, Nexus Mod downloads and batch updates, pack import/export, backup / restore, cache cleanup, DMF operations, performance tools, diagnostics and other long-running actions.
- Running tiles show a percentage, progress bar, current step and elapsed time; finished tiles show success, failure or cancelled state.
- Launcher update downloads and Nexus downloads report real byte progress and can be cancelled from the tile (HTTP stream is aborted and temporary files are cleaned). Other tasks can also be cancelled from the tile: their progress stops immediately, while an in-flight backend file step may finish in the background without rolling back already-written files. Finished tasks can be removed individually or cleared together.

## Treasure Box

- New sidebar entry below Settings, with an internal vertical navigation:
  - **Useful Docs & Links**: cards linking to original external documents. Only links, titles and short descriptions are stored locally; full content is never reposted. The first entry links to the Darktide error-code collection and solutions on Bilibili (`https://www.bilibili.com/opus/956608909234143235`).
  - **Handy Tools**: **Launch via Original Launcher** calls `launcher\Launcher.exe` from the game directory instead of `binaries\Darktide.exe`, intended to fix the UI switching to English after some game updates. Confirm the language inside the official launcher.
  - **Frame Generation Unlock**: backs up the existing `binaries\dbghelp.dll`, then installs the bundled performance `dbghelp.dll` (source: `https://www.nexusmods.com/site/mods/757`) and provides a restore button. Game updates or integrity verification restore defaults, so reapply when needed; adjust frame generation in the game's video settings, and press `~` under Esc for the English advanced settings menu.
  - **Memory / Streaming Texture Optimization**: backs up all three original files, then appends `--lua-heap-mb-size 2048` to `launcher\Launcher.exe.config`, applies the feedback/texture streaming values to `settings_common.ini`, and sets `fullscreen = true` plus `streaming_texture_pool_size = 1024` in `win32_settings.ini`. A restore button puts all three backups back; game updates or integrity verification require reapplying.
  - Performance tool original backups live under `<DataDir>/backups/performance/` and are excluded from automatic backup cleanup so restore remains available.

## Launcher Auto-Update

- Checks automatically at launcher startup and every 6 hours, plus a manual **Check for Updates** button under Settings → About.
- Choose **Stable** or **Beta** in Settings → About. Stable reads `/api/v1/stable/latest.json`; Beta reads `/api/v1/beta/latest.json`. The two channels are published independently: normal GitHub Releases feed Stable, while prerelease tags (such as `-beta`) feed Beta. An empty Beta channel reports that no version is available without falling back to Stable.
- Shows the new version, release notes and published time; download route is selected automatically from the egress IP: mainland China / China regions use the accelerated mirror, other regions use the direct GitHub release URL; either route falls back to the other on failure.
- Download progress is shown in the Task Center; the installer size and SHA-256 are verified before the user is asked to launch it.
- Temporary failure keeps the current version and does not downgrade; the downloaded installer is stored under `<DataDir>/updates/`.

## Data & Directories

| Path under `%APPDATA%\com.itsdapples.mourningstar\` | Contents |
| --- | --- |
| `config.json` | Game directory and cleanup settings |
| `mod_notes.json` | Dedicated Mod note store |
| `nexus_api_key.dat` | DPAPI-encrypted Nexus API Key |
| `backups/` | All backups, snapshots, deletion recovery and replaced-Mod backups |
| `downloads/` | Nexus download cache (safe to clean) |
| `exports/` | Exported packs and diagnostic packages (user files; not auto-cleaned) |
| `profiles/` | Profile JSON files |

Data from the previous application identifier is copied automatically on first launch under `com.itsdapples.mourningstar`.
