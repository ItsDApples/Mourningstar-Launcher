#!/usr/bin/env python3
"""Build the Mourningstar Launcher website as a self-contained static site.

No server is required: GitHub Pages serves the generated HTML, CSS, JS and the
static update JSON API.  The release feed is read from the GitHub Releases API
at build time (or from a checked-in snapshot when building locally offline).
"""
from __future__ import annotations

import argparse
import html
import json
import os
import posixpath
import re
import shutil
import sys
import urllib.request
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import unquote

try:
    import markdown
except ImportError:  # pragma: no cover - helpful message for humans
    print("Missing dependency 'Markdown'. Run: pip install -r website/requirements.txt", file=sys.stderr)
    raise SystemExit(1)

WEBSITE_DIR = Path(__file__).resolve().parent
REPO_ROOT = WEBSITE_DIR.parent
SNAPSHOT = WEBSITE_DIR / "data" / "releases.snapshot.json"

INSTALLER_RE = re.compile(r"^Mourningstar_v(?P<version>[^_]+)_x64-setup\.exe$", re.I)
SEMVER_RE = re.compile(r"^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$")

ROUTES = {
    "en": {"home": "", "docs_index": "docs/", "releases": "releases/"},
    "zh": {"home": "zh/", "docs_index": "zh/docs/", "releases": "zh/releases/"},
}
OTHER_LANG = {"en": "zh", "zh": "en"}
HTML_LANG = {"en": "en", "zh": "zh-CN"}
OG_LOCALE = {"en": "en_US", "zh": "zh_CN"}
LANG_LABEL = {"en": "English", "zh": "简体中文"}

DOC_ORDER = ["features", "nexus", "architecture", "building", "api", "legal", "licenses"]
HOME_DOC_ORDER = ["features", "nexus", "architecture", "building", "legal", "licenses"]

DOCS = {
    "features": {
        "source": {"en": "docs/FEATURES.md", "zh": "docs/zh-CN/FEATURES.md"},
        "nav": {"en": "Features", "zh": "功能详解"},
        "desc": {
            "en": "A complete tour of mod management, profiles, backups, DMF, diagnostics and the Treasure Box.",
            "zh": "完整了解 Mod 管理、预设、备份、DMF、诊断与百宝箱。",
        },
    },
    "nexus": {
        "source": {"en": "docs/NEXUS.md", "zh": "docs/zh-CN/NEXUS.md"},
        "nav": {"en": "Nexus Mods", "zh": "Nexus 集成"},
        "desc": {
            "en": "API keys, official REST downloads, the nxm:// handoff and update checks explained.",
            "zh": "API Key、官方 REST 下载、nxm:// 授权交接与更新检查。",
        },
    },
    "architecture": {
        "source": {"en": "docs/ARCHITECTURE.md", "zh": "docs/zh-CN/ARCHITECTURE.md"},
        "nav": {"en": "Architecture", "zh": "架构说明"},
        "desc": {
            "en": "How Tauri, the C# sidecar and the plain-JS frontend fit together — plus the write-safety model.",
            "zh": "进程分工、C# 核心分层、写入安全与加载清单格式。",
        },
    },
    "building": {
        "source": {"en": "docs/BUILDING.md", "zh": "docs/zh-CN/BUILDING.md"},
        "nav": {"en": "Building", "zh": "构建与发布"},
        "desc": {
            "en": "Build and test locally, understand CI, and ship a new version with confidence.",
            "zh": "本地构建、测试、CI 流程与发布新版本的步骤。",
        },
    },
    "api": {
        "source": {"en": "docs/API.md", "zh": "docs/zh-CN/API.md"},
        "nav": {"en": "Update API", "zh": "更新 API"},
        "desc": {
            "en": "Static JSON update feed for launchers: fields, downloads, caching and version checks.",
            "zh": "供启动器检查更新的静态 JSON 接口：字段、下载、缓存与版本比较。",
        },
    },
    "legal": {
        "source": {"en": "docs/LEGAL.md", "zh": "docs/zh-CN/LEGAL.md"},
        "nav": {"en": "Legal", "zh": "法律与风险"},
        "desc": {
            "en": "Unofficial-project notice, usage risks, disclaimer and upstream attribution.",
            "zh": "非官方声明、使用风险、免责声明与上游归属。",
        },
    },
    "licenses": {
        "source": {"en": "THIRD_PARTY_LICENSES.md", "zh": "docs/zh-CN/THIRD_PARTY_LICENSES.md"},
        "nav": {"en": "Licenses", "zh": "第三方许可"},
        "desc": {
            "en": "Licenses for DMF, dtkit-patch, SortableJS, dt-mod-autopatch and other bundled components.",
            "zh": "DMF、dtkit-patch、SortableJS、dt-mod-autopatch 等内置组件的许可说明。",
        },
    },
}


# ---------------------------------------------------------------------------
# Configuration, release data and the static update API
# ---------------------------------------------------------------------------

def load_config() -> dict:
    with (WEBSITE_DIR / "config.json").open("r", encoding="utf-8") as handle:
        config = json.load(handle)
    if not config["siteUrl"].endswith("/"):
        config["siteUrl"] += "/"
    if not config["githubProxy"].endswith("/"):
        config["githubProxy"] += "/"
    return config


def fetch_json(url: str, token: str | None) -> object:
    headers = {
        "Accept": "application/vnd.github+json",
        "User-Agent": "MourningstarSiteBuilder/1.0",
        "X-GitHub-Api-Version": "2022-11-28",
    }
    if token:
        headers["Authorization"] = f"Bearer {token}"
    request = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def load_raw_releases(args: argparse.Namespace, config: dict) -> list[dict]:
    if args.release_json:
        raw = json.loads(Path(args.release_json).read_text(encoding="utf-8"))
    elif args.offline:
        raw = json.loads(SNAPSHOT.read_text(encoding="utf-8"))
    else:
        try:
            raw = fetch_json(config["releaseApi"], os.environ.get("GITHUB_TOKEN"))
        except Exception as exc:  # printed as a build failure, never silently stale
            print(f"error: could not fetch releases from GitHub: {exc}", file=sys.stderr)
            print("hint: use --offline for a local build with the checked-in snapshot", file=sys.stderr)
            raise SystemExit(1)
    if not isinstance(raw, list) or not raw:
        print("error: the release feed is empty", file=sys.stderr)
        raise SystemExit(1)
    return raw


def proxy_url(url: str, proxy_prefix: str) -> str:
    return proxy_prefix + url


def asset_kind(name: str) -> str:
    if INSTALLER_RE.match(name):
        return "installer"
    if name == "SHA256SUMS.txt":
        return "checksums"
    if name == "LICENSE":
        return "license"
    if name == "README.md":
        return "readme-zh"
    if name == "README_EN.md":
        return "readme-en"
    if name.startswith("THIRD_PARTY_LICENSES"):
        return "third-party-licenses"
    return "other"


def sha256_from_asset(asset: dict) -> str | None:
    digest = asset.get("digest") or ""
    if isinstance(digest, str) and digest.lower().startswith("sha256:"):
        value = digest.split(":", 1)[1].strip().lower()
        if re.fullmatch(r"[0-9a-f]{64}", value):
            return value
    return None


def normalize_asset(asset: dict, proxy_prefix: str) -> dict:
    name = asset.get("name", "")
    direct = asset.get("browser_download_url") or asset.get("url") or ""
    return {
        "name": name,
        "kind": asset_kind(name),
        "size": int(asset.get("size") or 0),
        "sha256": sha256_from_asset(asset),
        "directUrl": direct,
        "acceleratedUrl": proxy_url(direct, proxy_prefix) if direct else "",
    }


def find_installer_asset(release: dict) -> dict | None:
    for asset in release.get("assets") or []:
        if INSTALLER_RE.match(asset.get("name", "")):
            return asset
    return None


def normalize_release(release: dict, config: dict, generated_at: str) -> dict:
    tag = release.get("tag_name") or ""
    version = tag[1:] if tag[:1].lower() == "v" else tag
    if not SEMVER_RE.match(version):
        raise ValueError(f"release tag is not a semantic version: {tag!r}")
    assets = [normalize_asset(asset, config["githubProxy"]) for asset in release.get("assets") or []]
    installer = next((asset for asset in assets if asset["kind"] == "installer"), None)
    if installer is None:
        raise ValueError(f"release {tag} has no installer asset named Mourningstar_v<version>_x64-setup.exe")
    if not installer["sha256"]:
        raise ValueError(f"installer {installer['name']} has no SHA-256 digest in the release feed")
    checksums = next((asset for asset in assets if asset["kind"] == "checksums"), None)
    published_at = release.get("published_at") or release.get("created_at") or ""
    return {
        "schemaVersion": 1,
        "version": version,
        "tag": tag,
        "name": release.get("name") or f"Mourningstar Launcher {tag}",
        "channel": "stable",
        "platform": "windows",
        "architecture": "x64",
        "publishedAt": published_at,
        "releaseUrl": release.get("html_url") or f"https://github.com/{config['owner']}/{config['repo']}/releases/tag/{tag}",
        "releaseNotes": release.get("body") or "",
        "releaseNotesUrl": f"{config['siteUrl']}releases/#{tag}",
        "download": {
            "name": installer["name"],
            "size": installer["size"],
            "sha256": installer["sha256"],
            "directUrl": installer["directUrl"],
            "acceleratedUrl": installer["acceleratedUrl"],
            "checksum": {
                "name": checksums["name"],
                "directUrl": checksums["directUrl"],
                "acceleratedUrl": checksums["acceleratedUrl"],
            }
            if checksums
            else None,
        },
        "assets": assets,
        "generatedAt": generated_at,
    }


