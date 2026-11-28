@echo off
:: Create Windows shortcut for Birds Hunter Offline Installer GUI
set "EXE_PATH=%~dp0..\\src-tauri\\target\\release\\birds-hunter-installer.exe"
set "SHORTCUT_PATH=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Birds Hunter Offline Installer.lnk"

:: Check if exe exists
if not exist "%EXE_PATH%" (
    echo Error: Executable not found at %EXE_PATH%
    exit /b 1
)

:: Check if shortcut already exists
if exist "%SHORTCUT_PATH%" (
    echo Shortcut already exists.
    exit /b 0
)

:: Create the shortcut using shortcut creation
:: Using a simple approach - create a .lnk via powershell or use the shell link
:: Since we may not have makelink, use a simple method

:: Try using PowerShell to create the shortcut
powershell -Command "
$WshShell = New-Object -ComObject WScript.Shell
$shortcut = $WshShell.CreateShortcut(\"%SHORTCUT_PATH%\")
$shortcut.TargetPath = \"%EXE_PATH%\"
$shortcut.WorkingDirectory = \"%CD%\"
$shortcut.Save()
Write-Host \"Shortcut created at: %SHORTCUT_PATH%\"
"

if errorlevel 1 (
    echo Warning: Could not create shortcut via PowerShell.
    echo You may need to create a shortcut manually pointing to: %EXE_PATH%
) else (
    echo Shortcut created successfully at: %SHORTCUT_PATH%
)

pause