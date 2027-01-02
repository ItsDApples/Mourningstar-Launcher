# -*- coding: utf-8 -*-
"""Cloud screenshot preview for the new Tauri web UI (mock bridge; preview-only)."""
import argparse, sys, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse

import json

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
WEB = ROOT / "web"
ANCHOR = '<script src="app.js"></script>'


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args): pass
    def _send(self, data: bytes, ctype: str):
        self.send_response(200)
        self.send_header("Content-Type", ctype); self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(data))); self.end_headers(); self.wfile.write(data)
    def do_GET(self):
        path = urlparse(self.path).path
        if path == "/favicon.ico":
            self.send_response(204); self.end_headers(); return
        if path in ("/", "/index.html"):
            html = (WEB / "index.html").read_text(encoding="utf-8")
            html = html.replace(ANCHOR, '<script src="__mock.js"></script>\n  ' + ANCHOR)
            self._send(html.encode("utf-8"), "text/html; charset=utf-8"); return
        if path == "/__mock.js":
            self._send((HERE / "mock.js").read_bytes(), "application/javascript; charset=utf-8"); return
        rel = path.lstrip("/")
        target = (WEB / rel).resolve()
        try: target.relative_to(WEB.resolve())
        except ValueError: self.send_error(403); return
        if not target.is_file(): self.send_error(404); return
        ctype = {".js": "application/javascript; charset=utf-8", ".css": "text/css; charset=utf-8", ".html": "text/html; charset=utf-8"}.get(target.suffix.lower(), "application/octet-stream")
        self._send(target.read_bytes(), ctype)


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--out", default="ui-preview-shots"); args = ap.parse_args()
    out = Path(args.out).resolve(); out.mkdir(parents=True, exist_ok=True)
    server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    base = f"http://127.0.0.1:{server.server_address[1]}/"
    from playwright.sync_api import sync_playwright
    results, errors = [], []
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", headless=True, args=["--force-device-scale-factor=1"])
        ctx = browser.new_context(viewport={"width": 1180, "height": 790}, device_scale_factor=1, locale="zh-CN")
        page = ctx.new_page()
        page.on("pageerror", lambda e: errors.append("pageerror: " + str(e)))
        page.on("console", lambda m: errors.append("console: " + m.text) if m.type == "error" else None)
        page.goto(base, wait_until="load"); page.wait_for_timeout(1200)
        # main view with a selected mod
        page.locator('.mod-row[data-name="Enhanced Weapon Info"]').first.click(); page.wait_for_timeout(450)
        page.screenshot(path=str(out / "01-mods-1180x790.png"))
        results.append({"shot": "01-mods-1180x790.png", "state": page.evaluate("""() => ({
            countOn: document.getElementById('countOn').textContent,
            countOff: document.getElementById('countOff').textContent,
            selected: !!document.querySelector('.mod-row.selected'),
            detailTitle: (document.querySelector('.detail-head h3') || {}).textContent || '',
            noteLabel: (document.querySelector('label[for="noteInput"]') || {}).textContent || '',
            toolbarHasDevButtons: !!document.querySelector('.toolbar #btnDepsCheck, .toolbar #btnRebuild'),
            updateBanner: !document.getElementById('modUpdateBanner').classList.contains('hidden'),
            updateChips: document.querySelectorAll('.mod-row .mod-update-chip').length,
            hasCheckUpdatesButton: !!document.querySelector('.toolbar #btnCheckModUpdates'),
            brandMark: !!document.querySelector('.brand .brand-mark'),
            iconColorControls: !!document.getElementById('iconColorPicker'),
            libraryNav: !!document.querySelector('.nav-btn[data-view="library"]'),
            libraryView: !!document.getElementById('view-library'),
            stats: document.getElementById('stats').textContent,
            calls: window.__PREVIEW_CALLS__.slice()
        })""")})
        # Installed-Mod update dialog: default all checked, version details visible
        page.locator('#btnOpenModUpdates').click(); page.wait_for_timeout(450)
        page.screenshot(path=str(out / "15-mod-updates-1180x790.png"))
        results.append({"shot": "15-mod-updates-1180x790.png", "state": page.evaluate("() => ({ dialog: !!document.querySelector('.update-modal'), items: document.querySelectorAll('.update-item').length, checked: document.querySelectorAll('.update-cb:checked').length, detail: document.querySelectorAll('.update-summary').length, confirmText: document.getElementById('updConfirm').textContent, selectedText: document.getElementById('updateSelectedCount').textContent })")})
        page.locator('#updCancel').click(); page.wait_for_timeout(200)
        for view, name in [("profiles", "02-profiles-1180x790.png"), ("backups", "03-backups-1180x790.png"), ("logs", "04-logs-1180x790.png"), ("settings", "05-settings-1180x790.png")]:
            page.locator(f'.nav-btn[data-view="{view}"]').click(); page.wait_for_timeout(550)
            if view == "logs":
                page.locator('#logFilters button[data-level="error"]').click(); page.wait_for_timeout(200)
            page.screenshot(path=str(out / name))
            results.append({"shot": name, "state": page.evaluate("() => ({ active: (document.querySelector('.view.active') || {}).id, title: document.getElementById('viewTitle').textContent })")})
            if view == "logs":
                page.locator('#btnExportDiag').click(); page.wait_for_timeout(220)
                page.screenshot(path=str(out / "20-task-fab-1180x790.png"))
                results.append({"shot": "20-task-fab-1180x790.png", "state": page.evaluate("() => ({ fab: !!document.getElementById('taskFab'), active: document.getElementById('taskFab').classList.contains('has-active'), badge: document.getElementById('taskFabBadge').textContent, oldProgressGone: !document.getElementById('globalProgress') })")})
                page.locator('#taskFab').click(); page.wait_for_timeout(150)
                page.screenshot(path=str(out / "20-task-center-1180x790.png"))
                results.append({"shot": "20-task-center-1180x790.png", "state": page.evaluate("() => ({ active: (document.querySelector('.view.active') || {}).id, title: document.getElementById('viewTitle').textContent, tiles: document.querySelectorAll('.task-tile').length, running: document.querySelectorAll('.task-tile.task-running').length, percent: parseInt((document.querySelector('.task-tile.task-running .task-percent') || {}).textContent || '0', 10), hasCancel: !!document.querySelector('.task-tile.task-running [data-task-action=\"cancel\"]'), hasBar: !!document.querySelector('.task-tile.task-running .task-bar i'), summary: document.getElementById('taskSummary').textContent })")})
                page.wait_for_timeout(2300)
                results.append({"shot": "20-task-done-1180x790.png", "state": page.evaluate("() => ({ tiles: document.querySelectorAll('.task-tile').length, success: document.querySelectorAll('.task-tile.task-success').length, percent: (document.querySelector('.task-tile.task-success .task-percent') || {}).textContent || '', hasDismiss: !!document.querySelector('.task-tile.task-success [data-task-action=\"dismiss\"]'), noCancel: !document.querySelector('.task-tile.task-running [data-task-action=\"cancel\"]') })")})
        # Nexus discovery page + file detail modal
        page.locator('.nav-btn[data-view="nexus"]').click(); page.wait_for_timeout(900)
        page.screenshot(path=str(out / "06-nexus-1180x790.png"))
        results.append({"shot": "06-nexus-1180x790.png", "state": page.evaluate("() => ({ active: (document.querySelector('.view.active') || {}).id, cards: document.querySelectorAll('.nexus-card').length, info: document.getElementById('nexusResultInfo').textContent })")})
        # Auto-update settings is now a modal, not an inline panel
        page.locator('#btnNexusAutoToggle').click(); page.wait_for_timeout(450)
        page.screenshot(path=str(out / "16-auto-update-settings-1180x790.png"))
        results.append({"shot": "16-auto-update-settings-1180x790.png", "state": page.evaluate("() => ({ dialog: !!document.querySelector('.auto-modal'), switches: document.querySelectorAll('.auto-modal .switch').length, autoCheck: document.getElementById('dlgAutoCheck').checked, autoInstall: document.getElementById('dlgAutoInstall').checked, inlinePanelGone: !document.getElementById('nexusAutoPanel') })")})
        page.locator('#autoCancel').click(); page.wait_for_timeout(200)
        page.locator('.nexus-card [data-nx-detail]').first.click(); page.wait_for_timeout(500)
        page.screenshot(path=str(out / "07-nexus-detail-1180x790.png"))
        results.append({"shot": "07-nexus-detail-1180x790.png", "state": page.evaluate("() => ({ modal: !document.getElementById('modalRoot').classList.contains('hidden'), files: document.querySelectorAll('.nexus-file').length })")})
        page.locator('#nmClose').click(); page.wait_for_timeout(250)
        # Switch one of the six original accent themes and verify it applies + persists in the page
        page.locator('.nav-btn[data-view="settings"]').click(); page.wait_for_timeout(450)
        page.locator('#settingsTabs [data-settings-tab="appearance"]').click(); page.wait_for_timeout(300)
        page.locator('.theme-swatch[data-theme="rage"]').click(); page.wait_for_timeout(650)
        page.screenshot(path=str(out / "08-settings-rage-theme-1180x790.png"))
        results.append({"shot": "08-settings-rage-theme-1180x790.png", "state": page.evaluate("() => ({ theme: document.documentElement.dataset.theme, active: document.querySelectorAll('.theme-swatch.active').length, stored: localStorage.getItem('dmm_ui_theme_v2') })")})
        # Custom icon color (CSS mask recolors brand mark immediately)
        page.locator('#iconColorPicker').evaluate("(el) => { el.value = '#ff2d55'; el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); }")
        page.wait_for_timeout(350)
        page.screenshot(path=str(out / "17-icon-color-custom-1180x790.png"))
        results.append({"shot": "17-icon-color-custom-1180x790.png", "state": page.evaluate("() => ({ iconColor: getComputedStyle(document.querySelector('.brand-mark')).backgroundColor, stored: localStorage.getItem('dmm_brand_icon_color_v1'), followPressed: document.getElementById('btnIconColorTheme').getAttribute('aria-pressed') })")})
        page.locator('#btnIconColorTheme').click(); page.wait_for_timeout(200)
        # Cleanup page has its own top tab, with backup/cache info and controls
        page.locator('#settingsTabs [data-settings-tab="cleanup"]').click(); page.wait_for_timeout(500)
        page.screenshot(path=str(out / "18-settings-cleanup-1180x790.png"))
        results.append({"shot": "18-settings-cleanup-1180x790.png", "state": page.evaluate("() => ({ activeTab: (document.querySelector('.settings-tab.active') || {}).dataset.settingsTab, activePage: (document.querySelector('.settings-page.active') || {}).dataset.settingsPage, stats: document.getElementById('cleanupStats').textContent, hasSave: !!document.getElementById('btnSaveCleanup'), hasCleanupBackups: !!document.getElementById('btnCleanupBackups'), hasCleanupCache: !!document.getElementById('btnCleanupCache'), hasShaderCache: !!document.querySelector('.settings-page.active #shaderState') })")})
        page.locator('#settingsTabs [data-settings-tab="about"]').click(); page.wait_for_timeout(350)
        page.screenshot(path=str(out / "19-settings-about-1180x790.png"))
        results.append({"shot": "19-settings-about-1180x790.png", "state": page.evaluate("() => ({ activeTab: (document.querySelector('.settings-tab.active') || {}).dataset.settingsTab, activePage: (document.querySelector('.settings-page.active') || {}).dataset.settingsPage, heading: (document.querySelector('.settings-page.active h3') || {}).textContent, repoButton: !!document.getElementById('btnOpenRepo'), upstreamButton: !!document.getElementById('btnOpenUpstream'), bilibiliButton: (document.getElementById('btnOpenBilibili') || {}).textContent, qqButton: (document.getElementById('btnOpenQqGroup') || {}).textContent, aboutText: document.querySelector('.settings-page.active').textContent, updateStatus: document.getElementById('launcherUpdateStatus').textContent, updateButton: !!document.getElementById('btnCheckLauncherUpdate') })")})
        page.locator('.nav-btn[data-view="mods"]').click(); page.wait_for_timeout(600)
        page.screenshot(path=str(out / "09-mods-rage-theme-1180x790.png"))
        results.append({"shot": "09-mods-rage-theme-1180x790.png", "state": page.evaluate("() => ({ theme: document.documentElement.dataset.theme, active: (document.querySelector('.view.active') || {}).id })")})
        # Mod row right-click custom menu (library action temporarily disabled; 2 actions remain)
        page.locator('.nav-btn[data-view="mods"]').click(); page.wait_for_timeout(450)
        page.locator('.mod-row[data-name="AutoLoot"]').first.click(button="right"); page.wait_for_timeout(350)
        page.screenshot(path=str(out / "11-context-menu-1180x790.png"))
        results.append({"shot": "11-context-menu-1180x790.png", "state": page.evaluate("() => ({ visible: !document.getElementById('modContextMenu').classList.contains('hidden'), count: document.querySelectorAll('#modContextMenu button').length, labels: Array.from(document.querySelectorAll('#modContextMenu button span')).map(x => x.textContent) })")})
        page.keyboard.press("Escape"); page.wait_for_timeout(150)
        # API Key not configured: key form visible, search page remains usable, old WebView login controls are gone
        page.evaluate("window.__PREVIEW_SET_LOGGED_IN__(false)")
        page.locator('.nav-btn[data-view="nexus"]').click(); page.wait_for_timeout(650)
        page.screenshot(path=str(out / "12-nexus-login-1180x790.png"))
        results.append({"shot": "12-nexus-login-1180x790.png", "state": page.evaluate("() => ({ loginVisible: !document.getElementById('nexusLoginBox').classList.contains('hidden'), mainHidden: document.getElementById('nexusMain').classList.contains('hidden'), saveButton: document.getElementById('btnNexusSaveKey').textContent, getKeyButton: document.getElementById('btnNexusGetKey').textContent, hasApiKeyInput: !!document.getElementById('nexusApiKeyInput'), oldLoginButtonGone: !document.getElementById('btnNexusLoginStart'), oldCookieButtonGone: !document.getElementById('btnNexusReadCookie') })")})
        # Independent import choices: load-order and mods-folder each have replace / merge / keep
        page.locator('.nav-btn[data-view="mods"]').click(); page.wait_for_timeout(400)
        page.set_input_files("#importFile", {"name": "pack.zip", "mimeType": "application/zip", "buffer": b"PK\x03\x04"})
        page.wait_for_timeout(450)
        page.screenshot(path=str(out / "13-import-custom-1180x790.png"))
        results.append({"shot": "13-import-custom-1180x790.png", "state": page.evaluate("() => ({ dialog: !!document.querySelector('.import-modal'), groups: document.querySelectorAll('.import-group').length, options: document.querySelectorAll('.import-opt').length, active: Array.from(document.querySelectorAll('.import-opt.active')).map(b => b.dataset.group + ':' + b.dataset.value) })")})
        page.keyboard.press("Escape"); page.wait_for_timeout(200)
        # Treasure box: vertical internal navigation with docs links and handy tools
        page.locator('.nav-btn[data-view="treasure"]').click(); page.wait_for_timeout(550)
        page.screenshot(path=str(out / "21-treasure-docs-1180x790.png"))
        results.append({"shot": "21-treasure-docs-1180x790.png", "state": page.evaluate("() => ({ active: (document.querySelector('.view.active') || {}).id, activePage: (document.querySelector('.treasure-page.active') || {}).dataset.treasurePagePanel, docs: document.querySelectorAll('.doc-link-card').length, linkText: (document.querySelector('.doc-link-card .btn') || {}).textContent, hasBilibili: (document.querySelector('.doc-link-card') || {}).textContent.includes('Bilibili') })")})
        page.locator('.treasure-nav-btn[data-treasure-page="tools"]').click(); page.wait_for_timeout(350)
        page.screenshot(path=str(out / "22-treasure-tools-1180x790.png"))
        results.append({"shot": "22-treasure-tools-1180x790.png", "state": page.evaluate("() => ({ active: (document.querySelector('.view.active') || {}).id, activePage: (document.querySelector('.treasure-page.active') || {}).dataset.treasurePagePanel, buttonText: (document.getElementById('btnLaunchOfficialLauncher') || {}).textContent, enabled: !document.getElementById('btnLaunchOfficialLauncher').disabled, hasDescription: (document.querySelector('.tool-card') || {}).textContent.includes('launcher\\\\Launcher.exe'), tools: document.querySelectorAll('.tool-card').length, frameButton: (document.getElementById('btnApplyFrameGen') || {}).textContent, optButton: (document.getElementById('btnApplyOptimization') || {}).textContent, frameStatus: (document.getElementById('frameGenStatus') || {}).textContent })")})
        page.locator('#btnLaunchOfficialLauncher').click(); page.wait_for_timeout(250)
        # Developer mode reveals dependency check, rebuild-order and test/simulate tiles in Settings
        page.keyboard.press("Escape"); page.wait_for_timeout(200)
        page.locator('.nav-btn[data-view="settings"]').click(); page.wait_for_timeout(450)
        page.locator('#settingsTabs [data-settings-tab="general"]').click(); page.wait_for_timeout(250)
        page.locator('.developer-toggle-panel .switch').click(); page.wait_for_timeout(500)
        page.locator('#settingsTabs [data-settings-tab="developer"]').click(); page.wait_for_timeout(350)
        page.screenshot(path=str(out / "14-developer-mode-1180x790.png"))
        results.append({"shot": "14-developer-mode-1180x790.png", "state": page.evaluate("() => ({ enabled: document.getElementById('devModeToggle').checked, optionsVisible: !document.getElementById('developerOptions').classList.contains('hidden'), activeTab: (document.querySelector('.settings-tab.active') || {}).dataset.settingsTab, activePage: (document.querySelector('.settings-page.active') || {}).dataset.settingsPage, tabs: Array.from(document.querySelectorAll('.settings-tab:not(.hidden)')).map(b => b.textContent), tiles: document.querySelectorAll('#developerOptions .dev-panel').length, hasDeps: !!document.querySelector('#developerOptions #btnDepsCheck'), hasRebuild: !!document.querySelector('#developerOptions #btnRebuild'), hasSim: !!document.querySelector('#developerOptions #btnSimOn') })")})
        browser.close()
    (out / "preview-report.json").write_text(json.dumps({"results": results, "errors": errors}, ensure_ascii=False, indent=2), encoding="utf-8")
    server.shutdown()
    print("errors:", errors)
    bad = []
    for r in results:
        shot = r["shot"]
        st = r.get("state", {})
        if st.get("countOn") not in (None, "8"):
            bad.append(r); continue
        if shot.startswith("01-") and (st.get("detailTitle") != "增强武器信息" or st.get("noteLabel") != "备注" or st.get("toolbarHasDevButtons") or not st.get("updateBanner") or st.get("updateChips") != 2 or not st.get("hasCheckUpdatesButton") or not st.get("brandMark") or not st.get("iconColorControls") or st.get("libraryNav") or st.get("libraryView") or (st.get("calls") or []).count("nexus_check_installed_start") != 1): bad.append(r)
        elif shot.startswith("15-") and (not st.get("dialog") or st.get("items") != 2 or st.get("checked") != 2 or st.get("detail") != 2 or "更新所选（2）" not in (st.get("confirmText") or "") or "已选择 2 / 2" not in (st.get("selectedText") or "")): bad.append(r)
        elif shot.startswith("06-") and st.get("cards") != 6: bad.append(r)
        elif shot.startswith("16-") and (not st.get("dialog") or st.get("switches") != 2 or not st.get("autoCheck") or st.get("autoInstall") or not st.get("inlinePanelGone")): bad.append(r)
        elif shot.startswith("07-") and (not st.get("modal") or st.get("files") != 3): bad.append(r)
        elif shot.startswith("08-") and (st.get("theme") != "rage" or st.get("active") != 1 or st.get("stored") != "rage"): bad.append(r)
        elif shot.startswith("17-") and (st.get("iconColor") != "rgb(255, 45, 85)" or st.get("stored") != "#ff2d55" or st.get("followPressed") != "false"): bad.append(r)
        elif shot.startswith("09-") and (st.get("theme") != "rage" or st.get("active") != "view-mods"): bad.append(r)
        elif shot.startswith("11-") and (not st.get("visible") or st.get("count") != 2 or st.get("labels") != ["启用此模组", "打开 Mod 目录"]): bad.append(r)
        elif shot.startswith("12-") and (not st.get("loginVisible") or st.get("mainHidden") or st.get("saveButton") != "保存并验证" or st.get("getKeyButton") != "获取 API Key" or not st.get("hasApiKeyInput") or not st.get("oldLoginButtonGone") or not st.get("oldCookieButtonGone")): bad.append(r)
        elif shot.startswith("13-") and (not st.get("dialog") or st.get("groups") != 2 or st.get("options") != 6 or st.get("active") != ["list:merge", "folder:merge"]): bad.append(r)
        elif shot.startswith("18-") and (st.get("activeTab") != "cleanup" or st.get("activePage") != "cleanup" or not st.get("hasSave") or not st.get("hasCleanupBackups") or not st.get("hasCleanupCache") or not st.get("hasShaderCache") or "备份" not in (st.get("stats") or "")): bad.append(r)
        elif shot.startswith("19-") and (st.get("activeTab") != "about" or st.get("activePage") != "about" or st.get("heading") != "关于" or not st.get("repoButton") or not st.get("upstreamButton") or "B 站视频" not in (st.get("bilibiliButton") or "") or "QQ 群" not in (st.get("qqButton") or "") or "CiJhuiDi/DarktideModManager" not in (st.get("aboutText") or "") or "ItsDApples" not in (st.get("aboutText") or "") or "CiJhuiDi7788" not in (st.get("aboutText") or "") or "已是最新版本" not in (st.get("updateStatus") or "") or not st.get("updateButton")): bad.append(r)
        elif shot.startswith("20-task-fab") and (not st.get("fab") or not st.get("active") or st.get("badge") != "1" or not st.get("oldProgressGone")): bad.append(r)
        elif shot.startswith("20-task-center") and (st.get("active") != "view-tasks" or st.get("title") != "任务中心" or not st.get("tiles") or not st.get("running") or not (st.get("percent") or 0) > 0 or not st.get("hasCancel") or not st.get("hasBar") or "进行中" not in (st.get("summary") or "")): bad.append(r)
        elif shot.startswith("20-task-done") and (not st.get("tiles") or not st.get("success") or st.get("percent") != "100%" or not st.get("hasDismiss") or not st.get("noCancel")): bad.append(r)
        elif shot.startswith("21-") and (st.get("active") != "view-treasure" or st.get("activePage") != "docs" or st.get("docs") != 1 or "前往原文" not in (st.get("linkText") or "") or not st.get("hasBilibili")): bad.append(r)
        elif shot.startswith("22-") and (st.get("active") != "view-treasure" or st.get("activePage") != "tools" or st.get("buttonText") != "用原版启动器启动" or not st.get("enabled") or not st.get("hasDescription") or st.get("tools") != 3 or st.get("frameButton") != "安装帧生成解锁" or st.get("optButton") != "应用性能优化" or "尚未安装" not in (st.get("frameStatus") or "")): bad.append(r)
        elif shot.startswith("14-") and (not st.get("enabled") or not st.get("optionsVisible") or st.get("activeTab") != "developer" or st.get("activePage") != "developer" or st.get("tabs") != ["通用", "外观主题", "备份与缓存", "关于", "开发者"] or st.get("tiles") != 3 or not st.get("hasDeps") or not st.get("hasRebuild") or not st.get("hasSim")): bad.append(r)
    if bad or errors:
        print("BAD", json.dumps(bad, ensure_ascii=False)); return 1
    print("OK", len(results), "screenshots")
    return 0


if __name__ == "__main__":
    sys.exit(main())