def collect_releases(raw: list[dict], config: dict, generated_at: str) -> list[dict]:
    candidates = [
        release
        for release in raw
        if not release.get("draft") and not release.get("prerelease") and find_installer_asset(release)
    ]
    candidates.sort(key=lambda item: item.get("published_at") or item.get("created_at") or "", reverse=True)
    releases = []
    for release in candidates:
        try:
            releases.append(normalize_release(release, config, generated_at))
        except ValueError as exc:
            print(f"warning: skipping release: {exc}", file=sys.stderr)
    if not releases:
        raise SystemExit("error: no stable release with an installer asset was found")
    return releases


def absolute_url(config: dict, route: str) -> str:
    if route == "":
        return config["siteUrl"]
    return config["siteUrl"].rstrip("/") + "/" + route.lstrip("/")


# ---------------------------------------------------------------------------
# Formatting and small HTML helpers
# ---------------------------------------------------------------------------

def esc(value: object) -> str:
    return html.escape(str(value), quote=True)


def clean_inline(value: str) -> str:
    """Turn a small piece of Markdown/HTML into plain text for titles/TOCs."""
    rendered = markdown.markdown(value)
    text = re.sub(r"<[^>]+>", "", rendered)
    text = re.sub(r"\s+", " ", html.unescape(text)).strip()
    return text


def format_bytes(size: int) -> str:
    if size >= 1024 * 1024:
        return f"{size / (1024 * 1024):.1f} MB"
    if size >= 1024:
        return f"{size / 1024:.0f} KB"
    return f"{size} B"


def parse_iso(value: str) -> datetime:
    text = (value or "").strip()
    if text.endswith("Z"):
        text = text[:-1] + "+00:00"
    try:
        parsed = datetime.fromisoformat(text)
    except ValueError:
        return datetime.now(timezone.utc)
    if parsed.tzinfo is None:
        parsed = parsed.replace(tzinfo=timezone.utc)
    return parsed


def format_date(value: str, lang: str) -> str:
    parsed = parse_iso(value)
    if lang == "zh":
        return f"{parsed.year}年{parsed.month}月{parsed.day}日"
    return parsed.strftime("%b %d, %Y").replace(" 0", " ")


def url_for(page_path: str, route: str) -> str:
    """Relative URL from an output HTML file to a site route (project Pages safe)."""
    page_dir = posixpath.dirname(page_path) or "."
    if route in ("", "/"):
        result = posixpath.relpath(".", page_dir)
        return "./" if result == "." else result + "/"
    if route.endswith("/"):
        target_dir = route.rstrip("/") or "."
        result = posixpath.relpath(target_dir, page_dir)
        return "./" if result == "." else result + "/"
    return posixpath.relpath(route, page_dir)


def doc_route(lang: str, slug: str) -> str:
    return f"docs/{slug}/" if lang == "en" else f"zh/docs/{slug}/"


ICON_PATHS = {
    "download": '<path d="M12 3v12m0 0 4.5-4.5M12 15l-4.5-4.5M4 19.5h16"/>',
    "arrow-right": '<path d="M5 12h14m-6-6 6 6-6 6"/>',
    "external": '<path d="M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
    "check": '<path d="m5 12.5 4.5 4.5L19 6.5"/>',
    "shield": '<path d="M12 3 4.5 6v6c0 4.2 3.1 7.5 7.5 9 4.4-1.5 7.5-4.8 7.5-9V6L12 3Z"/><path d="m8.8 12 2.2 2.2 4.2-4.4"/>',
    "grid": '<rect x="3.5" y="3.5" width="7" height="7" rx="1.5"/><rect x="13.5" y="3.5" width="7" height="7" rx="1.5"/><rect x="3.5" y="13.5" width="7" height="7" rx="1.5"/><rect x="13.5" y="13.5" width="7" height="7" rx="1.5"/>',
    "layers": '<path d="m12 3 9 5-9 5-9-5 9-5Z"/><path d="m3 12 9 5 9-5"/><path d="m3 16 9 5 9-5"/>',
    "play": '<path d="M8 5.5v13l11-6.5-11-6.5Z"/>',
    "globe": '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18"/>',
    "activity": '<path d="M3 12h4l2.5-6 5 12L17 12h4"/>',
    "box": '<path d="M3.5 8 12 4l8.5 4v8L12 20l-8.5-4V8Z"/><path d="m3.5 8 8.5 4 8.5-4M12 12v8"/>',
}


def icon(name: str, cls: str = "") -> str:
    class_attr = f' class="{cls}"' if cls else ""
    return (
        f'<svg{class_attr} viewBox="0 0 24 24" fill="none" stroke="currentColor" '
        f'stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">'
        f'{ICON_PATHS[name]}</svg>'
    )


def copy_button(text: str, lang: str, cls: str = "copy-btn") -> str:
    label = "Copy" if lang == "en" else "复制"
    copied = "Copied" if lang == "en" else "已复制"
    return (
        f'<button type="button" class="{cls}" data-copy="{esc(text)}" '
        f'data-copied-label="{copied}" aria-label="{label} {esc(label)}">{label}</button>'
    )


def highlight_json(value: object) -> str:
    text = value if isinstance(value, str) else json.dumps(value, ensure_ascii=False, indent=2)
    token_re = re.compile(
        r'("(?:[^"\\]|\\.)*")(\s*:)?|\b(true|false|null)\b|(-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)'
    )
    pieces: list[str] = []
    position = 0
    for match in token_re.finditer(text):
        pieces.append(html.escape(text[position:match.start()]))
        token = match.group(0)
        if match.group(1):
            css = "tok-key" if match.group(2) else "tok-str"
        elif match.group(3):
            css = "tok-bool"
        else:
            css = "tok-num"
        pieces.append(f'<span class="{css}">{html.escape(token)}</span>')
        position = match.end()
    pieces.append(html.escape(text[position:]))
    return "".join(pieces)


# ---------------------------------------------------------------------------
# Markdown -> HTML with repository-aware link rewriting
# ---------------------------------------------------------------------------

def build_source_mapping() -> dict[str, str]:
    mapping: dict[str, str] = {
        "README.md": ROUTES["zh"]["home"],
        "README_EN.md": ROUTES["en"]["home"],
        "LICENSE": "assets/LICENSE.txt",
    }
    for slug, meta in DOCS.items():
        for lang, source in meta["source"].items():
            mapping[source] = doc_route(lang, slug)
    return mapping


SOURCE_MAPPING = build_source_mapping()


def rewrite_links(html_text: str, source_rel: str, page_path: str, ctx: dict) -> str:
    source_dir = posixpath.dirname(source_rel)
    tag_re = re.compile(r"<(a|img)\b[^>]*>", re.I)
    attr_re = re.compile(r'\b(href|src)="([^"]*)"', re.I)
    config = ctx["config"]

    def rewrite_tag(tag_match: re.Match) -> str:
        tag = tag_match.group(0)
        tag_name = tag_match.group(1).lower()
        external = False

        def rewrite_attr(attr_match: re.Match) -> str:
            nonlocal external
            attr, raw_value = attr_match.group(1), attr_match.group(2)
            value = html.unescape(raw_value).strip()
            expected = "href" if tag_name == "a" else "src"
            if attr.lower() != expected:
                return attr_match.group(0)
            if not value:
                return f' {attr}=""'
            if value.startswith(("#", "mailto:", "tel:", "data:", "javascript:")):
                return f' {attr}="{html.escape(value, quote=True)}"'
            if value.startswith("//") or re.match(r"^[a-z][a-z0-9+.-]*:", value, re.I):
                external = bool(re.match(r"^https?://", value, re.I))
                return f' {attr}="{html.escape(value, quote=True)}"'

            path_part, sep, fragment = value.partition("#")
            path_part, qsep, query = path_part.partition("?")
            decoded = unquote(path_part)
            if not decoded:
                return f' {attr}="{html.escape(value, quote=True)}"'
            resolved = posixpath.normpath(
                decoded.lstrip("/") if decoded.startswith("/") else posixpath.join(source_dir, decoded)
            )
            if resolved == "README.md":
                target = ROUTES["zh"]["home"] if source_rel.startswith("docs/zh-CN/") else ROUTES["en"]["home"]
            else:
                target = SOURCE_MAPPING.get(resolved)
            if target is not None:
                new_value = url_for(page_path, target)
                if sep:
                    new_value += "#" + fragment
                if qsep:
                    new_value += "?" + query
                return f' {attr}="{html.escape(new_value, quote=True)}"'

            # Unknown repository-relative links are sent to GitHub rather than
            # becoming broken links on the generated site.
            github_base = f"https://github.com/{config['owner']}/{config['repo']}/blob/{config['branch']}/"
            new_value = github_base + resolved + (f"#{fragment}" if sep else "") + (f"?{query}" if qsep else "")
            external = True
            return f' {attr}="{html.escape(new_value, quote=True)}"'

        tag = attr_re.sub(rewrite_attr, tag)
        if tag_name == "a" and external and "target=" not in tag:
            tag = tag[:-1] + ' target="_blank" rel="noopener noreferrer">'
        return tag

    return tag_re.sub(rewrite_tag, html_text)


