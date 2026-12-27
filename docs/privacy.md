# Privacy

## Single-media preview (3.1.0 development)

Choosing preview launches yt-dlp with the configured authentication policy for a metadata request.
Cancelling stops the operation but cannot undo requests already made. A preview may fetch a cover
from the listed YouTube, Vimeo or Bilibili image hosts in `Views/PreviewCover.cs` over HTTPS.
That separate image request does not send browser cookies or default credentials, follow redirects,
or write an image cache. The host receives a normal request including the thumbnail URL and client IP.
Images are limited to 3 MiB and 4096 pixels per side, with a six-second request timeout.
Saving a cover beside the media is a separate, explicit download option.

Preset selection, filtering, recommendations and filename checks are local. They do not
contact a translation or recommendation service. Retrying a preview sends a new metadata
request; opening cookie settings does not enable authentication or start a download.

ytdlp-ui is a local desktop application. It does not implement analytics, advertising, a cloud account or application telemetry.

## Data processed locally

- settings and selected feature flags;
- download task metadata, timestamps, engine/format, result status and final output path;
- aggregate download counts, bytes and durations;
- bounded application/task logs;
- under Cache/Dependencies, pinned packages and optional interrupted package checkpoints (partial bytes, hashed pin identity, byte count, prefix checksum and optional strong ETag). Checkpoints older than seven days are not resumed. No signed redirect URLs are stored in these records;
- optional clipboard URLs while clipboard monitoring is explicitly enabled;
- optional Cookie file path or browser source selection when Cookie use is explicitly enabled.

Clipboard monitoring uses the Windows clipboard-change notification, ignores non-URL content and deduplicates recent URLs. It never defaults to automatic download. The application does not persist non-URL clipboard contents.

## Cookies and authenticated content

Cookie use is off by default. File mode treats the configured Cookie file as a read-only source input: for every yt-dlp metadata or download invocation, the application verifies that the source is readable, copies its bytes into a unique application-owned directory below `%LocalAppData%\IDM_UltraV3Pro\Temp\Cookies`, passes only that working-copy path to yt-dlp, and removes the owned directory when the invocation finishes. Concurrent invocations never share a writable Cookie jar, and the configured source path is not replaced with the temporary path.

Because yt-dlp may update a file supplied through `--cookies`, this lease prevents it from writing back to the user's source file. Cleanup runs after success, nonzero exit, runner exception, metadata parse error, cancellation and timeout. A cleanup failure is logged as a redacted warning without failing the download; a later provider startup removes stale application-owned working directories. Browser mode is unchanged and passes only a supported browser identifier through `--cookies-from-browser`.

The application does not display or log Cookie values and does not attempt to bypass browser/operating-system protections. Browser-lock, permission and decryption failures are reported as failures rather than worked around. Cookie files remain sensitive credentials and should be stored and backed up accordingly.

## Logs and diagnostics

The redactor removes Cookie arguments, Authorization values, common token/session assignments, URL credentials, query strings and fragments. Logs roll and expire according to the application's retention settings. Local messages can still contain titles, URL paths and local file paths. Diagnostic ZIPs include coarse system and dependency state, selected non-sensitive settings and event metadata (time, severity and a known component name, or Other). They omit free-form messages, exception details, settings files, history, downloads, Cookie data and private paths.

## Network connections

- User-entered HTTPS endpoints are contacted only when the user requests metadata or a download.
- For supported HTTPS YouTube hosts, the app can pass the existing Windows-selected local HTTP proxy to yt-dlp via `--proxy`. It applies to the whole tool invocation, including media requests. Only loopback addresses without embedded credentials, paths, queries or fragments qualify. The app does not configure a proxy, change Windows settings or persist this address. The endpoint is visible in the child process arguments.
- Explicit HTTP(S)/ALL proxy environment settings, a matching NO_PROXY entry or a Windows bypass for the input URL leave yt-dlp's routing unchanged. Other sites retain their existing behavior.
- Fixed dependency release endpoints are contacted only after the user confirms installation/update/repair.
- Redirects remain HTTPS and are validated against the operation's security policy.

The software does not weaken TLS validation or accept certificate errors.

## Deletion and uninstall

Removing a history entry does not delete the corresponding file. The installer removes program files on uninstall but retains `%LocalAppData%\IDM_UltraV3Pro` by default. The uninstaller can optionally remove `Cache` and `Tools`; it never targets the configured download directory. Users may manually remove remaining config/data/log directories after reviewing them.
