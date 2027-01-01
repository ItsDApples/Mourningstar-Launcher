#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod host;
mod nexus;

use std::sync::Mutex;
use tauri::Manager;

#[tauri::command]
fn pick_folder() -> Option<String> {
    rfd::FileDialog::new()
        .set_title("选择暗潮游戏目录（包含 bundle 或 mods 的那一层）")
        .pick_folder()
        .map(|p| p.to_string_lossy().to_string())
}

fn main() {
    tauri::Builder::default()
        .manage(nexus::NxmQueue::default())
        .plugin(tauri_plugin_single_instance::init(|app, argv, _cwd| {
            nexus::enqueue_nxm_args(app, argv);
        }))
        .plugin(tauri_plugin_shell::init())
        .manage(Mutex::new(host::Host::default()))
        .setup(|app| {
            nexus::enqueue_nxm_args(app.handle(), std::env::args().skip(1).collect());
            nexus::register_nxm_handler();
            // 启动时直接用固定蓝色的徽记设置主窗口/任务栏图标，不依赖前端加载或当前主题，避免首次打开时图标空白。
            if let Some(window) = app.get_webview_window("main") {
                let icon = tauri::image::Image::new_owned(
                    include_bytes!("../icons/window-icon-64.rgba").to_vec(),
                    64,
                    64,
                );
                let _ = window.set_icon(icon);
            }
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            host::dmm_call,
            pick_folder,
            nexus::nexus_login,
            nexus::nexus_read_cookie,
            nexus::nexus_close_login,
            nexus::nexus_browser_download_url,
            nexus::nexus_take_nxm_links
        ])
        .run(tauri::generate_context!())
        .expect("error while running Mourningstar Launcher");
}