def strip_language_switch(raw: str) -> str:
    text = raw.lstrip("\ufeff")
    lines = text.splitlines(keepends=True)
    if lines:
        first = lines[0]
        if "English" in first and "|" in first and ("简体中文" in first or "**English**" in first):
            lines = lines[1:]
            while lines and not lines[0].strip():
                lines = lines[1:]
    return "".join(lines)


def extract_h1(text: str, fallback: str) -> tuple[str, str]:
    match = re.search(r"(?m)^#\s+(.+?)\s*#*\s*$", text)
    if not match:
        return fallback, text
    title = clean_inline(match.group(1))
    text = text[: match.start()] + text[match.end():]
    return title, text


def toc_entries(tokens: list[dict]) -> list[tuple[int, str, str]]:
    entries: list[tuple[int, str, str]] = []

    def walk(items: list[dict]) -> None:
        for item in items or []:
            if 2 <= int(item.get("level", 0)) <= 3:
                entries.append((int(item["level"]), item.get("id", ""), clean_inline(item.get("name", ""))))
            walk(item.get("children") or [])

    walk(tokens)
    return entries


def render_toc(entries: list[tuple[int, str, str]], lang: str) -> str:
    if not entries:
        return f'<p class="toc-empty">{"No sections" if lang == "en" else "暂无分节"}</p>'
    items = []
    for level, anchor, name in entries:
        css = ' class="toc-sub"' if level == 3 else ""
        items.append(f'<li{css}><a href="#{esc(anchor)}">{esc(name)}</a></li>')
    return '<ul class="toc-list">' + "".join(items) + "</ul>"


def render_markdown_doc(source_rel: str, page_path: str, ctx: dict, fallback_title: str = "") -> tuple[str, str, list]:
    raw = (REPO_ROOT / source_rel).read_text(encoding="utf-8")
    text = strip_language_switch(raw)
    title, text = extract_h1(text, fallback_title)
    md = markdown.Markdown(
        extensions=["extra", "sane_lists", "toc"],
        extension_configs={"toc": {"toc_depth": "2-3"}},
    )
    rendered = md.convert(text)
    rendered = rewrite_links(rendered, source_rel, page_path, ctx)
    return title, rendered, md.toc_tokens


# ---------------------------------------------------------------------------
# Page shell: head, header, footer
# ---------------------------------------------------------------------------

def site_header(ctx: dict, lang: str, page_path: str, active: str, switch_route: str) -> str:
    config = ctx["config"]
    other = OTHER_LANG[lang]
    home = ROUTES[lang]["home"]
    docs_index = ROUTES[lang]["docs_index"]
    releases = ROUTES[lang]["releases"]
    latest = ctx["latest"]
    primary_download = latest["download"]["directUrl"] if lang == "en" else latest["download"]["acceleratedUrl"]
    labels = {
        "en": {
            "brand_sub": "DARKTIDE LAUNCHER",
            "features": "Features",
            "download": "Download",
            "docs": "Docs",
            "changelog": "Changelog",
            "api": "API",
            "download_btn": "Download",
            "switch": "中文",
            "switch_title": "切换到简体中文",
            "menu": "Open menu",
        },
        "zh": {
            "brand_sub": "哀星启动器",
            "features": "功能",
            "download": "下载",
            "docs": "文档",
            "changelog": "更新日志",
            "api": "API",
            "download_btn": "下载",
            "switch": "EN",
            "switch_title": "Switch to English",
            "menu": "打开菜单",
        },
    }[lang]
    home_href = url_for(page_path, home)
    nav = [
        (home_href + "#features", labels["features"], "features"),
        (home_href + "#download", labels["download"], "download"),
        (url_for(page_path, docs_index), labels["docs"], "docs"),
        (url_for(page_path, releases), labels["changelog"], "changelog"),
        (home_href + "#api", labels["api"], "api"),
    ]
    primary = []
    for href, label, key in nav:
        css = ' class="is-active"' if key == active else ""
        primary.append(f'<a href="{href}"{css}>{label}</a>')
    mobile = "".join(f'<a href="{href}">{label}</a>' for href, label, _ in nav)
    mobile += (
        f'<a href="{esc(primary_download)}" rel="noopener noreferrer">{labels["download_btn"]} v{esc(latest["version"])}</a>'
        f'<a class="mobile-lang" href="{url_for(page_path, switch_route)}" hreflang="{HTML_LANG[other]}" lang="{HTML_LANG[other]}">'
        f'{labels["switch"]} · {LANG_LABEL[other]}</a>'
    )
    brand_img = url_for(page_path, "assets/emblem.png")
    return f"""
<header class="site-header" data-header>
  <div class="container header-inner">
    <a class="brand" href="{home_href}" aria-label="Mourningstar Launcher — {labels['brand_sub']}">
      <img src="{brand_img}" width="40" height="40" alt="">
      <span class="brand-text"><span class="brand-name">MOURNINGSTAR</span><span class="brand-sub">{labels['brand_sub']}</span></span>
    </a>
    <nav class="primary-nav" aria-label="{ 'Primary' if lang == 'en' else '主导航' }">{''.join(primary)}</nav>
    <div class="header-actions">
      <a class="lang-switch" href="{url_for(page_path, switch_route)}" hreflang="{HTML_LANG[other]}" lang="{HTML_LANG[other]}" title="{labels['switch_title']}">{labels['switch']}</a>
      <a class="btn btn-outline btn-small header-download" href="{esc(primary_download)}" rel="noopener noreferrer">{labels['download_btn']}</a>
      <button class="nav-toggle" type="button" aria-expanded="false" aria-controls="mobile-nav" aria-label="{labels['menu']}"><span></span><span></span><span></span></button>
    </div>
  </div>
  <nav class="mobile-nav" id="mobile-nav" aria-label="{ 'Mobile' if lang == 'en' else '移动端导航' }">{mobile}</nav>
</header>"""


def site_footer(ctx: dict, lang: str, page_path: str) -> str:
    config = ctx["config"]
    repo_url = f"https://github.com/{config['owner']}/{config['repo']}"
    home = ROUTES[lang]["home"]
    texts = {
        "en": {
            "desc": "An unofficial launcher and mod manager for Warhammer 40,000: Darktide. Built with Tauri 2, Rust and C#/.NET 8.",
            "product": "Product", "developers": "Developers", "project": "Project",
            "download": "Download", "features": "Features", "changelog": "Changelog", "docs": "Documentation",
            "api_latest": "Update API (latest.json)", "api_docs": "API reference", "github": "GitHub repository", "issues": "Report an issue",
            "releases": "GitHub Releases", "license": "License", "legal": "Legal & disclaimer", "third_party": "Third-party licenses", "upstream": "Upstream project",
            "bottom": f"© {datetime.now(timezone.utc).year} ItsDApples · Mourningstar is an unofficial community project.",
            "legal": "Not affiliated with or endorsed by Fatshark, Games Workshop or Nexus Mods. Warhammer 40,000: Darktide and its marks belong to their respective owners.",
        },
        "zh": {
            "desc": "《Warhammer 40,000: Darktide》的非官方启动器与 Mod 管理器。基于 Tauri 2、Rust 与 C#/.NET 8 构建。",
            "product": "产品", "developers": "开发者", "project": "项目",
            "download": "下载", "features": "功能", "changelog": "更新日志", "docs": "文档",
            "api_latest": "更新 API（latest.json）", "api_docs": "API 文档", "github": "GitHub 仓库", "issues": "报告问题",
            "releases": "GitHub Releases", "license": "许可证", "legal": "法律与免责声明", "third_party": "第三方许可", "upstream": "上游项目",
            "bottom": f"© {datetime.now(timezone.utc).year} ItsDApples · 哀星启动器是非官方社区项目。",
            "legal": "与 Fatshark、Games Workshop、Nexus Mods 无隶属或背书关系。相关名称与商标归其各自权利人所有。",
        },
    }[lang]
    home_href = url_for(page_path, home)
    footer_brand_img = url_for(page_path, "assets/emblem.png")
    docs_folder = f"{repo_url}/tree/{config['branch']}/docs"
    return f"""
<footer class="site-footer">
  <div class="container">
    <div class="footer-grid">
      <div class="footer-brand">
        <a class="brand" href="{home_href}"><img src="{footer_brand_img}" width="38" height="38" alt=""><span class="brand-text"><span class="brand-name">MOURNINGSTAR</span><span class="brand-sub">{'哀星启动器' if lang == 'zh' else 'DARKTIDE LAUNCHER'}</span></span></a>
        <p>{texts['desc']}</p>
      </div>
      <div class="footer-col">
        <h4>{texts['product']}</h4>
        <a href="{home_href}#download">{texts['download']}</a>
        <a href="{home_href}#features">{texts['features']}</a>
        <a href="{url_for(page_path, ROUTES[lang]['releases'])}">{texts['changelog']}</a>
        <a href="{url_for(page_path, ROUTES[lang]['docs_index'])}">{texts['docs']}</a>
      </div>
      <div class="footer-col">
        <h4>{texts['developers']}</h4>
        <a href="{url_for(page_path, 'api/latest.json')}">{texts['api_latest']}</a>
        <a href="{url_for(page_path, doc_route(lang, 'api'))}">{texts['api_docs']}</a>
        <a href="{repo_url}" target="_blank" rel="noopener noreferrer">{texts['github']}</a>
        <a href="{repo_url}/issues" target="_blank" rel="noopener noreferrer">{texts['issues']}</a>
      </div>
      <div class="footer-col">
        <h4>{texts['project']}</h4>
        <a href="{repo_url}/releases" target="_blank" rel="noopener noreferrer">{texts['releases']}</a>
        <a href="{url_for(page_path, 'assets/LICENSE.txt')}">{texts['license']}</a>
        <a href="{url_for(page_path, doc_route(lang, 'legal'))}">{texts['legal']}</a>
        <a href="{url_for(page_path, doc_route(lang, 'licenses'))}">{texts['third_party']}</a>
        <a href="https://github.com/CiJhuiDi/DarktideModManager" target="_blank" rel="noopener noreferrer">{texts['upstream']}</a>
        <a href="{docs_folder}" target="_blank" rel="noopener noreferrer">{'Docs source' if lang == 'en' else '文档源码'}</a>
      </div>
    </div>
    <div class="footer-bottom">
      <p>{texts['bottom']}</p>
      <p class="footer-legal">{texts['legal']}</p>
    </div>
  </div>
</footer>"""


