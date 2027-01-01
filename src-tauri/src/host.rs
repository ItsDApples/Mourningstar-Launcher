//! Tauri ⇄ C# sidecar 桥。
//! Tauri 只负责窗口、WebView 与生命周期；所有业务逻辑都在 C# sidecar（Dmm.Host）里。
//! 通信协议：stdin/stdout 每行一个 JSON，`{id,method,params}` → `{id,ok,result|error}`。

use serde_json::Value;
use std::path::Path;
use std::sync::Mutex;
use tauri::{AppHandle, Manager, State};
use tauri_plugin_shell::process::{CommandChild, CommandEvent};
use tauri_plugin_shell::ShellExt;

#[derive(Default)]
pub struct Host {
    child: Option<CommandChild>,
    rx: Option<tokio::sync::mpsc::Receiver<CommandEvent>>,
    next_id: i64,
}

impl Host {
    fn copy_legacy_data_dir(src: &Path, dst: &Path) -> std::io::Result<()> {
        std::fs::create_dir_all(dst)?;
        for entry in std::fs::read_dir(src)? {
            let entry = entry?;
            let from = entry.path();
            let to = dst.join(entry.file_name());
            if from.is_dir() {
                Self::copy_legacy_data_dir(&from, &to)?;
            } else {
                std::fs::copy(&from, &to)?;
            }
        }
        Ok(())
    }

    fn reset(&mut self) {
        if let Some(child) = self.child.take() {
            let _ = child.kill();
        }
        self.rx = None;
    }

    fn start(&mut self, app: &AppHandle) -> Result<(), String> {
        let data_dir = app
            .path()
            .app_data_dir()
            .map_err(|e| format!("无法确定应用数据目录: {e}"))?;
        // 首次以新应用标识启动时，把旧数据目录里的设置/备份/Mod 库/会话迁移到新目录。
        // 旧目录只作为一次性迁移来源，之后不再读写，也不影响新目录里的 WebView2 数据。
        if !data_dir.exists() {
            if let Ok(base) = app.path().data_dir() {
                let legacy = base.join("com.itsdapples.darktide-mod-manager");
                if legacy.is_dir() {
                    let _ = Self::copy_legacy_data_dir(&legacy, &data_dir);
                }
            }
        }
        let _ = std::fs::create_dir_all(&data_dir);
        let resource_dir = app
            .path()
            .resource_dir()
            .map_err(|e| format!("无法确定资源目录: {e}"))?;
        let sidecar = app
            .shell()
            .sidecar("mourningstar-host")
            .map_err(|e| format!("找不到 mourningstar-host sidecar: {e}"))?
            .args([
                "--data-dir".to_string(),
                path_to_string(&data_dir),
                "--resource-dir".to_string(),
                path_to_string(&resource_dir),
            ]);
        let (rx, child) = sidecar
            .spawn()
            .map_err(|e| format!("启动 C# 后端失败: {e}"))?;
        self.child = Some(child);
        self.rx = Some(rx);
        Ok(())
    }

    fn call(&mut self, app: &AppHandle, method: &str, params: Value) -> Result<Value, String> {
        if self.child.is_none() {
            self.start(app)?;
        }
        let id = self.next_id;
        self.next_id += 1;
        let mut line = serde_json::to_string(&serde_json::json!({
            "id": id, "method": method, "params": params
        }))
        .map_err(|e| e.to_string())?;
        line.push('\n');
        {
            let child = self.child.as_mut().ok_or_else(|| "后端未运行".to_string())?;
            if let Err(e) = child.write(line.as_bytes()) {
                self.reset();
                return Err(format!("写入后端失败: {e}"));
            }
        }
        let terminal: &str = {
            let rx = self.rx.as_mut().ok_or_else(|| "后端输出通道不存在".to_string())?;
            loop {
                match rx.blocking_recv() {
                    Some(CommandEvent::Stdout(bytes)) => {
                        let text = String::from_utf8_lossy(&bytes);
                        let Ok(v) = serde_json::from_str::<Value>(text.trim()) else {
        eprintln!("[mourningstar-host] 非 JSON 输出: {text}");
                            continue;
                        };
                        if v.get("id").and_then(|x| x.as_i64()) != Some(id) {
                            continue;
                        }
                        let ok = v.get("ok").and_then(|x| x.as_bool()).unwrap_or(false);
                        return if ok {
                            Ok(v.get("result").cloned().unwrap_or(Value::Null))
                        } else {
                            Err(v.get("error")
                                .and_then(|x| x.as_str())
                                .unwrap_or("C# 后端返回错误")
                                .to_string())
                        };
                    }
                    Some(CommandEvent::Stderr(bytes)) => {
        eprintln!("[mourningstar-host] {}", String::from_utf8_lossy(&bytes));
                    }
        Some(CommandEvent::Error(err)) => eprintln!("[mourningstar-host] {err}"),
                    Some(CommandEvent::Terminated(_)) => break "后端进程已退出",
                    Some(_) => {}
                    None => break "后端输出通道已关闭",
                }
            }
        };
        self.reset();
        Err(terminal.to_string())
    }
}

fn path_to_string(p: &Path) -> String {
    p.to_string_lossy().to_string()
}

impl Drop for Host {
    fn drop(&mut self) {
        self.reset();
    }
}

/// 前端统一入口：`window.__TAURI__.core.invoke('dmm_call', { method, params })`。
/// 由于命令内部会阻塞等待 sidecar 返回，这里放到 blocking 线程池执行，避免卡住 UI 线程。
#[tauri::command]
pub async fn dmm_call(
    app: AppHandle,
    method: String,
    params: Option<Value>,
) -> Result<Value, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let state: State<'_, Mutex<Host>> = app.state();
        let mut host = state
            .lock()
            .map_err(|_| "后端状态锁已损坏，请重启应用".to_string())?;
        host.call(&app, &method, params.unwrap_or(Value::Null))
    })
    .await
    .map_err(|e| format!("后端任务异常: {e}"))?
}
