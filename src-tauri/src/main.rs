#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod host;

use std::sync::Mutex;

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_shell::init())
        .manage(Mutex::new(host::Host::default()))
        .invoke_handler(tauri::generate_handler![host::dmm_call])
        .run(tauri::generate_context!())
        .expect("error while running Darktide Mod Manager");
}
