# DMM Next · 暗潮 Mod 管理器（Tauri 2 + C#）

> 独立私有仓库，对 [CiJhuiDi/DarktideModManager](https://github.com/CiJhuiDi/DarktideModManager) 的完整重写尝试：桌面壳换成 **Tauri 2**，全部业务逻辑换成 **C# / .NET 8**，不沿用原 Python/pywebview 代码与 Liquid Glass 实验皮肤。

## 架构

```text
┌────────────── Tauri 2 (Rust) ──────────────┐
│ 窗口 / WebView2 / 生命周期 / sidecar 管理    │
│ invoke("dmm_call", { method, params })      │
└───────────────┬─────────────────────────────┘
                │ stdin/stdout 逐行 JSON-RPC
┌───────────────▼─────────────────────────────┐
│ Dmm.Host  (C# sidecar, self-contained exe)   │
│ Dmm.Core  (扫描 / 清单 / 备份 / 预设 / DMF /  │
│            导入导出 / 启动与日志)             │
└───────────────┬─────────────────────────────┘
                │ 读写游戏目录 mods / config / backups
┌───────────────▼─────────────────────────────┐
│ Darktide 游戏目录（mods、bundle、tools…）    │
└─────────────────────────────────────────────┘
```

- `src/Dmm.Core`：无 UI 依赖的 C# 业务核心（net8.0）。
- `src/Dmm.Host`：C# sidecar 入口，按行读取 JSON-RPC、调用核心并写回响应；文件夹选择框走 WinForms。
- `src-tauri`：Tauri 2 Rust 壳，只做窗口、进程管理、桥接 IPC；业务逻辑不写在 Rust 里。
- `web`：原生 HTML/CSS/JS 重写的新界面，无打包步骤、无外部 CDN。
- 详见 [架构说明](docs/ARCHITECTURE.md)。

## 当前功能（v0.1.0 重写基线）

- **模组三栏**：未启用 / 已启用 / 详情；搜索、双击启停、HTML5 拖拽排序与跨栏启用、保存/撤销、脏状态提示。
- **清单无损**：解析并保留 `--` 停用行、行尾整合包注释、独立注释；支持名称含空格的 mod（按最长已安装目录名匹配）；保存、预设、导入导出按同一模型处理。
- **元数据**：`.mod`（version/author/packages）、`info.json`（author/version/description/dependencies）、localization Lua 中文/英文显示名与描述、备注。
- **DMF 组件**：状态检测、一键安装 / 覆盖安装、自动备份被替换文件、启用 / 停用补丁（调用 `dtkit-patch.exe`）。
- **启动与防呆**：直接启动 `Darktide.exe`（带原启动参数）、强制终止进程树、游戏运行中锁定写操作、模拟运行测试。
- **预设**：保存当前启用顺序为预设、应用、删除。
- **备份**：手动快照、导入前自动备份、时间/大小/模组数列表、整包恢复、删除、备份清单保留。
- **整合包 / 单 mod 导入**：zip / tar / tgz 内置解压；7z / rar 如系统安装了 7-Zip/WinRAR 则调用；替换 / 合并叠加 / 仅更新新增（新 mod 保持停用）。
- **导出**：已启用 / 全部 / 仅清单三种 ZIP。
- **日志**：读取 Steam 或 Xbox/Game Pass 最新控制台日志，错误 / 警告 / 普通分类 + 关键词过滤。
- **主题**：全新的「暗色熔炉」视觉，不沿用上一轮 Liquid Glass 样式。

### 尚未移植的原项目高级能力

这些会在后续里程碑补齐，当前版本不要当成 Python 版的 100% 替代：

- 预设应用前的差异预览与多步骤冲突确认；管理器库（`my_mods`）完整工作流。
- 依赖关系图检查（缺依赖 / 循环 / 顺序提示）。
- crashify 异常块、原生崩溃调用链、MOD 错误排行与崩溃报告导出。
- 启动前着色器缓存预构建、启动器绕过兼容参数自动修复、托盘/单实例聚焦。
- 更新检查、详细日志导出与诊断包。

## 构建

前置：Windows 10/11、.NET 8 SDK、Node.js 22、Rust stable（MSVC 工具链）、WebView2 Runtime（Win11 自带）。

```powershell
# 一键：C# 测试 → 发布 C# sidecar → 构建 Tauri NSIS 安装包
./scripts/build.ps1

# 只跑 C# 核心测试
dotnet test tests/Dmm.Core.Tests/Dmm.Core.Tests.csproj -c Release
```

产物：

- `src-tauri/target/release/dmm-tauri.exe`（主程序）
- `src-tauri/target/release/bundle/nsis/*-setup.exe`（安装包）

CI 在 GitHub 托管 `windows-2022` runner 上执行同样的编译、测试与打包，本机不需要装完整工具链。

## 工作流

| 工作流 | 触发 | 作用 |
| --- | --- | --- |
| [CI](.github/workflows/ci.yml) | push `main` / PR / 手动 | .NET restore+build+test；发布 sidecar；Rust fmt+clippy；Tauri 构建；上传安装包、免安装 exe、校验和 Artifact |
| [Release](.github/workflows/release.yml) | tag `v*` / 手动 | 重新构建并测试；准备安装包、可执行文件、LICENSE/README、`SHA256SUMS.txt`；tag 触发时自动创建/更新 GitHub Release |
| [Dependabot](.github/dependabot.yml) | 每周 | 更新 NuGet、Cargo、GitHub Actions 依赖 |

发布新版本：改 `src-tauri/tauri.conf.json`、`Cargo.toml` 与 `Constants.Version`，提交后打 `vX.Y.Z` 标签即可。

## 来源与许可证

- **来源**：基于上游 [CiJhuiDi/DarktideModManager](https://github.com/CiJhuiDi/DarktideModManager) 的社区 fork 重写，维护者 [ItsDApples](https://github.com/ItsDApples)。原项目设计、功能规格、`dmf_payload` 内置组件及部分行为语义来自上游；本仓库的 C# / Tauri / 前端代码为新写。
- **许可证**：沿用上游 **PolyForm Noncommercial License 1.0.0**（见 [LICENSE](LICENSE)），保留 `Required Notice: Copyright © 2026 DMM 作者 (Darktide Mod Manager)`。个人与非盈利使用、修改、分发允许，**禁止任何商业用途**；分发须随附许可证与 Required Notice。
- **第三方组件**：DMF、dtkit-patch、dt-mod-autopatch 等按各自上游许可证分发，见 [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md)。
