#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::process::{Command, Stdio};

#[cfg(windows)]
use std::os::windows::process::CommandExt;

/// Spawn helper that never shows a console window on Windows.
#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

fn command(program: &str) -> Command {
    let mut cmd = Command::new(program);
    #[cfg(windows)]
    cmd.creation_flags(CREATE_NO_WINDOW);
    cmd
}

/// Check if WebView2 Runtime is installed via its EdgeUpdate registry key.
#[tauri::command]
async fn check_webview2() -> Result<bool, String> {
    let reg_path = r"HKLM\SOFTWARE\Microsoft\EdgeUpdate\Clients\{EA32B935-BC57-47C0-9A5A-30C7C5DE8C17}";
    let output = command("reg")
        .arg("query")
        .arg(reg_path)
        .output()
        .map_err(|e| format!("Failed to query registry: {}", e))?;
    Ok(output.status.success())
}

/// Locate the .NET installer engine next to this executable.
fn find_installer() -> Option<std::path::PathBuf> {
    let exe = std::env::current_exe().ok()?;
    let parent = exe.parent()?;
    for candidate in [
        parent.join("installer").join("BirdsHunterInstaller.exe"),
        parent.join("BirdsHunterInstaller.exe"),
    ] {
        if candidate.exists() {
            return Some(candidate);
        }
    }
    None
}

/// Run the installer engine and return its stdout.
#[tauri::command]
async fn run_installer(args: Vec<String>) -> Result<String, String> {
    let path = find_installer().ok_or_else(|| "BirdsHunterInstaller.exe not found".to_string())?;
    let output = command(path.to_string_lossy().as_ref())
        .args(&args)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .output()
        .map_err(|e| format!("Failed to start installer: {}", e))?;

    let stdout = String::from_utf8_lossy(&output.stdout).trim().to_string();
    if output.status.success() {
        return Ok(stdout);
    }
    let stderr = String::from_utf8_lossy(&output.stderr).trim().to_string();
    Err(format!("{} {}", stdout, stderr).trim().to_string())
}

/// Native folder picker, so the GUI needs no extra plugin.
#[tauri::command]
async fn pick_folder() -> Result<Option<String>, String> {
    let script = "Add-Type -AssemblyName System.Windows.Forms; \
        $d = New-Object System.Windows.Forms.FolderBrowserDialog; \
        $d.Description = 'Select the Birds Hunter game folder'; \
        if ($d.ShowDialog() -eq 'OK') { Write-Output $d.SelectedPath }";
    let output = command("powershell")
        .args(["-NoProfile", "-STA", "-Command", script])
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .output()
        .map_err(|e| format!("Failed to open folder picker: {}", e))?;
    let picked = String::from_utf8_lossy(&output.stdout).trim().to_string();
    Ok(if picked.is_empty() { None } else { Some(picked) })
}

fn main() {
    tauri::Builder::default()
        .invoke_handler(tauri::generate_handler![
            check_webview2,
            run_installer,
            pick_folder
        ])
        .run(tauri::generate_context!())
        .expect("error while running tauri application");
}