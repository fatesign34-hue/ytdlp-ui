# Third-party notices

IDM Ultra V3 Pro does not claim ownership of third-party tools. The default installer uses the online-bootstrap model: these executables are downloaded only after user confirmation and are not committed to the source tree or bundled in the application installer.

## Managed runtime tools

| Component | Fixed version | Windows x64 SHA-256 | License | Source |
|---|---:|---|---|---|
| yt-dlp | 2026.12.12 | `4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6` | GPL-3.0-or-later for the PyInstaller executable, Unlicense for the core source | [release](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.12), [licensing](https://github.com/yt-dlp/yt-dlp/blob/2026.12.12/README.md#licensing) |
| FFmpeg + ffprobe, Gyan essentials build | 8.1.2 | `db580001caa24ac104c8cb856cd113a87b0a443f7bdf47d8c12b1d740584a2ec` | GPL-3.0-or-later build | [FFmpeg Windows builds](https://ffmpeg.org/download.html#build-windows), [distributor](https://www.gyan.dev/ffmpeg/builds/), [8.1.2 archive](https://github.com/GyanD/codexffmpeg/releases/tag/8.1.2), [legal](https://ffmpeg.org/legal.html) |
| Deno | 2.8.1 | `5fb5bac71f609fb91ec8960fb290885aadc27eeb22f07a8eca0c3db6be38b11a` | MIT | [release](https://github.com/denoland/deno/releases/tag/v2.8.1), [license](https://github.com/denoland/deno/blob/v2.8.1/LICENSE.md) |
| aria2 | 1.37.0 | `67d015301eef0b612191212d564c5bb0a14b5b9c4796b76454276a4d28d9b288` | GPL-2.0-or-later | [release](https://github.com/aria2/aria2/releases/tag/release-1.37.0), [license](https://github.com/aria2/aria2/blob/release-1.37.0/COPYING) |

The authoritative machine-readable record, including URLs, expected sizes, minimum versions, architecture, update channel and downgrade policy, is `Resources/dependencies.json`.

Deno was selected because current yt-dlp EJS guidance names it as the recommended/default external JavaScript runtime and specifies a minimum supported version. The official yt-dlp executable bundles the EJS scripts, while the runtime is managed separately. aria2 is optional and restricted to ordinary HTTPS file URLs; yt-dlp media fragments use native concurrent fragments.

## NuGet build and test dependencies

The application has no third-party runtime NuGet package. The test project directly references MSTest 4.3.2; its complete resolved graph is locked in `tests/IDM_UltraV3Pro.Tests/packages.lock.json`.

| Package | Resolved version | License |
|---|---:|---|
| MSTest, MSTest.TestAdapter, MSTest.TestFramework, MSTest.Analyzers | 4.3.2 | MIT |
| Microsoft.NET.Test.Sdk, Microsoft.CodeCoverage, Microsoft.TestPlatform.ObjectModel, Microsoft.TestPlatform.TestHost | 18.4.0 | MIT |
| Microsoft.Testing.Extensions.CodeCoverage | 18.9.0 | Microsoft .NET Library license included in the NuGet package |
| Microsoft.Testing.Extensions.Telemetry, Microsoft.Testing.Extensions.TrxReport, Microsoft.Testing.Extensions.TrxReport.Abstractions, Microsoft.Testing.Extensions.VSTestBridge, Microsoft.Testing.Platform, Microsoft.Testing.Platform.MSBuild | 2.3.2 | MIT |
| Microsoft.DiaSymReader | 2.2.9 | MIT |
| Microsoft.Extensions.DependencyModel | 10.0.8 | MIT |
| Microsoft.ApplicationInsights | 2.23.0 | MIT |
| Newtonsoft.Json | 13.0.3 | MIT |

These packages are used only for build/test output and are not shipped as application features. Package metadata and license files in the restored NuGet cache remain authoritative.

## .NET and Windows components

The self-contained EXE embeds .NET and Windows Desktop runtime components. The installer ships the MIT licenses from the actual win-x64 runtime packages and the runtime and desktop distribution notices under `Notices/`. See [.NET Runtime](https://github.com/dotnet/runtime) and [WPF](https://github.com/dotnet/wpf).

[Inno Setup](https://jrsoftware.org/files/is/license.txt) generates the installer and uninstaller. The compiler itself is not distributed. The project icon generation script optionally uses [Pillow](https://github.com/python-pillow/Pillow/blob/main/LICENSE) during development only.
