@echo off
setlocal EnableExtensions DisableDelayedExpansion

rem Relaunch with administrator rights when the batch file is not elevated.
fltmc >nul 2>&1
if errorlevel 1 (
    echo Requesting administrator permission...
    set "BHO_INSTALLER_BATCH=%~f0"
    powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "$batch = $env:BHO_INSTALLER_BATCH; try { Start-Process -FilePath $batch -Verb RunAs -WorkingDirectory (Split-Path -LiteralPath $batch) -ErrorAction Stop; exit 0 } catch { [Console]::Error.WriteLine('Administrator permission was not granted.'); exit 1 }"
    if errorlevel 1 (
        echo Installation was not started.
        pause
        exit /b 1
    )
    exit /b 0
)

rem Download and install the latest Birds Hunter Offline desktop app.
set "REPO_OWNER=manifest-dex"
set "REPO_NAME=birds-hunter-offline"
set "INSTALL_DIR=%APPDATA%\BirdsHunterOffline"
set "WORK_DIR=%TEMP%\BirdsHunterOffline-%RANDOM%-%RANDOM%"

echo Fetching latest release info...
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference = 'Stop'; try { Add-Type -AssemblyName System.Net.Http; $repo = '%REPO_OWNER%/%REPO_NAME%'; $release = Invoke-RestMethod -Uri ('https://api.github.com/repos/' + $repo + '/releases/latest'); if ($release.draft -or $release.prerelease) { throw 'The latest release is not a stable release.' }; $asset = @($release.assets | Where-Object { $_.name -match '^BirdsHunterOffline-Installer-.+-win64\.zip$' } | Select-Object -First 1); if ($asset.Count -ne 1) { throw 'The latest release does not contain the desktop installer ZIP.' }; $checksumAsset = @($release.assets | Where-Object { $_.name -eq ($asset[0].name + '.sha256') } | Select-Object -First 1); if ($checksumAsset.Count -ne 1) { throw 'The release is missing the installer ZIP checksum.' }; $work = '%WORK_DIR%'; $install = '%INSTALL_DIR%'; $zip = Join-Path $work $asset[0].name; New-Item -ItemType Directory -Path $work -Force | Out-Null; New-Item -ItemType Directory -Path $install -Force | Out-Null; Write-Host ('Downloading ' + $asset[0].name + '...'); $client = New-Object System.Net.Http.HttpClient; $client.DefaultRequestHeaders.UserAgent.ParseAdd('BirdsHunterOfflineInstaller/1.0'); $response = $client.GetAsync($asset[0].browser_download_url, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult(); $response.EnsureSuccessStatusCode() | Out-Null; $total = $response.Content.Headers.ContentLength; $sourceStream = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(); $output = [System.IO.File]::Create($zip); $buffer = New-Object byte[] 65536; $received = 0L; $lastUpdate = [DateTime]::MinValue; try { while (($count = $sourceStream.Read($buffer, 0, $buffer.Length)) -gt 0) { $output.Write($buffer, 0, $count); $received += $count; if ($total) { $percent = [Math]::Min(100, [Math]::Floor(100 * $received / $total)); if (((Get-Date) - $lastUpdate).TotalMilliseconds -ge 150 -or $received -ge $total) { $filled = [Math]::Min(30, [Math]::Floor($percent * 30 / 100)); $bar = ('#' * $filled).PadRight(30, '-'); $currentMb = [Math]::Round($received / 1MB, 1); $totalMb = [Math]::Round($total / 1MB, 1); Write-Host -NoNewline ([char]13 + 'Downloading [' + $bar + '] ' + $percent + ' pct (' + $currentMb + ' / ' + $totalMb + ' MB)'); $lastUpdate = Get-Date } } else { if (((Get-Date) - $lastUpdate).TotalMilliseconds -ge 150) { Write-Host -NoNewline ([char]13 + 'Downloading... ' + [Math]::Round($received / 1MB, 1) + ' MB'); $lastUpdate = Get-Date } } } } finally { $output.Dispose(); $sourceStream.Dispose(); $response.Dispose(); $client.Dispose() }; Write-Host ''; $sumFile = Join-Path $work 'installer.sha256'; Invoke-WebRequest -Uri $checksumAsset[0].browser_download_url -OutFile $sumFile; $expected = ((Get-Content -Raw $sumFile).Trim() -split '\s+')[0].ToLowerInvariant(); $actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant(); if ($expected -notmatch '^[0-9a-f]{64}$' -or $actual -ne $expected) { throw 'The installer ZIP checksum does not match the release checksum.' }; $extract = Join-Path $work 'extracted'; Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force; $gui = Join-Path $extract 'Birds Hunter Offline Installer.exe'; $engine = Join-Path $extract 'installer\BirdsHunterInstaller.exe'; if (!(Test-Path -LiteralPath $gui -PathType Leaf) -or !(Test-Path -LiteralPath $engine -PathType Leaf)) { throw 'The ZIP is missing the desktop app or its required installer engine.' }; Write-Host 'Installing desktop app files...'; try { Copy-Item -LiteralPath $gui -Destination $install -Force -ErrorAction Stop } catch { $installedGui = Join-Path $install "Birds Hunter Offline Installer.exe"; $processName = [IO.Path]::GetFileNameWithoutExtension($installedGui); $running = @(Get-Process -Name $processName -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $installedGui }); if ($running.Count -eq 0) { throw }; Write-Host "Closing the running app before updating..."; foreach ($process in $running) { $null = $process.CloseMainWindow() }; $deadline = (Get-Date).AddSeconds(8); do { Start-Sleep -Milliseconds 250; $running = @(Get-Process -Name $processName -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $installedGui }) } while ($running.Count -gt 0 -and (Get-Date) -lt $deadline); if ($running.Count -gt 0) { $running | Stop-Process -Force -ErrorAction SilentlyContinue }; Copy-Item -LiteralPath $gui -Destination $install -Force -ErrorAction Stop }; Copy-Item -LiteralPath (Join-Path $extract 'installer') -Destination $install -Recurse -Force; $installedGui = Join-Path $install 'Birds Hunter Offline Installer.exe'; $desktop = [Environment]::GetFolderPath('Desktop'); if ($desktop -and (Test-Path -LiteralPath $desktop)) { $shell = New-Object -ComObject WScript.Shell; $shortcut = $shell.CreateShortcut((Join-Path $desktop 'Birds Hunter Offline.lnk')); $shortcut.TargetPath = $installedGui; $shortcut.WorkingDirectory = $install; $shortcut.Save() }; Write-Host ('Installed to ' + $installedGui); Start-Process -FilePath $installedGui; exit 0 } catch { [Console]::Error.WriteLine(('ERROR: ' + $_.Exception.Message)); exit 1 }"
if errorlevel 1 goto :failed

echo Installation complete.
if exist "%WORK_DIR%" rmdir /s /q "%WORK_DIR%" >nul 2>&1
exit /b 0

:failed
echo Installation failed. Check the error above and try again.
if exist "%WORK_DIR%" rmdir /s /q "%WORK_DIR%" >nul 2>&1
pause
exit /b 1
