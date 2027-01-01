#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod host;
mod nexus;

use std::sync::Mutex;

#[tauri::command]
fn pick_folder() -> Option<String> {
    rfd::FileDialog::new()
        .set_title("选择暗潮游戏目录（包含 bundle 或 mods 的那一层）")
        .pick_folder()
        .map(|p| p.to_string_lossy().to_string())
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_shell::init())
        .manage(Mutex::new(host::Host::default()))
        .invoke_handler(tauri::generate_handler![
            host::dmm_call,
            pick_folder,
            nexus::nexus_login,
            nexus::nexus_read_cookie,
            nexus::nexus_close_login,
            nexus::nexus_browser_download_url
        ])
        .run(tauri::generate_context!())
        .expect("error while running Darktide Mod Manager");
}