def render_shell(
    ctx: dict,
    *,
    lang: str,
    page_path: str,
    title: str,
    description: str,
    body: str,
    active: str = "",
    page_class: str = "",
    og_image: str = "assets/screenshots/mods.webp",
    switch_route: str | None = None,
    canonical_route: str | None = None,
) -> str:
    if switch_route is None:
        switch_route = ROUTES[OTHER_LANG[lang]]["home"]
    if canonical_route is None:
        canonical_route = ROUTES[lang]["home"]
    base = url_for(page_path, "assets")
    config = ctx["config"]
    icon_href = url_for(page_path, "assets/icon.png")
    css_href = url_for(page_path, "assets/site.css")
    js_href = url_for(page_path, "assets/site.js")
    canonical = absolute_url(config, canonical_route)
    og_url = absolute_url(config, og_image)
    other = OTHER_LANG[lang]
    if lang == "en":
        en_url, zh_url = canonical, absolute_url(config, switch_route)
    else:
        en_url, zh_url = absolute_url(config, switch_route), canonical
    body_class = f' class="{page_class}"' if page_class else ""
    header = site_header(ctx, lang, page_path, active, switch_route)
    footer = site_footer(ctx, lang, page_path)
    skip = "Skip to content" if lang == "en" else "跳到正文"
    return f"""<!doctype html>
<html lang="{HTML_LANG[lang]}">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{esc(title)}</title>
  <meta name="description" content="{esc(description)}">
  <link rel="canonical" href="{esc(canonical)}">
  <link rel="alternate" hreflang="en" href="{esc(en_url)}">
  <link rel="alternate" hreflang="zh-CN" href="{esc(zh_url)}">
  <link rel="alternate" hreflang="x-default" href="{esc(en_url)}">
  <meta name="theme-color" content="#060911">
  <meta property="og:type" content="website">
  <meta property="og:site_name" content="Mourningstar Launcher">
  <meta property="og:title" content="{esc(title)}">
  <meta property="og:description" content="{esc(description)}">
  <meta property="og:url" content="{esc(canonical)}">
  <meta property="og:image" content="{esc(og_url)}">
  <meta property="og:locale" content="{OG_LOCALE[lang]}">
  <meta property="og:locale:alternate" content="{OG_LOCALE[other]}">
  <meta name="twitter:card" content="summary_large_image">
  <meta name="twitter:title" content="{esc(title)}">
  <meta name="twitter:description" content="{esc(description)}">
  <meta name="twitter:image" content="{esc(og_url)}">
  <link rel="icon" type="image/png" href="{icon_href}">
  <link rel="apple-touch-icon" href="{icon_href}">
  <link rel="stylesheet" href="{css_href}">
  <script>document.documentElement.classList.add('js');</script>
</head>
<body{body_class}>
  <a class="skip-link" href="#main">{skip}</a>
  <div class="site-bg" aria-hidden="true"></div>
  {header}
  <main id="main">
{body}
  </main>
  {footer}
  <script src="{js_href}" defer></script>
</body>
</html>
"""


# ---------------------------------------------------------------------------
# Home page
# ---------------------------------------------------------------------------

