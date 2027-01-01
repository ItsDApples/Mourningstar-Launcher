//! Nexus 网页登录辅助：在应用自己的 WebView2 窗口里打开 Nexus 官网，用户登录后从共享 WebView2 会话读取 Cookie。
//! 不读取 Edge/Chrome 的浏览器 Cookie 数据库，也不依赖浏览器扩展。

use serde_json::Value;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};
use tauri::{AppHandle, Manager, WebviewUrl, WebviewWindow, WebviewWindowBuilder};

/// 单实例模式下由 `nxm://` 回调传入、等待前端领取的下载链接。
#[derive(Default)]
pub struct NxmQueue(pub Mutex<Vec<String>>);

pub fn enqueue_nxm_args<R: tauri::Runtime>(app: &tauri::AppHandle<R>, argv: Vec<String>) {
    let queue = app.state::<NxmQueue>();
    let Ok(mut items) = queue.0.lock() else { return; };
    for arg in argv {
        if arg.to_ascii_lowercase().starts_with("nxm://") && !items.contains(&arg) {
            items.push(arg);
        }
    }
}

#[tauri::command]
pub fn nexus_take_nxm_links(queue: tauri::State<'_, NxmQueue>) -> Vec<String> {
    let mut items = queue.0.lock().unwrap_or_else(|e| e.into_inner());
    std::mem::take(&mut *items)
}

/// 注册当前用户级的 `nxm://` 协议处理器（指向当前安装的可执行文件，不写系统级注册表）。
#[cfg(target_os = "windows")]
pub fn register_nxm_handler() {
    if let Ok(exe) = std::env::current_exe() {
        let exe = exe.to_string_lossy();
        let command = format!("\"{exe}\" \"%1\"");
        let _ = std::process::Command::new("reg")
            .args(["add", r"HKCU\Software\Classes\nxm", "/ve", "/d", "URL:NXM Protocol", "/f"])
            .output();
        let _ = std::process::Command::new("reg")
            .args(["add", r"HKCU\Software\Classes\nxm", "/v", "URL Protocol", "/d", "", "/f"])
            .output();
        let _ = std::process::Command::new("reg")
            .args(["add", r"HKCU\Software\Classes\nxm\shell\open\command", "/ve", "/d", command.as_str(), "/f"])
            .output();
    }
}

#[cfg(not(target_os = "windows"))]
pub fn register_nxm_handler() {}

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

async fn eval_js(win: &WebviewWindow, js: String) -> Result<String, String> {
    let (tx, rx) = tokio::sync::oneshot::channel::<String>();
    let tx = Arc::new(Mutex::new(Some(tx)));
    win.eval_with_callback(js, move |result| {
        if let Ok(mut guard) = tx.lock() {
            if let Some(sender) = guard.take() {
                let _ = sender.send(result);
            }
        }
    })
    .map_err(|e| e.to_string())?;
    match tokio::time::timeout(Duration::from_secs(4), rx).await {
        Ok(Ok(value)) => Ok(value),
        Ok(Err(_)) => Err("浏览器脚本回调已关闭".to_string()),
        Err(_) => Err("浏览器脚本执行超时".to_string()),
    }
}

fn decode_eval_result(raw: &str) -> String {
    let t = raw.trim();
    if t.starts_with('"') {
        serde_json::from_str::<String>(t).unwrap_or_else(|_| t.to_string())
    } else {
        t.to_string()
    }
}

