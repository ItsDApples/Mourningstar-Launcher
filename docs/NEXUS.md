# Nexus Mods 搜索、下载与自动更新

## 参考的现有项目与接口

- [Talya1412/nexus-mcp](https://github.com/Talya1412/nexus-mcp)：借鉴其 GraphQL 查询结构（`ModsFilter` 的 `gameDomainName` / `name WILDCARD` / `adultContent`、`ModsSort`、`modFiles` 字段选取）。本应用最终不使用官方 API Key / REST v1 下载接口。
- [Pathoschild/FluentNexus](https://github.com/Pathoschild/FluentNexus) 与 [LaughingLeader/NexusModsNET](https://github.com/LaughingLeader/NexusModsNET)：参考 .NET 客户端对 Nexus API 的封装方式与按 mod/file 维度组织数据的模型。
- Microsoft Edge 扩展 [Nexus Mods 直链工具](https://microsoftedge.microsoft.com/addons/detail/nexus-mods-%E7%9B%B4%E9%93%BE%E5%B7%A5%E5%85%B7/miimgnpfoneefmlbepcfmnibaeafkeeh?hl=zh-CN)：参考其网页会话直链流程（扩展通过 `chrome.cookies` 取 `nexusmods_session`，GET 模组文件页解析 `game_id`，再 POST `Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl` 携带 `fid` / `game_id` / `X-Requested-With` 取得 JSON `url`）。本应用等价实现该流程，但不读取浏览器扩展或 Cookie 数据库。
- 目标游戏域固定为 `warhammer40kdarktide`。文件筛选、分类与自动更新策略为本项目自行实现。

## 功能

1. **应用内登录 Nexus**：Nexus 页点击「打开 Nexus 登录窗口」→ Tauri 用应用自己的 WebView2 打开独立登录窗口 `https://www.nexusmods.com/` → 用户在该窗口完成登录 → 前端轮询 Tauri `nexus_read_cookie`，通过 `Webview::cookies_for_url("https://www.nexusmods.com/")` 从应用自己的共享 WebView2 会话读取 Cookie → 保存到 C# 后端（DPAPI 加密 `nexus_cookie.dat`）→ 关闭登录窗口并进入 Nexus 主界面。不读取 Edge/Chrome 的浏览器数据库，不使用 API Key，不需要手动粘贴 Cookie。也支持 `NEXUS_SESSION_COOKIE` 环境变量。
2. **模组搜索**：使用 Nexus 网页的公开 GraphQL 路由 `POST https://api-router.nexusmods.com/graphql`（无需 API Key；有登录 Cookie 时附带 Cookie），支持按名称通配、排序（下载/点赞/最近更新/最新发布/相关度）、分页、隐藏成人内容。卡片展示封面、作者、版本、分类、简介、下载/点赞/文件大小与安装状态。
3. **详情与文件**：点击「详情 / 文件」加载完整描述（BBCode → 纯文本）与 `modFiles` 列表，可按文件下载；默认「下载主文件」选择最新的 MAIN 分类文件，跳过 ARCHIVED / OLD / DELETED。
4. **下载并安装**：只通过应用内登录得到的网页会话获取直链（官方 API Key / REST v1 直链已删除）→ 流式下载到 `<数据目录>/downloads/<模组>-<fileId>.<扩展名>` → 复用 C# 导入器解压并安装到游戏 `mods/`（已有版本先自动备份）。
5. **自动更新**：
   - 模组管理器工具栏的「检查更新」调用 `nexus_check_installed`，扫描**所有已安装 Mod**（`ScanMods()`，含未启用和未通过本应用安装的 Mod）：已跟踪的 Mod 直接使用已知 `ModId` 拉取详情；未知的 Mod 用本地目录名 / 显示名在 Nexus 按规范化同名匹配，找到后取 `mod.version` 并按数字段与本地 `.mod` 版本比较。
   - 自动检查只在每次启动器启动时执行一次（`autoCheckOnStart`，默认开）；不随刷新/切换页面重复触发，也没有定时轮询。手动「检查更新」按钮可随时重新检查。检查用受控并发（默认 8 个线程，可用 `DMM_NEXUS_CHECK_CONCURRENCY` 设为 1–16）并复用共享 HttpClient 连接池，避免逐个 Mod 串行 TLS 握手导致速度慢。检查由 Host 的 `nexus_check_installed_start` 启动后台 `Task.Run` 并立即返回 `jobId`，前端每 350ms 轮询 `nexus_check_installed_status`；sidecar 的 JSON-RPC 主循环保持可响应，因此检查期间管理器库、日志、设置等页面不会卡住。结果直接进入模组页：有更新时顶部显示可点击小框「发现 N 个 Mod 有可用更新」，对应 Mod 行显示「更新」标记。
   - 点击小框/标记打开**更新弹窗**：每个更新显示当前版本 → 最新版本、作者、更新时间与摘要，默认全选；可取消勾选，点「更新所选」后逐个通过网页会话直链下载并覆盖安装到本地目录名（`targetName`），写前自动备份旧版本；也可在每个条目打开 Nexus 页面查看完整更新说明。
   - 「自动更新设置」也是弹窗：启动时自动检查、发现更新自动下载并安装（默认关闭；开启后启动检查有更新且已有登录会话时跳过询问直接更新全部）。游戏未运行且登录会话有效时才能自动安装。
   - 对没有本地版本号或 Nexus 未找到同名条目的 Mod，分别标为未知 / 未匹配，不会猜测更新。
6. **网页会话直链（真实应用内浏览器上下文）**：仅靠后端 HttpClient 请求 Nexus 文件页会被 Cloudflare 以 HTTP 403 challenge 拦截（即使带浏览器 UA 与 Cookie）。现在下载分两步：
   - `nexus_prepare_browser_download` 解析目标文件并生成一次性 token（`gameId` 来自公开 GraphQL，不再抓 HTML）；
   - 前端调用 Tauri 命令 `nexus_browser_download_url`，在应用自己的隐藏 WebView2 辅助窗口里打开 Nexus Mod 文件页，用页面真实上下文执行同源 `fetch('/Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl', {fid, game_id, credentials:'include', X-Requested-With:'XMLHttpRequest'})`，通过 `eval_with_callback` 读取结果；这是真实浏览器 UA/Cookie/Cloudflare 会话，能通过校验。若出现 Cloudflare 人机验证，辅助窗口会自动显示供用户点选，验证后继续，成功后自动隐藏。
   - 取得允许域名直链后由 `nexus_install_browser_download(token, url)` 下载到 `downloads` 并导入/覆盖本地目录；token 一次有效，下载失败不会自动打开系统默认浏览器。Cookie 仍经 DPAPI 加密保存，不上传、不回显；只接受 `nexusmods.com` / `nexus-cdn.com` 域名下 HTTPS 直链。

## 安全与边界

- 只保存网页会话 Cookie 的 DPAPI 密文；UI 不提供回显。旧版 `nexus_key.dat` 会在启动时清理。Cookie 只用于用户本人已登录 Nexus 会话的直链生成及同域下载，不会发送给第三方域名。登录窗口是应用自己的 WebView2 窗口，与 Edge/Chrome 个人配置隔离。
- GraphQL 仅用于只读搜索/详情；不会自动 endorse、上传或修改 Nexus 账号数据。
- 更新检查覆盖所有已安装 Mod；已知跟踪的直接使用 ModId，未跟踪的按规范化同名匹配，未匹配或本地版本未知的不会列为可用更新；更新时以用户勾选为准（默认全选），并在写入前备份。
- 游戏运行中安装/更新会被后端的运行锁拒绝；取消跟踪只移除记录，不删除本地模组。
- 下载文件名做安全化，导入沿用防 Zip Slip 校验；被替换的模组与清单均先备份。
- Nexus 网页接口可用性由 Nexus Mods 决定；本功能需要联网，本仓库 CI 使用注入的假 HTTP handler 做离线单元测试，不访问 Nexus 账号服务。
- 网页会话直链与 Edge 扩展同流程，直链有时效性；会话过期时点「重新登录」刷新。自动化可能受 Nexus 网站改版/风控影响；本实现不绕过登录、Premium 或任何访问控制，只自动化用户本人已登录会话的网页下载流程。
- **网络代理与 hosts 中转**：后端 HttpClient 默认绕过系统代理（解决 `127.0.0.1:7890` 等本地代理未启动导致的「目标计算机积极拒绝」），并读取 Windows `hosts`：若发现 Nexus 域名指向回环地址（例如 SteamCommunity 302 / S302 写入的 `127.0.0.1 api-router.nexusmods.com #S302` 等条目），会显式把 TCP 连接发到该回环中转地址（端口 443），同时保留原域名的 Host 与 TLS SNI，并使用 Windows 受信任证书校验 S302 根证书。登录弹窗是应用自己的 WebView2 窗口，与主窗口共用同一 WebView2 环境选项（不附加不同的 `--proxy-server` 参数，避免 Windows HRESULT 0x8007139F）；它使用系统 hosts 解析并走 S302 中转，不打开默认浏览器。若所在网络需要 HTTP 代理而非 hosts 中转，可在启动应用前设置 `DMM_NEXUS_PROXY=http://127.0.0.1:你的端口`，或 `DMM_NEXUS_USE_SYSTEM_PROXY=1` 沿用系统代理；只设置一个即可。