HOME_COPY = {
    "en": {
        "meta_title": "Mourningstar Launcher — Darktide launcher & mod manager",
        "meta_desc": "An unofficial Windows launcher and mod manager for Warhammer 40,000: Darktide. Manage load orders, profiles, backups, DMF and Nexus Mods.",
        "eyebrow": "UNOFFICIAL COMMUNITY TOOL · WARHAMMER 40,000: DARKTIDE",
        "h1": 'Bring order<br>to the <span class="gold">dark.</span>',
        "lead": "Mourningstar is a calm command deck for <em>Warhammer 40,000: Darktide</em> — organize your mods, protect your load order and get to the fight without the busywork.",
        "primary": "Download for Windows",
        "secondary": "Explore features",
        "note": "Direct download from GitHub Releases. Installer and SHA-256 are pulled from the latest release.",
        "hero_alt": "Mourningstar Launcher mod management screen with sample data",
        "signal": [("Latest version", "v{version}"), ("Installer", "{size} · x64"), ("Platform", "Windows 10 / 11"), ("License", "PolyForm NC 1.0.0")],
        "features_kicker": "01 / COMMAND DECK",
        "features_h2": "Everything between you and the drop.",
        "features_p": "From the first backup to the last load-order save, Mourningstar keeps the fiddly parts close at hand and the risky parts guarded.",
        "features": [
            ("grid", "Three-pane mod control", "Sort enabled and disabled mods across three clear panes. Search, drag, right-click and keep notes — changes stay in memory until you hit Save.", ["Mods", "Load order", "Notes"]),
            ("layers", "Profiles & safe backups", "Save a playstyle as a reusable profile with a difference preview. Lists are backed up before writing, deleted mods go to recovery, and caches can be pruned on a schedule.", ["Profiles", "Snapshots", "Cleanup"]),
            ("play", "DMF & launch, handled", "Detect, install, enable or roll back DMF, launch or force-stop the game, and validate shader caches before launch — with write locks while the game is running.", ["DMF", "Launch", "Shaders"]),
            ("globe", "Nexus Mods, woven in", "Search Nexus Mods, inspect details and download through the official REST flow. Premium accounts go direct; free accounts finish through the browser's nxm:// handoff, then updates arrive in bulk.", ["GraphQL", "REST", "NXM"]),
            ("activity", "Logs that explain things", "Filter and search Darktide's console logs, rank Mod errors, surface crash blocks and export a complete diagnostics ZIP in one click.", ["Diagnostics", "Crashes", "Export"]),
            ("box", "A sharper toolbox", "Six restrained theme accents, a fluid light-glass interface, and a Treasure Box for curated external docs and the original-launcher tool.", ["Themes", "Docs", "Treasure Box"]),
        ],
        "showcase_kicker": "02 / LIVE INTERFACE",
        "showcase_h2": "A quiet cockpit for a loud galaxy.",
        "showcase_p": "No dashboards to configure and no feature maze. The things you touch every session are on the first screen; the deeper controls stay out of the way until you need them.",
        "shots": [
            ("mods.webp", "01", "One screen, full control", "Enabled, disabled and details in three panes. Drag to reorder, double-click to toggle, and save only when the order is right."),
            ("profiles.webp", "02", "Switch playstyles in a click", "Snapshot the current setup as a profile, preview the differences and apply it without rebuilding your list by hand."),
            ("nexus.webp", "03", "Mods, straight from the source", "Search Nexus Mods inside the launcher, see installed versions at a glance and update the ones that need it."),
            ("treasure.webp", "04", "The little things, in one box", "Curated links to the original authors' documentation and a handy original-launcher tool live together in the Treasure Box."),
        ],
        "gallery_note": "Interface previews use sample data. Actual screens may vary with installed mods and theme.",
        "download_kicker": "03 / DEPLOY",
        "download_h2": "Pick your install route.",
        "download_p": "One NSIS installer for Windows. Every release ships with the self-contained .NET backend, READMEs, third-party notices and a SHA-256 checksum list.",
        "checks": ["Windows 10 / 11 x64", "No separate .NET runtime needed", "WebView2 Runtime required (usually built into Windows 11)", "Installer is hosted on GitHub Releases — this site does not host binaries."],
        "checksum_label": "Installer SHA-256",
        "docs_kicker": "04 / FIELD MANUAL",
        "docs_h2": "Read the manual. Then break the meta.",
        "docs_p": "Every feature, protocol and caveat is documented in the repository — now readable as a proper site, in English and Simplified Chinese.",
        "api_kicker": "05 / LAUNCHER UPDATE FEED",
        "api_h2": "One static endpoint. Zero servers.",
        "api_p": "The launcher update feed is plain JSON served by GitHub Pages. It always points at the newest stable release, with the official direct URL, the China-friendly accelerated URL, file size and SHA-256. No token, no backend — one GET is all a launcher needs.",
        "read_doc": "Read document",
    },
    "zh": {
        "meta_title": "哀星启动器 · Mourningstar — 暗潮启动器与 Mod 管理器",
        "meta_desc": "《Warhammer 40,000: Darktide》的非官方 Windows 启动器与 Mod 管理器：管理加载顺序、预设、备份、DMF 与 Nexus Mods。",
        "eyebrow": "非官方社区工具 · WARHAMMER 40,000: DARKTIDE",
        "h1": '把暗潮，<br>握在<span class="gold">手中。</span>',
        "lead": "哀星启动器（Mourningstar）是《Warhammer 40,000: Darktide》的非官方桌面工作台：把 Mod 启停、加载顺序、预设备份、DMF 安装与 Nexus 下载收进一个克制的界面。",
        "primary": "通过 GitHub 加速下载",
        "secondary": "查看功能",
        "note": "国内用户优先使用 GitHub Proxy 加速链；安装包原文件托管在 GitHub Releases，可随时切换官方直链。",
        "hero_alt": "哀星启动器模组管理界面预览（示例数据）",
        "signal": [("最新版本", "v{version}"), ("安装包", "{size} · x64"), ("平台", "Windows 10 / 11"), ("许可证", "PolyForm NC 1.0.0")],
        "features_kicker": "01 / 指挥甲板",
        "features_h2": "从第一份备份，到最后一次保存。",
        "features_p": "把琐碎的操作收进顺手的工具里，把有风险的动作拦在写入之前。",
        "features": [
            ("grid", "三栏 Mod 管理", "未启用、已启用、详情三栏并排；搜索、拖拽排序、双击启停与右键菜单都在手边。改动先留在内存，点「保存更改」才落盘。", ["Mod 管理", "加载顺序", "独立备注"]),
            ("layers", "预设与可靠备份", "把当前的启停与顺序存成预设，应用前先看差异；清单写入前自动备份，删除的 Mod 进入回收目录，缓存可按策略定时清理。", ["预设", "快照", "清理"]),
            ("play", "DMF 与启动一条龙", "检测、安装、启用或还原 DMF，启动或强制结束游戏，启动前校验着色器缓存；游戏运行期间自动锁住写操作。", ["DMF", "启动", "着色器"]),
            ("globe", "Nexus Mods 原生集成", "在启动器里搜索、看详情并走官方 REST 下载；Premium 账号直连，免费账号通过浏览器 nxm:// 交接继续安装，还能批量检查已安装 Mod 的更新。", ["GraphQL", "REST", "NXM"]),
            ("activity", "看得懂的日志与诊断", "过滤、搜索暗潮控制台日志，汇总 Mod 错误排行与崩溃块；需要求助时一键导出完整诊断包。", ["诊断", "崩溃分析", "导出"]),
            ("box", "更顺手的百宝箱", "六套克制主题色、浅色流光玻璃界面，再加一个百宝箱：常用外部文档只做卡片跳转，并提供原版启动器入口。", ["主题", "文档", "百宝箱"]),
        ],
        "showcase_kicker": "02 / 界面实录",
        "showcase_h2": "给喧嚣的星系，一间安静驾驶舱。",
        "showcase_p": "不用配置仪表盘，也不用在功能迷宫里找入口。每次启动都会用到的操作放在第一屏，更深的开关留在需要时再打开。",
        "shots": [
            ("mods.webp", "01", "一屏掌控全部 Mod", "未启用、已启用、详情三栏并列。拖动调整顺序，双击切换启停，确认无误再保存。"),
            ("profiles.webp", "02", "一键切换玩法", "把当前搭配保存为预设，应用前预览增删与重排差异，不必每次从头调整。"),
            ("nexus.webp", "03", "从源头找到 Mod", "直接在启动器内搜索 Nexus Mods，查看已安装版本，把需要更新的 Mod 一次处理好。"),
            ("treasure.webp", "04", "零碎工具，收进百宝箱", "原作者外部文档入口与原版启动器工具各归其位，不转载正文，只把入口整理好。"),
        ],
        "gallery_note": "界面截图使用演示数据，实际画面会随已装 Mod 与主题变化。",
        "download_kicker": "03 / 部署",
        "download_h2": "选一条下载路线。",
        "download_p": "Windows 只有一个 NSIS 安装包，随包携带自包含 .NET 后端；Release 同时提供 README、第三方许可与 SHA-256 校验清单。",
        "checks": ["Windows 10 / 11 x64", "无需单独安装 .NET 运行时", "需要 WebView2 Runtime（Windows 11 通常自带）", "安装包托管在 GitHub Releases，本站不另外保存二进制文件。"],
        "checksum_label": "安装包 SHA-256",
        "docs_kicker": "04 / 作战手册",
        "docs_h2": "先把手册读明白。",
        "docs_p": "功能、协议与注意事项都来自仓库里的原始文档，现在以中英双语网站呈现，随仓库更新自动重建。",
        "api_kicker": "05 / 启动器更新源",
        "api_h2": "一个静态端点，零后端。",
        "api_p": "更新检查接口就是 GitHub Pages 上的一份 JSON：始终指向最新稳定版，同时给出 GitHub 官方直链、国内加速链、文件大小与 SHA-256。启动器只需一次 GET，无需令牌，也无需自建服务器。",
        "read_doc": "阅读文档",
    },
}


def doc_card(ctx: dict, lang: str, slug: str, page_path: str, number: int) -> str:
    meta = DOCS[slug]
    href = url_for(page_path, doc_route(lang, slug))
    read_label = HOME_COPY[lang]["read_doc"]
    return (
        f'<a class="doc-card" href="{href}">'
        f'<span class="doc-num">{number:02d} / DOC</span>'
        f'<h3>{esc(meta["nav"][lang])}</h3>'
        f'<p>{esc(meta["desc"][lang])}</p>'
        f'<span class="doc-link">{read_label} {icon("arrow-right")}</span>'
        f'</a>'
    )


