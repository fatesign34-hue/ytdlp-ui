# ytdlp-ui 3.1.0：yt-dlp 软暂停与恢复

## 适用范围

本文对应当前 3.1.0 源码。软暂停由 `YtDlpDownloadEngine` 实现，旧版的[验收记录](docs/final-verification.md)只适用于 3.0.3。

保持不变：

- `Aria2DownloadEngine.SupportsPause == false`；
- `DirectHttpDownloadEngine.SupportsPause == false`；
- FFmpeg 后处理阶段不允许暂停；
- 暂停任务不会写入历史或统计终态；
- 暂停不会增加 `RetryCount`。

## 工作原理

暂停：

1. `DownloadQueueService` 只取消当前运行会话的 `CancellationTokenSource`；
2. `ProcessRunner` 终止本应用启动的 yt-dlp 进程树；
3. yt-dlp 的 `.part`、分片文件和已经提交的输出 stem 保留；
4. 状态从 `Downloading` 变为 `Paused`，已显示进度和已下载字节保留；
5. 不触发任务终态、历史或统计提交。

恢复：

1. 同一个 `DownloadTask` 从 `Paused` 回到 `Queued`；
2. 复用完全相同的 committed stem，不重新选择 `(2)` 后缀，也不附加内部 GUID；
3. yt-dlp 使用 `--continue` 和 `--part` 尝试从原临时文件续传；
4. 已经开始过下载的任务跳过重复 metadata preflight；
5. 恢复不增加重试次数。

下载时将 yt-dlp 的初始读取块设为 160 KiB，后续仍由工具自动调整。这能减少首次显示进度后立即暂停却没有数据写入磁盘的情况。进度显示的是已接收字节，不保证每个字节都已写入文件。首块还没写入时就暂停，或服务器不支持续传时，恢复可能从头开始。

这里的“暂停”不是把 Windows 进程挂起。应用会结束当前 yt-dlp 调用，再依赖 yt-dlp 和服务器的续传能力重启调用；某些站点或协议可能重新请求部分分片。后处理阶段拒绝暂停，以免损坏 FFmpeg 合并、封装或转码输出。

## 构建与自动测试

在 PowerShell 中进入项目根目录后运行：

```powershell
Set-Location "<project-root>"
.\scripts\restore.ps1
.\scripts\test.ps1 -Configuration Debug -NoRestore
.\scripts\test.ps1 -Configuration Release -NoRestore
```

当前测试宿主是 Microsoft Testing Platform。若普通 `dotnet test` 显示 0 项并以退出码 5 结束，应停止并改用上述脚本调用的真实测试可执行文件，不能把它报告为通过。

## 真实运行验收

1. 添加一个用户有权下载、体积足够大的 yt-dlp 媒体任务。
2. 等任务进入“下载中”，记录当前进度、已下载字节和任务文件名。
3. 点击“暂停”，确认状态变为“已暂停”、速度和 ETA 清零，进度与 `.part` 保留。
4. 点击“恢复”，确认继续同一任务和同一输出 stem，没有出现 `(2)` 或 GUID。
5. 观察下载是否从已有进度续传，而不是从 0 开始。
6. 完成后确认文件按钮、目录按钮、历史记录均指向 `after_move` 返回的真实最终路径。

自动测试涵盖状态机、跳过重复预检、固定文件名和重名处理。真实续传需单独验证：比对暂停时的临时文件与成品前缀、恢复后首个字节计数、日志和最终路径。不得据此推断所有站点都支持续传。
