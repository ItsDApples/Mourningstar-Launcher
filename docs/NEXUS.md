# Nexus Mods 搜索、下载与自动更新

## 参考的现有项目与接口

- [Talya1412/nexus-mcp](https://github.com/Talya1412/nexus-mcp)：借鉴其对 Nexus Mods REST v1 与 GraphQL v2 的拆分——搜索/详情走 `POST https://api.nexusmods.com/v2/graphql`，下载直链走 `GET https://api.nexusmods.com/v1/games/{game_domain}/mods/{mod_id}/files/{file_id}/download_link.json`，API Key 通过 `apikey` 请求头传递；GraphQL 的 `ModsFilter`（`gameDomainName` / `name WILDCARD` / `adultContent`）、`ModsSort` 结构与字段选取均参考该项目。
- [Pathoschild/FluentNexus](https://github.com/Pathoschild/FluentNexus) 与 [LaughingLeader/NexusModsNET](https://github.com/LaughingLeader/NexusModsNET)：参考 .NET 客户端对 Nexus API 的封装方式与按 mod/file 维度组织数据的模型。
- Microsoft Edge 扩展 [Nexus Mods 直链工具](https://microsoftedge.microsoft.com/addons/detail/nexus-mods-%E7%9B%B4%E9%93%BE%E5%B7%A5%E5%85%B7/miimgnpfoneefmlbepcfmnibaeafkeeh?hl=zh-CN)：参考其网页会话直链流程（扩展通过 `chrome.cookies` 取 `nexusmods_session`，GET 模组文件页解析 `game_id`，再 POST `Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl` 携带 `fid` / `game_id` / `X-Requested-With` 取得 JSON `url`）。本应用等价实现该流程，但不读取浏览器扩展或 Cookie 数据库。
- 目标游戏域固定为 `warhammer40kdarktide`。文件筛选、分类与自动更新策略为本项目自行实现。

## 功能

1. **连接 Nexus**：在「Nexus」页粘贴个人 API Key，调用 `GET /v1/users/validate.json` 校验并显示用户名 / Premium 状态。Key 使用 Windows DPAPI（CurrentUser）加密存到 `nexus_key.dat`，不写入 `config.json`、不进入日志；也支持 `NEXUS_API_KEY` 环境变量（优先于文件）。
2. **模组搜索**：GraphQL v2 `mods(filter, sort, offset, count)`，支持按名称通配、排序（下载/点赞/最近更新/最新发布/相关度）、分页、隐藏成人内容。卡片展示封面、作者、版本、分类、简介、下载/点赞/文件大小与安装状态。
3. **详情与文件**：点击「详情 / 文件」加载完整描述（BBCode → 纯文本）与 `modFiles` 列表，可按文件下载；默认「下载主文件」选择最新的 MAIN 分类文件，跳过 ARCHIVED / OLD / DELETED。
4. **下载并安装**：优先用「网页会话直链」（如已配置，见下）→ 失败则回退官方 v1 `download_link.json` → 流式下载到 `<数据目录>/downloads/<模组>-<fileId>.<扩展名>` → 复用 C# 导入器解压并安装到游戏 `mods/`（已有版本先自动备份）。
5. **自动更新**：
   - 安装成功后写入 `nexus_tracking.json`（modId、已安装版本、最新版本、fileId、本地目录名等）。
   - 检查更新时逐项拉取 GraphQL `mod.version`，按数字段比较版本；只提示比已安装版本更新的版本。
   - 可手动「更新全部」，也可开启「启动时自动检查」「发现更新后自动下载并安装」；应用运行期间每 6 小时还会自动检查一次。启动时与周期检查由前端调度，C# 后端执行实际检查/更新；应用未运行时不更新。
   - 更新时强制导入到已跟踪的本地目录名，避免压缩包顶层目录改名产生重复 mod；写前照常自动备份。
6. **普通账号直链（网页会话模式）**：在 Nexus 页「网页直链设置」粘贴用户自己已登录账号的 `nexusmods_session` Cookie 值（或完整 Cookie 串 / `NEXUS_SESSION_COOKIE` 环境变量）。应用以该会话 GET `https://www.nexusmods.com/warhammer40kdarktide/mods/{id}?tab=files` 解析 `game_id`，再 POST `https://www.nexusmods.com/Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl`（`fid`、`game_id`，`X-Requested-With: XMLHttpRequest`，带 Cookie 与 Referer）取得 JSON `url`，下载时携带同一会话与 Referer。与 Edge 扩展原理一致，因此普通账号也可在应用内直接下载（前提：用户自己的账号已登录且有权下载该文件、会话未过期、未触发额外验证）。Cookie 经 Windows DPAPI 加密保存到 `nexus_cookie.dat`，不读取浏览器数据库、不上传、不回显；只接受 `nexusmods.com` / `nexus-cdn.com` 域名下 HTTPS 直链。若网页会话与官方 API 都取不到直链（会话过期/要求登录/触发验证等），返回 `requiresManual: true` 与文件页地址并打开浏览器供手动下载。

## 安全与边界

- 只保存 API Key 与网页会话 Cookie 的 DPAPI 密文；UI 不提供回显。Cookie 只用于用户本人已登录 Nexus 会话的直链生成及同域下载，不会发送给第三方域名。
- GraphQL 仅用于只读搜索/详情；不会自动 endorse、上传或修改 Nexus 账号数据。
- 自动更新只更新**通过本页面下载安装并处于跟踪列表**的模组；手动放到 `mods/` 的旧模组不会强行猜测 Nexus 对应关系。
- 游戏运行中安装/更新会被后端的运行锁拒绝；取消跟踪只移除记录，不删除本地模组。
- 下载文件名做安全化，导入沿用防 Zip Slip 校验；被替换的模组与清单均先备份。
- Nexus API 配额与可用性由 Nexus Mods 决定；本功能需要联网，本仓库 CI 使用注入的假 HTTP handler 做离线单元测试，不访问 Nexus 线上服务。
- 网页会话直链与 Edge 扩展同流程，直链有时效性；会话过期需要在浏览器重新登录后更新粘贴。自动化可能受 Nexus 网站改版/风控影响；本实现不绕过登录、Premium 或任何访问控制，只自动化用户本人已登录会话的网页下载流程。
