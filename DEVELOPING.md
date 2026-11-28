## Building the mod archive (when you have the game install)

If you have a Birds Hunter game install with BepInEx 6 IL2CPP, you can produce the `BirdsHunterOffline.zip` that every release carries.

1. Open a PowerShell prompt in this repo root.
2. Run: `.\scripts\build-mod.ps1 -GamePath "C:\Games\Birds Hunter"`
   - This invokes `dotnet build -c Release -p:GamePath=<path>` and produces `BirdsHunterOffline.zip` with its `release-manifest.json`.
3. Verify the zip: `Get-FileHash .\BirdsHunterOffline.zip -Algorithm SHA256`
4. Upload both `BirdsHunterOffline.zip` and `BirdsHunterOffline.zip.sha256` to the GitHub release (the release workflow will then refuse to publish until the archive matches the tag).

The script requires .NET 8 SDK and a path to a valid game install. Without the game, the mod archive cannot be built; the release workflow intentionally blocks publishing without it.