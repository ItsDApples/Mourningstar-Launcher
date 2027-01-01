//! Nexus 网页登录辅助：在应用自己的 WebView2 窗口里打开 Nexus 官网，用户登录后从共享 WebView2 会话读取 Cookie。
//! 不读取 Edge/Chrome 的浏览器 Cookie 数据库，也不依赖浏览器扩展。

use serde_json::Value;
use tauri::{AppHandle, Manager, WebviewUrl, WebviewWindowBuilder};

#[tauri::command]
pub fn nexus_login(app: AppHandle) -> Result<bool, String> {
    if let Some(win) = app.get_webview_window("nexus-login") {
        let _ = win.show();
        let _ = win.set_focus();
        return Ok(true);
    }
    let url = url::Url::parse("https://www.nexusmods.com/").map_err(|e| e.to_string())?;
    // 注意：不要在第二个 WebView2 窗口上设置不同的 additional_browser_args。
    // 主窗口与登录窗口必须共用同一套 WebView2 环境选项，否则 Windows 可能返回
    // HRESULT 0x8007139F（组或资源的状态不正确）。网络代理由后端及 hosts 中转处理。
    WebviewWindowBuilder::new(&app, "nexus-login", WebviewUrl::External(url))
        .title("登录 Nexus Mods · 登录完成后回到主窗口")
        .inner_size(1080.0, 780.0)
        .min_inner_size(760.0, 560.0)
        .center()
        .build()
        .map_err(|e| format!("打开登录窗口失败: {e}"))?;
    Ok(true)
}

/// 读取主 WebView 的 Nexus 会话 Cookie（登录窗口与主窗口共享同一 WebView2 数据目录）。
/// Windows 上同步读取 Cookie 可能死锁，这里放到 blocking 线程池并走 async 命令。
#[tauri::command]
pub async fn nexus_read_cookie(app: AppHandle) -> Result<Value, String> {
    let window_open = app.get_webview_window("nexus-login").is_some();
    let result = tauri::async_runtime::spawn_blocking(move || -> Result<Option<String>, String> {
        let url = url::Url::parse("https://www.nexusmods.com/").map_err(|e| e.to_string())?;
        let webview = app
            .get_webview_window("main")
            .ok_or_else(|| "主 WebView 不存在".to_string())?;
        let cookies = webview
            .cookies_for_url(url)
            .map_err(|e| format!("读取 WebView Cookie 失败: {e}"))?;
        let has_session = cookies
            .iter()
            .any(|c| c.name() == "nexusmods_session" && !c.value().is_empty());
        if !has_session {
            return Ok(None);
        }
        let header = cookies
            .iter()
            .filter(|c| !c.name().is_empty() && !c.value().is_empty())
            .map(|c| format!("{}={}", c.name(), c.value()))
            .collect::<Vec<_>>()
            .join("; ");
        Ok(if header.is_empty() { None } else { Some(header) })
    })
    .await
    .map_err(|e| format!("读取 Cookie 任务失败: {e}"))??;
    Ok(serde_json::json!({ "cookie": result, "windowOpen": window_open }))
}

#[tauri::command]
pub fn nexus_close_login(app: AppHandle) -> bool {
    if let Some(win) = app.get_webview_window("nexus-login") {
        let _ = win.close();
    }
    true
}
