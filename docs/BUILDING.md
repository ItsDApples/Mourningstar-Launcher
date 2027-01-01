**English** | [简体中文](zh-CN/BUILDING.md)

# Building & Releasing

## Requirements

- Windows 10/11 x64
- .NET 8 SDK
- Node.js 22 (for building the Tauri installer; frontend is plain HTML/CSS/JS with no runtime build)
- Rust stable (MSVC toolchain)
- WebView2 Runtime (usually included with Windows 11)

## Local Build

```powershell
# One command: C# tests → publish C# sidecar → build Tauri NSIS installer
./scripts/build.ps1
```

Outputs:

- C# sidecar publish: `build/host/` (copied to `src-tauri/binaries/mourningstar-host-<triple>.exe` for Tauri packaging)
- Tauri build output: `src-tauri/target/release/`
- Installer: `src-tauri/target/release/bundle/nsis/`

## Technical Architecture

- **Desktop shell**: Tauri 2 + Rust (window, WebView2, lifecycle, sidecar launch, single-instance, `nxm://` registration)
- **Business backend**: C# / .NET 8 single-file sidecar (`mourningstar-host.exe`), JSON-RPC over stdin/stdout
- **Frontend**: plain HTML / CSS / JavaScript, no build step
- **Tests**: xUnit (`tests/Dmm.Core.Tests`)
- Module responsibilities, data flow and security details: [ARCHITECTURE.md](ARCHITECTURE.md).

## CI / Release

- `.github/workflows/ci.yml`: C# tests, trimmed sidecar publish + smoke test, Rust fmt/clippy, Tauri installer, artifact upload on Windows.
- `.github/workflows/ui-preview.yml`: headless browser screenshots and assertions for `web/`.
- `.github/workflows/release.yml`: on `v*` tags (or manual trigger), builds and publishes a GitHub Release with installer, README, LICENSE, THIRD_PARTY_LICENSES and `SHA256SUMS.txt`.

When releasing a new version, update:

- `version` in `src-tauri/tauri.conf.json`
- `version` in `src-tauri/Cargo.toml`
- `Constants.Version` in `src/Dmm.Core/Models.cs`
- version shown in `.ci/ui-preview/mock.js`

Then commit to `main` and create/push the tag:

```powershell
git tag -a v1.0.1 -m "Mourningstar Launcher v1.0.1"
git push origin v1.0.1
```
