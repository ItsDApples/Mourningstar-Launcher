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

#[tauri::command]
fn set_window_icon(app: tauri::AppHandle, rgba: Vec<u8>, width: u32, height: u32) -> Result<(), String> {
    if width == 0 || height == 0 || rgba.len() as u64 != width as u64 * height as u64 * 4 {
        return Err("invalid icon RGBA payload".to_string());
    }
    let icon = tauri::image::Image::new_owned(rgba, width, height);
    let window = app.get_webview_window("main").ok_or_else(|| "main window not found".to_string())?;
    window.set_icon(icon).map_err(|e| e.to_string())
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
            nexus::nexus_browser_download_url,
            set_window_icon
        ])
        .run(tauri::generate_context!())
        .expect("error while running Darktide Mod Manager");
}
