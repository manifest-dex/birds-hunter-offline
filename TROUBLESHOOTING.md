# Birds Hunter Installer - Troubleshooting

## Common Issues

### 1. WebView2 Runtime Error
**Symptoms**: Installer exits immediately with error code -1073741511.

**Cause**: WebView2 Runtime not installed.

**Solution**: Install from [https://aka.ms/getwebview2runtime](https://aka.ms/getwebview2runtime). Windows 10 1809+ has it pre-installed.

### 2. Installer Won't Start
**Symptoms**: "BirdsHunterInstaller.exe not found".

**Solution**: Rebuild: `cd tauri && bun run build`. Ensure .NET 8 SDK is installed.

### 3. --check Shows Errors
**Symptoms**: Installer reports issues finding the game.

**Solution**: Use GUI "Change Folder" button, or run: `birds-hunter-installer.exe --path "C:\\Path\\To\\Birds Hunter"`

### 4. Permission Denied
**Symptoms**: Access errors when writing to directories.

**Solution**: Run as Administrator. Avoid system directories. Use custom folder like `C:\\Games\\Birds Hunter`.

### 5. Antivirus False Positive
**Symptoms**: Defender flags installer as malicious.

**Solution**: False positive. Verify SHA-256 hash matches GitHub Releases. Add exception if concerned.

### 6. Version Mismatch
**Symptoms**: CI fails with manifest version errors.

**Solution**: Ensure `<Version>` in `BirdsHunterOffline.csproj` matches the release tag (e.g., `1.1.1` for `v1.1.1`).

### 7. Signing Errors
**Symptoms**: "signing the installer failed".

**Solution**: Configure `WINDOWS_SIGN_PFX_BASE64` secret, or skip signing — installer works unsigned.

### 8. Portable Launcher Issues
**Symptoms**: Launcher can't find exe or detect WebView2.

**Solution**: Verify binary at `tauri/src-tauri/target/release/birds-hunter-installer.exe`. Run from project root.

## Quick Fixes

| Issue | Command |
|-------|---------|
| Install WebView2 | `start https://aka.ms/getwebview2runtime` |
| Rebuild Tauri | `cd tauri && bun run build` |
| Check version | `birds-hunter-installer.exe --version` |
| Run check mode | `birds-hunter-installer.exe --check` |
| Launch portable | `launch-installer-portable.bat` |