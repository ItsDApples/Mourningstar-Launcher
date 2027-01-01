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
- **模组行右键菜单**：替换浏览器原生右键菜单，只保留三个操作——启用/停用此模组、收入/移出管理器库、打开该 Mod 自己的目录（目录缺失时禁用）；支持键盘方向键 / Home / End / Escape，点击外部、滚动或失焦自动关闭。
- **清单无损**：解析并保留 `--` 停用行、行尾整合包注释、独立注释；支持名称含空格的 mod（按最长已安装目录名匹配）；保存、预设、导入导出按同一模型处理。
- **元数据**：`.mod`（version/author/packages）、`info.json`（author/version/description/dependencies）、localization Lua 中文/英文显示名与描述、备注。备注只有一个模型：**加载清单中 mod 名后面的行尾说明就是「备注」**（`ModName    备注` / `--ModName    备注`）。详情页的「备注」直接编辑该行并写前备份，启停/顺序/独立注释不变；列表与搜索都读取同一份备注。旧版 `notes.json` 的「我的备注」会在首次加载时迁移到行尾备注并把旧文件归档为 `.migrated.bak`，不再维护第二套个人备注。
- **DMF 组件**：状态检测、一键安装 / 覆盖安装、自动备份被替换文件、启用 / 停用补丁（调用 `dtkit-patch.exe`）。
- **启动与防呆**：直接启动 `Darktide.exe`（带原启动参数）、强制终止进程树、游戏运行中锁定写操作、模拟运行测试。
- **预设**：保存当前启用顺序为预设、应用、删除。
- **备份**：手动快照、导入前自动备份、时间/大小/模组数列表、整包恢复、删除、备份清单保留。
- **管理器库（我的 mod）**：在模组详情一键「收入管理器库」，把自己的 mod 当前版本复制进独立库目录；库页面显示「库内有副本 / 游戏目录已部署 / 已启用」与大小、更新时间，支持「更新库副本」「部署回游戏」「移出库」。部署会先备份游戏里现有版本，原目录若为源码 Junction 会替换为普通副本并明确提示；替换整合包删除旧 mods 前会自动把自管 mod 的最新开发版本同步进库。
- **整合包 / 单 mod 导入（全自定义）**：zip / tar / tgz 内置解压；7z / rar 如系统安装了 7-Zip/WinRAR 则调用。导入弹窗把 **模组清单** 与 **模组文件夹里的模组** 分开选择，各自独立支持 **替换 / 合并 / 保留原有**：清单可替换为包内清单、**合并时重叠 Mod 完全保留本地启停/顺序/备注（本地停用不会被包内启用重新开启），只追加本地没有且未安装的包内条目**、或一字节不改；文件夹可备份同步后只保留包内模组、合并覆盖同名文件保留其余本地模组、或完全不写任何文件。两项可任意组合（如只换清单不动文件夹、只换文件夹保留原清单）；写入前自动备份，启用条目缺少目录时返回 warning 提示。
- **导出**：已启用 / 全部 / 仅清单三种 ZIP。
- **日志**：读取 Steam 或 Xbox/Game Pass 最新控制台日志，错误 / 警告 / 普通分类 + 关键词过滤。
- **依赖与加载顺序检查**：解析 `info.json` 的 `required` / `self_after` / `self_before`，报告缺依赖（错误）、依赖未启用、加载顺序不当，并用有向图 DFS 检测循环依赖；应用每次启动都会自动检查一次并提示结果，模组页与详情页直接标出问题。
- **开发者模式**：设置页的「开发者模式」开关会本地记住；关闭时只显示正常功能，开启后在设置下方显示「开发者选项」三块磁贴——依赖检查（手动立即检查）、重建清单、测试与模拟；模组工具栏不再放依赖检查/重建清单按钮。详情页的辅助说明只保留「备注」两字。
- **预设差异预览**：应用预设前先显示将启用 / 将停用 / 顺序调整 / 磁盘缺失目录，确认后才写入（写前自动备份）。
- **崩溃与日志诊断**：解析 `<<crashify-exception>>` 软异常块与原生 Fatal 崩溃上下文，按 `[MOD][名称]` 聚合错误排行，统计疑似被吞掉的引擎错误；可一键导出诊断 ZIP（状态、模组清单、原始日志、分析 JSON、系统信息）；启动进程异常 NTSTATUS 退出码会标记为「疑似崩溃」。
- **着色器缓存**：复刻官方启动器步骤——启动前调用 `darktide_shader_cache_builder.exe -i bundled_shader_cache.hans -o %APPDATA%\Fatshark\Darktide\shader_cache.hans -device-index 0`；失败只记录、绝不阻止启动。设置页可查看构建器/输入/输出状态并手动校验重建。
- **Nexus Mods 发现与更新**：新增「Nexus」页——**应用内登录弹窗**：点击「打开 Nexus 登录窗口」会在应用自己的 WebView2 弹窗（不是默认浏览器）打开 Nexus 官网，用户登录后自动读取本次 WebView2 会话的 Cookie（DPAPI 加密保存），无需 API Key、无需手动粘贴 Cookie、不读取 Edge/Chrome 数据库；模组搜索/排序/分页/隐藏成人内容走公开网页 GraphQL；模组下载与详情走应用自己的隐藏 WebView2 辅助窗口，在 Nexus 页面真实浏览器上下文里调用 `GenerateDownloadUrl`（解决 Cloudflare 对后端 HttpClient 的 403 challenge；遇到验证会自动显示辅助窗口），取得直链后由 C# 下载导入，不再打开系统默认浏览器。**更新检查在模组管理器页**：检查每个已安装 Mod（已跟踪的用已知 Nexus ModId，未跟踪的按目录名 / 显示名在 Nexus 按同名匹配）并比较本地与最新版本；检查在 C# 后台任务运行（启动返回 jobId、前端轮询进度），不再占用 sidecar JSON-RPC 主循环，因此管理器库、日志等其他页面检查期间也能正常操作；自动检查只在每次启动器启动时执行一次（不再定时轮询），手动可随时点「检查更新」；默认 8 个并发查询（环境变量 `DMM_NEXUS_CHECK_CONCURRENCY` 可调 1–16）并复用 HTTP 连接池。发现更新在模组页显示小框并在对应行显示「更新」标记；点击后弹出更新窗口，展示旧版本 → 新版本、作者、更新时间与摘要，勾选要更新的 Mod（默认全选）后逐个下载覆盖安装并备份旧版本。自动更新设置改为弹窗。详见 [Nexus 集成说明](docs/NEXUS.md)。
- **主题**：全新浅色「流光玻璃」界面（大圆角、柔和阴影、流体动效），设置页可切换原来的六套主题色：深渊绿、欢愉紫、疫病青、愤怒橙、神秘蓝、帝皇金；选择立即生效并记住，不沿用上一轮 Liquid Glass 样式。
- **新徽记图标与换色**：应用图标、安装包图标与侧栏品牌 Logo 已换成新的方舟+星芒+双翼徽记（由提供图生成透明通道蒙版与多尺寸 ICO/PNG）。侧栏 Logo 通过 CSS mask 着色；设置 → 外观新增「应用内 Logo 颜色」，可选「跟随主题」或自定义任意颜色并记住。软件/窗口/任务栏/EXE 图标固定为蓝色：安装包/EXE 使用固定蓝色图标资源，Rust 在主窗口 setup 阶段直接写入内嵌的固定蓝色 64×64 RGBA 图标，启动即显示，不再依赖前端异步加载或主题切换。

