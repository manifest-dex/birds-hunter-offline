# Build the Tauri GUI (Windows)

## Prerequisites (install on your Windows machine)

1. **Rust** — `winget install Rustlang.Rust` or https://rustup.rs/
2. **Node.js 20+** — `winget install OpenJS.NodeJS` or https://nodejs.org/
3. **.NET 8 SDK** — `winget install Microsoft.DotNet.SDK.8` (already have)
4. **WebView2 Runtime** — `winget install Microsoft.EdgeWebView2Runtime` (usually pre-installed on Win10/11)

## Build Steps

```powershell
# 1. Build the .NET installer (24 MB trimmed single-file)
cd birds-hunter-offline
dotnet publish installer/BirdsHunterInstaller.csproj -c Release -r win-x64 --self-contained true -o out

# 2. Copy the .NET exe into Tauri's resource folder
mkdir tauri\src-tauri\installer
copy out\BirdsHunterInstaller.exe tauri\src-tauri\installer\

# 3. Install Tauri CLI and deps
cd tauri
npm install

# 4. Build the Tauri app (~3-5 MB native binary)
npm run build
```

## Output

- **`tauri/src-tauri/target/release/birds-hunter-installer.exe`** — ~3-5 MB native GUI
- Runs on Windows 10+ without .NET, Node, or Rust installed
- Embeds the .NET installer as a resource (copied to app folder at runtime)

## How it works

| Layer | Technology | Size |
|-------|------------|------|
| Frontend | HTML/CSS/JS (Tauri) | ~50 KB |
| Backend | Rust (Tauri 2) | ~3 MB |
| Installer logic | .NET 8 (embedded exe) | 24 MB |
| **Total** | **Single native binary** | **~27 MB** |

The Rust backend calls the embedded `BirdsHunterInstaller.exe` via Tauri's `shell` plugin — same CLI, native GUI wrapper.

## Alternative: No .NET embedding

If you want the tiniest possible binary (~3 MB) and don't mind requiring .NET 8 on target machines:

```rust
// In main.rs, change find_installer() to always return Err("DOTNET_CLI")
```

Then the app calls `dotnet run --project installer/BirdsHunterInstaller.csproj` — requires .NET SDK on user machine.

## Development

```powershell
cd tauri
npm run dev   # Hot-reload dev server
```

## Icons

Add `tauri/icons/icon.ico` (256x256) for the Windows executable icon.