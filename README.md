# IDM Ultra V3 Pro

## About / 多语言简介

| Language | IDM Ultra V3 Pro · Windows x64 · WPF / .NET · yt-dlp · FFmpeg · aria2 |
|---|---|
| 简体中文 | Windows 下载管理器，支持媒体与 HTTPS 文件下载、任务队列和断点续传。 |
| 繁體中文 | Windows 下載管理員，支援媒體與 HTTPS 檔案下載、工作佇列及續傳。 |
| English | Windows download manager for media and HTTPS files, with a queue and resumable transfers. |
| 日本語 | メディアと HTTPS ファイルに対応し、キュー管理と再開機能を備えた Windows 用ダウンロードマネージャーです。 |
| 한국어 | 미디어 및 HTTPS 파일 다운로드, 대기열 관리와 이어받기를 지원하는 Windows 다운로드 관리자입니다. |
| Español | Gestor de descargas para Windows con cola y reanudación para contenido multimedia y archivos HTTPS. |
| Français | Gestionnaire de téléchargements pour Windows avec file d’attente et reprise des téléchargements de médias et de fichiers HTTPS. |
| Deutsch | Windows-Downloadmanager für Medien und HTTPS-Dateien mit Warteschlange und fortsetzbaren Downloads. |
| Português (Brasil) | Gerenciador de downloads para Windows com fila e retomada de downloads de mídia e arquivos HTTPS. |
| Русский | Менеджер загрузок для Windows с очередью и докачкой медиафайлов и файлов по HTTPS. |

Only download content you are allowed to access and save. Resume support depends on the source.

## 项目说明

IDM Ultra V3 Pro 是面向 Windows 10/11 x64 的 WPF 下载管理器。它可以下载用户有权获取的普通 HTTPS 文件，并通过 yt-dlp 获取受支持站点的公开视频或音频；FFmpeg 用于合并、封装、转码和媒体探测，aria2 仅作为普通文件直链的可选加速器。

当前版本为 **3.0.3 候选版 1**（WPF / .NET 10 / win-x64）。[真实运行验收](docs/final-verification.md)尚未完成。

本项目独立开发，与 Internet Download Manager 及其开发商无官方关联。

本项目不提供 DRM、付费墙、登录权限或访问控制绕过功能。使用者必须遵守内容许可、站点条款和适用法律。

## 安装与首次启动

从项目 Releases 的 `v3.0.3-rc.1` 页面获取安装包和 `SHA256SUMS.txt`。在下载目录打开 PowerShell，运行 `Get-FileHash -Algorithm SHA256 .\IDM_UltraV3Pro_Setup_3.0.3.exe`。若摘要与清单中同名文件不一致，请停止安装。候选安装包未签名，请保留 Windows 安全保护。

1. 运行 `IDM_UltraV3Pro_Setup_3.0.3.exe`。默认按当前用户安装到 `%LocalAppData%\Programs\IDM Ultra V3 Pro`，不要求管理员权限。
2. 安装结束后启动应用。缺少关键工具时会打开依赖管理向导；应用本身仍可启动，不会因离线或依赖损坏直接崩溃。
3. 查看组件版本、来源和许可证，确认后再下载。工具安装到 `%LocalAppData%\IDM_UltraV3Pro\Tools`，不会修改系统 `PATH`。
4. 离线环境可在“依赖管理”中导入与清单版本匹配的本地 EXE 或 ZIP；导入内容同样会经过哈希、架构和版本验证。

安装器采用小体积的在线引导方案，不把 yt-dlp、FFmpeg、Deno 或 aria2 二进制直接混入源码/安装包。卸载默认保留配置、历史、工具和用户下载文件；卸载时可选择额外清理缓存和托管工具，但不会删除下载内容。

## 使用

- 输入完整的 `https://` 链接，然后选择视频、纯音频、兼容模式或普通文件模式。
- 媒体模式支持分辨率、容器、字幕、缩略图及播放列表选项；真正的站点支持判断交给 yt-dlp。
- yt-dlp 任务支持软暂停：应用取消当前 yt-dlp 进程并保留 `.part`、已提交输出名和已显示进度；恢复时复用同一任务、同一输出名与 `--continue`，并跳过重复 metadata 预检。它不是操作系统级的进程挂起，站点是否能精确续传仍由 yt-dlp 和服务器决定。
- 最大下载并发可设为 1–16，yt-dlp 视频分片并发可设为 1–32，aria2 连接数可设为 1–16；设置保存后即时应用。
- 每个任务支持取消、重试、打开真实最终文件/目录和查看有界日志；历史记录使用 yt-dlp `after_move` 返回的真实路径，并维护累计下载统计。
- Cookie 默认关闭。文件模式把用户选择的 Cookie 文件视为只读源输入，为每次 yt-dlp 调用创建唯一私有工作副本，并在调用结束后清理；yt-dlp 不会收到用户设置的源文件路径。浏览器 Cookie 模式继续直接使用 `--cookies-from-browser`。Cookie 仍是敏感凭据，不会显示内容或写入日志。
- aria2 默认关闭，仅用于普通 HTTPS 文件直链。媒体分片仍由 yt-dlp 原生并发处理。

