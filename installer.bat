@echo off
rem Birds Hunter Offline installer (UI-only, no --parameters)
set "REPO_OWNER=manifest-dex"
set "REPO_NAME=birds-hunter-offline"
set "GIT_TAG=v1.2.0"
set "INSTALL_DIR=%APPDATA%\BirdsHunterOffline"
mkdir "%INSTALL_DIR%"

echo Fetching latest release info…
for /f "tokens=*" %%A in ('gh release view "%GIT_TAG%" --json "assets" -q ".assets[] | select(.name, .browser_download_url) | .[] | select(.name)"') do (
    set "ASSET_NAME=%%A"
)
if not defined ASSET_NAME (
    echo ERROR: Could not fetch release assets.
    pause
    exit /b 1
)
echo Found asset: %ASSET_NAME%

rem --- Download the zip asset ---
for /f "tokens=*" %%A in ('gh release view "%GIT_TAG%" --json "assets" -q ".assets[] | select(.name, .browser_download_url) | .[] | select(.name == \"BirdsHunterOffline-Installer-%GIT_TAG%-win64.zip\") | .browser_download_url') do (
    set "ZIP_URL=%%A"
)

if not defined ZIP_URL (
    echo ERROR: Could not find BirdsHunterOffline zip in release assets.
    pause
    exit /b 1
)

echo Downloading %ZIP_URL%
curl -fL "%ZIP_URL%" -o "%TEMP%\birds-hunter-offline.zip"
if errorlevel 1 (
    echo ERROR: Failed to download zip.
    pause
    exit /b 1
)

rem --- Extract the zip (using unzip from WSL/Git Bash) ---
echo Extracting zip…
pushd "%TEMP%"
if exist extracted rmdir /s /q extracted
mkdir extracted
unzip -o "%TEMP%\birds-hunter-offline.zip" -d extracted >nul:
if errorlevel 1 (
    echo WARNING: unzip failed – trying PowerShell fallback...
    powershell -Command "Expand-Archive -Path '%TEMP%\birds-hunter-offline.zip' -DestinationPath extracted -Force" >nul:
)

rem --- Copy the Tauri GUI exe to the install folder ---
copy "extracted\Birds Hunter Offline Installer.exe" "%INSTALL_DIR%\birds-hunter-installer.exe" >nul:
echo Installed to "%INSTALL_DIR%\birds-hunter-installer.exe"

rem --- Create a Desktop shortcut (optional) ---
set "DESKTOP=%USERPROFILE%\Desktop"
if exist "%DESKTOP%" (
    set "LNK=%DESKTOP%\Birds Hunter Offline.lnk"
    powershell -Command "
        $WshShell = New-Object -ComObject Wscript.Shell
        $shortcut = $WshShell.CreateShortcut('%LNK%')
        $shortcut.TargetPath '%INSTALL_DIR%\birds-hunter-installer.exe'
        $shortcut.WorkingDirectory '%INSTALL_DIR%'
        $shortcut.Save()
    " >nul:
)

rem --- Launch the GUI ---
echo Launching Birds Hunter Offline…
start "" "%INSTALL_DIR%\birds-hunter-installer.exe"

popd
echo Installation complete.