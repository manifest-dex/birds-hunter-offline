# Releasing

One release per version. `vX.Y.Z` carries:

| Asset | What it is |
| --- | --- |
| `BirdsHunterOffline-Installer-X.Y.Z-win64.zip` | The desktop app: Tauri GUI + the engine in `installer\` |
| `BirdsHunterOffline-Installer-X.Y.Z-win64.zip.sha256` | Its checksum |
| `BirdsHunterOffline-Installer.exe` + `.sha256` | The Windows bootstrap downloader (converted from `installer.bat`) |
| `BirdsHunterOffline.zip` | The mod archive, uploaded by hand from a machine with the game |

The console engine is bundled inside the Tauri desktop ZIP and is not published as a separate download. The bootstrap
source remains in `installer.bat`; its converted executable is stored at `release-assets/BirdsHunterOffline-Installer.exe`.
When changing the batch source, reconvert it with the documented 64-bit console, administrator, visible-output,
UPX-disabled settings and replace that executable before releasing.

The release workflow refuses to attach anything to a release without the mod archive, and refuses an archive
that does not carry a manifest for that tag.

## 1. Bump the mod version

`BirdsHunterOffline.csproj` → `<Version>` must equal the tag (`1.2.0` for `v1.2.0`). The packaged archive
records this version and the release workflow compares it with the tag.

The engine version in `installer/BirdsHunterInstaller.csproj` may stay behind: a mod-only release keeps the
engine at its old version, and clients skip an engine update when it is byte-identical to the bundled one. It
may never be *ahead* of the tag.

## 2. Build the archive on a machine with the game

The archive contains BepInEx and the game's runtime files, so it cannot be built on CI:

```powershell
dotnet build -c Release -p:GamePath="<path-to-game>"
```

That writes `bin/Release/net6.0/BirdsHunterOffline.zip` with a `release-manifest.json` inside it: the version,
the commit it was built from, and the SHA-256 of every file. Commit first — the manifest records `HEAD`.

## 3. Create the release and upload the archive

```powershell
git tag -a v1.2.0 -m "v1.2.0"
git push origin v1.2.0
gh release create v1.2.0 bin/Release/net6.0/BirdsHunterOffline.zip --title v1.2.0 --notes "pending"
gh release edit v1.2.0 --draft=false   # publishing triggers the workflow
```

Publishing runs `.github/workflows/installer.yml`, which:

1. checks the tag against both `<Version>` values,
2. downloads `BirdsHunterOffline.zip` and verifies every file against its manifest and the tag's commit,
3. builds and tests the engine, then optionally signs it before bundling it inside the Tauri app,
4. builds the Tauri GUI against that engine and uploads `BirdsHunterOffline-Installer-X.Y.Z-win64.zip` and the
   `BirdsHunterOffline-Installer.exe` bootstrap, each with its `.sha256` sidecar, after asserting the GUI exe is
   a GUI-subsystem binary carrying the comctl32 v6 manifest,
5. rewrites the notes from the commits since the previous release and retitles the release after the tag.

Nothing has to be uploaded by hand a second time.

Archives built before the manifest existed (1.1.1 and older) carry none, so re-running the workflow for those
tags fails on purpose: the archive has to be rebuilt from the tag before that release can be re-published.

## Dry run

```powershell
gh workflow run release -f tag=v1.2.0 -f dry_run=true
```

Builds and verifies everything, prints the notes, uploads nothing and leaves the release alone.

## Signing

Set repository secrets `WINDOWS_SIGN_PFX_BASE64` (a base64 `.pfx`) and `WINDOWS_SIGN_PFX_PASSWORD`. Without
them the bundled engine is unsigned; its containing desktop ZIP has a SHA-256 sidecar and the hash in the notes.

## Holding or rolling back a bad release

The installer always takes the newest non-draft release. To take a bad version out of circulation without
deleting anything:

```powershell
gh release edit v1.2.0 --prerelease
```

Clients skip prereleases, so the previous release becomes latest again. Fix forward with a new tag, then
clear the flag once the replacement is out. Anyone already on the bad version can install the good one with
**Install / Update** in the window, which keeps the replaced version in `%LOCALAPPDATA%\BirdsHunterOffline\backups`
before writing.

To hold a release *without* making it latest during a re-run, pass `mark_latest=false` when dispatching:

```powershell
gh workflow run release -f tag=v1.2.0 -f mark_latest=false
```

## Beta builds

Tag `v1.3.0-beta.1` and publish it as a prerelease. Stable users never see it, since the window only installs
releases that are not prereleases; promoting it means publishing a normal release (and, if the version differs,
a tag matching it).
