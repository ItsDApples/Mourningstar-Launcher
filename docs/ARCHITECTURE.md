**English** | [简体中文](zh-CN/ARCHITECTURE.md)

# Architecture

## Why Tauri 2 + C#

Tauri 2's native backend is Rust. This repository uses **Tauri 2 as the desktop shell** (window, WebView2, lifecycle, sidecar management) and places **all business logic in a C# sidecar**. Rust keeps only one bridge command, `dmm_call`, with no business rules, so the core can be tested independently with `dotnet test` and the shell can be replaced later.

## Process & Protocol

1. At startup, Tauri (`src-tauri/src/host.rs`) launches `mourningstar-host.exe` via `tauri-plugin-shell`'s sidecar capability.
2. Arguments pass `--data-dir` (application data directory) and `--resource-dir <resource_dir>`; C# resolves configuration, backups and `dmf_payload` from them. On first launch with the new application identifier, the legacy data directory is copied to the new one.
3. The frontend invokes `window.__TAURI__.core.invoke("dmm_call", { method, params })`; Rust dispatches to a blocking thread pool and writes one JSON line to sidecar stdin.
4. Sidecar stdout emits one `{id, ok, result|error}` object per line; Rust serializes writes with a lock. stderr is log-only.
5. On app exit, Rust's `Host::Drop` terminates the sidecar.

## C# Core Layers

`Workspace` is a partial class split by domain:

- `Workspace.cs`: paths, configuration (`config.json` atomic writes), game-directory detection (Steam `libraryfolders.vdf` + XboxGames).
- `Workspace.Mods.cs`: load-order parsing/rendering/normalization, lossless toggling/ordering, Mod scanning, metadata and profiles.
- `Workspace.Backups.cs`: snapshots, load-order `.bak`, restore and deletion.
- `Workspace.Dmf.cs`: DMF status, payload version, install/overwrite, backup of replaced files and `dtkit-patch`.
- `Workspace.Game.cs`: launch/terminate/simulated running state, write lock and log reading.
- `Workspace.Import.cs`: safe extraction (Zip Slip protection), single Mod / pack import, export and recoverable deletion. Import treats `listMode` (load list: replace / merge / keep) and `folderMode` (Mods folder: replace / merge / keep) as independent axes. When both are keep, it returns without changes; other writes back up first. In list `merge`, overlapping Mods and locally installed but disabled Mods keep local state; only Mods that are neither installed nor listed locally are appended from the pack.
- `Workspace.Dependencies.cs`: dependency/order rules, cycle detection and profile diff previews.
- `Workspace.Diagnostics.cs`: crashify / native crash parsing, Mod error ranking and diagnostic ZIP export.
- `Workspace.Shader.cs`: shader cache status and pre-launch validation/rebuild (failure does not block launch).
- `Workspace.Nexus.cs`: Nexus API Key (DPAPI), GraphQL v2 search/details, REST v1 download links/NXM flow, install tracking, version comparison and automatic updates; the HTTP handler is injectable for offline tests.
- `Workspace.Storage.cs`: centralized backup/cache usage statistics, manual cleanup and scheduled cleanup by age/count/size limits.
- `Workspace.MyMods.cs`: self-managed Mod library (`my_mods/` + `my_mods.json`): add/update library copies, deploy to game (backup first, detect source junctions), remove and sync before pack replacement. Its frontend UI is currently disabled.

## Data Write Safety

- All writes go through `WithWriteGuard`, which checks whether the game is running; while running, the request fails and the RPC layer returns `ok:false`.
- Before load-order writes, a `backups/mod_load_order.<timestamp>.bak` is created; the newest 20 copies are retained by the writer, with unified cleanup rules also applying.
- All backups are centralized under `<DataDir>/backups/` (legacy `dmf_backups/` is migrated automatically); `Workspace.Storage.cs` provides usage statistics, manual cleanup and scheduled cleanup by days/count/capacity.
- Configuration is atomically replaced via temp file + `File.Move(overwrite)`. Notes are persisted in `<DataDir>/mod_notes.json`. Old `notes.json` and inline load-order remarks migrate into the note store at startup / game-directory setup.
- Deleting a Mod moves it to `backups/removed_<timestamp>/<name>` for recovery.
- Every extracted entry must resolve inside the extraction temp directory; otherwise it is rejected.

## Load-Order Format

Matches the Darktide Mod Framework convention:

```text
ModName                    Enabled (Mod name only; no remarks/Chinese)
--ModName                  Disabled (kept in place)
--ModName    note          Disabled + note (only disabled lines may carry notes)
-- standalone comment       Comment
```

The parser uses **longest-prefix matching** against known local/pack directory names (followed by whitespace or end of line), so `A La Mode` is not split into `A` + note. Enabled-line remarks from old lists or imported packs are extracted into `mod_notes.json`; writes emit only the Mod name for enabled lines. `set_order` uses a slot algorithm: the target enabled order fills existing Mod slots, disabled lines stay in place with `--`, and new names are inserted relative to neighboring existing targets.

## Frontend

`web/` is a build-free vanilla SPA:

- State lives in memory; enable/disable and drag changes edit `enabledOrder` locally until **Save Changes** calls `set_order`; dirty state is derived by comparing with `savedOrder`.
- Drag and drop uses HTML5 Drag & Drop; supports cross-pane and before/after insertion.
- All user content is escaped with `esc()` before DOM insertion to prevent Mod-name/note HTML injection.
- Visual style: light luminous glass, six themes, new ark/star-wing emblem.

## Known Tradeoffs

- 7z/rar depend on external system tools; zip/tar/tgz are built into .NET.
- Pack import retains pack load-order entries and present items; not every legacy edge case is handled.
- End-to-end verification does not run the real game here; DMF install and launch paths should be validated on a real installation.
- Dependency checks rely on `info.json.dependencies` fields `required` / `self_after` / `self_before`; `.mod` `packages` are displayed as reference dependencies only.

## Release Size & Single-File Backend

- The C# backend publishes as single-file `mourningstar-host.exe`: plain `net8.0`, `PublishTrimmed=true`, `TrimMode=partial`, built-in compression and only English/Chinese satellite resources; about 11 MB.
- Folder selection dialog lives in Tauri Rust (`rfd::FileDialog`); WinForms is not included in the backend.
- CI smoke-tests the trimmed sidecar via JSON-RPC (`ping` / `status` / `nexus_state` / `get_mods`).
- NSIS uses LZMA compression. CI/Release ships a single installer (about 7 MB) plus docs and `SHA256SUMS.txt`, not a nested outer ZIP.
- Single-file backend supports future app self-updates by replacing just that file; Nexus Mod updates currently replace full Mod packages (no binary diff updater yet).
