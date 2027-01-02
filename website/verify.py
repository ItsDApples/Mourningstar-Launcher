#!/usr/bin/env python3
"""Verify the generated static site before GitHub Pages uploads it."""
from __future__ import annotations

import json
import re
import sys
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urlsplit

WEBSITE_DIR = Path(__file__).resolve().parent
REPO_ROOT = WEBSITE_DIR.parent
DOC_SLUGS = ["features", "nexus", "architecture", "building", "legal", "licenses"]
REQUIRED_PAGES = [
    "index.html",
    "zh/index.html",
    "docs/index.html",
    "zh/docs/index.html",
    "releases/index.html",
    "zh/releases/index.html",
    "404.html",
] + [f"docs/{slug}/index.html" for slug in DOC_SLUGS] + [f"zh/docs/{slug}/index.html" for slug in DOC_SLUGS]
REQUIRED_ASSETS = [
    "assets/site.css",
    "assets/site.js",
    "assets/emblem.png",
    "assets/emblem-blue.png",
    "assets/icon.png",
    "assets/LICENSE.txt",
    "assets/screenshots/mods.webp",
    "assets/screenshots/profiles.webp",
    "assets/screenshots/nexus.webp",
    "assets/screenshots/treasure.webp",
    "api/latest.json",
    "api/v1/latest.json",
    "api/releases.json",
    "api/v1/releases.json",
    "api/v1/stable/latest.json",
    "api/v1/stable/releases.json",
    "api/v1/beta/latest.json",
    "api/v1/beta/releases.json",
    "sitemap.xml",
    "robots.txt",
    ".nojekyll",
]


class PageParser(HTMLParser):
    def __init__(self) -> None:
        super().__init__(convert_charrefs=True)
        self.html_attrs: dict[str, str | None] = {}
        self.links: list[tuple[str, str, str]] = []
        self.has_title = False
        self.has_viewport = False
        self.has_main = False
        self.has_header = False
        self.has_footer = False
        self.has_menu_button = False
        self.primary_download: str | None = None

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        values = {key: value for key, value in attrs}
        if tag == "html":
            self.html_attrs = values
        elif tag == "title":
            self.has_title = True
        elif tag == "meta" and values.get("name") == "viewport":
            self.has_viewport = True
        elif tag == "main":
            self.has_main = True
        elif tag == "header":
            self.has_header = True
        elif tag == "footer":
            self.has_footer = True
        elif tag == "button" and "nav-toggle" in (values.get("class") or ""):
            self.has_menu_button = True
        if tag == "a" and "download-card-primary" in (values.get("class") or ""):
            self.primary_download = values.get("href")
        for attr in ("href", "src"):
            value = values.get(attr)
            if value:
                self.links.append((tag, attr, value))