### 尚未移植的原项目高级能力

这些会在后续里程碑补齐，当前版本不要当成 Python 版的 100% 替代：

- 更细粒度的预设冲突多步骤向导与上游全部整合包兼容边缘规则。
- 原生崩溃调用链的完整符号化解析（当前提供崩溃上下文块与错误聚合，不做 dump 文件解析）。
- 托盘 / 单实例聚焦、更新检查，以及其余原版设置项（着色器缓存详情、自动修补细节）。
- Nexus 采用应用内 WebView2 登录弹窗（不是 OAuth，也不是默认浏览器；与 Edge/Chrome 会话隔离，需要在弹窗里登录一次）；Cookie 过期需点「重新登录」；应用关闭期间不会后台检查或更新；若 Nexus 网站改版或触发验证，仍可能只能手动下载。
- 后端默认绕过失效的系统代理并自动识别 Windows hosts 中指向本机的 Nexus 中转（如 SteamCommunity 302 / S302 的 `#S302` 条目），显式走该回环中转并保留原域名 SNI/Host；登录弹窗使用应用自己的 WebView2 与 hosts 解析。需要 HTTP 代理时设置 `DMM_NEXUS_PROXY=http://127.0.0.1:端口` 或 `DMM_NEXUS_USE_SYSTEM_PROXY=1`。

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
- `src-tauri/target/release/dmm-host.exe`（裁剪压缩后的 C# 后端单文件，约 11 MB）
- `src-tauri/target/release/bundle/nsis/*-setup.exe`（安装包）

> CI/Release 只分发单个 NSIS 安装包（约 7 MB）+ 文档 + 校验和，不再重复压缩成第二个大 ZIP。体积优化细节见 [架构说明](docs/ARCHITECTURE.md#发布体积优化2026-12-30)。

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
