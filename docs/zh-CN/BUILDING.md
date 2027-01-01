[English](../BUILDING.md) | **简体中文**

# 构建与发布

## 环境要求

- Windows 10/11 x64
- .NET 8 SDK
- Node.js 22（仅用于构建 Tauri 安装包，前端是原生 HTML/CSS/JS，无运行时构建）
- Rust stable（MSVC 工具链）
- WebView2 Runtime（Windows 11 通常自带）

## 本地构建

```powershell
# 一键：C# 测试 → 发布 C# sidecar → 构建 Tauri NSIS 安装包
./scripts/build.ps1
```

产物位置：

- C# sidecar 输出：`build/host/`（发布到 `src-tauri/binaries/mourningstar-host-<triple>.exe` 后随 Tauri 打包）
- Tauri 构建目录：`src-tauri/target/release/`
- 安装包：`src-tauri/target/release/bundle/nsis/`

## 技术结构

- **桌面壳**：Tauri 2 + Rust（窗口、WebView2、生命周期、sidecar 启动、单实例、`nxm://` 注册）
- **业务后端**：C# / .NET 8 单文件 sidecar（`mourningstar-host.exe`），通过 JSON-RPC over stdin/stdout 与前端通信
- **前端**：原生 HTML / CSS / JavaScript，无打包步骤
- **测试**：xUnit（`tests/Dmm.Core.Tests`）
- 模块职责、数据流与安全细节见 [架构说明](ARCHITECTURE.md)。

## CI / 发布

- `.github/workflows/ci.yml`：Windows 上运行 C# 测试、发布并冒烟测试裁剪 sidecar、Rust fmt/clippy、Tauri 安装包、Artifact 上传。
- `.github/workflows/ui-preview.yml`：对 `web/` 做无头浏览器截图预览与断言。
- `.github/workflows/release.yml`：推送 `v*` 标签（或手动触发）时构建并发布 GitHub Release，上传安装包、README（中文与英文）、LICENSE、THIRD_PARTY_LICENSES 与 `SHA256SUMS.txt`。

发布新版本时同步修改：

- `src-tauri/tauri.conf.json` 的 `version`
- `src-tauri/Cargo.toml` 的 `version`
- `src/Dmm.Core/Models.cs` 的 `Constants.Version`
- `.ci/ui-preview/mock.js` 中显示的版本

然后提交到 `main`，创建并推送对应 tag，例如：

```powershell
git tag -a v1.0.1 -m "Mourningstar Launcher v1.0.1"
git push origin v1.0.1
```
