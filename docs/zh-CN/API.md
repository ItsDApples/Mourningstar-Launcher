[English](../API.md) | **简体中文**

> 仅供启动器维护者参考。更新接口仍以静态 JSON 提供，但本页不会出现在公开网站的导航、文档目录或页面中。

# 启动器更新 API

启动器更新 API 是一组**静态 JSON 文件**：每次网站构建时生成，由 GitHub Pages 直接托管。它没有服务器进程、数据库、访问令牌或运行时依赖；每次构建读取 GitHub Releases 后写出下面的文件。

本页只描述**网站侧契约**，不包含桌面启动器端的实现。

## 端点

项目 GitHub Pages 站点基地址：

```text
https://itsdapples.github.io/Mourningstar-Launcher/
```

| 端点 | 用途 |
| --- | --- |
| `GET /api/latest.json` | 最新正式版文档的友好别名。 |
| `GET /api/v1/latest.json` | **带版本的正式版最新发布文档**，启动器推荐使用这个地址。 |
| `GET /api/releases.json` | 最近的稳定版本列表，供更新日志或历史页面使用（别名）。 |
| `GET /api/v1/releases.json` | 带版本的最近稳定版本列表。 |
| `GET /api/v1/stable/latest.json` | 显式指定正式渠道，与 `/api/v1/latest.json` 返回相同数据。 |
| `GET /api/v1/stable/releases.json` | 正式版历史。 |
| `GET /api/v1/beta/latest.json` | 带有效安装包的最新已发布测试版。 |
| `GET /api/v1/beta/releases.json` | 已发布测试版历史，按发布时间从新到旧排列。 |

渠道由 GitHub Release 的「预发行」（pre-release）标记决定，不按标签后缀推断；草稿不进入任何渠道。测试版沿用下方版本对象结构，`channel` 为 `beta`，更新说明链接指向 GitHub Release。没有可用测试版时，列表返回 `releases: []`，最新接口仍返回 HTTP 200，内容为 `{ "schemaVersion": 1, "channel": "beta", "generatedAt": "…", "latest": null }`。这表示暂无测试版，不回退到正式版。

所有端点都是普通 HTTPS `GET`，返回 UTF-8 JSON。不需要 API Key、特殊请求头或认证。这是公开的静态文件，启动器读取它时不消耗 GitHub REST API 的调用额度——请让启动器请求 Pages 上的 JSON，而不是 `api.github.com`。

## 最新版本响应（`schemaVersion: 1`）

下面是删减后的示例（具体值会随每次发布变化）：

```json
{
  "schemaVersion": 1,
  "version": "1.0.2",
  "tag": "v1.0.2",
  "name": "Mourningstar Launcher v1.0.2",
  "channel": "stable",
  "platform": "windows",
  "architecture": "x64",
  "publishedAt": "2027-01-01T11:28:47Z",
  "releaseUrl": "https://github.com/ItsDApples/Mourningstar-Launcher/releases/tag/v1.0.2",
  "releaseNotes": "## Mourningstar Launcher v1.0.2\n...",
  "releaseNotesUrl": "https://itsdapples.github.io/Mourningstar-Launcher/releases/#v1.0.2",
  "download": {
    "name": "Mourningstar_v1.0.2_x64-setup.exe",
    "size": 7571402,
    "sha256": "240d531842f4664207ed2017593ca7ff6db2b5419af3b93e7f09cd10e05d7b6b",
    "directUrl": "https://github.com/ItsDApples/Mourningstar-Launcher/releases/download/v1.0.2/Mourningstar_v1.0.2_x64-setup.exe",
    "acceleratedUrl": "https://gh-proxy.com/https://github.com/ItsDApples/Mourningstar-Launcher/releases/download/v1.0.2/Mourningstar_v1.0.2_x64-setup.exe",
    "checksum": {
      "name": "SHA256SUMS.txt",
      "directUrl": "https://github.com/ItsDApples/Mourningstar-Launcher/releases/download/v1.0.2/SHA256SUMS.txt",
      "acceleratedUrl": "https://gh-proxy.com/https://github.com/ItsDApples/Mourningstar-Launcher/releases/download/v1.0.2/SHA256SUMS.txt"
    }
  },
  "assets": [
    {
      "name": "Mourningstar_v1.0.2_x64-setup.exe",
      "kind": "installer",
      "size": 7571402,
      "sha256": "240d531842f4664207ed2017593ca7ff6db2b5419af3b93e7f09cd10e05d7b6b",
      "directUrl": "https://github.com/ItsDApples/Mourningstar-Launcher/releases/download/v1.0.2/Mourningstar_v1.0.2_x64-setup.exe",
      "acceleratedUrl": "https://gh-proxy.com/https://github.com/ItsDApples/Mourningstar-Launcher/releases/download/v1.0.2/Mourningstar_v1.0.2_x64-setup.exe"
    }
  ],
  "generatedAt": "2027-01-01T12:00:00Z"
}
```

