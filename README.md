# ytdlp-ui

## About / 多语言简介

| Language | ytdlp-ui · Windows x64 · WPF / .NET · yt-dlp · FFmpeg · aria2 |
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

**3.1.0:** Settings → Language → Save & apply. The published 3.0.3 RC1 does not include this language switcher.
Only download content you are allowed to access and save. Resume support depends on the source.

## 项目说明

ytdlp-ui（原名 IDM Ultra V3 Pro）是面向 Windows 10/11 x64 的 WPF 下载管理器。它可以下载用户有权获取的普通 HTTPS 文件，并通过 yt-dlp 获取受支持站点的公开视频或音频；FFmpeg 用于合并、封装、转码和媒体探测，aria2 仅作为普通文件直链的可选加速器。

**[下载 ytdlp-ui 3.1.0（Windows x64）](https://github.com/fatesign34-hue/ytdlp-ui/releases/tag/v3.1.0)** · [所有版本](https://github.com/fatesign34-hue/ytdlp-ui/releases) · [本地构建与验证](docs/build-and-release.md)

在发布页的 **Assets** 里选择 `ytdlp-ui-Setup-3.1.0.exe`。旧名 RC1 的安装包为 `IDM_UltraV3Pro_Setup_3.1.0.exe`。两者的数字版本都是 3.1.0，请按文件名和同一发布页的校验清单区分。

在小屏或高缩放下，格式选择窗中部可滚动查看文件名和保存目录，底部保留入队按钮。选中下载历史后，可在表格下方查看并复制完整标题和路径。

这是独立开发的第三方图形界面，与 yt-dlp 官方项目及 Internet Download Manager 均无官方关联。

本项目不提供 DRM、付费墙、登录权限或访问控制绕过功能。使用者必须遵守内容许可、站点条款和适用法律。

## 安装与首次启动（ytdlp-ui 3.1.0）

在安装包目录运行 `Get-FileHash -Algorithm SHA256 .\ytdlp-ui-Setup-3.1.0.exe`，与 `SHA256SUMS.txt` 中的同名条目核对。若摘要不一致，请停止安装。此版本未做 Authenticode 签名，摘要只能核对文件内容，不能确认发布者身份。请保留 Windows 安全保护。

1. 退出正在运行的旧版，运行 `ytdlp-ui-Setup-3.1.0.exe`。默认按当前用户安装到 `%LocalAppData%\Programs\ytdlp-ui`，不要求管理员权限。原位升级会保留旧版安装目录，无须先卸载或手动移动数据。
2. 安装结束后启动应用。缺少关键工具时会打开依赖管理向导；应用本身仍可启动，不会因离线或依赖损坏直接崩溃。
3. 查看组件版本、来源和许可证，确认后再下载。工具安装到 `%LocalAppData%\IDM_UltraV3Pro\Tools`，不会修改系统 `PATH`。
4. 离线环境可在“依赖管理”中导入与清单版本匹配的本地 EXE 或 ZIP；导入内容同样会经过哈希、架构和版本验证。

安装器采用小体积的在线引导方案，不把 yt-dlp、FFmpeg、Deno 或 aria2 二进制直接混入源码/安装包。卸载默认保留配置、历史、工具和用户下载文件；卸载时可选择额外清理缓存和托管工具，但不会删除下载内容。

## 使用（3.1.0）

- 在“设置”窗口顶部找到 **Language**，选择界面语言后保存。默认跟随系统，不支持的系统语言回退到英语。切换不更改字幕语言、媒体标题、文件名或历史记录。诊断日志和部分引擎错误保留原文。

- `Ctrl+L` 定位链接栏，回车或“快速下载”直接加入队列。`Ctrl+F` 按标题、作者或文件名搜索。状态筛选和紧凑模式只改变显示，不暂停任务。点击每行的 `…` 查看日志、打开目录或管理任务。
- 在链接栏下方选择快捷预设：最佳画质（MKV）、1080p MP4、720p 节省空间、原始音频、MP3 音频或最佳兼容性。预设只改变当前窗口内的选择，不自动下载、不改全局设置；手动修改模式或相关输出选项后切回“自定义”。1080p 和 720p 是高度上限，不会放大源视频。
- “解析并选择”适用于单条媒体。可选视频流、独立音轨、音频提取格式、字幕（含自动字幕）、封面和本次保存目录。关闭预览不入队；“加入队列”后才正式保留文件名。实际文件名可能因重名或封装而变化，流大小不等于输出文件大小。
- 在选择窗口，可按清晰度、FPS、动态范围、视频编码、是否含音轨组合筛选。点击“使用推荐”选中当前筛选内的建议组合；没有符合上限的推荐时需手动选流。将鼠标停在编码上可查看原始标识。最佳兼容性偏好 H.264 + AAC，不保证所有设备都支持源编码；节省空间会在同一清晰度下优先考虑较小的已知传输大小。
- “文件名”只填名称，不填路径，扩展名由输出格式决定。可用“还原标题”撤销改名。预计名称会避开同名文件与临时文件，实际名称在开始下载时再次核对。历史标题仍为媒体标题，路径以下载完成后实际文件为准。
- 解析失败可原地重新解析、检查组件或打开 Cookie 设置。请只在有访问权限时自行配置；按钮不会代为开启认证。未确认的预览不会创建下载任务。
- 在“设置 → 高级”选择深色、浅色或跟随系统。播放列表仍使用快速下载和原有设置；普通文件直链不进行媒体解析。
- 输入完整的 `https://` 链接，然后选择视频、纯音频、兼容模式或普通文件模式。
- 媒体模式支持分辨率、容器、字幕、缩略图及播放列表选项；真正的站点支持判断交给 yt-dlp。
- yt-dlp 任务支持软暂停：应用取消当前 yt-dlp 进程并保留 `.part`、已提交输出名和已显示进度；恢复时复用同一任务、同一输出名与 `--continue`，并跳过重复 metadata 预检。它不是操作系统级的进程挂起，站点是否能精确续传仍由 yt-dlp 和服务器决定。
- 最大下载并发可设为 1–16，yt-dlp 视频分片并发可设为 1–32，aria2 连接数可设为 1–16；设置保存后即时应用。
- 每个任务支持取消、重试、打开真实最终文件/目录和查看有界日志；历史记录使用 yt-dlp `after_move` 返回的真实路径，并维护累计下载统计。
- Cookie 默认关闭。文件模式把用户选择的 Cookie 文件视为只读源输入，为每次 yt-dlp 调用创建唯一私有工作副本，并在调用结束后清理；yt-dlp 不会收到用户设置的源文件路径。浏览器 Cookie 模式继续直接使用 `--cookies-from-browser`。Cookie 仍是敏感凭据，不会显示内容或写入日志。
- aria2 默认关闭，仅用于普通 HTTPS 文件直链。媒体分片仍由 yt-dlp 原生并发处理。

### 隔离验收（可选）

正常打开程序继续使用原有设置。要在本机用空白配置验收，请先关闭已运行的程序，再从发布目录运行 `& ".\ytdlp-ui.exe" --isolated-acceptance`。标题栏会显示“隔离验收”。每次启动在系统临时目录中创建新的 `ytdlp-ui-acceptance-…\IDM_UltraV3Pro`，不迁移旧设置、历史或统计，默认关闭 Cookie 和剪贴板监控。默认保存位置也在这个新目录中，可在主窗口查看。

这只是数据隔离，不是网络或安全沙箱。仍会使用本机网络以及正常的工具查找规则。请勿导入日常配置、打开 Cookie 或选择私人下载目录。临时文件夹不会由应用在退出时删除，也不保证由系统长期保留。正式下载请用普通模式。

## 手动配置依赖

3.1.0 要求 yt-dlp 2026.12.12 或更高版本。旧版可能能解析 YouTube 标题，但请求媒体时返回 403。请在“依赖管理”中更新，或离线导入与清单匹配的官方 Windows x64 文件。自定义路径验证失败时，若托管版本验证通过，解析与下载都会使用托管版本，原路径设置不变。此更新不能解决所有 403，也不能替代访问权限。

安装向导可选简体中文或英文，与应用内的十种语言设置相互独立。组件下载在 60 秒内未收到数据时超时，暂时性故障最多尝试 5 次。失败后可选择“仅重试失败项”，支持续传时会复用已验证的片段；主动取消不会创建续传记录。也可以按固定版本离线导入。FFmpeg 8.1.2 使用 [Gyan 的固定归档](https://github.com/GyanD/codexffmpeg/releases/tag/8.1.2)，与原包哈希一致。请保留 ZIP 原样导入。

“设置 → 工具路径”接受绝对可执行文件路径，解析顺序是：用户指定路径、应用托管工具、应用目录下的便携工具、`PATH`。程序不再扫描下载目录。修改路径后会立即清除缓存并重新验证。

受管版本、下载地址和 SHA-256 位于 `Resources/dependencies.json`；不要把远程 JSON 或来源不明的可执行文件加入清单。详细策略见 [依赖管理](docs/dependency-management.md)。

## 用户数据位置

ytdlp-ui 与旧版共用同一个用户数据目录和单实例锁。路径中的 `IDM_UltraV3Pro` 是兼容标识，请勿手动改名。旧的固定任务栏图标若失效，请从开始菜单重新固定 `ytdlp-ui`。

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
dotnet build .\ytdlp-ui.slnx -c Debug --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Debug\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 226
dotnet build .\ytdlp-ui.slnx -c Release --no-restore
& ".\artifacts\bin\IDM_UltraV3Pro.Tests\Release\net10.0-windows\IDM_UltraV3Pro.Tests.exe" --minimum-expected-tests 226
.\scripts\publish.ps1 -Runtime win-x64 -NoRestore
.\scripts\build-installer.ps1 -SkipPublish
```

本项目使用 Microsoft Testing Platform。不要把普通 `dotnet test` 返回“发现 0 项、退出码 5”的结果当成通过；发布验证必须运行上面的测试可执行文件并设置 `--minimum-expected-tests 226`，或使用等价的 `scripts\test.ps1` 入口。

发布目录是 `artifacts\publish\win-x64`，本地构建的安装包输出到 `artifacts\installer\ytdlp-ui-Setup-3.1.0.exe`。主程序为 `ytdlp-ui.exe`。发布是 `net10.0-windows`、`win-x64`、self-contained、single-file 主程序；WPF/运行时可能仍生成必要旁加载文件，因此安装器会复制完整发布目录，而不是只复制 EXE。

更多信息：

- [架构](docs/architecture.md)
- [构建与发布](docs/build-and-release.md)
- [3.1.0 人工验收清单](docs/manual-acceptance.md)
- [故障排查](docs/troubleshooting.md)
- [隐私说明](docs/privacy.md)
- [安全策略](SECURITY.md)
- [第三方许可](THIRD_PARTY_NOTICES.md)

## 常见问题

- YouTube 连接超时：3.1.0 会把 Windows 为该链接选定的本机 HTTP 代理用于 yt-dlp 解析和下载。已有代理环境变量和排除规则优先，不修改系统设置。没有本机代理时按原配置运行。
- 能看到标题却收到 403：页面解析和媒体下载是两次不同的请求。请核对下载权限和依赖管理中的工具版本。403 不等于 Cookie 无效；429 表示请求过于频繁，请稍后再试。
- “缺少依赖”：打开依赖管理，重试、修复或离线导入。离线时普通文件内置下载仍可用，媒体功能保持禁用。
- Cookie 读取失败：先关闭浏览器后重试，或导出为可读 Cookie 文件；程序不会规避浏览器/Windows 的权限和解密机制。
- 下载完成但文件不可见：历史记录会显示“文件不存在”，可查看任务日志中的 `after_move` 最终路径。
- 诊断：从日志窗口导出 ZIP。包内只含系统和工具状态、部分设置开关与计数，以及事件时间、级别和模块名。日志正文、异常详情、网址、用户路径和 Cookie 不会导出。

## 许可证

本项目当前源码采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE)，标识为 `LicenseRef-MITNC-1.0`。这是一份源码可用许可，不是标准 MIT 许可证，也不符合 OSI 的开源定义。

许可第 2 条排除 Anthropic 及条款定义的相关方。独立用户为自身非 Anthropic 目的使用自选工具不受该条限制，但这不授予 Anthropic 保留、训练或评估本项目内容的权利。再分发时须保留版权声明、许可声明及第 2 条限制，具体以 [LICENSE](LICENSE) 为准。

已发布的 [v3.0.3-rc.1](https://github.com/fatesign34-hue/ytdlp-ui/releases/tag/v3.0.3-rc.1) 仍适用[该版本的 MIT 许可证](https://github.com/fatesign34-hue/ytdlp-ui/blob/v3.0.3-rc.1/LICENSE)。外部工具和构建依赖保留各自许可证，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
