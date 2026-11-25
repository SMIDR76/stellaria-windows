#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod diagnostics;
mod foreground;
mod installation;
mod tray;
mod update;

use std::io::{Read, Seek, SeekFrom};
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::Command;

use serde::Serialize;
use tauri::ipc::Response;
use tauri::Emitter;
use winreg::enums::HKEY_CURRENT_USER;
use winreg::RegKey;

const CREATE_NO_WINDOW: u32 = 0x0800_0000;
const HELPER: &str = "stellaria-helper.exe";
const HELPER_VERBS: [&str; 6] = ["start", "restore-shell", "install", "uninstall", "shutdown", "unblock"];
const LINK_PREFIX: &str = "stellaria://";
const SETTINGS_LINKS: [&str; 1] = ["ms-settings:appsfeatures"];
const LOG_BYTES: u64 = 96 * 1024;
const MAX_WALLPAPER: u64 = 64 * 1024 * 1024;
const WALLPAPER_TYPES: [&str; 6] = ["jpg", "jpeg", "png", "bmp", "webp", "gif"];

#[derive(Serialize)]
struct Runtime {
    port: u16,
    token: String,
}

fn environment(name: &str) -> PathBuf {
    PathBuf::from(std::env::var_os(name).unwrap_or_default())
}

fn binaries(app: Option<&Path>, profile: &Path) -> PathBuf {
    app.and_then(Path::parent)
        .filter(|folder| folder.join(HELPER).is_file())
        .map(Path::to_path_buf)
        .unwrap_or_else(|| profile.join(".stellaria").join("bin"))
}

fn binaries_directory() -> PathBuf {
    binaries(std::env::current_exe().ok().as_deref(), &environment("USERPROFILE"))
}

fn helper_path() -> PathBuf {
    binaries_directory().join(HELPER)
}

fn app_directory() -> PathBuf {
    let binaries = binaries_directory();
    if binaries.file_name().is_some_and(|name| name.eq_ignore_ascii_case("bin")) {
        binaries.parent().map(Path::to_path_buf).unwrap_or(binaries)
    } else {
        binaries
    }
}

fn run_helper(verb: &str) -> Result<i32, String> {
    if !HELPER_VERBS.contains(&verb) {
        return Err("unknown-verb".into());
    }
    let path = helper_path();
    if !path.exists() {
        return Err("helper-missing".into());
    }
    Command::new(path)
        .arg(format!("--{verb}"))
        .creation_flags(CREATE_NO_WINDOW)
        .status()
        .map(|status| status.code().unwrap_or(-1))
        .map_err(|error| error.to_string())
}

#[tauri::command]
fn runtime() -> Result<Runtime, String> {
    let path = environment("LOCALAPPDATA").join("Stellaria").join("launcher.json");
    let text = std::fs::read_to_string(&path).map_err(|_| "helper-offline".to_string())?;
    let value: serde_json::Value = serde_json::from_str(&text).map_err(|error| error.to_string())?;
    let port = value["port"].as_u64().filter(|port| (47610..=47619).contains(port)).ok_or("helper-offline")?;
    let token = value["token"].as_str().filter(|token| token.len() == 64).ok_or("helper-offline")?;
    Ok(Runtime { port: port as u16, token: token.to_string() })
}

#[tauri::command]
async fn helper(verb: String) -> Result<i32, String> {
    tauri::async_runtime::spawn_blocking(move || run_helper(&verb)).await.map_err(|error| error.to_string())?
}

#[tauri::command]
async fn installation() -> Result<installation::Installation, String> {
    tauri::async_runtime::spawn_blocking(installation::detect).await.map_err(|error| error.to_string())
}

#[tauri::command]
async fn install_zebar() -> Result<i32, String> {
    tauri::async_runtime::spawn_blocking(installation::install_zebar).await.map_err(|error| error.to_string())?
}

#[tauri::command]
fn open_folder(target: String) -> Result<(), String> {
    let path = installation::folder(&target).ok_or("unknown-folder")?;
    if !path.is_dir() {
        return Err("folder-missing".into());
    }
    Command::new(environment("WINDIR").join("explorer.exe")).arg(path).spawn().map(|_| ()).map_err(|error| error.to_string())
}

