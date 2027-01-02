[English](README_EN.md) | **简体中文**

**官网与文档**：[itsdapples.github.io/Mourningstar-Launcher](https://itsdapples.github.io/Mourningstar-Launcher/)

# 哀星启动器 · Mourningstar

**Mourningstar-Launcher** — 《Warhammer 40,000: Darktide》的启动器与 Mod 管理器。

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

## 项目简介

哀星启动器是面向《Warhammer 40,000: Darktide》的 Windows 桌面工具：统一管理游戏 Mod 的启停、排序、备注与预设，支持整合包导入导出、备份恢复、DMF 组件安装与着色器缓存构建，并集成 Nexus Mods 搜索、官方 REST 下载与更新检查。

项目使用 **Tauri 2 + Rust** 作为桌面壳，**C# / .NET 8** 单文件 sidecar 承载全部业务逻辑；前端为原生 HTML / CSS / JavaScript，无额外运行时依赖。

## 技术栈

| 层次 | 技术 |
| --- | --- |
| 桌面应用 | Tauri 2、WebView2、Windows NSIS 安装包 |
| 桌面壳 | Rust、`tauri-plugin-single-instance`、`nxm://` 协议注册 |
| 业务后端 | C# / .NET 8、单一文件裁剪发布、JSON-RPC over stdin/stdout |
| 前端 | 原生 HTML / CSS / JavaScript（无构建步骤） |
| 数据处理 | `System.Text.Json`、DPAPI 凭据加密、NDJSON / ZIP |
| 网络集成 | Nexus Mods GraphQL v2、REST v1、NXM 下载授权、HTTP/hosts 中转兼容 |
| 测试与 CI | xUnit、GitHub Actions（Windows）、UI Preview 无头截图断言 |
| 打包发布 | NSIS、LZMA、`gh release`、SHA-256 校验 |

## 项目统计

| 最新版本 | 总下载量 | Stars | Forks | Open Issues |
| --- | --- | --- | --- | --- |
| [![Release](https://img.shields.io/github/v/release/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/releases) | [![Downloads](https://img.shields.io/github/downloads/ItsDApples/Mourningstar-Launcher/total?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/releases) | [![Stars](https://img.shields.io/github/stars/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/stargazers) | [![Forks](https://img.shields.io/github/forks/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/forks) | [![Issues](https://img.shields.io/github/issues/ItsDApples/Mourningstar-Launcher?style=flat-square)](https://github.com/ItsDApples/Mourningstar-Launcher/issues) |

> 统计徽章由 GitHub / Shields.io 实时生成；下载量按 GitHub Releases 资产下载次数统计。

## 作者与上游

- **当前项目维护者**：ItsDApples（显示名 DApples_）— [GitHub](https://github.com/ItsDApples)
- **上游项目**：[CiJhuiDi/DarktideModManager](https://github.com/CiJhuiDi/DarktideModManager)（原「暗潮 Mod 管理器」）
- **上游作者**：CiJhuiDi（显示名 CiJhuiDi7788）— [GitHub](https://github.com/CiJhuiDi)
- **当前仓库**：[ItsDApples/Mourningstar-Launcher](https://github.com/ItsDApples/Mourningstar-Launcher)

哀星启动器在功能设计上参考了上游「暗潮 Mod 管理器」，并将界面与核心重写为 Tauri 2 + C# / .NET 8；原上游项目的许可证与 `Required Notice` 已保留在 [LICENSE](LICENSE)。上游项目、Mod 作者与游戏厂商均为独立第三方。

## 功能速览

- **模组管理**：三栏启停、搜索、拖拽排序、预设、脏状态保存 / 撤销；运行中写锁保护。
- **独立备注库**：备注保存在 `mod_notes.json`；启用行只写 Mod 名，停用行 `--ModName` 才允许行尾备注，避免 Mod Loader 报错。
- **导入导出**：整合包 / 单 Mod 导入，清单与 Mods 文件夹各自独立选择替换 / 合并 / 保留；整合包保留完整加载顺序与启停状态；合并时保持本地已有顺序、仅追加新 Mod，顺序/依赖问题由检查弹窗提示用户手动调整；替换前自动备份，支持备注导入导出。
- **备份与清理**：所有备份统一收口到启动器数据的 `backups/`；设置页可手动或定期清理旧备份、下载缓存与着色器缓存。
- **DMF 与启动**：DMF 安装 / 开启 / 关闭 / 完全卸载；完全卸载会还原补丁并删除 DMF 组件与工具，保留其他 Mod；同时支持游戏启动 / 强杀、运行锁、启动前着色器缓存校验。
- **Nexus Mods**：公开 GraphQL 搜索 / 详情；个人 API Key + 官方 REST `download_link.json`；Premium 直接下载，免费账号通过浏览器「Mod Manager Download」的 `nxm://` 回调继续；覆盖全部已安装 Mod 的更新检查与勾选更新。
- **日志与诊断**：日志分级 / 搜索、Mod 错误排行、崩溃分析、诊断 ZIP 导出与一键定位文件。
- **任务中心**：右下角常驻入口，点击打开独立任务页面；启动器更新、Nexus 下载/批量更新、导入导出、备份、清理、DMF 与性能工具等耗时操作都以磁贴显示百分比进度、状态和耗时；下载类任务显示真实字节进度，并支持取消与清除已结束任务。
- **百宝箱**：侧栏入口，内部纵向导航分为「常用文档及网址」「妙妙工具」；文档仅以卡片形式跳转原作者原文，不转载正文；妙妙工具提供「用原版启动器启动」、**帧生成解锁**（备份并替换 `binaries\dbghelp.dll`，可还原）与**防爆内存/流式纹理优化**（备份并修改 `Launcher.exe.config`、`settings_common.ini`、`win32_settings.ini`，可一键还原）。
- **启动器自动更新**：可在「设置 → 关于」选择正式版（stable）或测试版（beta），分别从官网更新 API 的独立渠道检查与推送；启动时及每 6 小时按当前渠道自动检查，也可手动检查；展示更新说明；每次下载前自动测试 GitHub 直链、gh-proxy.com 与 gh.api.99988866.xyz 三条线路的速度并选择最快者，失败自动回退其他线路；下载后校验文件大小与 SHA-256，再启动安装程序。
- **界面与设置**：浅色流光玻璃、六套主题色、新方舟星翼徽记与 Logo 自定义颜色；设置页顶部标签「通用 / 外观主题 / 备份与缓存 / 关于 / 开发者（隐藏，开启开发者模式后显示）」。

> 完整功能与细节请见 **[功能详细介绍](docs/zh-CN/FEATURES.md)**（[English](docs/FEATURES.md)）。

## 下载与安装

前往 **[GitHub Releases](https://github.com/ItsDApples/Mourningstar-Launcher/releases/latest)** 下载最新版本：

```text
Mourningstar_v<版本>_x64-setup.exe
```

### 系统要求

- Windows 10 / 11 x64
- WebView2 Runtime（Windows 11 通常自带；部分 Windows 10 需要安装）
- 无需单独安装 .NET 运行时（业务后端随安装包携带自包含单文件）

### 安装步骤

1. 从 Releases 下载 `Mourningstar_v<版本>_x64-setup.exe`；每个 Release 同时提供 `SHA256SUMS.txt` 用于校验安装包。
2. 运行安装程序，按提示完成安装。
3. 首次启动后在「设置 → 通用」选择包含 `bundle` 或 `Mods` 的暗潮游戏目录，按需安装 / 启用 DMF。
4. 使用 Nexus 集成时，在「Nexus」页填写并验证个人 API Key；免费账号下载时需在浏览器 Mod 页面点击 **Mod Manager Download**。

> 安装或更新前建议备份游戏目录、Mods 与重要配置；旧版数据目录会在首次以新应用标识启动时自动迁移。

## 文档

| 文档 | 内容 |
| --- | --- |
| [功能详细介绍](docs/zh-CN/FEATURES.md) | 所有功能的完整说明与行为细节（[English](docs/FEATURES.md)） |
| [架构说明](docs/zh-CN/ARCHITECTURE.md) | 分层、模块职责、数据写入安全、清单格式与发布体积（[English](docs/ARCHITECTURE.md)） |
| [Nexus 集成说明](docs/zh-CN/NEXUS.md) | API Key、官方 REST、NXM、更新检查、网络与 hosts 中转（[English](docs/NEXUS.md)） |
| [构建与发布](docs/zh-CN/BUILDING.md) | 本地构建、依赖、CI / Release 流程与版本发布步骤（[English](docs/BUILDING.md)） |
| [法律声明与免责声明](docs/zh-CN/LEGAL.md) | 非官方声明、使用风险、免责声明、上游与第三方归属（[English](docs/LEGAL.md)） |
| [第三方组件许可证](docs/zh-CN/THIRD_PARTY_LICENSES.md) | DMF、dtkit-patch、dt-mod-autopatch 等组件许可（[English](THIRD_PARTY_LICENSES.md)） |

## 构建

需要 Windows 10/11、.NET 8 SDK、Node.js 22、Rust stable（MSVC 工具链）与 WebView2 Runtime：

```powershell
./scripts/build.ps1
```

更详细的构建依赖、产物位置与发布流程见 [构建与发布](docs/zh-CN/BUILDING.md)（[English](docs/BUILDING.md)）。

## 许可证与风险提示

本项目采用 **PolyForm Noncommercial License 1.0.0**，**禁止商业用途**；分发须随附许可证与 Required Notice，详见 [LICENSE](LICENSE)。

本项目是非官方社区工具，与 Fatshark、Games Workshop、Nexus Mods 及其关联公司无隶属、合作或背书关系。本工具会修改游戏目录、Mod 清单、DMF 组件与相关缓存；使用前请自行备份并阅读 **[法律声明、风险提示与免责声明](docs/zh-CN/LEGAL.md)**（[English](docs/LEGAL.md)）。
