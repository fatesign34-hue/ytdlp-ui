# Troubleshooting

## Application does not start

Check `%LocalAppData%\IDM_UltraV3Pro\Logs`. Failures before normal logging create `startup-crash-*.log`. A second instance exits intentionally; close the existing instance or end it normally before retrying.

## Required dependency is missing or invalid

Open “依赖管理” and inspect status, detected/target versions and details.

- **Offline/network error:** retry when HTTPS is available or use offline import with the exact pinned asset.
- **CONNECT_TIMEOUT / READ_TIMEOUT / CONNECTION_LOST / RESPONSE_ENDED:** check connectivity, then choose “Retry failed tools”. After closing the window, use Install missing or install one component. Resume depends on the server and a matching checkpoint. A log entry with hop=0 refers to the original request; higher values indicate validated redirects.
- **TLS_AUTH / TLS_FAILED:** check system time and certificate trust. Do not disable verification. For HTTP 429 wait before trying again.
- **Hash/length mismatch or invalid range:** the package is not activated. Retry or import the exact pinned package. Never execute a partial file.
- **Architecture mismatch:** select the Windows x64 asset.
- **Version too old:** restore the managed version or update the local manifest through a reviewed release change.
- **Locked/permission denied:** close other application instances and security scanners that hold the staging file, then retry. No administrator elevation should normally be needed.

## YouTube preview or media request fails (3.1.0)

- A reset by itself does not identify a TLS failure or an expired session. For an explicit TLS handshake failure check the network and proxy; for certificate verification check the clock and certificate trust. Never bypass verification. A proxy connection error or HTTP 407 needs a working proxy. A DNS lookup failure needs name resolution. None of those messages is a request for cookies.

- For a connection timeout, check connectivity and any existing Windows proxy. The app can reuse a credential-free loopback HTTP proxy for a YouTube invocation, not a remote or authenticated proxy. It leaves explicit proxy environment settings alone. It does not disable TLS verification.
- A title and format list only prove that metadata was available. A 403 on the media request is a separate refusal, not evidence that cookies are invalid. Check that saving the video is permitted and review the yt-dlp version in dependency management. Do not disable security checks. For 429, wait before trying again.
- A definite network or access failure during a single-video quick download stops before assigning a filename or starting a second process. Use Retry after resolving the cause. Resuming a paused download still reuses its original name and partial file.

## yt-dlp reports login, private, regional or unavailable content

The application classifies and displays these failures but does not bypass access controls. Confirm that the account is authorized and the site permits downloading. Cookie use is opt-in; close the browser if its database is locked, choose a readable exported Cookie file, or leave Cookie disabled. Never send Cookie content in support logs.

## FFmpeg or ffprobe failure

Use dependency “修复” to validate both executables from the same fixed build. Confirm there is sufficient free space and that the source file still exists. Conversion writes a temporary output first; a failed conversion does not silently delete the original.

## aria2 falls back to the built-in downloader

This is expected if aria2 is unavailable, the server rejects range requests, or aria2 exits unsuccessfully. aria2 is optional and only handles ordinary HTTPS file mode. Media pages should use yt-dlp.

## History says the file is missing

History records yt-dlp's final `after_move` path. If the file was moved/deleted externally, the row is marked missing instead of throwing. Re-download creates a new task; deleting a history row never deletes the downloaded file.

## Download completed but the file does not open

Select its history row and check the full path below the table. If the file exists but Windows has no player associated with the extension, open its folder and use **Open with**, or choose a player in Windows Default apps. If access is denied, check the file permissions. Neither case needs a second download.

## Settings/history/statistics JSON is corrupt

The persistence layer renames the corrupt document with a `.corrupt-<timestamp>` suffix and attempts recovery from `.bak`. If both are invalid, safe defaults load and the original corrupt files remain available for manual diagnosis. Do not paste them publicly if they contain private media titles or URLs.

## Export diagnostics

Use the log window's diagnostic export. The ZIP contains system and dependency state, selected non-sensitive settings, and event times, severity and component names. Free-form messages and exception details stay local. If an existing ZIP is open in another program, close it or choose a different path and retry. Review any archive before sharing it.
