# Build and release

## Prerequisites

- Windows 10 or 11 x64
- PowerShell 7 (pwsh)
- .NET SDK 10.0.302 or a compatible 10.0 patch selected by `global.json`
- Inno Setup 6 for installer compilation; use [6.6.1 or later](https://jrsoftware.org/files/is6-whatsnew.htm) for the [notimestamp flag](https://jrsoftware.org/inno-setup/documentation/topic_filessection.htm). Older compilers keep local file timestamps.
- Optional configured signing tool/certificate for production signing

All scripts resolve the repository from `$PSScriptRoot`, stop on failures and can be called from any working directory. Outputs and the local NuGet cache are under `artifacts`; no script contains a developer-specific path.

## Reproducible workflow

```powershell
Set-Location "<project-root>"
# Start from a clean checkout. Preserve previous evidence outside the project.
.\scripts\restore.ps1
dotnet format .\ytdlp-ui.slnx --verify-no-changes --no-restore
dotnet build .\ytdlp-ui.slnx -c Debug --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Debug\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 214
dotnet build .\ytdlp-ui.slnx -c Release --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Release\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 214
.\scripts\publish.ps1 -Runtime win-x64 -NoRestore
.\scripts\build-installer.ps1 -SkipPublish
.\scripts\package-source.ps1 -Version 3.1.0
```

The test projects use Microsoft Testing Platform. In this configuration, plain `dotnet test` can discover zero tests and exit with code 5; that output is neither a pass nor an acceptable release check. The direct Debug and Release executables above must each report 214 discovered tests, 214 passed, 0 failed and 0 skipped. `scripts\test.ps1` provides the same guarded entry point and accepts `-MinimumExpectedTests 214`.

For CI or controlled release, restore with the checked-in lock files:

```powershell
dotnet restore .\ytdlp-ui.slnx --configfile .\NuGet.config --locked-mode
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
- installer: `artifacts\installer\ytdlp-ui-Setup-3.1.0.exe`
- source archive: `artifacts\source\ytdlp-ui-3.1.0-source.zip`

The publish profile enables self-contained single-file publishing, keeps trimming and ReadyToRun disabled, and targets `win-x64`. “Single-file” applies to managed application/runtime bundling; the complete publish directory remains the deployable unit because WPF/native sidecars and copied notice/manifest files may exist.

The ytdlp-ui build under test displays 3.1.0 in the application and installer. The published RC1 and this build share the same numeric version, but use different installer filenames. Keep their output directories separate and verify SHA-256 against the matching manifest. Test installing over RC1; the older installer cannot distinguish these builds by numeric version. The installer uses its own English defaults plus project-provided Simplified Chinese messages in `installer/ChineseSimplified.isl`. Untranslated diagnostic messages fall back to English. Test both languages and check upgrade, uninstall and downgrade refusal in an isolated Windows environment. The test script uses a fresh report directory per run and rejects skipped tests.

### Upgrade shortcut regression

See the [manual checklist](manual-acceptance.md). The executable is now `ytdlp-ui.exe`. Keep the previous AppId, mutex and `%LocalAppData%\IDM_UltraV3Pro` data root. Only retire recognized legacy files after checking their identity and the new shortcuts. Preserve custom links and unknown binaries; a pinned taskbar item may need re-pinning.

In a disposable guest, install 3.0.3 to a custom folder and enable its desktop shortcut. Upgrade in English, then repeat in Simplified Chinese. Check that the original install path and desktop choice survive, and that exactly one Start menu uninstall link points to the registered uninstaller. Repeat from a machine already containing the two old links. If the opposite-language link points elsewhere or carries custom arguments, verify its bytes are preserved. A conflicting destination must not be overwritten. Verify default uninstall preserves downloaded files, settings, tools and history. Use synthetic data only.

## Comparing two clean builds

Use the same source bytes, .NET SDK patch, runtime packs and PowerShell version. Build from two different absolute directories with separate, initially empty output trees. Compare the published EXE and every sidecar by relative path, length and SHA-256. Release maps the checkout root to a fixed compiler path; Debug keeps local paths for breakpoints. The source packager sorts normalized paths ordinally and sets each ZIP entry's timestamp to 1980-01-01. Verify entry names and contents too: timestamps are not provenance. Compare installer hashes separately; matching application binaries alone do not establish identical installers.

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