#[tauri::command]
fn open_external(url: String) -> Result<(), String> {
    let allowed = SETTINGS_LINKS.contains(&url.as_str())
        || (url.starts_with("https://") && url.len() < 512 && !url.chars().any(|c| c.is_whitespace() || c == '"' || c == '^' || c == '&'));
    if !allowed {
        return Err("refused".into());
    }
    Command::new("rundll32.exe")
        .args(["url.dll,FileProtocolHandler", &url])
        .creation_flags(CREATE_NO_WINDOW)
        .spawn()
        .map(|_| ())
        .map_err(|error| error.to_string())
}

#[tauri::command]
async fn diagnostic_report() -> Result<String, String> {
    tauri::async_runtime::spawn_blocking(diagnostics::report).await.map_err(|error| error.to_string())
}

#[tauri::command]
fn initial_link() -> Option<String> {
    std::env::args().find(|argument| argument.starts_with(LINK_PREFIX))
}

#[tauri::command]
fn log_tail(lines: usize) -> Result<Vec<String>, String> {
    let path = environment("LOCALAPPDATA").join("Stellaria").join("logs").join("helper.log");
    let mut file = std::fs::File::open(path).map_err(|_| "log-missing".to_string())?;
    let length = file.metadata().map_err(|error| error.to_string())?.len();
    file.seek(SeekFrom::Start(length.saturating_sub(LOG_BYTES))).map_err(|error| error.to_string())?;
    let mut bytes = Vec::new();
    file.read_to_end(&mut bytes).map_err(|error| error.to_string())?;
    let text = String::from_utf8_lossy(&bytes);
    let all: Vec<&str> = text.lines().filter(|line| !line.trim().is_empty()).collect();
    let skip = all.len().saturating_sub(lines.min(400));
    Ok(all[skip..].iter().map(|line| line.to_string()).collect())
}

#[tauri::command]
async fn wallpaper() -> Result<Response, String> {
    tauri::async_runtime::spawn_blocking(|| {
        let desktop = RegKey::predef(HKEY_CURRENT_USER).open_subkey(r"Control Panel\Desktop").map_err(|_| "no-wallpaper".to_string())?;
        let path: String = desktop.get_value("WallPaper").map_err(|_| "no-wallpaper".to_string())?;
        let path = PathBuf::from(path);
        let extension = path.extension().and_then(|value| value.to_str()).unwrap_or_default().to_ascii_lowercase();
        let size = std::fs::metadata(&path).map_err(|_| "no-wallpaper".to_string())?.len();
        if !WALLPAPER_TYPES.contains(&extension.as_str()) || size > MAX_WALLPAPER {
            return Err("no-wallpaper".to_string());
        }
        std::fs::read(&path).map(Response::new).map_err(|_| "no-wallpaper".to_string())
    })
    .await
    .map_err(|error| error.to_string())?
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_single_instance::init(|app, arguments, _| {
            tray::reveal(app, None);
            if let Some(link) = arguments.into_iter().find(|argument| argument.starts_with(LINK_PREFIX)) {
                let _ = app.emit("deep-link", link);
            }
        }))
        .manage(update::UpdateState::default())
        .setup(|app| {
            tray::create(app.handle())?;
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            runtime,
            helper,
            installation,
            install_zebar,
            open_folder,
            open_external,
            initial_link,
            log_tail,
            diagnostic_report,
            wallpaper,
            tray::tray_labels,
            update::check_update,
            update::download_update,
            update::install_update,
            update::installed,
            update::release_notes,
            foreground::present_window
        ])
        .run(tauri::generate_context!())
        .expect("Stellaria could not start");
}

#[cfg(test)]
mod tests {
    use super::*;

    fn folder(name: &str) -> PathBuf {
        let path = std::env::temp_dir().join(format!("stellaria-test-{}-{name}", std::process::id()));
        let _ = std::fs::remove_dir_all(&path);
        std::fs::create_dir_all(path.join("bin")).unwrap();
        path
    }

    #[test]
    fn the_helper_next_to_the_app_is_used_wherever_it_is_installed() {
        let root = folder("custom");
        let bin = root.join("bin");
        std::fs::write(bin.join(HELPER), b"").unwrap();
        assert_eq!(binaries(Some(&bin.join("stellaria-launcher.exe")), &root), bin);
        std::fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn the_default_folder_is_used_when_no_helper_is_next_to_the_app() {
        let root = folder("default");
        let expected = root.join(".stellaria").join("bin");
        assert_eq!(binaries(Some(&root.join("bin").join("stellaria-launcher.exe")), &root), expected);
        assert_eq!(binaries(None, &root), expected);
        std::fs::remove_dir_all(root).unwrap();
    }
}
