# Changelog

## [3.1.0](https://github.com/fatesign34-hue/ytdlp-ui/releases/tag/v3.1.0)

- Rename the app to ytdlp-ui. Keep the existing per-user data directory, installer identity and single-instance lock for upgrades. New downloads and source archives use the ytdlp-ui name.
- Fit dialogs to smaller work areas, keep key actions reachable at high DPI and localize dependency checks and progress messages in all ten UI languages.
- Distinguish incomplete transfers from sign-in failures and unsupported links. Keep partial data for retrying the same task when the source supports resuming.
- Validate ffprobe next to the selected FFmpeg executable even if the folder is not named `bin`. Do not use a different installation in a neighboring directory.
- Keep history actions disabled until a record is selected, so an empty selection no longer reports a missing file or folder.
- Wait for pending log writes when flushing and report a stopped writer without hanging.
- Reduce the risk of an empty partial file when pausing at the first progress update. Keep adaptive reads and resume support.
- Add opt-in `--isolated-acceptance` for a fresh temporary application profile without importing existing user data. This does not isolate network access.

- Retry interrupted dependency response reads, including truncated TLS frames, without treating storage or certificate errors as retryable.
- Close the diagnostic ZIP before replacing it on Windows. Export event metadata instead of free-form messages and exceptions that can reveal paths or URLs.
- Recover missing optional settings and retain valid history and statistics when older data contains null entries, duplicate case variants or invalid durations.
- Release the import file before saving settings so Windows can replace the active file or rotate its backup.
- Honour cancellation when a missing tool or a transport error is reported late. Do not leave a hidden queue entry if admission was cancelled.
- All callers now wait for the same shutdown. Abandoning one wait cannot dispose tools while the queue is still draining.
- Release unused file names when removing finished rows, keep on-disk files and partial downloads protected, and reject retries of removed rows.
- Stop showing an ETA on finished tasks. Keep terminal notifications scoped to each attempt without retaining removed task IDs.
- Check for an existing instance before opening user data services. Use the same 3.1.0 display version in the application and installer.
- Keep cancellations distinct from failed FFmpeg probes. Ignore unavailable stream fields and out-of-range durations without discarding valid metadata.

## 3.1.0 — [Release Candidate 1](https://github.com/fatesign34-hue/ytdlp-ui/releases/tag/v3.1.0-rc.1)

- Resume interrupted tool downloads when supported, check ranges and complete package hashes, and distinguish connection, read, TLS and HTTP failures.
- Retry only failed online installations after confirmation, without reinstalling verified tools or automatically sending offline imports to the network.
- Keep one localized uninstall shortcut on upgrades, including repairs of the older Chinese/English pair. Leave unrelated shortcuts alone.
- Keep window actions accessible on smaller work areas, including the format and settings dialogs. Show selectable full titles and paths for the selected history item.
- Distinguish missing files, missing default players and shell failures. Separate explicit TLS handshakes, proxy errors and DNS failures from account prompts in all ten languages.
- Make the task log's Close button work on the modeless window and show log lines from the top.
- Normalize Release compiler paths, source archive ordering and ZIP timestamps. Omit payload file timestamps with Inno Setup 6.6.1 or later.

- Offer a Simplified Chinese / English setup wizard. Preserve tools by default and block silent downgrades.
- Use Gyan’s release archive for the identical FFmpeg 8.1.2 package. Enforce package lengths and versions, stop cancelled batches, and restore managed files if activation fails.
- Retry stalled HTTP and fragment downloads with bounded backoff; do not silently skip missing video fragments.

- Preserve unrelated files in the installation directory when upgrading.
- Publish completed HTTPS and aria2 transfers without replacing existing files. Keep interrupted downloads out of the final filename and offer retry when a direct transfer stops receiving data for a minute.
- Preserve the previous outcome on immediate retry. History and statistics count each retry separately; resuming a paused download stays in the same attempt.
- Pin the Windows yt-dlp executable and minimum version to 2026.12.12 to address cases where YouTube metadata succeeded but media requests returned HTTP 403. Use the verified managed fallback for downloads when a configured yt-dlp fails validation.