def render_home(ctx: dict, lang: str) -> str:
    copy = HOME_COPY[lang]
    page_path = "index.html" if lang == "en" else "zh/index.html"
    home = ROUTES[lang]["home"]
    latest = ctx["latest"]
    download = latest["download"]
    size = format_bytes(download["size"])
    if lang == "en":
        primary_url = download["directUrl"]
        secondary_url = download["checksum"]["directUrl"] if download.get("checksum") else primary_url
        secondary_href = url_for(page_path, home) + "#features"
        hero_primary_label = copy["primary"]
        hero_primary_url = primary_url
    else:
        primary_url = download["acceleratedUrl"]
        secondary_url = download["directUrl"]
        secondary_href = url_for(page_path, home) + "#features"
        hero_primary_label = copy["primary"]
        hero_primary_url = primary_url

    facts = [copy["signal"][0][1].format(version=latest["version"]), f"v{latest['version']} · {'stable' if lang == 'en' else '稳定版'}", f"{size} {'installer' if lang == 'en' else '安装包'}", "PolyForm Noncommercial" if lang == "en" else "PolyForm 非商业许可"]

    feature_cards = []
    for index, (icon_name, title, text, tags) in enumerate(copy["features"], 1):
        tag_html = "".join(f"<span>{esc(tag)}</span>" for tag in tags)
        feature_cards.append(
            f'<article class="feature-card">'
            f'<span class="feature-index">{index:02d}</span>'
            f'<span class="feature-icon">{icon(icon_name)}</span>'
            f'<h3>{esc(title)}</h3><p>{esc(text)}</p>'
            f'<div class="feature-tags">{tag_html}</div></article>'
        )

    shot_html = []
    for index, (image, num, title, text) in enumerate(copy["shots"]):
        width_class = " shot-w7" if index in (0, 3) else " shot-w5"
        image_url = url_for(page_path, f"assets/screenshots/{image}")
        shot_html.append(
            f'<figure class="shot{width_class}">'
            f'<img src="{image_url}" width="1180" height="790" loading="{"eager" if index == 0 else "lazy"}" alt="{esc(title)}">'
            f'<figcaption><span class="shot-num">{num}</span><div><strong>{esc(title)}</strong><p>{esc(text)}</p></div></figcaption>'
            f'</figure>'
        )

    check_html = "".join(f"<li>{icon('check')}<span>{esc(item)}</span></li>" for item in copy["checks"])

    if lang == "en":
        download_cards = f"""
        <a class="download-card download-card-primary" href="{esc(primary_url)}" rel="noopener noreferrer">
          <span class="download-card-label">OFFICIAL · DEFAULT LINK</span>
          <strong>Download from GitHub Releases</strong>
          <span class="download-file">{esc(download['name'])}</span>
          <span class="download-meta">{esc(size)} · v{esc(latest['version'])} · Windows x64</span>
          <span class="download-cta">Get the latest installer {icon('arrow-right')}</span>
        </a>
        <a class="download-card" href="{esc(secondary_url)}" rel="noopener noreferrer">
          <span class="download-card-label">RELEASE INTEGRITY</span>
          <strong>Checksums &amp; release notes</strong>
          <span class="download-file">SHA256SUMS.txt</span>
          <span class="download-meta">SHA-256 · plain text · from the same release</span>
          <span class="download-cta">Open checksum file {icon('arrow-right')}</span>
        </a>"""
        fineprint = (
            "Installer comes directly from GitHub Releases. In mainland China? "
            f'<a href="{url_for(page_path, ROUTES["zh"]["home"])}">Switch to 中文</a> for the GitHub Proxy accelerated download.'
        )
        checksum_link = download["checksum"]["directUrl"]
    else:
        download_cards = f"""
        <a class="download-card download-card-primary" href="{esc(primary_url)}" rel="noopener noreferrer">
          <span class="download-card-label">国内推荐 · GITHUB PROXY</span>
          <strong>通过 GitHub Proxy 加速下载</strong>
          <span class="download-file">{esc(download['name'])}</span>
          <span class="download-meta">{esc(size)} · v{esc(latest['version'])} · Windows x64</span>
          <span class="download-cta">下载最新安装包 {icon('arrow-right')}</span>
        </a>
        <a class="download-card" href="{esc(secondary_url)}" rel="noopener noreferrer">
          <span class="download-card-label">OFFICIAL · 备用直链</span>
          <strong>GitHub 官方直链</strong>
          <span class="download-file">{esc(download['name'])}</span>
          <span class="download-meta">{esc(size)} · v{esc(latest['version'])} · Windows x64</span>
          <span class="download-cta">使用官方原链接下载 {icon('arrow-right')}</span>
        </a>"""
        fineprint = (
            "GitHub Proxy 是第三方公益加速服务，可用性由该服务决定；若加速链接失效，请改用上方官方直链。"
            "安装包与校验值始终来自 GitHub Releases。"
        )
        checksum_link = download["checksum"]["acceleratedUrl"]

    checksum_name = download["checksum"]["name"] if download.get("checksum") else ""
    docs_cards = "".join(
        doc_card(ctx, lang, slug, page_path, DOC_ORDER.index(slug) + 1) for slug in HOME_DOC_ORDER
    )
    api_endpoint = absolute_url(ctx["config"], "api/latest.json")
    sample = {
        "schemaVersion": 1,
        "version": latest["version"],
        "tag": latest["tag"],
        "publishedAt": latest["publishedAt"],
        "download": {
            "name": download["name"],
            "size": download["size"],
            "sha256": download["sha256"],
            "directUrl": download["directUrl"],
            "acceleratedUrl": download["acceleratedUrl"],
        },
    }
    sample_html = highlight_json(sample)

    if lang == "en":
        secondary_label = f"{copy['secondary']}"
        note_icon = icon("shield")
        features_link = url_for(page_path, ROUTES["en"]["docs_index"])
        btn_secondary = f'<a class="btn btn-outline btn-large" href="{secondary_href}">{esc(secondary_label)} {icon("arrow-right")}</a>'
        hero_primary_text = f'{icon("download")} {esc(hero_primary_label)} <span class="btn-meta">v{esc(latest["version"])}</span>'
        docs_all_label = "Browse all documentation"
        more_label = "API reference"
        json_label = "View latest.json"
        code_title = "latest.json · fields shown for clarity"
        signal_html = "".join(
            f"<div><span>{esc(label)}</span><strong>{esc(value.format(version=latest['version'], size=size))}</strong></div>"
            for label, value in copy["signal"]
        )
        section_titles = {
            "features_more": "Explore the details",
            "api_url_label": "Launcher update endpoint",
            "gallery_note": copy["gallery_note"],
        }
    else:
        features_link = url_for(page_path, ROUTES["zh"]["docs_index"])
        btn_secondary = f'<a class="btn btn-outline btn-large" href="{secondary_href}">{esc(copy["secondary"])} {icon("arrow-right")}</a>'
        hero_primary_text = f'{icon("download")} {esc(hero_primary_label)} <span class="btn-meta">v{esc(latest["version"])}</span>'
        docs_all_label = "浏览全部文档"
        more_label = "API 文档"
        json_label = "查看 latest.json"
        code_title = "latest.json · 为便于阅读仅展示部分字段"
        signal_html = "".join(
            f"<div><span>{esc(label)}</span><strong>{esc(value.format(version=latest['version'], size=size))}</strong></div>"
            for label, value in copy["signal"]
        )
        section_titles = {
            "features_more": "查看功能细节",
            "api_url_label": "启动器更新接口",
            "gallery_note": copy["gallery_note"],
        }

    body = f"""
<section class="hero">
  <div class="container hero-grid">
    <div class="hero-copy">
      <div class="eyebrow"><span class="eyebrow-dot"></span>{esc(copy['eyebrow'])}</div>
      <h1>{copy['h1']}</h1>
      <p class="hero-lead">{copy['lead']}</p>
      <div class="hero-actions">
        <a class="btn btn-primary btn-large" href="{esc(hero_primary_url)}" rel="noopener noreferrer">{hero_primary_text}</a>
        {btn_secondary}
      </div>
      <p class="hero-note">{icon('shield')}<span>{esc(copy['note'])}</span></p>
      <div class="hero-facts">{''.join(f'<span>{esc(fact)}</span>' for fact in facts)}</div>
    </div>
    <div class="hero-visual" aria-label="{esc(copy['hero_alt'])}">
      <div class="orbit orbit-a" aria-hidden="true"></div>
      <div class="orbit orbit-b" aria-hidden="true"></div>
      <img class="hero-emblem" src="{url_for(page_path, 'assets/emblem.png')}" alt="" aria-hidden="true">
      <span class="hero-chip hero-chip-top"><span class="live-dot"></span>v{esc(latest['version'])} · STABLE</span>
      <figure class="hero-shot">
        <img src="{url_for(page_path, 'assets/screenshots/mods.webp')}" width="1180" height="790" alt="{esc(copy['hero_alt'])}">
      </figure>
      <span class="hero-chip hero-chip-bottom"><span class="live-dot"></span>WINDOWS 10 / 11 · x64</span>
    </div>
  </div>
</section>

<section class="signal-strip" aria-label="Release facts">
  <div class="container signal-grid">{signal_html}</div>
</section>

<section class="section feature-section" id="features">
  <div class="container">
    <header class="section-head">
      <div><span class="kicker">{esc(copy['features_kicker'])}</span><h2>{esc(copy['features_h2'])}</h2></div>
      <p>{esc(copy['features_p'])}</p>
    </header>
    <div class="feature-grid">{''.join(feature_cards)}</div>
  </div>
</section>

<section class="section showcase" id="showcase">
  <div class="container">
    <header class="section-head">
      <div><span class="kicker">{esc(copy['showcase_kicker'])}</span><h2>{esc(copy['showcase_h2'])}</h2></div>
      <p>{esc(copy['showcase_p'])}</p>
    </header>
    <div class="showcase-grid">{''.join(shot_html)}</div>
    <p class="gallery-note">{esc(copy['gallery_note'])}</p>
  </div>
</section>

<section class="section download-section" id="download">
  <div class="container download-grid">
    <div class="download-copy">
      <span class="kicker">{esc(copy['download_kicker'])}</span>
      <h2>{esc(copy['download_h2'])}</h2>
      <p>{esc(copy['download_p'])}</p>
      <ul class="check-list">{check_html}</ul>
    </div>
    <div class="download-cards">
      {download_cards}
      <div class="checksum">
        <div class="checksum-body"><span class="checksum-label">{esc(copy['checksum_label'])}</span><code>{esc(download['sha256'])}</code></div>
        {copy_button(download['sha256'], lang)}
      </div>
      <p class="fineprint">{fineprint} <a href="{esc(checksum_link)}" rel="noopener noreferrer">{esc(checksum_name)} {icon('external')}</a></p>
    </div>
  </div>
</section>

<section class="section docs-section" id="docs">
  <div class="container">
    <header class="section-head">
      <div><span class="kicker">{esc(copy['docs_kicker'])}</span><h2>{esc(copy['docs_h2'])}</h2></div>
      <p>{esc(copy['docs_p'])} <a class="doc-link" href="{features_link}" style="display:inline-flex;margin-top:10px">{docs_all_label} {icon('arrow-right')}</a></p>
    </header>
    <div class="docs-grid">{docs_cards}</div>
  </div>
</section>

<section class="section api-section" id="api">
  <div class="container">
    <div class="api-panel">
      <div class="api-copy">
        <span class="kicker">{esc(copy['api_kicker'])}</span>
        <h2>{esc(copy['api_h2'])}</h2>
        <p>{esc(copy['api_p'])}</p>
        <div class="api-endpoint">
          <span class="api-method">GET</span><code>{esc(api_endpoint)}</code>{copy_button(api_endpoint, lang)}
        </div>
        <div class="api-actions">
          <a class="btn btn-primary" href="{url_for(page_path, doc_route(lang, 'api'))}">{more_label} {icon('arrow-right')}</a>
          <a class="api-inline-link" href="{url_for(page_path, 'api/latest.json')}">{json_label} →</a>
        </div>
      </div>
      <div class="api-code" aria-label="Example update response">
        <div class="code-head"><i></i><i></i><i></i><span>{code_title}</span></div>
        <pre><code>{sample_html}</code></pre>
      </div>
    </div>
  </div>
</section>
"""
    switch_route = ROUTES[OTHER_LANG[lang]]["home"]
    return render_shell(
        ctx,
        lang=lang,
        page_path=page_path,
        title=copy["meta_title"],
        description=copy["meta_desc"],
        body=body,
        page_class="page-home",
        og_image="assets/screenshots/mods.webp",
        switch_route=switch_route,
        canonical_route=home,
    )


# ---------------------------------------------------------------------------
# Documentation index + pages
# ---------------------------------------------------------------------------

