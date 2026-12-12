# Build and release

## Prerequisites

- Windows 10 or 11 x64
- PowerShell 7 (pwsh)
- .NET SDK 10.0.302 or a compatible 10.0 patch selected by `global.json`
- Inno Setup 6 for installer compilation
- Optional configured signing tool/certificate for production signing

All scripts resolve the repository from `$PSScriptRoot`, stop on failures and can be called from any working directory. Outputs and the local NuGet cache are under `artifacts`; no script contains a developer-specific path.

## Reproducible workflow

```powershell
Set-Location "<project-root>"
# Start from a clean checkout. Preserve previous evidence outside the project.
.\scripts\restore.ps1
dotnet format .\IDM_UltraV3Pro.slnx --verify-no-changes --no-restore
dotnet build .\IDM_UltraV3Pro.slnx -c Debug --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Debug\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 79
dotnet build .\IDM_UltraV3Pro.slnx -c Release --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Release\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 79
.\scripts\publish.ps1 -Runtime win-x64 -NoRestore
.\scripts\build-installer.ps1 -SkipPublish
.\scripts\package-source.ps1 -Version 3.0.3
```

The test projects use Microsoft Testing Platform. In this configuration, plain `dotnet test` can discover zero tests and exit with code 5; that output is neither a pass nor an acceptable release check. The direct Debug and Release executables above must each report 79 discovered tests, 79 passed, 0 failed and 0 skipped. `scripts\test.ps1` provides the same guarded entry point and accepts `-MinimumExpectedTests 79`.

For CI or controlled release, restore with the checked-in lock files:

```powershell
dotnet restore .\IDM_UltraV3Pro.slnx --configfile .\NuGet.config --locked-mode
```

## Outputs

Run source packaging in a clean checkout of the reviewed commit. It reads the
tracked paths by default. For a pre-commit build outside Git, supply
`-FileList` with an audited UTF-8 list of relative source paths, one per line.
Keep the list outside the project. Check the resulting ZIP entry names and
bytes against the release commit. Preserve previous artifacts before rebuilding.
The Windows publish tree includes runtime license files under `Notices/`.

- project builds: `artifacts\bin\<project>\<configuration>`
- intermediates: `artifacts\obj\<project>`
- test reports: `artifacts\test-results\<configuration>`
- self-contained publish: `artifacts\publish\win-x64`
- installer: `artifacts\installer\IDM_UltraV3Pro_Setup_3.0.3.exe`
- source archive: `artifacts\source\IDM_UltraV3Pro-3.0.3-source.zip`

The publish profile enables self-contained single-file publishing, keeps trimming and ReadyToRun disabled, and targets `win-x64`. “Single-file” applies to managed application/runtime bundling; the complete publish directory remains the deployable unit because WPF/native sidecars and copied notice/manifest files may exist.

## Installer signing hook

`scripts/build-installer.ps1` accepts `-SignToolName`. The name must correspond to a trusted Inno Setup sign-tool configuration on the release machine:

```powershell
.\scripts\build-installer.ps1 -SkipPublish -SignToolName "my-sign-tool"
```

Do not store private keys, passwords or signing certificates in the repository or CI artifact. Timestamping and certificate-protected signing should run only in an approved release environment.

## Release checklist

1. Review dependency manifest diffs, upstream notices, hashes and asset lengths.
2. Restore with `--locked-mode`; format, build Debug/Release and run both MTP executables with the exact minimum expected test count and zero warnings.
3. Classify every remaining old version string; do not publish while any `STALE_INVALID` current-version reference remains.
4. Publish into a newly generated `artifacts\publish\win-x64` and audit every output name for logs, settings, history, Cookie files, temporary data, databases, partial downloads, test results and backups.
5. Compile the installer from that publish directory, verify version/architecture/per-user path, static privacy exclusions and upgrade/downgrade behavior.
6. Exercise first-run online install, offline import, cancellation, retry, repair and rollback in a clean Windows VM.
7. Confirm uninstall leaves config/history/downloads and only removes cache/tools after explicit consent.
8. Scan/sign artifacts, record SHA-256 values, then create release notes and upload artifacts only after automated and manual release gates are classified separately.

Never claim clean-machine installation or real-media download success unless those checks were actually performed and recorded for that release.