- Use the Windows-selected local HTTP proxy for YouTube preview and download when applicable. Leave explicit proxy settings and non-YouTube links alone.
- Distinguish media refusals from page failures, rate limits, network errors and sign-in requirements in all ten languages. Avoid a duplicate download after a definitive single-video preflight failure.
- Keep progressive video formats with missing codec metadata selectable. Distinguish unknown audio from explicitly silent streams.
- Keep the selected output format visible when switching between video and audio extraction.
- Close the HTTPS temporary file before renaming it on Windows, avoid existing partial downloads, and guard disk-space checks against overflow.
- Update the last queued task's status on completion and stop marking yt-dlp version warnings as download errors.
- Switch between ten built-in interface languages in Settings, or follow Windows. Media titles and subtitle preferences stay unchanged.
- Apply six session-only presets to quick downloads and media previews.
- Filter streams by height, frame rate, dynamic range, codec and included audio. Show readable codec names with the original technical identifiers on hover.
- Suggest available video and audio pairs, respecting the requested height limit and explicit overrides.
- Edit the output name before enqueueing without replacing the media title, reserving names early or changing how resumed downloads locate partial files.
- Retry a failed preview or open tool and cookie settings from the download center.
- Filter and search the download queue, switch to compact rows and use per-task actions.
- Choose a light, dark or Windows system theme in advanced settings.
- Preview one media link and choose streams, audio conversion, subtitles, cover and output folder.
- Reuse fresh preview metadata on first enqueue. Recheck filename collisions before downloading.
- Preserve audio extraction and video merge/remux options when selecting explicit format IDs.

## 3.0.3 — Release Candidate 1

The candidate uses the tag `v3.0.3-rc.1`. Real media and second-machine
installation checks remain pending. See [verification](docs/final-verification.md).

### Fixed

- Fixed WPF `TaskLogWindow` binding to use explicit `OneWay` binding.
- Fixed YouTube metadata parsing when yt-dlp returns `null` numeric fields.
- Fixed YouTube tasks retaining hostname placeholders instead of real metadata titles.
- Fixed downloaded media filenames using the hostname plus an internal task GUID.
- Added deterministic, collision-safe output stem reservation for existing files, partial files and concurrent tasks.
- Preserved committed output names across pause, resume and retry after a download has started.
- Protected user Cookie source files by using a private working copy for every yt-dlp invocation.
- Added automatic Cookie working-copy cleanup after success, failure, cancellation, timeout and parsing errors.
- Added stale Cookie working-copy cleanup owned by the application.
- Prevented Cookie configuration diagnostics from leaking source or working-copy paths.
- Unified product, assembly, manifest, installer and network User-Agent versions at 3.0.3.

### Tests

- Expanded the automated feature regression baseline from 55 to 74 tests.
- Added five 3.0.3 release-consistency tests, bringing the release suite to 79 tests.

The final YouTube title UI, final downloaded filename and real pause/resume continuation checks remain manual release gates and are not claimed as completed here.

## 3.0.2

- Historical project version retained for release traceability. The pre-3.0.3 changelog did not contain detailed 3.0.2 release notes, so no unverified feature claims or release date have been reconstructed.

## 3.0.1

- Historical project version retained for release traceability. The pre-3.0.3 changelog did not contain detailed 3.0.1 release notes, so no unverified feature claims or release date have been reconstructed.

## 3.0.0 — 2026-07-28

- 将启动、路径、设置、持久化、日志、依赖管理、进程执行、下载队列、历史和统计拆分为明确服务边界。
- 引入安全的 `ArgumentList` 进程执行、stdout/stderr 并发读取、超时/取消和进程树终止。
- 增加固定依赖清单、可信来源限制、长度/SHA-256/架构/版本检查、安全解压、原子升级和回滚。
- 新增 yt-dlp 结构化进度、最终输出路径、格式选择、音频/兼容模式、字幕、缩略图、播放列表和错误分类。
- 将 FFmpeg 改为真实后处理服务；aria2 限制为普通 HTTPS 直链并支持安全降级。
- 重构任务状态机、动态并发队列、取消/重试、历史真实路径及累计统计。
- 新增传输控制台 UI、依赖管理、日志、诊断导出、设置/历史/统计窗口和事件驱动剪贴板监控。
- 新增 31 项离线自动化测试、固定 NuGet 锁文件、Windows CI、发布脚本和 Inno Setup 安装器。
- 清理 `.vs`、`bin`、`obj`、旧发布目录、用户专属文件和未引用旧实现。
