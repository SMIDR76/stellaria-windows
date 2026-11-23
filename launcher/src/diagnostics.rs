use std::ffi::c_void;
use std::fmt::Write as _;
use std::path::PathBuf;

use windows_sys::Win32::Foundation::{LPARAM, RECT};
use windows_sys::Win32::Graphics::Gdi::{EnumDisplayMonitors, GetMonitorInfoW, HDC, HMONITOR, MONITORINFO};
use windows_sys::Win32::UI::HiDpi::{GetDpiForMonitor, MDT_EFFECTIVE_DPI};
use windows_sys::Win32::UI::WindowsAndMessaging::{FindWindowExW, GetWindowRect, IsWindowVisible};
use winreg::enums::HKEY_LOCAL_MACHINE;
use winreg::RegKey;

use crate::{environment, installation};

const PRIMARY: u32 = 1;

struct Tool {
    name: &'static str,
    processes: &'static [&'static str],
    folders: &'static [&'static str],
}

const TOOLS: &[Tool] = &[
    Tool { name: "ExplorerPatcher", processes: &["ep_dwm.exe", "ep_weather_host.exe"], folders: &["ExplorerPatcher"] },
    Tool { name: "StartAllBack", processes: &["startallbackcfg.exe"], folders: &["StartAllBack"] },
    Tool { name: "Windhawk", processes: &["windhawk.exe"], folders: &["Windhawk"] },
    Tool { name: "Start11", processes: &["start11srv.exe", "start11.exe"], folders: &["Stardock\\Start11"] },
    Tool { name: "TranslucentTB", processes: &["translucenttb.exe"], folders: &[] },
    Tool { name: "RoundedTB", processes: &["roundedtb.exe"], folders: &[] },
    Tool { name: "TaskbarX", processes: &["taskbarx.exe"], folders: &[] },
    Tool { name: "YASB", processes: &["yasb.exe"], folders: &[] },
    Tool { name: "Seelen UI", processes: &["seelen-ui.exe", "slu-service.exe"], folders: &[] },
    Tool { name: "GlazeWM", processes: &["glazewm.exe"], folders: &[] },
    Tool { name: "komorebi", processes: &["komorebi.exe"], folders: &[] },
    Tool { name: "Rainmeter", processes: &["rainmeter.exe"], folders: &[] },
    Tool { name: "Nexus Dock", processes: &["nexus.exe"], folders: &[] },
];

struct Screen {
    width: i32,
    height: i32,
    scale: u32,
    primary: bool,
}

fn windows_version() -> String {
    let Ok(key) = RegKey::predef(HKEY_LOCAL_MACHINE).open_subkey(r"SOFTWARE\Microsoft\Windows NT\CurrentVersion") else {
        return "unknown".into();
    };
    let read = |name: &str| key.get_value::<String, _>(name).unwrap_or_default();
    let build: u32 = read("CurrentBuild").parse().unwrap_or(0);
    let revision: u32 = key.get_value("UBR").unwrap_or(0);
    let product = read("ProductName").replace("Windows 10", if build >= 22000 { "Windows 11" } else { "Windows 10" });
    format!("{product} {} (build {build}.{revision})", read("DisplayVersion"))
}

unsafe extern "system" fn collect(monitor: HMONITOR, _: HDC, _: *mut RECT, data: LPARAM) -> i32 {
    let screens = unsafe { &mut *(data as *mut Vec<Screen>) };
    let mut info: MONITORINFO = unsafe { std::mem::zeroed() };
    info.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
    if unsafe { GetMonitorInfoW(monitor, &mut info) } == 0 {
        return 1;
    }
    let (mut dpi_x, mut dpi_y) = (96u32, 96u32);
    let scale = if unsafe { GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, &mut dpi_x, &mut dpi_y) } == 0 { dpi_x * 100 / 96 } else { 100 };
    screens.push(Screen {
        width: info.rcMonitor.right - info.rcMonitor.left,
        height: info.rcMonitor.bottom - info.rcMonitor.top,
        scale,
        primary: info.dwFlags & PRIMARY != 0,
    });
    1
}

fn screens() -> Vec<Screen> {
    let mut screens: Vec<Screen> = Vec::new();
    unsafe {
        EnumDisplayMonitors(std::ptr::null_mut(), std::ptr::null(), Some(collect), &mut screens as *mut Vec<Screen> as LPARAM);
    }
    screens
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

fn taskbars() -> (usize, usize) {
    let (mut total, mut shown) = (0, 0);
    for class in ["Shell_TrayWnd", "Shell_SecondaryTrayWnd"] {
        let name = wide(class);
        let mut window: *mut c_void = std::ptr::null_mut();
        loop {
            window = unsafe { FindWindowExW(std::ptr::null_mut(), window, name.as_ptr(), std::ptr::null()) };
            if window.is_null() {
                break;
            }
            total += 1;
            let mut rect: RECT = unsafe { std::mem::zeroed() };
            unsafe { GetWindowRect(window, &mut rect) };
            if unsafe { IsWindowVisible(window) } != 0 && rect.right - rect.left > 4 && rect.bottom - rect.top > 4 {
                shown += 1;
            }
        }
    }
    (total, shown)
}

fn tools(processes: &[String]) -> Vec<&'static str> {
    let roots: Vec<PathBuf> = ["ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA"]
        .iter()
        .map(|name| environment(name))
        .chain(std::iter::once(environment("LOCALAPPDATA").join("Programs")))
        .collect();
    TOOLS
        .iter()
        .filter(|tool| {
            tool.processes.iter().any(|name| processes.iter().any(|running| running == name))
                || tool.folders.iter().any(|folder| roots.iter().any(|root| root.join(folder).is_dir()))
        })
        .map(|tool| tool.name)
        .collect()
}

