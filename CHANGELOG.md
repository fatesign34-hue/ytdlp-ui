# Changelog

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
