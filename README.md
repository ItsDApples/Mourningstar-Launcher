# 哀星启动器 · Mourningstar

**Mourningstar-Warhammer40k-Darktide-Launcher** — 《Warhammer 40,000: Darktide》的启动器与 Mod 管理器，基于 **Tauri 2 + C# / .NET 8**。

- 技术结构、模块职责、发布与体积说明：[架构说明](docs/ARCHITECTURE.md)
- Nexus Mods 登录、下载、更新检查与代理/hosts 中转说明：[Nexus 集成说明](docs/NEXUS.md)

## 功能

- **模组管理**：未启用 / 已启用 / 详情三栏；搜索、双击启停、拖拽排序、跨栏启用、保存 / 撤销与脏状态提示。
- **无损清单与独立备注**：保留 `--` 停用行、独立注释与含空格的 Mod 名。备注统一保存在数据目录的 `mod_notes.json`，不再写进启用行的行尾；启用行只输出 `ModName`，只有停用行 `--ModName` 才允许附带备注（暗潮 Mod Loader 不接受启用行行尾的备注/中文）。启动时会把旧版 `notes.json` 与清单行尾备注迁移进 `mod_notes.json` 并清理启用行；导入整合包会导入其中备注（行尾注释与 `mod_notes.json`），导出整合包把备注单独放进 `mod_notes.json`。
- **模组行右键菜单**：当前提供启用 / 停用、打开该 Mod 自己的目录；模组库相关项已暂时注释停用。
- **预设与备份**：预设保存 / 应用前差异预览 / 删除；手动快照、导入前自动备份、整包恢复、删除与备份清单保留。
- **导入导出（全自定义）**：支持 zip / tar / tgz，7z / rar 依赖本机 7-Zip / WinRAR。导入时 **模组清单** 与 **模组文件夹** 各自独立选择 **替换 / 合并 / 保留原有**：
  - 清单合并时，重叠 Mod 保留本地启停状态、顺序与备注；本地已安装但停用的 Mod 不会被包内启用重新启用；只追加本地没有的新 Mod。
  - 文件夹替换前自动备份并同步自管 Mod；合并覆盖同名文件、保留其余本地 Mod；保留原有则不写入任何文件。
  - 可导出已启用 / 全部 / 仅清单三种 ZIP。
- **管理器库（暂时停用）**：前端侧栏入口、模组库页面、详情页按钮、右键菜单项及相关事件处理均已注释隐藏；后端 C# 接口与数据保留，后续可恢复。
- **备份与缓存清理**：所有备份统一放在启动器自身数据目录的 `backups/` 下（整合包/导入备份、手动快照、DMF 备份、清单备份、删除回收与替换旧版备份；旧 `dmf_backups/` 启动时自动收口）。设置页新增「备份与缓存清理」：可开启定期清理（间隔天数）、设置备份保留天数、缓存保留天数、每类备份数量上限与备份总容量上限（MB），也可手动「立即清理备份 / 立即清理缓存」并查看占用；缓存包括 Nexus 下载压缩包与着色器缓存，导出文件不会被清理。
- **DMF 与启动器**：DMF 状态检测 / 安装 / 启用 / 停用；启动/强杀 `Darktide.exe`；游戏运行时锁定写操作；启动前自动构建着色器缓存（失败不阻止启动）。
- **日志与诊断**：控制台日志分类、关键词过滤、MOD 错误排行、crashify / 原生崩溃块、诊断 ZIP；启动异常退出码提示疑似崩溃。
- **依赖检查**：解析 `required` / `self_after` / `self_before`，报告缺依赖、未启用依赖、顺序问题与循环依赖；每次启动自动检查一次。
- **开发者模式**：设置页开关本地记忆；开启后显示开发者选项——依赖检查、重建清单、测试与模拟。
- **Nexus Mods 集成**：
  - 搜索、排序、分页、详情、文件列表使用公开 GraphQL；API Key 通过 Windows DPAPI 保存（也可用 `NEXUS_API_KEY`），并在 Nexus 页面输入验证；
  - 下载使用 Nexus 官方 REST `download_link.json`：Premium 账号由 API Key 直接取得 CDN 直链；免费账号在官方接口返回 403 时，通过应用注册的 `nxm://` 协议处理器接管浏览器 Mod 页面上的「Mod Manager Download」，收到临时 `key/expires` 后自动继续下载与安装；
  - 模组页「检查更新」覆盖所有已安装 Mod；自动检查仅在每次启动器启动时执行一次；默认 8 路并发、复用 HTTP 连接池；
  - 有更新时模组页显示小框与行内标记，点击后弹窗展示版本/作者/更新时间/摘要，默认全选后覆盖更新并备份；
  - 自动更新设置弹窗；检查在后台任务运行，不阻塞管理器库、日志、设置等页面。
- **界面与主题**：浅色流光玻璃界面；六套主题色（深渊绿、欢愉紫、疫病青、愤怒橙、神秘蓝、帝皇金）；新方舟星翼徽记；应用内 Logo 支持跟随主题或自定义颜色，软件/窗口/任务栏/安装包图标固定为蓝色。
- **设置页标签导航**：顶部标签分为「通用 / 外观主题 / 备份与缓存 / 开发者（仅开发者模式开启时显示）/ 关于」；通用包含开发者模式开关、游戏目录、DMF 组件、着色器缓存；外观主题含主题色与 Logo 颜色；备份与缓存清理、关于各自独立成页。

## 构建

前置：Windows 10/11、.NET 8 SDK、Node.js 22、Rust stable（MSVC 工具链）、WebView2 Runtime。

```powershell
# 一键：C# 测试 → 发布 C# sidecar → 构建 Tauri NSIS 安装包
./scripts/build.ps1
```

构建产物位于 `src-tauri/target/release/`，安装包位于 `src-tauri/target/release/bundle/nsis/`。

GitHub Actions 托管在 `windows-2022` 上执行同样的构建、测试与打包；[CI](.github/workflows/ci.yml) 在 push / PR / 手动触发时运行，[Release](.github/workflows/release.yml) 在 tag `v*` 或手动触发时准备发布文件并创建/更新 Release。发布新版本时同步修改 `src-tauri/tauri.conf.json`、`src-tauri/Cargo.toml` 与 `Constants.Version`。

## 许可证与第三方组件

- 本项目采用 **PolyForm Noncommercial License 1.0.0**，禁止商业用途；分发须随附 [LICENSE](LICENSE) 中的许可证与 Required Notice。
- DMF、dtkit-patch、dt-mod-autopatch 等第三方组件按各自许可证分发，详见 [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md)。