def render_docs_index(ctx: dict, lang: str) -> str:
    page_path = "docs/index.html" if lang == "en" else "zh/docs/index.html"
    route = ROUTES[lang]["docs_index"]
    repo_url = f"https://github.com/{ctx['config']['owner']}/{ctx['config']['repo']}"
    if lang == "en":
        title = "Documentation — Mourningstar Launcher"
        description = "English documentation for Mourningstar Launcher: features, Nexus Mods integration, architecture, building, update API, legal notices and third-party licenses."
        kicker = "FIELD MANUAL · ENGLISH"
        h1 = 'Everything, <span class="gold">documented.</span>'
        intro = "Feature deep-dives, architecture notes and the details behind the buttons. Every page is rendered from the repository's own Markdown so the site never drifts from the source."
        label = "Choose your chapter"
        note = f'<a href="{repo_url}/tree/main/docs">Docs source on GitHub</a><a href="{url_for(page_path, "api/latest.json")}">Update API · latest.json</a><a href="{url_for(page_path, ROUTES["en"]["releases"])}">Changelog</a>'
    else:
        title = "文档 — 哀星启动器 · Mourningstar"
        description = "哀星启动器的中文文档：功能详解、Nexus Mods 集成、架构说明、构建发布、更新 API、法律声明与第三方许可。"
        kicker = "作战手册 · 简体中文"
        h1 = '把每个细节，<span class="gold">写清楚。</span>'
        intro = "从功能细节到架构、构建和更新接口，所有页面都直接由仓库 Markdown 生成，文档与代码保持同一份真相。"
        label = "选择章节"
        note = f'<a href="{repo_url}/tree/main/docs/zh-CN">文档源码（GitHub）</a><a href="{url_for(page_path, "api/latest.json")}">更新 API · latest.json</a><a href="{url_for(page_path, ROUTES["zh"]["releases"])}">更新日志</a>'
    cards = "".join(doc_card(ctx, lang, slug, page_path, index) for index, slug in enumerate(DOC_ORDER, 1))
    body = f"""
<section class="docs-index-hero">
  <div class="container">
    <span class="kicker">{kicker}</span>
    <h1>{h1}</h1>
    <p>{intro}</p>
  </div>
</section>
<section class="docs-index-body">
  <div class="container">
    <div class="docs-index-label">{label}</div>
    <div class="docs-index-grid">{cards}</div>
    <div class="docs-index-note">{note}</div>
  </div>
</section>
"""
    return render_shell(
        ctx,
        lang=lang,
        page_path=page_path,
        title=title,
        description=description,
        body=body,
        active="docs",
        page_class="",
        switch_route=ROUTES[OTHER_LANG[lang]]["docs_index"],
        canonical_route=route,
    )


def render_doc_page(ctx: dict, lang: str, slug: str) -> str:
    meta = DOCS[slug]
    route = doc_route(lang, slug)
    page_path = route + "index.html"
    source_rel = meta["source"][lang]
    fallback = meta["nav"][lang]
    title, rendered, toc_tokens = render_markdown_doc(source_rel, page_path, ctx, fallback)
    repo_url = f"https://github.com/{ctx['config']['owner']}/{ctx['config']['repo']}"
    source_url = f"{repo_url}/blob/{ctx['config']['branch']}/{source_rel}"
    index_number = DOC_ORDER.index(slug) + 1

    if lang == "en":
        page_title = f"{title} — Mourningstar Launcher"
        description = meta["desc"]["en"]
        kicker = f"FIELD MANUAL · {index_number:02d}"
        home_label, docs_label = "Home", "Docs"
        meta_prefix = "English"
        source_label = "View source on GitHub"
        sidebar_title = "Documentation"
        edit_label = "Edit this page on GitHub"
        footer_note = f"Rendered from <code>{esc(source_rel)}</code> in the repository."
        nav_label = "Documentation chapters"
        mobile_summary = "Documentation contents"
        prev_label, next_label = "Previous", "Next"
        sidebar_note = "Spotted something unclear or out of date? The source lives in the repository — pull requests are welcome."
        sidebar_link = "Open the documentation folder →"
        docs_index = ROUTES[lang]["docs_index"]
    else:
        page_title = f"{title} — 哀星启动器 · Mourningstar"
        description = meta["desc"]["zh"]
        kicker = f"作战手册 · {index_number:02d}"
        home_label, docs_label = "首页", "文档"
        meta_prefix = "简体中文"
        source_label = "在 GitHub 查看源文件"
        sidebar_title = "文档目录"
        edit_label = "在 GitHub 编辑此页"
        footer_note = f"由仓库中的 <code>{esc(source_rel)}</code> 生成。"
        nav_label = "文档章节"
        mobile_summary = "文档目录"
        prev_label, next_label = "上一篇", "下一篇"
        sidebar_note = "发现表述不清或内容过时？源文件就在仓库里，欢迎提交 Pull Request。"
        sidebar_link = "打开文档目录 →"
        docs_index = ROUTES[lang]["docs_index"]

    nav_links = []
    for item in DOC_ORDER:
        current = ' aria-current="page"' if item == slug else ""
        nav_links.append(
            f'<a href="{url_for(page_path, doc_route(lang, item))}"{current}>'
            f'<span class="num">{DOC_ORDER.index(item) + 1:02d}</span><span>{esc(DOCS[item]["nav"][lang])}</span></a>'
        )
    docs_nav = "".join(nav_links)
    toc_html = render_toc(toc_entries(toc_tokens), lang)
    index = DOC_ORDER.index(slug)
    prev_slug = DOC_ORDER[index - 1] if index > 0 else None
    next_slug = DOC_ORDER[index + 1] if index < len(DOC_ORDER) - 1 else None
    pager_parts = []
    if prev_slug:
        pager_parts.append(
            f'<a class="prev" href="{url_for(page_path, doc_route(lang, prev_slug))}">'
            f'<span class="pager-label">{prev_label}</span><span class="pager-title">← {esc(DOCS[prev_slug]["nav"][lang])}</span></a>'
        )
    if next_slug:
        pager_parts.append(
            f'<a class="next" href="{url_for(page_path, doc_route(lang, next_slug))}">'
            f'<span class="pager-label">{next_label}</span><span class="pager-title">{esc(DOCS[next_slug]["nav"][lang])} →</span></a>'
        )
    pager_html = f'<nav class="doc-pager" aria-label="{"Pagination" if lang == "en" else "文档翻页"}">{"".join(pager_parts)}</nav>' if pager_parts else ""
    docs_folder = f"{repo_url}/tree/{ctx['config']['branch']}/{'docs/zh-CN' if lang == 'zh' else 'docs'}"

    body = f"""
<div class="docs-hero">
  <div class="container">
    <nav class="breadcrumbs" aria-label="Breadcrumb">
      <a href="{url_for(page_path, ROUTES[lang]['home'])}">{home_label}</a><span class="sep">/</span>
      <a href="{url_for(page_path, docs_index)}">{docs_label}</a><span class="sep">/</span>
      <span aria-current="page">{esc(title)}</span>
    </nav>
    <span class="kicker">{kicker}</span>
    <h1>{esc(title)}</h1>
    <p class="docs-meta"><span>{meta_prefix}</span><span>·</span><span>{meta['nav'][lang]}</span><span>·</span><a href="{esc(source_url)}" target="_blank" rel="noopener noreferrer">{source_label} ↗</a></p>
  </div>
</div>
<div class="container docs-layout">
  <aside class="docs-sidebar">
    <div class="sidebar-title">{sidebar_title}</div>
    <nav class="docs-nav" aria-label="{nav_label}">{docs_nav}</nav>
    <div class="docs-sidebar-footer"><p>{sidebar_note}</p><a href="{docs_folder}" target="_blank" rel="noopener noreferrer">{sidebar_link}</a></div>
  </aside>
  <div class="doc-main">
    <details class="doc-mobile-nav"><summary>{mobile_summary}</summary><nav class="docs-nav" aria-label="{nav_label}">{docs_nav}</nav></details>
    <article class="doc-prose">
      {rendered}
    </article>
    <div class="doc-footer"><span>{footer_note}</span><a href="{esc(source_url)}" target="_blank" rel="noopener noreferrer">{edit_label} ↗</a></div>
    {pager_html}
  </div>
  <aside class="docs-toc" aria-label="{'On this page' if lang == 'en' else '本页目录'}">
    <div class="sidebar-title">{'On this page' if lang == 'en' else '本页目录'}</div>
    {toc_html}
  </aside>
</div>
"""
    return render_shell(
        ctx,
        lang=lang,
        page_path=page_path,
        title=page_title,
        description=description,
        body=body,
        active="docs",
        page_class="page-docs",
        og_image="assets/icon.png",
        switch_route=doc_route(OTHER_LANG[lang], slug),
        canonical_route=route,
    )


# ---------------------------------------------------------------------------
# Changelog + 404
# ---------------------------------------------------------------------------

def render_release_notes(ctx: dict, lang: str, page_path: str, release: dict) -> str:
    body = release.get("releaseNotes") or ""
    if re.match(r"^\s*##\s+", body):
        body = re.sub(r"^\s*##\s+.*(?:\r?\n)+", "", body, count=1)
    rendered = markdown.markdown(body, extensions=["extra", "sane_lists"])
    return rewrite_links(rendered, "README_EN.md" if lang == "en" else "README.md", page_path, ctx)