## 手动配置依赖

“设置 → 工具路径”接受绝对可执行文件路径，解析顺序是：用户指定路径、应用托管工具、应用目录下的便携工具、`PATH`。程序不再扫描下载目录。修改路径后会立即清除缓存并重新验证。

受管版本、下载地址和 SHA-256 位于 `Resources/dependencies.json`；不要把远程 JSON 或来源不明的可执行文件加入清单。详细策略见 [依赖管理](docs/dependency-management.md)。

## 用户数据位置

| 数据 | 路径 |
|---|---|
| 设置 | `%LocalAppData%\IDM_UltraV3Pro\Config` |
| 历史与统计 | `%LocalAppData%\IDM_UltraV3Pro\Data` |
| 日志 | `%LocalAppData%\IDM_UltraV3Pro\Logs` |
| 缓存 | `%LocalAppData%\IDM_UltraV3Pro\Cache` |
| 托管工具 | `%LocalAppData%\IDM_UltraV3Pro\Tools` |
| 临时文件 | `%LocalAppData%\IDM_UltraV3Pro\Temp` |
| 默认下载目录 | 当前用户的 Windows“下载”已知文件夹 |

旧版 `%AppData%\IDM_UltraV3Pro` 数据仅在目标不存在或旧文件更新时迁移，不覆盖更新数据。JSON 使用临时文件、备份和原子替换；损坏文件会改名保留后尝试从 `.bak` 恢复。

## 构建、测试和发布

要求 Windows x64、PowerShell 7、与 `global.json` 匹配的 .NET 10 SDK。安装包构建另需 Inno Setup 6。以下命令按顺序执行，任一步失败就停止。

```powershell
Set-Location "<project-root>"
.\scripts\restore.ps1
dotnet build .\IDM_UltraV3Pro.slnx -c Debug --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Debug\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 79
dotnet build .\IDM_UltraV3Pro.slnx -c Release --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Release\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 79
.\scripts\publish.ps1 -Runtime win-x64 -NoRestore
.\scripts\build-installer.ps1 -SkipPublish
```

本项目使用 Microsoft Testing Platform。不要把普通 `dotnet test` 返回“发现 0 项、退出码 5”的结果当成通过；发布验证必须运行上面的测试可执行文件并设置 `--minimum-expected-tests 79`，或使用等价的 `scripts\test.ps1` 入口。

发布目录是 `artifacts\publish\win-x64`，安装包输出到 `artifacts\installer\IDM_UltraV3Pro_Setup_3.0.3.exe`。发布是 `net10.0-windows`、`win-x64`、self-contained、single-file 主程序；WPF/运行时可能仍生成必要旁加载文件，因此安装器会复制完整发布目录，而不是只复制 EXE。

更多信息：

- [架构](docs/architecture.md)
- [构建与发布](docs/build-and-release.md)
- [故障排查](docs/troubleshooting.md)
- [隐私说明](docs/privacy.md)
- [安全策略](SECURITY.md)
- [第三方许可](THIRD_PARTY_NOTICES.md)

## 常见问题

- “缺少依赖”：打开依赖管理，重试、修复或离线导入。离线时普通文件内置下载仍可用，媒体功能保持禁用。
- Cookie 读取失败：先关闭浏览器后重试，或导出为可读 Cookie 文件；程序不会规避浏览器/Windows 的权限和解密机制。
- 下载完成但文件不可见：历史记录会显示“文件不存在”，可查看任务日志中的 `after_move` 最终路径。
- 诊断：打开日志窗口或导出诊断包。诊断包不含 Cookie、历史 URL、下载内容和用户路径设置。

## 许可证

本项目当前源码采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE)，标识为 `LicenseRef-MITNC-1.0`。这是一份源码可用许可，不是标准 MIT 许可证，也不符合 OSI 的开源定义。

许可第 2 条排除 Anthropic 及条款定义的相关方。独立用户为自身非 Anthropic 目的使用自选工具不受该条限制，但这不授予 Anthropic 保留、训练或评估本项目内容的权利。再分发时须保留版权声明、许可声明及第 2 条限制，具体以 [LICENSE](LICENSE) 为准。

已发布的 [v3.0.3-rc.1](https://github.com/fatesign34-hue/IDM-UltraV3Pro/releases/tag/v3.0.3-rc.1) 仍适用[该版本的 MIT 许可证](https://github.com/fatesign34-hue/IDM-UltraV3Pro/blob/v3.0.3-rc.1/LICENSE)。外部工具和构建依赖保留各自许可证，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
