# Troubleshooting

## Application does not start

Check `%LocalAppData%\IDM_UltraV3Pro\Logs`. Failures before normal logging create `startup-crash-*.log`. A second instance exits intentionally; close the existing instance or end it normally before retrying.

## Required dependency is missing or invalid

Open “依赖管理” and inspect status, detected/target versions and details.

- **Offline/network error:** retry when HTTPS is available or use offline import with the exact pinned asset.
- **Hash/length mismatch:** do not execute the file. Delete the cached partial file through repair and re-download from the displayed source.
- **Architecture mismatch:** select the Windows x64 asset.
- **Version too old:** restore the managed version or update the local manifest through a reviewed release change.
- **Locked/permission denied:** close other application instances and security scanners that hold the staging file, then retry. No administrator elevation should normally be needed.

## yt-dlp reports login, private, regional or unavailable content

The application classifies and displays these failures but does not bypass access controls. Confirm that the account is authorized and the site permits downloading. Cookie use is opt-in; close the browser if its database is locked, choose a readable exported Cookie file, or leave Cookie disabled. Never send Cookie content in support logs.

## FFmpeg or ffprobe failure

Use dependency “修复” to validate both executables from the same fixed build. Confirm there is sufficient free space and that the source file still exists. Conversion writes a temporary output first; a failed conversion does not silently delete the original.

## aria2 falls back to the built-in downloader

This is expected if aria2 is unavailable, the server rejects range requests, or aria2 exits unsuccessfully. aria2 is optional and only handles ordinary HTTPS file mode. Media pages should use yt-dlp.

## History says the file is missing

History records yt-dlp's final `after_move` path. If the file was moved/deleted externally, the row is marked missing instead of throwing. Re-download creates a new task; deleting a history row never deletes the downloaded file.

## Settings/history/statistics JSON is corrupt

The persistence layer renames the corrupt document with a `.corrupt-<timestamp>` suffix and attempts recovery from `.bak`. If both are invalid, safe defaults load and the original corrupt files remain available for manual diagnosis. Do not paste them publicly if they contain private media titles or URLs.

## Export diagnostics

Use the log window's diagnostic export. The ZIP contains system/dependency state, redacted logs and non-sensitive feature flags. It excludes Cookie data, history URLs, download contents and configured paths. Review any archive before sharing it.
