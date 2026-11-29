# Birds Hunter Installer - Troubleshooting

## Common Issues

### 1. The app exits immediately with 0xC0000139 (-1073741511)
**Symptoms**: Nothing appears, or a hidden "Entry Point Not Found" dialog flashes; exit code `-1073741511`.

**Cause**: The binary was built without its Windows application manifest, so Windows loads `comctl32` v5.82,
which has no `TaskDialogIndirect` export. Fixed in 1.2.0 (`build.rs` calls `tauri_build::build()`).

**Solution**: Use a current release. If you build it yourself, make sure `tauri/src-tauri/build.rs` is
`fn main() { tauri_build::build() }` and rebuild — an empty `build.rs` reproduces this exactly.

### 2. "BirdsHunterInstaller.exe not found"
**Symptoms**: The window opens but every action fails with this message.

**Cause**: The engine was not extracted next to the GUI, or `installer\` was moved.

**Solution**: Re-extract the release zip so that `installer\BirdsHunterInstaller.exe` is present
inside the app folder, then start `Birds Hunter Offline Installer.exe`. The engine is an internal
component and refuses to run outside the desktop app.

### 3. WebView2 Runtime missing
**Symptoms**: A notice in the window pointing at https://aka.ms/getwebview2runtime.

**Solution**: Install the WebView2 Runtime. Windows 10 1809+ and Windows 11 usually have it already.

### 4. The window cannot find the game
**Symptoms**: Check Updates or Install / Update reports that it could not locate Birds Hunter.

**Solution**: Use the window's "Change Folder" button and pick the folder that contains `BirdsHunter.exe`.
If the folder is under Program Files, run the window as Administrator.

### 5. Permission Denied
**Symptoms**: Access errors when writing to directories.

**Solution**: Avoid system directories and install to something like `C:\Games\Birds Hunter`. If the game
itself lives under Program Files, run the app as Administrator.

### 6. Antivirus False Positive
**Symptoms**: Defender flags the installer as malicious.

**Solution**: False positive from an unsigned single-file exe. Verify the SHA-256 against the release
(`.sha256` sidecars ship with the desktop zip and bootstrap) before adding an exception.

### 7. Version Mismatch in CI
**Symptoms**: CI fails with manifest version errors.

**Solution**: Ensure `<Version>` in `BirdsHunterOffline.csproj` matches the release tag (e.g., `1.2.0` for
`v1.2.0`).

### 8. Signing Errors
**Symptoms**: "signing the installer failed".

**Solution**: Configure the `WINDOWS_SIGN_PFX_BASE64` and `WINDOWS_SIGN_PFX_PASSWORD` secrets, or skip signing —
the installer works unsigned.

### 9. The window is blank
**Symptoms**: A window appears but no controls render.

**Cause**: A frontend asset or the Tauri global bridge is missing after a rebuild.

**Solution**: Confirm `tauri/src-tauri/tauri.conf.json` keeps `"frontendDist": "../frontend"` and
`"withGlobalTauri": true`, and that `tauri/frontend/index.html` exists. Rebuild with `cd tauri && npm run build`.

## Quick Fixes

| Issue | Command |
|-------|---------|
| Install WebView2 | `start https://aka.ms/getwebview2runtime` |
| Rebuild the GUI | `cd tauri && npm ci && npm run build` |
| Rebuild the engine | `dotnet publish installer/BirdsHunterInstaller.csproj -c Release -r win-x64 --self-contained true -o out` |
| Check for updates | Click **Check Updates** in the window |
| Re-pick the game folder | Click **Change Folder** in the window |
