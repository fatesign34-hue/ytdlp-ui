# IDM Ultra V3 Pro 3.0.3 release verification

> Historical record for 3.0.3 only. Its test counts, filenames and pending checks are not 3.1.0 results. See [Build and release](build-and-release.md) for the current procedure.

Target: IDM Ultra V3 Pro 3.0.3 / .NET 10 / WPF / win-x64

This document separates automated release evidence from manual runtime evidence. A pending manual item must not be described as passed.

## Version sources

| Source | Required value | Status |
|---|---:|---|
| `IDM_UltraV3Pro.csproj` `Version` | 3.0.3 | PASS |
| `IDM_UltraV3Pro.csproj` `AssemblyVersion` | 3.0.3.0 | PASS |
| `IDM_UltraV3Pro.csproj` `FileVersion` | 3.0.3.0 | PASS |
| `app.manifest` assembly identity | 3.0.3.0 | PASS |
| Inno Setup `MyAppVersion` | 3.0.3 | PASS |
| Runtime network User-Agent | derived from assembly version | PASS |

Historical version headings in `CHANGELOG.md` remain valid history. Old backup/audit files are not current version sources and must not enter a public source archive or installer.

## Release candidate checks

The product version stays at 3.0.3 for the v3.0.3-rc.1 pre-release. See
[build and release](build-and-release.md) for the locked restore, format,
build, packaging and installer checks. Run both Microsoft Testing Platform
executables with `--minimum-expected-tests 79`. Each configuration must
pass all tests, with no skips and no build warnings. Zero tests is a failure.

Check the source ZIP against the public commit, including dotfiles. Inspect
the complete publish tree, runtime notices and installer compiler inputs.
Publish the installer and reviewed source ZIP with a separate SHA256SUMS.txt.
File sizes, hashes and CI results belong to the individual build and should
be checked against the specific release.

## Manual runtime validation

| Gate | Status | Evidence still needed |
|---|---|---|
| `YOUTUBE_FINAL_TITLE_UI_VALIDATION` | PENDING | Real title displayed in the task list |
| `YOUTUBE_FINAL_FILENAME_VALIDATION` | PENDING | Real title and final container reflected in file and history |
| `PAUSE_RESUME_REAL_DOWNLOAD_VALIDATION` | PENDING | Resume the same partial download without starting over |
| `SECOND_MACHINE_INSTALLATION` | PENDING | Clean Windows x64 install, first launch and uninstall on a separate machine |

Use only authorized media. Keep account data, links and diagnostic files private.
Passing offline tests or CI does not establish these four results. This build
remains a release candidate until the runtime checks have been accepted.
