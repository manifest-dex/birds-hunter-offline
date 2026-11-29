#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::io::{BufRead, BufReader, Read};
use std::process::{Command, Stdio};
use std::sync::{Arc, Mutex};
use tauri::Emitter;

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

/// Check the documented WebView2 runtime registration keys and require a real runtime version.
#[tauri::command]
async fn check_webview2() -> Result<bool, String> {
    let keys = [
        r"HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
        r"HKCU\Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
        r"HKLM\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
    ];
    for key in keys {
        let result = command("reg")
            .args(["query", key, "/v", "pv"])
            .output()
            .map_err(|e| format!("Failed to query the WebView2 registry: {e}"))?;
        if result.status.success() {
            let output = String::from_utf8_lossy(&result.stdout);
            let version = output
                .lines()
                .find(|line| line.split_whitespace().any(|part| part.eq_ignore_ascii_case("REG_SZ")))
                .and_then(|line| line.split_whitespace().last());
            if version
                .and_then(|text| text.split('.').map(str::parse::<u32>).collect::<Result<Vec<_>, _>>().ok())
                .is_some_and(|parts| !parts.is_empty() && parts.iter().any(|part| *part > 0))
            {
                return Ok(true);
            }
        }
    }
    Ok(false)
}

/// Locate the .NET installer engine next to this executable.
fn find_installer() -> Option<std::path::PathBuf> {
    let exe = std::env::current_exe().ok()?;
    let parent = exe.parent()?;
    for candidate in [
        parent.join("installer").join("BirdsHunterInstaller.exe"),
        parent.join("BirdsHunterInstaller.exe"),
    ] {
        if candidate.is_file() {
            return Some(candidate);
        }
    }
    None
}

fn forward_output<R: Read + Send + 'static>(
    reader: R,
    app: tauri::AppHandle,
    captured: Arc<Mutex<String>>,
) -> std::thread::JoinHandle<()> {
    std::thread::spawn(move || {
        for line in BufReader::new(reader).lines() {
            match line {
                Ok(line) => {
                    let _ = app.emit("installer-output", line.clone());
                    if let Ok(mut output) = captured.lock() {
                        output.push_str(&line);
                        output.push('\n');
                    }
                }
                Err(error) => {
                    let message = format!("Could not read installer output: {error}");
                    let _ = app.emit("installer-output", message.clone());
                    if let Ok(mut output) = captured.lock() {
                        output.push_str(&message);
                        output.push('\n');
                    }
                    break;
                }
            }
        }
    })
}

/// Run the installer engine and stream its output into the activity panel.
#[tauri::command]
async fn run_installer(args: Vec<String>, app: tauri::AppHandle) -> Result<String, String> {
    let path = find_installer().ok_or_else(|| {
        "BirdsHunterInstaller.exe was not found beside the desktop app.".to_string()
    })?;
    tauri::async_runtime::spawn_blocking(move || {
        let mut child = command(path.to_string_lossy().as_ref())
            .args(&args)
            .env("BHO_DESKTOP_UI_PARENT_PID", std::process::id().to_string())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped())
            .spawn()
            .map_err(|e| format!("Failed to start installer: {e}"))?;
        let stdout = child.stdout.take().ok_or("Installer stdout was unavailable")?;
        let stderr = child.stderr.take().ok_or("Installer stderr was unavailable")?;
        let captured = Arc::new(Mutex::new(String::new()));
        let out_thread = forward_output(stdout, app.clone(), Arc::clone(&captured));
        let err_thread = forward_output(stderr, app, Arc::clone(&captured));
        let status = child
            .wait()
            .map_err(|e| format!("Failed while waiting for installer: {e}"))?;
        out_thread
            .join()
            .map_err(|_| "Installer stdout reader stopped unexpectedly".to_string())?;
        err_thread
            .join()
            .map_err(|_| "Installer stderr reader stopped unexpectedly".to_string())?;
        let output = captured
            .lock()
            .map_err(|_| "Installer output buffer was unavailable".to_string())?
            .trim()
            .to_string();
        if status.success() {
            Ok(output)
        } else {
            Err(format!("Installer exited with code {}.", status.code().unwrap_or(-1)))
        }
    })
    .await
    .map_err(|e| format!("Installer task failed: {e}"))?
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
        .map_err(|e| format!("Failed to open folder picker: {e}"))?;
    if !output.status.success() {
        return Err(String::from_utf8_lossy(&output.stderr).trim().to_string());
    }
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
