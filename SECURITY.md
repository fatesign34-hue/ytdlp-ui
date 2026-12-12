# Security policy

## Supported version

当前维护版本为 3.x，目标平台是 Windows 10/11 x64 与 .NET 10 self-contained 发布。

## Reporting a vulnerability

如仓库的 Security 页面提供私密漏洞报告入口，请使用该入口。若入口不可用，请仅在 Issue 中请求私密联系方式，勿公开漏洞利用细节、Cookie、敏感 URL、令牌、签名证书、崩溃包或个人下载记录。私密报告可包含版本、复现步骤、预期与实际行为和脱敏日志。

## Security boundaries

- 只支持用户有权访问的内容；不接受 DRM、付费墙、登录权限或访问控制绕过请求。
- 外部进程参数通过 `ProcessStartInfo.ArgumentList` 传递，不经 `cmd.exe` 或 PowerShell 拼接。
- 依赖 URL 固定在本地清单中并受 HTTPS 主机/路径允许列表约束；下载后验证长度和 SHA-256。
- ZIP 解压拒绝绝对路径、设备路径、`..`、重复目标、符号链接、重解析点和异常压缩比。
- 日志会隐藏 Cookie、Authorization、凭据以及 URL 查询和片段；诊断包不导出设置、历史或下载内容。
- 应用不修改系统 `PATH`，工具保存在当前用户可写目录，默认安装不请求管理员权限。

依赖清单或安装器签名配置发生变更时，应重新执行供应链审查、锁文件还原、Release 测试和发布目录审计。
