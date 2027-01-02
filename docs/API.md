**English** | [简体中文](zh-CN/API.md)

> Kept for launcher maintainers. The update endpoints remain available as static JSON, but this page is not linked from or rendered on the public website.

# Launcher Update API

The launcher update API is a set of **static JSON files** generated during every website build and served directly by GitHub Pages. There is no server process, database, access token or runtime dependency. Each build reads GitHub Releases and writes the files below.

This page documents the **server side contract only**. The desktop launcher implementation is intentionally out of scope here.

## Endpoints

Base URL for the project Pages site:

```text
https://itsdapples.github.io/Mourningstar-Launcher/
```

| Endpoint | Purpose |
| --- | --- |
| `GET /api/latest.json` | Friendly alias of the versioned latest-release document. |
| `GET /api/v1/latest.json` | **Versioned latest stable release.** Use this in launchers. |
| `GET /api/releases.json` | Recent stable releases, for changelog or history views (alias). |
| `GET /api/v1/releases.json` | Versioned recent-stable-releases feed. |
| `GET /api/v1/stable/latest.json` | Explicit stable endpoint; same response as `/api/v1/latest.json`. |
| `GET /api/v1/stable/releases.json` | Explicit stable release history. |
| `GET /api/v1/beta/latest.json` | Latest published GitHub pre-release with an eligible installer. |
| `GET /api/v1/beta/releases.json` | Published pre-release history, newest first. |

The GitHub Release **pre-release** flag selects `beta`; regular releases stay in `stable` even if their tags have a suffix. Drafts are excluded from both feeds. A beta release uses the same release object shown below with `channel: "beta"` and links to its GitHub Release for notes. If no eligible beta exists, its history returns `releases: []` and its latest endpoint returns HTTP 200 with `{ "schemaVersion": 1, "channel": "beta", "generatedAt": "…", "latest": null }`. Clients should treat this as no beta available, not as a stable fallback.

All endpoints are plain HTTPS `GET` requests returning UTF-8 JSON. No API key, custom header or authentication is needed. The site is public and static, so it is not affected by GitHub REST API rate limits at request time — point the launcher at the Pages JSON file, not at `api.github.com`.

## Latest-release response (`schemaVersion: 1`)

An abridged example (values will change with every release):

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

### Top-level fields

| Field | Type | Description |
| --- | --- | --- |
| `schemaVersion` | integer | Always `1` for this contract. |
| `version` | string | Latest stable version **without** a leading `v`, e.g. `1.0.2`. |
| `tag` | string | Git tag of the release, e.g. `v1.0.2`. |
| `name` | string | GitHub release title. |
| `channel` | string | `stable` for documents served by `/latest.json`. Drafts and pre-releases are excluded. |
| `platform` | string | `windows`. |
| `architecture` | string | `x64`. |
| `publishedAt` | string | ISO 8601 UTC release publish time. |
| `releaseUrl` | string | Canonical GitHub Release page. |
| `releaseNotes` | string | Raw Markdown release notes from GitHub. Render or strip Markdown as appropriate. |
| `releaseNotesUrl` | string | Web changelog page + `#v<version>` anchor. |
| `download` | object | The Windows x64 installer for this release. See below. |
| `assets` | array | All GitHub release assets, each normalized with direct and accelerated URLs. |
| `generatedAt` | string | UTC time this static JSON was built. It is the build time, not the release time. |

### `download` object

| Field | Type | Description |
| --- | --- | --- |
| `name` | string | Installer file name (`Mourningstar_v<version>_x64-setup.exe`). |
| `size` | integer | Exact size in bytes. |
| `sha256` | string | Lower-case hex SHA-256 of the installer asset. Verify after download. |
| `directUrl` | string | **Official GitHub Releases URL. This is the default link** (used by the English site). |
| `acceleratedUrl` | string | GitHub Proxy URL for users who choose acceleration (used by the Chinese site). |
| `checksum` | object or `null` | The release's `SHA256SUMS.txt` with `name`, `directUrl`, `acceleratedUrl`. |

`acceleratedUrl` is always the proxy base URL followed by `directUrl`, e.g. `https://gh-proxy.com/` + `https://github.com/...`. The proxy is a third-party public service and is not operated by this project. Treat an accelerated download as a convenience route: fall back to `directUrl` if it fails, and always verify `sha256` before executing the file. The installed bytes are expected to be identical on both routes.

### `assets` entries

Each entry contains `name`, `kind`, `size`, `sha256` (may be `null` for an asset without a digest), `directUrl` and `acceleratedUrl`. `kind` is one of `installer`, `checksums`, `license`, `readme-zh`, `readme-en`, `third-party-licenses` or `other`.

## Releases feed (`/api/v1/releases.json`)

```json
{
  "schemaVersion": 1,
  "generatedAt": "2027-01-01T12:00:00Z",
  "releases": [
    { "schemaVersion": 1, "version": "1.0.2", "tag": "v1.0.2", "download": { } }
  ]
}
```

`releases` is ordered newest first and contains only non-draft, non-prerelease releases with an installer asset. Each item has the same shape as the latest-release document above.

## Suggested check flow (launcher side)

1. `GET` the versioned endpoint `.../api/v1/latest.json`.
2. Treat a network error, non-2xx status or invalid JSON as a **failed check**; keep the current version and allow a retry later. Never downgrade because of a transient failure.
3. Validate `schemaVersion == 1`, then compare `version` with the local version using numeric semantic-version rules (split on `.`, compare major → minor → patch). Ignore a leading `v`; `version` is already normalized.
4. If remote `version` is greater than local, present `name`, `releaseNotes` and `publishedAt`. Choose `download.acceleratedUrl` for a “China acceleration” option or `download.directUrl` as the default; let the user fall back to the other route.
5. Download the installer, verify its SHA-256 equals `download.sha256`, then launch the installer/update flow.
6. A missing `download.sha256` or `download` object should be treated as an invalid response for this contract.

Pseudo-code for the comparison:

```text
remote = parse_semver(response.version)          # "1.0.2" -> (1, 0, 2)
local  = parse_semver(current_version)
if remote > local:
    update_available = true
else:
    update_available = false
```

## Caching and freshness

- GitHub Pages serves these files as static assets and may attach its own HTTP cache headers. Launchers should choose a sensible local check interval (for example 6–12 hours, plus a manual “check now” action) and tolerate cached responses.
- `generatedAt` changes on every site build; `publishedAt` is the release timestamp. Do not compare `generatedAt` with `publishedAt` to decide whether an update exists.
- The site is rebuilt by GitHub Actions when the website, docs or release workflow changes, on published/edited releases, on a periodic schedule, and after the Release workflow publishes a new tag. A newly published release can take a few minutes to appear in the JSON while Pages deploys.
- `/api/latest.json` and `/api/v1/latest.json` are identical today. New launchers should pin the `/api/v1/` path; backward-compatible fields may be added within `schemaVersion: 1`, while a breaking change will use a new versioned path.

## Notes for implementers

- No authentication or custom headers are required. Native desktop HTTP clients are not subject to browser CORS rules; browser/WebView callers should verify the origin allows cross-origin reads in the target runtime.
- The API is read-only. It cannot start a download, mutate releases or report client state.
- All URLs are HTTPS. Only trust the release feed served from this project's GitHub Pages site (or its GitHub source repository).
