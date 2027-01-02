# Mourningstar Launcher website

GitHub Pages 网站源码：把仓库里的中英文文档与 Releases 下载生成到 `_site/`，同时生成供启动器读取的静态更新 JSON。更新接口不在公开页面、导航、首页区块或文档目录中露出。构建产物不提交，由 `.github/workflows/pages.yml` 上传并部署。

## 站点结构

| 路径 | 内容 |
| --- | --- |
| `/` | 英文首页（默认语言，主下载按钮走 GitHub 官方直链） |
| `/zh/` | 中文首页（主下载按钮走 GitHub Proxy 加速链，附官方直链备用） |
| `/docs/`、`/zh/docs/` | 文档目录 + 6 篇中英文文档页 |
| `/releases/`、`/zh/releases/` | 从 Releases 生成的更新日志 |
| `/api/latest.json` | 仅数据接口：最新正式版更新数据（友好别名，不在页面露出） |
| `/api/v1/latest.json` | 仅数据接口：带版本的更新数据，启动器推荐路径（不在页面露出） |
| `/api/v1/releases.json` | 仅数据接口：最近稳定版列表，同样有 `/api/releases.json` 别名（不在页面露出） |
| `/api/v1/stable/latest.json`、`/api/v1/stable/releases.json` | 显式正式渠道，内容与原接口一致。 |
| `/api/v1/beta/latest.json`、`/api/v1/beta/releases.json` | 测试渠道，只收录 GitHub Releases 中标记为预发行的版本。 |
| `/sitemap.xml`、`/robots.txt`、`/404.html` | SEO 与 GitHub Pages 辅助文件 |

所有页面都使用相对链接，项目站点即使位于 `https://<owner>.github.io/<repo>/` 子路径下也能正常加载。

## 本地构建

需要 Python 3.12+（3.10+ 也可）。

```powershell
python -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install -r website/requirements.txt

# 用仓库里的 Releases 快照离线构建（不请求 GitHub，不用于正式发布）
python website/build.py --offline --output _site

# 校验所有页面、内部链接、下载地址与 API JSON（并确认页面不露出 API）
python website/verify.py _site

# 本地预览（相对链接在本地根路径下同样可用）
python -m http.server 8000 --directory _site
```

正式构建（CI 使用）会实时读取 GitHub Releases：

```powershell
$env:GITHUB_TOKEN = "..."   # 可选但推荐，避免匿名 API 限流
python website/build.py --output _site
```

- 网络失败时构建会直接失败，不会悄悄发布旧数据。
- `--offline` 使用 `website/data/releases.snapshot.json`；`--release-json <file>` 可指定任意 GitHub Releases JSON 进行测试。
- 安装包 SHA-256 来自 Release 资产的 `digest`（GitHub 为上传资产提供的 SHA-256）。缺少安装包或摘要的 Release 会被视为无效，不会出现在 `latest.json` 中。

## 配置

编辑 `website/config.json`：

| 字段 | 说明 |
| --- | --- |
| `owner` / `repo` / `branch` | GitHub 仓库坐标，用于源码链接、API 与站点基地址。仓库改名后要同步这里。 |
| `siteUrl` | GitHub Pages 完整基地址（含末尾 `/`）。用于 canonical、Open Graph、sitemap 与站内链接。当前为 `https://itsdapples.github.io/Mourningstar-Launcher/`。 |
| `githubProxy` | GitHub Proxy 前缀，当前为 `https://gh-proxy.com/`。生成方式：前缀直接拼接 GitHub 原始 URL。换成其他 gh-proxy 兼容实例只改这一处，网站与 API 会一起更新。 |
| `githubProxyName` | 预留的代理名称字段。 |
| `releaseApi` | 构建时读取的 GitHub Releases API 地址（`?per_page=20`）。 |

只改 `githubProxy` 即可切换加速节点；每个下载资产会在 API 中同时保留官方 `directUrl` 与 `acceleratedUrl`，中文站主推加速链，英文站默认官方直链。