### 顶层字段

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `schemaVersion` | 整数 | 当前契约为 `1`。 |
| `version` | 字符串 | 最新正式版本号，**不带**前缀 `v`，例如 `1.0.2`。 |
| `tag` | 字符串 | 该版本的 Git tag，例如 `v1.0.2`。 |
| `name` | 字符串 | GitHub Release 标题。 |
| `channel` | 字符串 | `/latest.json` 固定为 `stable`；草稿与预发布版本不会进入。 |
| `platform` | 字符串 | `windows`。 |
| `architecture` | 字符串 | `x64`。 |
| `publishedAt` | 字符串 | Release 发布时间，ISO 8601 UTC。 |
| `releaseUrl` | 字符串 | GitHub Release 页面地址。 |
| `releaseNotes` | 字符串 | GitHub Release 正文的原始 Markdown，可按需渲染或去除 Markdown。 |
| `releaseNotesUrl` | 字符串 | 网站更新日志页 + `#v<版本>` 锚点。 |
| `download` | 对象 | 该版本的 Windows x64 安装包，字段见下。 |
| `assets` | 数组 | Release 的全部资产，每个都带官方直链与加速链。 |
| `generatedAt` | 字符串 | 本次静态 JSON 的构建时间（UTC），不是版本发布时间。 |

### `download` 对象

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `name` | 字符串 | 安装包文件名，格式为 `Mourningstar_v<版本>_x64-setup.exe`。 |
| `size` | 整数 | 文件精确字节数。 |
| `sha256` | 字符串 | 安装包的小写十六进制 SHA-256，下载后应校验。 |
| `directUrl` | 字符串 | **GitHub 官方直链，也是默认链接**（英文站使用）。 |
| `acceleratedUrl` | 字符串 | 面向国内用户的 GitHub Proxy 加速链（中文站主推）。 |
| `checksum` | 对象或 `null` | 该版本 `SHA256SUMS.txt` 的 `name`、`directUrl`、`acceleratedUrl`。 |

`acceleratedUrl` 始终等于代理前缀 + `directUrl`，例如 `https://gh-proxy.com/` + `https://github.com/...`。代理是第三方公益服务，不由本项目运营。把加速链当作便利通道：失败时回退到 `directUrl`，执行前始终校验 `sha256`。两条路线最终应得到完全相同的文件。

### `assets` 条目

每一项包含 `name`、`kind`、`size`、`sha256`（无摘要的资产可能为 `null`）、`directUrl`、`acceleratedUrl`。`kind` 取值为 `installer`、`checksums`、`license`、`readme-zh`、`readme-en`、`third-party-licenses` 或 `other`。

## 版本列表（`/api/v1/releases.json`）

```json
{
  "schemaVersion": 1,
  "generatedAt": "2027-01-01T12:00:00Z",
  "releases": [
    { "schemaVersion": 1, "version": "1.0.2", "tag": "v1.0.2", "download": { } }
  ]
}
```

`releases` 按发布时间从新到旧排列，只包含非草稿、非预发布且带安装包资产的版本；每一项的结构与上面的最新版本文档相同。

## 建议的检查流程（启动器端）

1. `GET` 带版本端点 `.../api/v1/latest.json`。
2. 网络错误、非 2xx 状态或 JSON 无法解析都算**检查失败**：保留当前版本并稍后重试；不要因为一次临时失败而降级。
3. 校验 `schemaVersion == 1`，再用数字语义化版本规则比较 `version` 与本地版本（按 `.` 拆分，依次比较主版本、次版本、修订号）。无需处理前导 `v`，`version` 已规范化。
4. 远端 `version` 大于本地版本时，展示 `name`、`releaseNotes` 与 `publishedAt`。默认使用 `download.directUrl`；向国内用户提供“加速下载”选项时使用 `download.acceleratedUrl`，并允许用户在失败时回退另一条路线。
5. 下载安装包，确认 SHA-256 等于 `download.sha256`，然后进入安装或更新流程。
6. 缺少 `download` 对象或 `download.sha256` 时，应视为无效响应。

版本比较伪代码：

```text
remote = parse_semver(response.version)          # "1.0.2" -> (1, 0, 2)
local  = parse_semver(current_version)
if remote > local:
    update_available = true
else:
    update_available = false
```

## 缓存与更新时机

- GitHub Pages 作为静态资源托管这些文件，可能附带自己的 HTTP 缓存头。启动器应自行设定合理的检查间隔（例如 6–12 小时，另加手动“立即检查”），并容忍拿到缓存响应。
- `generatedAt` 每次网站构建都会变化，`publishedAt` 才是版本发布时间；不要用两者比较来判断是否有更新。
- 网站由 GitHub Actions 在网站、文档或发布工作流变更时、Release 发布/编辑时、定时任务中以及 Release 工作流发布新 tag 之后自动重建。新版本在 Release 发布后可能需要几分钟才出现在 JSON 中（等待 Pages 部署完成）。
- `/api/latest.json` 与 `/api/v1/latest.json` 目前内容一致。新启动器建议固定使用 `/api/v1/` 路径；`schemaVersion: 1` 内可能追加向后兼容字段，破坏性变更会启用新的版本路径。

## 实现备注

- 无需认证或特殊请求头。原生桌面 HTTP 客户端不受浏览器 CORS 限制；如果由浏览器或 WebView 发起请求，请在目标运行时确认跨域读取允许。
- API 只读，不能替客户端启动下载、修改 Release 或上报客户端状态。
- 所有地址均为 HTTPS。请只信任本项目 GitHub Pages 站点（或其 GitHub 源仓库）提供的更新数据。
