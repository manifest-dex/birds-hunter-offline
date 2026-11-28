# Releasing

One release per version. `vX.Y.Z` carries:

| Asset | What it is |
| --- | --- |
| `BirdsHunterOffline-Installer-X.Y.Z-win64.zip` | The desktop app: Tauri GUI + the engine in `installer\` |
| `BirdsHunterOffline-Installer-X.Y.Z-win64.zip.sha256` | Its checksum |
| `BirdsHunterInstaller.exe` + `.sha256` | The engine alone, for scripts and `--update-installer` |
| `BirdsHunterOffline.zip` | The mod archive, uploaded by hand from a machine with the game |

The release workflow refuses to attach anything to a release without the mod archive, and refuses an archive
that does not carry a manifest for that tag.

## 1. Bump the mod version

`BirdsHunterOffline.csproj` → `<Version>` must equal the tag (`1.2.0` for `v1.2.0`). The packaged archive
records this version and the release workflow compares it with the tag.

The installer version in `installer/BirdsHunterInstaller.csproj` may stay behind: a mod-only release keeps the
installer at its old version, and clients skip the download because the published exe is byte-identical to the
one they run. It may never be *ahead* of the tag.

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
3. builds, tests, optionally signs and uploads `BirdsHunterInstaller.exe` plus its `.sha256`,
4. builds the Tauri GUI against that engine and uploads `BirdsHunterOffline-Installer-X.Y.Z-win64.zip` plus its
   `.sha256`, after asserting the exe is a GUI-subsystem binary carrying the comctl32 v6 manifest,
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
them the installer is uploaded unsigned, with a SHA-256 sidecar and the hash in the notes.

## Holding or rolling back a bad release

The installer always takes the newest non-draft release. To take a bad version out of circulation without
deleting anything:

```powershell
gh release edit v1.2.0 --prerelease
```

Clients skip prereleases, so the previous release becomes latest again. Fix forward with a new tag, then
clear the flag once the replacement is out — users who already installed the bad version can run:

```powershell
BirdsHunterInstaller.exe --rollback
```

Which reinstalls the version recorded before the current one. `--install v1.1.1` pins any release explicitly,
`--repair` reinstalls the current one, and `--restore-saves` copies saved progress back from the newest
backup if an upgrade damaged it.

To hold a release *without* making it latest during a re-run, pass `mark_latest=false` when dispatching:

```powershell
gh workflow run release -f tag=v1.2.0 -f mark_latest=false
```

## Beta builds

Tag `v1.3.0-beta.1`, publish it as a prerelease, and testers opt in with `--channel beta`. Stable users never
see it; promoting it means publishing a normal release (and, if the version differs, a tag matching it).
