# Nexus Mods 搜索、下载与自动更新

## 参考的现有项目与接口

- [Talya1412/nexus-mcp](https://github.com/Talya1412/nexus-mcp)：借鉴其对 Nexus Mods REST v1 与 GraphQL v2 的拆分——搜索/详情走 `POST https://api.nexusmods.com/v2/graphql`，下载直链走 `GET https://api.nexusmods.com/v1/games/{game_domain}/mods/{mod_id}/files/{file_id}/download_link.json`，API Key 通过 `apikey` 请求头传递；GraphQL 的 `ModsFilter`（`gameDomainName` / `name WILDCARD` / `adultContent`）、`ModsSort` 结构与字段选取均参考该项目。
- [Pathoschild/FluentNexus](https://github.com/Pathoschild/FluentNexus) 与 [LaughingLeader/NexusModsNET](https://github.com/LaughingLeader/NexusModsNET)：参考 .NET 客户端对 Nexus API 的封装方式与按 mod/file 维度组织数据的模型。
- 目标游戏域固定为 `warhammer40kdarktide`。文件筛选、分类与自动更新策略为本项目自行实现。

## 功能

1. **连接 Nexus**：在「Nexus」页粘贴个人 API Key，调用 `GET /v1/users/validate.json` 校验并显示用户名 / Premium 状态。Key 使用 Windows DPAPI（CurrentUser）加密存到 `nexus_key.dat`，不写入 `config.json`、不进入日志；也支持 `NEXUS_API_KEY` 环境变量（优先于文件）。
2. **模组搜索**：GraphQL v2 `mods(filter, sort, offset, count)`，支持按名称通配、排序（下载/点赞/最近更新/最新发布/相关度）、分页、隐藏成人内容。卡片展示封面、作者、版本、分类、简介、下载/点赞/文件大小与安装状态。
3. **详情与文件**：点击「详情 / 文件」加载完整描述（BBCode → 纯文本）与 `modFiles` 列表，可按文件下载；默认「下载主文件」选择最新的 MAIN 分类文件，跳过 ARCHIVED / OLD / DELETED。
4. **下载并安装**：获取 v1 `download_link.json` 直链 → 流式下载到 `<数据目录>/downloads/<模组>-<fileId>.<扩展名>` → 复用 C# 导入器解压并安装到游戏 `mods/`（已有版本先自动备份）。
5. **自动更新**：
   - 安装成功后写入 `nexus_tracking.json`（modId、已安装版本、最新版本、fileId、本地目录名等）。
   - 检查更新时逐项拉取 GraphQL `mod.version`，按数字段比较版本；只提示比已安装版本更新的版本。
   - 可手动「更新全部」，也可开启「启动时自动检查」「发现更新后自动下载并安装」；应用运行期间每 6 小时还会自动检查一次。启动时与周期检查由前端调度，C# 后端执行实际检查/更新；应用未运行时不更新。
   - 更新时强制导入到已跟踪的本地目录名，避免压缩包顶层目录改名产生重复 mod；写前照常自动备份。
6. **普通账号回退**：若下载直链接口返回 401/403（Nexus 对普通账号直链的限制或作者关闭直链），不会伪造成功，而是返回 `requiresManual: true` 与模组文件页地址，UI 打开浏览器由用户手动下载。Premium / 作者启用直链的模组可由本应用直接下载。

## 安全与边界

- 只保存 API Key 的 DPAPI 密文；UI 不提供回显 Key 的接口。
- GraphQL 仅用于只读搜索/详情；不会自动 endorse、上传或修改 Nexus 账号数据。
- 自动更新只更新**通过本页面下载安装并处于跟踪列表**的模组；手动放到 `mods/` 的旧模组不会强行猜测 Nexus 对应关系。
- 游戏运行中安装/更新会被后端的运行锁拒绝；取消跟踪只移除记录，不删除本地模组。
- 下载文件名做安全化，导入沿用防 Zip Slip 校验；被替换的模组与清单均先备份。
- Nexus API 配额与可用性由 Nexus Mods 决定；本功能需要联网，本仓库 CI 使用注入的假 HTTP handler 做离线单元测试，不访问 Nexus 线上服务。
