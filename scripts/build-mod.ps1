<#
.SYNOPSIS
Build the BirdsHunterOffline mod archive from a game install.

.DESCRIPTION
Runs `dotnet build -c Release -p:GamePath=<path>` and reports the archive the build writes
(`BirdsHunterOffline.zip` next to the built assembly), with its `release-manifest.json` inside.
Requires the .NET SDK and a Birds Hunter install with BepInEx 6 IL2CPP.

.EXAMPLE
.\scripts\build-mod.ps1 -GamePath "C:\Games\Birds Hunter"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$GamePath
)

$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if (-not (Test-Path (Join-Path $GamePath 'BirdsHunter.exe'))) {
        Write-Warning "'$GamePath' does not contain BirdsHunter.exe; the build will probably fail on the interop assemblies."
    }

    Write-Host "Building the mod archive for: $GamePath"
    dotnet build BirdsHunterOffline.csproj -c Release -p:GamePath="$GamePath"
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed (exit $LASTEXITCODE). Check GamePath and that the game install has BepInEx 6 IL2CPP."
    }

    # The project writes the archive beside the built assembly (see ZipPath in the csproj).
    $zip = Get-ChildItem -Path bin/Release -Filter BirdsHunterOffline.zip -Recurse -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $zip) {
        throw "The build did not write BirdsHunterOffline.zip under bin/Release. Packaging stops when the manifest step fails."
    }

    $hash = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash.ToLower()
    "$hash  $($zip.Name)" | Set-Content "$($zip.FullName).sha256" -Encoding ascii

    Write-Host ""
    Write-Host "Archive:  $($zip.FullName)"
    Write-Host "SHA-256:  $hash"
    Write-Host ""
    Write-Host "Upload both files to the release; the release workflow refuses to publish until the archive's"
    Write-Host "release-manifest.json matches the tag."
}
finally {
    Pop-Location
}