def main() -> int:
    site = Path(sys.argv[1]) if len(sys.argv) > 1 else REPO_ROOT / "_site"
    if not site.is_absolute():
        site = (Path.cwd() / site).resolve()
    errors: list[str] = []
    checks = 0

    def check(condition: bool, message: str) -> None:
        nonlocal checks
        checks += 1
        if not condition:
            errors.append(message)

    config = json.loads((WEBSITE_DIR / "config.json").read_text(encoding="utf-8"))
    proxy_prefix = config["githubProxy"] if config["githubProxy"].endswith("/") else config["githubProxy"] + "/"
    site_url = config["siteUrl"] if config["siteUrl"].endswith("/") else config["siteUrl"] + "/"

    for rel in REQUIRED_PAGES + REQUIRED_ASSETS:
        check((site / rel).is_file(), f"missing required file: {rel}")

    if errors:
        for message in errors:
            print(f"FAIL  {message}")
        return 1

    latest = json.loads((site / "api/latest.json").read_text(encoding="utf-8"))
    versioned = json.loads((site / "api/v1/latest.json").read_text(encoding="utf-8"))
    releases_feed = json.loads((site / "api/v1/releases.json").read_text(encoding="utf-8"))

    check(latest == versioned, "api/latest.json and api/v1/latest.json differ")
    for path in ("api/releases.json", "api/v1/stable/releases.json"):
        check(json.loads((site / path).read_text(encoding="utf-8")) == releases_feed, f"{path}: stable feed alias differs")
    check(json.loads((site / "api/v1/stable/latest.json").read_text(encoding="utf-8")) == latest, "stable latest alias differs")
    check(latest.get("schemaVersion") == 1, "latest schemaVersion is not 1")
    check(latest.get("channel") == "stable", "latest channel is not stable")
    check(latest.get("platform") == "windows" and latest.get("architecture") == "x64", "latest platform/arch mismatch")
    version = latest.get("version", "")
    tag = latest.get("tag", "")
    check(bool(re.fullmatch(r"\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?", version)), f"invalid normalized version: {version!r}")
    check(tag == f"v{version}", f"tag {tag!r} does not match version {version!r}")
    for field in ("name", "publishedAt", "releaseUrl", "releaseNotes", "releaseNotesUrl", "generatedAt"):
        check(bool(latest.get(field)), f"latest missing field: {field}")

    download = latest.get("download") or {}
    expected_name = f"Mourningstar_v{version}_x64-setup.exe"
    check(download.get("name") == expected_name, f"installer name mismatch: {download.get('name')!r}")
    check(isinstance(download.get("size"), int) and download["size"] > 0, "installer size is invalid")
    check(bool(re.fullmatch(r"[0-9a-f]{64}", str(download.get("sha256", "")))), "installer sha256 is not 64 lower-case hex")
    direct = download.get("directUrl", "")
    accelerated = download.get("acceleratedUrl", "")
    check(direct.startswith("https://github.com/"), f"direct installer URL is not GitHub: {direct!r}")
    check(direct.endswith("/" + expected_name), "direct installer URL does not end with installer name")
    check(accelerated == proxy_prefix + direct, "accelerated URL is not proxy prefix + direct URL")
    checksum = download.get("checksum") or {}
    check(checksum.get("name") == "SHA256SUMS.txt", "checksum asset missing or misnamed")
    check(checksum.get("directUrl", "").startswith("https://github.com/"), "checksum direct URL invalid")
    check(checksum.get("acceleratedUrl") == proxy_prefix + checksum.get("directUrl", ""), "checksum accelerated URL invalid")

    assets = latest.get("assets") or []
    installer_assets = [asset for asset in assets if asset.get("kind") == "installer"]
    check(len(installer_assets) == 1, "expected exactly one installer asset in release assets")
    check(all(asset.get("directUrl") and asset.get("acceleratedUrl") for asset in assets), "some asset is missing direct/accelerated URL")
    check(any(asset.get("name") == expected_name and asset.get("sha256") == download.get("sha256") for asset in installer_assets), "installer asset does not match download block")
    check(latest.get("releaseNotesUrl", "").startswith(site_url), "releaseNotesUrl not under siteUrl")

    check(releases_feed.get("schemaVersion") == 1, "releases feed schemaVersion is not 1")
    feed_releases = releases_feed.get("releases") or []
    check(bool(feed_releases), "releases feed is empty")
    dates = [item.get("publishedAt", "") for item in feed_releases]
    check(dates == sorted(dates, reverse=True), "releases feed is not sorted newest first")
    check(all(not item.get("tag", "").startswith("draft") for item in feed_releases), "unexpected draft in releases feed")
    check(bool(feed_releases) and feed_releases[0] == latest, "stable latest does not match first release")
    check(all(item.get("channel") == "stable" for item in feed_releases), "stable feed contains other channels")

    beta_feed = json.loads((site / "api/v1/beta/releases.json").read_text(encoding="utf-8"))
    beta_latest = json.loads((site / "api/v1/beta/latest.json").read_text(encoding="utf-8"))
    beta_items = beta_feed["releases"]
    check(beta_feed["schemaVersion"] == 1, "beta feed schemaVersion is not 1")
    beta_dates = [item["publishedAt"] for item in beta_items]
    check(beta_dates == sorted(beta_dates, reverse=True), "beta feed is not sorted newest first")
    check(not ({item["tag"] for item in beta_items} & {item["tag"] for item in feed_releases}), "release appears in both channels")
    if beta_items:
        check(beta_latest == beta_items[0], "beta latest does not match first beta release")
        for item in beta_items:
            asset = item["download"]
            check(item["schemaVersion"] == 1 and item["channel"] == "beta", "invalid beta release schema/channel")
            check(item["releaseNotesUrl"] == item["releaseUrl"], "beta notes must link to GitHub Release")
            check(asset["size"] > 0 and bool(re.fullmatch(r"[0-9a-f]{64}", asset["sha256"])), "invalid beta installer integrity metadata")
            check(asset["directUrl"].startswith("https://github.com/") and asset["acceleratedUrl"] == proxy_prefix + asset["directUrl"], "invalid beta installer links")
    else:
        check(beta_latest == {"schemaVersion": 1, "channel": "beta", "generatedAt": beta_feed["generatedAt"], "latest": None}, "empty beta channel must explicitly return latest: null")

    # Parse every HTML page, enforce shell requirements and check internal links.
    internal_links = 0
    external_links = 0
    for html_rel in REQUIRED_PAGES:
        path = site / html_rel
        parser = PageParser()
        parser.feed(path.read_text(encoding="utf-8"))
        check(parser.html_attrs.get("lang") in ("en", "zh-CN"), f"{html_rel}: missing/incorrect html lang")
        check(parser.has_title, f"{html_rel}: missing title")
        check(parser.has_viewport, f"{html_rel}: missing viewport meta")
        check(parser.has_main and parser.has_header and parser.has_footer, f"{html_rel}: missing main/header/footer shell")
        if html_rel != "404.html":
            check(parser.has_menu_button, f"{html_rel}: missing mobile menu toggle")
        for _, _, link in parser.links:
            value = link.strip()
            if not value or value.startswith(("#", "mailto:", "tel:", "data:", "javascript:")):
                continue
            parts = urlsplit(value)
            if parts.scheme or value.startswith("//"):
                external_links += 1
                continue
            if parts.path.startswith("/"):
                errors.append(f"{html_rel}: root-absolute link is not project-Pages safe: {value}")
                continue
            internal_links += 1
            target = (path.parent / unquote(parts.path)).resolve()
            if "api/" in parts.path.lower():
                errors.append(f"{html_rel}: update API link should stay hidden from public pages: {value}")
            if target.is_dir():
                target = target / "index.html"
            try:
                target.relative_to(site.resolve())
            except ValueError:
                errors.append(f"{html_rel}: internal link escapes site directory: {value}")
                continue
            if not target.exists():
                errors.append(f"{html_rel}: broken internal link: {value}")

        if html_rel in ("index.html", "zh/index.html"):
            expected = direct if html_rel == "index.html" else accelerated
            check(parser.primary_download == expected, f"{html_rel}: primary download link does not follow language default")
        if html_rel.startswith("docs/") or html_rel.startswith("zh/docs/"):
            if html_rel.endswith("/index.html") and html_rel not in ("docs/index.html", "zh/docs/index.html"):
                html_text = path.read_text(encoding="utf-8")
                check('class="doc-prose"' in html_text, f"{html_rel}: missing rendered documentation body")
                check("<h2" in html_text, f"{html_rel}: documentation body has no sections")

    root = (site / "index.html").read_text(encoding="utf-8")
    zh_home = (site / "zh/index.html").read_text(encoding="utf-8")
    check('<html lang="en">' in root, "English home is not the default root page")
    check("Download for Windows" in root, "English home missing primary download label")
    check("通过 GitHub 加速下载" in zh_home, "Chinese home missing accelerated download label")
    check("GitHub 官方直链" in zh_home, "Chinese home missing official fallback link")
    for home_name, home_text in (("index.html", root), ("zh/index.html", zh_home)):
        check('id="api"' not in home_text and "api-section" not in home_text, f"{home_name}: home page still exposes the update API section")
        check("latest.json" not in home_text and "更新 API" not in home_text and "Update API" not in home_text, f"{home_name}: home page still mentions the update API")
    check(not (site / "docs/api/index.html").exists() and not (site / "zh/docs/api/index.html").exists(), "hidden API documentation pages should not be generated")

    css = (site / "assets/site.css").read_text(encoding="utf-8")
    check("@media (max-width: 960px)" in css and "@media (prefers-reduced-motion: reduce)" in css, "responsive/reduced-motion CSS missing")
    check("gh-proxy" not in root.split("download-card-primary", 1)[-1].split("</a>", 1)[0], "English default primary card should not be the proxy link")

    sitemap = (site / "sitemap.xml").read_text(encoding="utf-8")
    locs = re.findall(r"<loc>([^<]+)</loc>", sitemap)
    check(len(locs) >= 6 + len(DOC_SLUGS) * 2, "sitemap has too few URLs")
    check(all(loc.startswith(site_url) for loc in locs), "sitemap contains a URL outside siteUrl")
    robots = (site / "robots.txt").read_text(encoding="utf-8")
    check(f"Sitemap: {site_url}sitemap.xml" in robots, "robots.txt does not point at the sitemap")

    for doc_slug in DOC_SLUGS:
        for lang_prefix in ("docs/", "zh/docs/"):
            page_text = (site / f"{lang_prefix}{doc_slug}/index.html").read_text(encoding="utf-8")
            check('rel="alternate" hreflang="en"' in page_text and 'rel="alternate" hreflang="zh-CN"' in page_text, f"{lang_prefix}{doc_slug}: missing language alternates")

    print(f"Checked {checks} assertions, {len(REQUIRED_PAGES)} pages, {internal_links} internal links, {external_links} external links.")
    print(f"Latest release: {tag} · {download.get('name')} · {download.get('size')} bytes")
    if errors:
        print(f"\n{len(errors)} problem(s) found:")
        for message in errors:
            print(f"FAIL  {message}")
        return 1
    print("Website verification passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