def render_releases(ctx: dict, lang: str) -> str:
    page_path = "releases/index.html" if lang == "en" else "zh/releases/index.html"
    route = ROUTES[lang]["releases"]
    if lang == "en":
        title = "Changelog — Mourningstar Launcher"
        description = "Release history for Mourningstar Launcher, pulled from GitHub Releases at build time — the same data that feeds the launcher update API."
        kicker = "RELEASE LOG"
        h1 = "Every version, dated and documented."
        intro = "Stable releases pulled from GitHub at build time. The same data feeds the launcher update API, so what you read here is what a launcher sees."
        github_label = "All releases on GitHub"
        empty = "No stable release with an installer was found."
    else:
        title = "更新日志 — 哀星启动器 · Mourningstar"
        description = "哀星启动器版本记录，构建时从 GitHub Releases 拉取，与启动器更新 API 使用同一份数据。"
        kicker = "版本记录"
        h1 = "每个版本，都有迹可循。"
        intro = "稳定性版本由构建时从 GitHub 自动拉取，与启动器更新 API 共用同一份数据：这里看到的，就是启动器会拿到的。"
        github_label = "在 GitHub 查看全部版本"
        empty = "暂未找到带安装包的稳定版本。"

    cards = []
    for release in ctx["releases"]:
        download = release["download"]
        notes = render_release_notes(ctx, lang, page_path, release)
        size = format_bytes(download["size"])
        date = format_date(release["publishedAt"], lang)
        if lang == "en":
            primary = f'<a class="btn btn-primary" href="{esc(download["directUrl"])}" rel="noopener noreferrer">{icon("download")} Download v{esc(release["version"])}</a>'
            secondary = f'<a class="btn btn-outline" href="{esc(release["releaseUrl"])}" target="_blank" rel="noopener noreferrer">Release on GitHub {icon("external")}</a>'
        else:
            primary = f'<a class="btn btn-primary" href="{esc(download["acceleratedUrl"])}" rel="noopener noreferrer">{icon("download")} 加速下载 v{esc(release["version"])}</a>'
            secondary = f'<a class="btn btn-outline" href="{esc(download["directUrl"])}" rel="noopener noreferrer">GitHub 官方直链 {icon("external")}</a>'
        cards.append(
            f'<article class="release-card" id="{esc(release["tag"])}">'
            f'<div class="release-head"><span class="release-version">{esc(release["tag"])}</span>'
            f'<h2>{esc(release["name"])}</h2><time class="release-date" datetime="{esc(release["publishedAt"])}">{date}</time></div>'
            f'<div class="release-notes">{notes}</div>'
            f'<div class="release-actions">{primary}{secondary}<span class="release-size">{esc(download["name"])} · {esc(size)}</span></div>'
            f'</article>'
        )
    cards_html = "".join(cards) if cards else f'<p class="release-empty">{empty}</p>'
    github_url = f"https://github.com/{ctx['config']['owner']}/{ctx['config']['repo']}/releases"
    body = f"""
<div class="container releases-main">
  <header class="releases-hero">
    <span class="kicker">{kicker}</span>
    <h1>{h1}</h1>
    <p>{intro}</p>
  </header>
  <div class="release-list">{cards_html}</div>
  <p class="gallery-note" style="text-align:left;margin-top:26px"><a class="api-inline-link" href="{github_url}" target="_blank" rel="noopener noreferrer">{github_label} ↗</a></p>
</div>
"""
    return render_shell(
        ctx,
        lang=lang,
        page_path=page_path,
        title=title,
        description=description,
        body=body,
        active="changelog",
        page_class="page-releases",
        switch_route=ROUTES[OTHER_LANG[lang]]["releases"],
        canonical_route=route,
    )


def render_404(ctx: dict) -> str:
    page_path = "404.html"
    body = """
<div class="container">
  <section class="not-found">
    <span class="not-code">ERROR 404 / LOST IN THE WARP</span>
    <h1>This page drifted<br>off the chart.</h1>
    <p>The link may be old, or the page has moved. Head back to the launch deck, browse the documentation, or jump to the changelog.</p>
    <div class="hero-actions">
      <a class="btn btn-primary btn-large" href="./">Back to home</a>
      <a class="btn btn-outline btn-large" href="docs/">Open documentation</a>
      <a class="btn btn-outline btn-large" href="releases/">Changelog</a>
    </div>
  </section>
</div>
"""
    return render_shell(
        ctx,
        lang="en",
        page_path=page_path,
        title="Page not found — Mourningstar Launcher",
        description="The requested page could not be found.",
        body=body,
        page_class="page-not-found",
        switch_route=ROUTES["zh"]["home"],
        canonical_route="",
    )


# ---------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------

def write_text(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")


def write_json(path: Path, payload: object) -> None:
    write_text(path, json.dumps(payload, ensure_ascii=False, indent=2) + "\n")


def prepare_output(output: Path) -> None:
    resolved = output.resolve()
    root = REPO_ROOT.resolve()
    website = WEBSITE_DIR.resolve()
    protected = [root, website, root / "docs", root / ".git", root / ".github"]
    if resolved == resolved.parent or resolved in protected or website in resolved.parents:
        raise SystemExit(f"refusing to clean unsafe output directory: {resolved}")
    if resolved.exists():
        shutil.rmtree(resolved)
    resolved.mkdir(parents=True, exist_ok=True)


def build_sitemap(ctx: dict, generated_date: str) -> str:
    config = ctx["config"]
    routes = [
        ("", "weekly", "1.0"),
        ("zh/", "weekly", "0.9"),
        ("docs/", "weekly", "0.8"),
        ("zh/docs/", "weekly", "0.8"),
        ("releases/", "weekly", "0.6"),
        ("zh/releases/", "weekly", "0.6"),
    ]
    for slug in DOC_ORDER:
        priority = "0.8" if slug in ("features", "api") else "0.7"
        routes.append((doc_route("en", slug), "monthly", priority))
        routes.append((doc_route("zh", slug), "monthly", priority))
    lines = ['<?xml version="1.0" encoding="UTF-8"?>', '<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">']
    for route, changefreq, priority in routes:
        lines.append(
            f"  <url><loc>{esc(absolute_url(config, route))}</loc><lastmod>{generated_date}</lastmod>"
            f"<changefreq>{changefreq}</changefreq><priority>{priority}</priority></url>"
        )
    lines.append("</urlset>")
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", default=str(REPO_ROOT / "_site"), help="output directory (default: <repo>/_site)")
    parser.add_argument("--offline", action="store_true", help="build from website/data/releases.snapshot.json instead of GitHub")
    parser.add_argument("--release-json", help="use a specific GitHub Releases JSON file")
    args = parser.parse_args()

    config = load_config()
    generated_at = datetime.now(timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z")
    raw = load_raw_releases(args, config)
    releases = collect_releases(raw, config, generated_at)
    latest = releases[0]
    ctx = {
        "config": config,
        "site_url": config["siteUrl"],
        "releases": releases,
        "latest": latest,
        "generated_at": generated_at,
    }

    output = Path(args.output)
    if not output.is_absolute():
        output = REPO_ROOT / output
    prepare_output(output)

    # Static files bundled with the site.
    shutil.copytree(WEBSITE_DIR / "assets", output / "assets", dirs_exist_ok=True)
    license_path = REPO_ROOT / "LICENSE"
    if license_path.exists():
        (output / "assets").mkdir(parents=True, exist_ok=True)
        shutil.copyfile(license_path, output / "assets" / "LICENSE.txt")

    # Static update API.  /api/latest.json is the friendly alias; /api/v1 is
    # the versioned contract documented in docs/API.md.
    write_json(output / "api" / "latest.json", latest)
    write_json(output / "api" / "v1" / "latest.json", latest)
    write_json(output / "api" / "releases.json", {
        "schemaVersion": 1,
        "generatedAt": generated_at,
        "releases": releases,
    })
    write_json(output / "api" / "v1" / "releases.json", {
        "schemaVersion": 1,
        "generatedAt": generated_at,
        "releases": releases,
    })

    # HTML pages.
    write_text(output / "index.html", render_home(ctx, "en"))
    write_text(output / "zh" / "index.html", render_home(ctx, "zh"))
    write_text(output / "docs" / "index.html", render_docs_index(ctx, "en"))
    write_text(output / "zh" / "docs" / "index.html", render_docs_index(ctx, "zh"))
    for lang in ("en", "zh"):
        for slug in DOC_ORDER:
            page_path = doc_route(lang, slug) + "index.html"
            write_text(output / page_path, render_doc_page(ctx, lang, slug))
        write_text(output / ROUTES[lang]["releases"] / "index.html", render_releases(ctx, lang))
    write_text(output / "404.html", render_404(ctx))

    # Small site-level metadata.
    generated_date = generated_at[:10]
    write_text(output / "sitemap.xml", build_sitemap(ctx, generated_date))
    write_text(output / "robots.txt", f"User-agent: *\nAllow: /\n\nSitemap: {absolute_url(config, 'sitemap.xml')}\n")
    write_text(output / ".nojekyll", "")

    print(f"Built {len(releases)} release(s) into {output}")
    print(f"Latest: {latest['tag']} · {latest['download']['name']} · {format_bytes(latest['download']['size'])}")
    print(f"API:    {latest['download']['directUrl']}")
    print(f"Mirror: {latest['download']['acceleratedUrl']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
