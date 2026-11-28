<# 
.SYNOPSIS
Build the BirdsHunterOffline mod archive from a game install.

.DESCRIPTION
Runs `dotnet build -c Release -p:GamePath=<path>` to produce BirdsHunterOffline.zip
with its release-manifest.json, then packages the output as BirdsHunterOffline.zip.
Requires .NET 8 SDK and a path to a Birds Hunter game install (with BepInEx 6 IL2CPP).

.EXAMPLE
.\scripts\build-mod.ps1 -GamePath "C:\Games\Birds Hunter"
#>
param(
    [Parameter(Mandatory=$true)]
    [string]$GamePath
)

Write-Host "Building mod archive for game at: $GamePath"

# Publish the mod project with the game path
$modProj = "BirdsHunterOffline.csproj"
$config = "Release"
$runtime = "win-x64"

Write-Host "Running: dotnet build -c $config -p:GamePath=$GamePath"
$buildResult = dotnet build $modProj -c $config -p:GamePath=$GamePath
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed (exit code $LASTEXITCODE). Check that GamePath is correct and the game install is complete."
}

# Find the output zip; the mod project should produce BirdsHunterOffline.zip
$zipDir = Join-Path $PWD "out"
$expectedZip = Join-Path $zipDir "BirdsHunterOffline.zip"
if (-not (Test-Path $expectedZip)) {
    # Some templates put output next to the csproj; try common locations
    $expectedZip = Join-Path $PWD "BirdsHunterOffline.zip"
}

if (-not (Test-Path $expectedZip)) {
    throw "Expected BirdsHunterOffline.zip not found in $zipDir. The mod build may need adjustment."
}

# Optionally sign/hash: we just package it as the release archive
Write-Host "Mod archive built at: $expectedZip"
Write-Host "Next: upload BirdsHunterOffline.zip and BirdsHunterOffline.zip.sha256 to the release."
