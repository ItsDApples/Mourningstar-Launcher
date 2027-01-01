**English** | [简体中文](zh-CN/NEXUS.md)

# Nexus Mods Search, Downloads & Updates

## Data Sources & References

- Search/details use public GraphQL: `POST https://api-router.nexusmods.com/graphql` (search, sorting, pagination, `modFiles`; game domain fixed to `warhammer40kdarktide`).
- Downloads use the official Nexus REST API: `GET https://api.nexusmods.com/v1/games/{game}/mods/{modId}/files/{fileId}/download_link.json`, with the user's own `apikey` header.
- Free-account `nxm://` handoff references [ww0031/wanmod](https://github.com/ww0031/wanmod): when official REST returns 403 for a free account, open the default browser on the Mod file page so the user can click **Mod Manager Download**; Nexus hands a short-lived `nxm://` authorization (`key` / `expires`) back to this app, which then retries the same official REST endpoint with those parameters.

## Flow

1. **Configure API Key**: On the Nexus page, enter a personal API Key → `nexus_set_key` stores it encrypted with Windows DPAPI in `<data>/nexus_api_key.dat` (`NEXUS_API_KEY` env var is also supported) → `nexus_validate_key` calls `/v1/users/validate.json` for account name and Premium status. The API Key is only sent to `api.nexusmods.com`.
2. **Search / details**: Public GraphQL, no API Key required. Cards show cover, author, version, category, summary, downloads/endorsements/file size and installed state. Details show full description and `modFiles`; "Download main file" selects the newest `MAIN` file and skips `ARCHIVED` / `OLD` / `DELETED`.
3. **Prepare download**: `nexus_prepare_download` resolves the target file and creates a one-time token (`modId`, `fileId`, `modName`, `version`, `fileName`).
4. **Request official download**: `nexus_download_official(token, nxmUrl?)`:
   - **Premium account**: API Key returns an official CDN link directly → download to `<data>/downloads/<mod>-<fileId>.<ext>` → reuse the C# importer to extract and install to game `mods/` (backup old version first).
   - **Free account**: REST without a key returns 403 → `premiumRequired` response with `...?tab=files&file_id=...&nmm=1`; after a dialog, the frontend opens that Mod page in the default browser. The user clicks **Mod Manager Download** and allows the `nxm://` handler when prompted.
5. **`nxm://` protocol handler**: Rust registers the current executable under `HKCU\Software\Classes\nxm` at startup. A `tauri-plugin-single-instance` plugin forwards the second process's `nxm://` argument to the running instance's `NxmQueue`. The frontend polls `nexus_take_nxm_links`, matches `modId/fileId`, then calls `nexus_download_official(token, nxmUrl)`.
6. **Retry with authorization**: Backend parses `nxm://game/mods/{modId}/files/{fileId}?key=...&expires=...`, appends `key` / `expires` to the official REST `download_link.json` URL and sends `apikey` again; on success it downloads and installs. Expired authorization asks the user to click Mod Manager Download again.
7. **Legacy WebView Cookie flow**: old `nexus_login` / `nexus_read_cookie` / `nexus_prepare_browser_download` / `nexus_browser_download_url` implementations remain in Rust/C# but are no longer called by the frontend and are not the main download path.

## Update Checks

- The Mods page **Check Updates** starts `nexus_check_installed_start`; the Host runs `Task.Run` and returns a `jobId` immediately. The frontend polls `nexus_check_installed_status`, keeping Library/Logs/Settings responsive.
- Checks cover all installed Mods: tracked ones use their known ModId; untracked ones search Nexus by normalized directory/display name, then compare version segments between local and upstream versions.
- Automatic checks run once per launcher start (`autoCheckOnStart`, default on); default concurrency 8 (`DMM_NEXUS_CHECK_CONCURRENCY`, 1–16) with a shared pooled HttpClient. Unmatched or version-less Mods are not listed as updates.
- Available updates show a small box on the Mods page and an inline update badge; clicking opens a dialog with current → latest version, author, updated time and summary, all selected by default. Each selected Mod downloads with `targetName` overwrite and backup. Auto-update settings is a modal dialog.

## Security & Boundaries

- API Keys are stored with Windows DPAPI for the current user; password input never reflects the value; keys go only to the official Nexus API.
- Only HTTPS links under `nexusmods.com` / `nexus-cdn.com` are accepted; download filenames are sanitized, imports retain Zip Slip protection, replacements/load-order writes back up first.
- Game-running installs/updates are rejected by the write lock. The app never endorses, uploads or modifies Nexus account data, and does not bypass Premium or site access controls; free accounts receive time-limited NXM authorization from the Nexus page.
- `nxm://` registration writes only the per-user registry key `HKCU\Software\Classes\nxm`.
- Networking: backend HttpClient bypasses dead system proxies and detects Windows hosts entries pointing Nexus domains to a loopback relay (such as S302's `#S302` entries), explicitly connecting to that relay while preserving the original Host/SNI. Use `DMM_NEXUS_PROXY=http://127.0.0.1:port` or `DMM_NEXUS_USE_SYSTEM_PROXY=1` to choose a proxy explicitly.