/// 在应用自己的 WebView2 隐藏辅助窗口中打开 Nexus Mod 文件页，用真实浏览器上下文（浏览器 UA、Cookie、Cloudflare 通过后的会话）
/// 调用 GenerateDownloadUrl，返回可直接下载的 Nexus 直链。若页面出现 Cloudflare 人机验证，窗口会自动显示供用户完成验证；成功后隐藏。
#[tauri::command]
pub async fn nexus_browser_download_url(
    app: AppHandle,
    page_url: String,
    game_id: String,
    file_id: i64,
) -> Result<String, String> {
    if !game_id.chars().all(|c| c.is_ascii_digit()) || game_id.is_empty() {
        return Err("无效的 game_id".to_string());
    }
    let url = url::Url::parse(&page_url).map_err(|e| format!("无效的 Nexus 页面地址: {e}"))?;
    let host = url.host_str().unwrap_or_default().to_lowercase();
    if url.scheme() != "https"
        || !(host == "nexusmods.com" || host.ends_with(".nexusmods.com"))
    {
        return Err("只允许从 Nexus 官方 HTTPS 页面获取下载链接".to_string());
    }
    let win = match app.get_webview_window("nexus-fetch") {
        Some(w) => w,
        None => WebviewWindowBuilder::new(&app, "nexus-fetch", WebviewUrl::External(url.clone()))
            .title("Nexus 下载直链")
            .inner_size(1000.0, 760.0)
            .visible(false)
            .build()
            .map_err(|e| format!("创建 Nexus 下载浏览器窗口失败: {e}"))?,
    };
    let _ = win.navigate(url.clone());
    let fetch_js = format!(
        r#"(function(){{try{{if(document.readyState!=='complete'||window.__dmmFetchBusy)return;window.__dmmFetchBusy=true;window.__dmmFetchResult=null;var body=new URLSearchParams({{fid:'{file_id}',game_id:'{game_id}'}}).toString();fetch('/Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl',{{method:'POST',credentials:'include',headers:{{'Content-Type':'application/x-www-form-urlencoded; charset=UTF-8','X-Requested-With':'XMLHttpRequest','Accept':'application/json, text/javascript, */*; q=0.01'}},body:body}}).then(async function(r){{var text=await r.text();var data=null;try{{data=JSON.parse(text);}}catch(e){{}}window.__dmmFetchResult={{status:r.status,url:(data&&typeof data.url==='string')?data.url:'',message:(data&&data.message)?String(data.message).slice(0,200):'',challenge:/Just a moment|cf-challenge|challenge-platform|Enable JavaScript and cookies|Verify you are human/i.test(text)}};}}).catch(function(e){{window.__dmmFetchResult={{status:0,url:'',message:String(e),challenge:false}};}}).finally(function(){{window.__dmmFetchBusy=false;}});}}catch(e){{window.__dmmFetchBusy=false;window.__dmmFetchResult={{status:0,url:'',message:String(e),challenge:false}};}}}})();"#
    );
    let state_js = "JSON.stringify({ready:document.readyState,host:location.host,title:document.title,result:window.__dmmFetchResult||null})".to_string();
    let started = Instant::now();
    let mut shown = false;
    let mut last_message = "尚未获得下载链接".to_string();
    loop {
        if started.elapsed() > Duration::from_secs(100) {
            let _ = win.hide();
            return Err(format!("获取 Nexus 下载链接超时：{last_message}"));
        }
        if app.get_webview_window("nexus-fetch").is_none() {
            return Err("Nexus 下载浏览器窗口已关闭".to_string());
        }
        let _ = eval_js(&win, fetch_js.clone()).await;
        tokio::time::sleep(Duration::from_millis(900)).await;
        let Ok(raw_state) = eval_js(&win, state_js.clone()).await else { continue; };
        let decoded = decode_eval_result(&raw_state);
        let Ok(state) = serde_json::from_str::<Value>(&decoded) else { continue; };
        let Some(result) = state.get("result").filter(|r| !r.is_null()) else { continue; };
        let status = result.get("status").and_then(|v| v.as_i64()).unwrap_or(0);
        let url_text = result.get("url").and_then(|v| v.as_str()).unwrap_or("");
        let challenge = result.get("challenge").and_then(|v| v.as_bool()).unwrap_or(false);
        if status == 200 && !url_text.is_empty() {
            let Ok(download_url) = url::Url::parse(url_text) else {
                last_message = "Nexus 返回的下载链接格式无效".to_string();
                continue;
            };
            let dh = download_url.host_str().unwrap_or_default().to_lowercase();
            let allowed = download_url.scheme() == "https"
                && (dh == "nexusmods.com" || dh.ends_with(".nexusmods.com") || dh == "nexus-cdn.com" || dh.ends_with(".nexus-cdn.com"));
            if !allowed {
                last_message = "Nexus 返回了不在允许域名下的下载链接".to_string();
                continue;
            }
            let _ = win.hide();
            return Ok(download_url.to_string());
        }
        if status == 401 {
            last_message = "Nexus 登录会话已过期（HTTP 401）".to_string();
        } else if status == 403 || challenge {
            last_message = "Cloudflare 人机验证未完成（HTTP 403）".to_string();
            if !shown && started.elapsed() > Duration::from_secs(3) {
                let _ = win.show();
                let _ = win.set_focus();
                shown = true;
            }
        } else if !url_text.is_empty() || status != 0 {
            let message = result.get("message").and_then(|v| v.as_str()).unwrap_or("");
            last_message = format!("Nexus 接口返回 HTTP {status}{}", if message.is_empty() { String::new() } else { format!("：{message}") });
        }
    }
}
