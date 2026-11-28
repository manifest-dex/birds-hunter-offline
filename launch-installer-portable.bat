@echo off
:: Portable launcher for Birds Hunter Offline Installer (Tauri GUI)
:: Auto-detects WebView2 Runtime, installs if needed, then launches the GUI

set "SCRIPT_DIR=%~dp0"
set "PROJECT_ROOT=%SCRIPT_DIR:~0,-1%"
set "EXE_PATH=%PROJECT_ROOT%\tauri\src-tauri\target\release\birds-hunter-installer.exe"

echo.
echo ==========================================
echo Birds Hunter Offline Installer - GUI Launcher
echo ==========================================
echo.

:: Check if WebView2 Runtime is installed
echo Checking for WebView2 Runtime...

reg query "HKLM\SOFTWARE\Microsoft\EdgeUpdate\Clients\{EA32B935-BC57-47C0-9A5A-30C7C5DE8C17}" >nul 2>&1
if %errorlevel% == 0 (
    echo WebView2 Runtime detected.
    goto :launch_gui
) else (
    echo WebView2 Runtime not detected in standard registry location.
)

:: Check Windows version
for /f "tokens=3" %%I in ('ver') do set WINDOWS_VERSION=%%I
echo.
echo Windows version: %WINDOWS_VERSION%

if /i "%WINDOWS_VERSION%" GEQ "10.0.1809" (
    echo Windows 10 1809+ detected - WebView2 should be pre-installed.
    reg query "HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Appx\PackageRepository\Packages\Microsoft.WebView2" >nul 2>&1
    if %errorlevel% == 0 (
        echo WebView2 package found.
        goto :launch_gui
    )
) else (
    echo.
    echo Windows version earlier than 10.1809.
    echo WebView2 Runtime is not pre-installed on this version.
)

:: Prompt for manual installation
echo.
echo WebView2 Runtime is not detected.
echo Please install manually from: https://aka.ms/getwebview2runtime
echo.

set /p proceed="Run installer anyway? (Y/N): "

if /i "%proceed%" == "Y" (
    goto :launch_gui
) else (
    echo.
    echo Setup cancelled.
    exit /b 1
)

:launch_gui
echo.
echo Launching Birds Hunter Offline Installer...
echo.

call "%EXE_PATH%" --check

echo.
echo Installer has finished.
echo.
pause