## 内容来源

- 文档正文直接来自仓库的 Markdown，不在网站目录重复维护：
  - `docs/*.md` 与 `docs/zh-CN/*.md`
  - `THIRD_PARTY_LICENSES.md` 与 `docs/zh-CN/THIRD_PARTY_LICENSES.md`
- `docs/API.md` 与 `docs/zh-CN/API.md` 只保留在仓库供维护者参考，不生成站内页面、不出现在导航和 sitemap。
- 生成器会去掉文档顶部的语言切换行与首个 H1，再套上网站壳与目录；文档里的相对链接按 `SOURCE_MAPPING` 改写为站内地址（例如 `../LICENSE` → `assets/LICENSE.txt`）。
- 首页文案位于 `website/build.py` 的 `HOME_COPY`，功能/截图/更新日志文案也在其中；修改文案后重新构建即可。
- 新增文档页：把文件加入 `DOCS` 与 `DOC_ORDER`，生成器会自动创建 `/docs/<slug>/` 与 `/zh/docs/<slug>/` 页面、导航、sitemap 与语言切换。若增加新的相对链接目标，同时补充 `build_source_mapping()`。
- 视觉样式：`website/assets/site.css`；交互脚本（移动端菜单、复制按钮、滚动显露，尊重 `prefers-reduced-motion`）：`website/assets/site.js`。
- 截图在 `website/assets/screenshots/`，来自本地界面预览（演示数据）；替换时保持相同文件名与 `1180×790` 比例即可。

## API 数据流

API 仅作为后台数据接口存在：公开网站不显示更新源面板、导航链接、页脚链接或 API 文档页，只用页面里的实际版本号渲染下载区。

```text
GitHub Releases API
        │  (website/build.py, build time)
        ▼
api/latest.json ──► api/v1/latest.json
api/releases.json ─► api/v1/releases.json
        │
        ├─► 首页下载区（官方直链 / 加速链 + SHA-256）
        ├─► Releases 更新日志页
        └─► 启动器 GET /api/v1/latest.json 检查更新
```

完整字段说明、推荐检查流程与缓存建议见 [docs/API.md](../docs/API.md) / [中文版](../docs/zh-CN/API.md)。

## 部署到 GitHub Pages

`pages.yml` 在以下时机运行：

- 推送到 `main` 且改动涉及 `website/**`、`docs/**`、README、LICENSE、第三方许可或 Pages/release 工作流；
- `release` 的发布、编辑、重新发布、取消发布、删除事件；
- 每 6 小时定时刷新一次（兜底处理不经 Actions 发布的 Release）；
- 手动 `workflow_dispatch`；
- 被 `release.yml` 在发布新 tag 后通过 `workflow_call` 调用，因此正式发布新版本后 API 会立刻跟进，不必等定时任务。

工作流会：

1. 安装 `website/requirements.txt`；
2. `python website/build.py --output _site` 实时拉取 Releases 并生成站点与 API；
3. `python website/verify.py _site` 做构建后验收（缺页、断链、API 字段、默认下载链接、sitemap 等）；
4. `actions/configure-pages@v5`（带 `enablement: true`，仓库尚未启用 Pages 时尝试自动启用，构建类型为 GitHub Actions）；
5. 上传 artifact 并在 `github-pages` 环境部署。

首次使用若仓库策略不允许工作流自动启用 Pages，请在仓库 **Settings → Pages → Build and deployment → Source** 选择 **GitHub Actions**，然后重新运行 `Pages` 工作流即可。更新接口是纯静态 JSON，不需要任何服务器或额外域名。

## 注意

- 安装包本体始终托管在 GitHub Releases，网站和 API 只生成链接与校验值，不复制二进制文件。
- GitHub Proxy 是第三方公益服务，可能不可用或变更；官网中文页与 API 都保留官方直链作为回退。
- 不要提交 `_site/` 与 `_preview/`（已在 `.gitignore` 中忽略）。
