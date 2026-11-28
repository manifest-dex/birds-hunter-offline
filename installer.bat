@echo off
rem ============================================================
rem Birds Hunter Offline – simple installer (bat → exe)
rem Extracts the release zip and launches the Tauri GUI.
rem ============================================================

rem --- Where to store the installed files ---
set "INSTALL_DIR=%APPDATA%\BirdsHunterOffline"
mkdir "%INSTALL_DIR%"

rem --- Path to the release zip (same folder as this bat, or pass as %1) ---
set "ZIP_FILE=%~dp0BirdsHunterOffline-Installer-1.2.0-win64.zip"
if not exist "%ZIP_FILE%" (
    set "ZIP_FILE=%1"
)
if not exist "%ZIP_FILE%" (
    echo ERROR: Zip not found. Usage: installer.bat [path\to\zip]
    pause
    exit /b 1
)

rem --- Extract the zip (using unzip from WSL/Git Bash) ---
echo Extracting zip …
pushd "%TEMP%"
if exist extracted rmdir /s /q extracted
mkdir extracted
unzip -o "%ZIP_FILE%" -d extracted >nul:
if errorlevel 1 (
    echo WARNING: unzip failed – trying PowerShell fallback...
    powershell -Command "Expand-Archive -Path '%ZIP_FILE%' -DestinationPath extracted -Force" >nul:
)

rem --- Copy the Tauri GUI exe to the install folder ---
copy "extracted\Birds Hunter Offline Installer.exe" "%INSTALL_DIR%\birds-hunter-installer.exe" >nul:
echo Installed to "%INSTALL_DIR%\birds-hunter-installer.exe"

rem --- Create a Start Menu shortcut (optional) ---
set "DESKTOP=%USERPROFILE%\Desktop"
if exist "%DESKTOP%" (
    echo %DESKTOP%
    set "LNK=%DESKTOP%\\Birds Hunter Offline.lnk"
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
pause