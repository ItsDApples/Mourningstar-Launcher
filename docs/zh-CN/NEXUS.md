[English](../NEXUS.md) | **简体中文**

# Nexus Mods 搜索、下载与自动更新

## 数据来源与参考

- 搜索/详情使用公开 GraphQL：`POST https://api-router.nexusmods.com/graphql`（搜索、排序、分页、`modFiles` 字段；游戏域固定为 `warhammer40kdarktide`）。
- 下载使用 Nexus 官方 REST API：`GET https://api.nexusmods.com/v1/games/{game}/mods/{modId}/files/{fileId}/download_link.json`，请求头携带用户自己的 `apikey`。
- 免费账号的 `nxm://` 交接方式参考 [ww0031/wanmod](https://github.com/ww0031/wanmod)：官方 REST 对免费账号返回 403 时，在默认浏览器打开 Mod 文件页让用户点击 **Mod Manager Download**，Nexus 通过 `nxm://` 协议把带 `key`/`expires` 的临时下载授权交回本应用，再带这两个参数请求同一个官方 REST 接口取得直链。

## 功能流程

1. **配置 API Key**：Nexus 页「配置 Nexus Mods API Key」输入个人 API Key → `nexus_set_key` 用 Windows DPAPI 加密保存到 `<数据目录>/nexus_api_key.dat`（也支持 `NEXUS_API_KEY` 环境变量）→ `nexus_validate_key` 调 `/v1/users/validate.json` 获取用户名与是否 Premium。API Key 只发送给 `api.nexusmods.com`。
2. **搜索 / 详情**：公开 GraphQL，不要求 API Key；卡片展示封面、作者、版本、分类、简介、下载/点赞/文件大小与安装状态。详情加载完整描述与 `modFiles`，默认主文件选择最新的 `MAIN` 分类，跳过 `ARCHIVED` / `OLD` / `DELETED`。
3. **下载准备**：`nexus_prepare_download` 解析目标文件并生成一次性 token（`modId`、`fileId`、`modName`、`version`、`fileName`）。
4. **官方 REST 申请下载**：`nexus_download_official(token, nxmUrl?)`：
   - **Premium 账号**：API Key 直接换取官方 CDN 直链 → 下载到 `<数据目录>/downloads/<模组>-<fileId>.<扩展名>` → 复用 C# 导入器解压并安装到游戏 `mods/`（已有版本先备份）。
   - **免费账号**：不带 `key` 请求时 REST 返回 403 → 返回 `premiumRequired`、文件页地址 `...?tab=files&file_id=...&nmm=1`；前端弹窗提示后调用系统默认浏览器打开该 Mod 页面；用户点击页面上的 **Mod Manager Download**；浏览器询问 `nxm://` 处理程序时选择允许。
5. **`nxm://` 协议处理器**：Rust 在启动时把当前可执行文件注册到 `HKCU\Software\Classes\nxm`；应用使用 `tauri-plugin-single-instance` 保证单实例，第二个进程收到的 `nxm://` 参数会转交给已运行实例的 `NxmQueue`。前端轮询 `nexus_take_nxm_links`，按 `modId/fileId` 匹配当前下载后调用 `nexus_download_official(token, nxmUrl)`。
6. **带授权重试**：后端解析 `nxm://game/mods/{modId}/files/{fileId}?key=...&expires=...`，把 `key`、`expires` 拼到官方 REST `download_link.json` 查询串并再次携带 `apikey`；成功返回直链后下载安装。授权过期会提示用户在浏览器 Mod 页面重新点击 Mod Manager Download。
7. **旧 WebView Cookie 流程**：`nexus_login` / `nexus_read_cookie` / `nexus_prepare_browser_download` / `nexus_browser_download_url` 等旧实现保留在 Rust/C# 中但前端不再调用，不再作为下载主路径。

## 自动更新

- 模组管理器工具栏「检查更新」调用后台 `nexus_check_installed_start`，Host 用 `Task.Run` 执行并立刻返回 `jobId`；前端轮询 `nexus_check_installed_status`，不阻塞管理器库、日志、设置等页面。
- 检查覆盖所有已安装 Mod：已跟踪的直接用已知 ModId，未跟踪的按规范化目录名/显示名在 Nexus 搜索同名条目，按版本数字段比较本地与上游版本。
- 自动检查仅在启动器启动时执行一次（`autoCheckOnStart`，默认开）；默认 8 路并发（`DMM_NEXUS_CHECK_CONCURRENCY` 可调 1–16），复用共享 HttpClient 连接池；未匹配或本地无版本号的不列为更新。
- 发现更新在模组页显示小框与行内「更新」标记；点击后弹窗展示当前 → 最新版本、作者、更新时间、摘要，默认全选，更新时逐个下载覆盖本地目录（`targetName`）并备份；自动更新设置改为弹窗。

## 安全与边界

- API Key 只通过 Windows DPAPI 当前用户加密保存，UI 密码框不回显；只发送给 Nexus 官方 API。
- 只接受 `nexusmods.com` / `nexus-cdn.com` 域名下 HTTPS 直链；下载文件名安全化，导入继续防 Zip Slip，替换/清单写入前自动备份。
- 游戏运行中安装/更新被写锁拒绝；不自动 endorse/上传/修改 Nexus 账号数据；不绕过 Premium 或网站访问控制，免费账号由 Nexus 页面签发带时效的 NXM 授权。
- `nxm://` 注册仅写当前用户注册表 `HKCU\Software\Classes\nxm`，不写系统级注册表。
- 网络：后端 HttpClient 默认绕过失效的系统代理，自动识别 Windows hosts 中指向回环地址的 Nexus 中转（如 S302 的 `#S302` 条目），显式连接回环中转并保留原域名 Host/SNI。可用 `DMM_NEXUS_PROXY=http://127.0.0.1:端口` 或 `DMM_NEXUS_USE_SYSTEM_PROXY=1` 显式指定代理。