fn zebar_packs() -> Vec<String> {
    let Ok(text) = std::fs::read_to_string(installation::zebar_settings()) else { return Vec::new() };
    let Ok(value) = serde_json::from_str::<serde_json::Value>(text.trim_start_matches('\u{feff}')) else { return Vec::new() };
    let mut packs: Vec<String> = Vec::new();
    for entry in value["startupConfigs"].as_array().into_iter().flatten() {
        let pack = entry["pack"].as_str().unwrap_or("?");
        let widget = entry["widget"].as_str().unwrap_or("?");
        if pack != "stellaria" {
            packs.push(format!("{pack}/{widget}"));
        }
    }
    packs
}

fn component(value: &serde_json::Value) -> String {
    if !value["present"].as_bool().unwrap_or(false) {
        return "missing".into();
    }
    let version = value["version"].as_str().unwrap_or("?");
    match value["path"].as_str() {
        Some(path) => format!("{version} ({path})"),
        None => version.to_string(),
    }
}

fn private(text: String) -> String {
    let profile = environment("USERPROFILE").display().to_string();
    if profile.len() < 4 {
        return text;
    }
    let mut result = text.replace(&profile, "%USERPROFILE%");
    if !profile.is_ascii() || !result.is_ascii() {
        return result;
    }
    let lower = profile.to_ascii_lowercase();
    while let Some(index) = result.to_ascii_lowercase().find(&lower) {
        result.replace_range(index..index + profile.len(), "%USERPROFILE%");
    }
    result
}

pub fn report() -> String {
    let processes = installation::running_processes();
    let install = serde_json::to_value(installation::detect()).unwrap_or_default();
    let mut text = String::new();
    let _ = writeln!(text, "Stellaria diagnostic report");
    let _ = writeln!(text, "- App: {}", component(&install["launcher"]));
    let _ = writeln!(text, "- Windows: {}", windows_version());
    let list = screens();
    let described: Vec<String> = list
        .iter()
        .map(|screen| format!("{}x{} at {}%{}", screen.width, screen.height, screen.scale, if screen.primary { " (primary)" } else { "" }))
        .collect();
    let _ = writeln!(text, "- Screens: {} ({})", list.len(), described.join(", "));
    let _ = writeln!(
        text,
        "- Helper: {}, {}",
        component(&install["helper"]),
        if install["helperRunning"].as_bool().unwrap_or(false) { "running" } else { "not running" }
    );
    let _ = writeln!(
        text,
        "- Zebar: {}, {}",
        component(&install["zebar"]),
        if install["zebarRunning"].as_bool().unwrap_or(false) { "running" } else { "not running" }
    );
    let _ = writeln!(text, "- Widget pack: {}", component(&install["pack"]));
    let tasks = install["tasks"].as_array().map(|tasks| tasks.iter().filter(|task| task.as_bool() == Some(true)).count()).unwrap_or(0);
    let _ = writeln!(text, "- Logon tasks: {tasks} of 3");
    let (total, shown) = taskbars();
    let _ = writeln!(text, "- Windows taskbar: {shown} of {total} visible");
    let others = zebar_packs();
    let _ = writeln!(text, "- Other Zebar widgets: {}", if others.is_empty() { "none".to_string() } else { others.join(", ") });
    let found = tools(&processes);
    let _ = writeln!(text, "- Desktop tools: {}", if found.is_empty() { "none found".to_string() } else { found.join(", ") });
    let stale: Vec<&str> = [".caelestia"].into_iter().filter(|name| environment("USERPROFILE").join(name).is_dir()).collect();
    if !stale.is_empty() {
        let _ = writeln!(text, "- Old install folders: {}", stale.join(", "));
    }
    private(text)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_report_names_every_section() {
        let text = report();
        for label in ["App:", "Windows:", "Screens:", "Helper:", "Zebar:", "Widget pack:", "Logon tasks:", "Windows taskbar:", "Other Zebar widgets:", "Desktop tools:"] {
            assert!(text.contains(label), "{label} is missing from\n{text}");
        }
        assert!(!text.contains(&environment("USERPROFILE").display().to_string()));
    }
}
