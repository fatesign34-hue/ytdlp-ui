# Privacy

IDM Ultra V3 Pro is a local desktop application. It does not implement analytics, advertising, a cloud account or application telemetry.

## Data processed locally

- settings and selected feature flags;
- download task metadata, timestamps, engine/format, result status and final output path;
- aggregate download counts, bytes and durations;
- bounded application/task logs;
- optional clipboard URLs while clipboard monitoring is explicitly enabled;
- optional Cookie file path or browser source selection when Cookie use is explicitly enabled.

Clipboard monitoring uses the Windows clipboard-change notification, ignores non-URL content and deduplicates recent URLs. It never defaults to automatic download. The application does not persist non-URL clipboard contents.

## Cookies and authenticated content

Cookie use is off by default. File mode treats the configured Cookie file as a read-only source input: for every yt-dlp metadata or download invocation, the application verifies that the source is readable, copies its bytes into a unique application-owned directory below `%LocalAppData%\IDM_UltraV3Pro\Temp\Cookies`, passes only that working-copy path to yt-dlp, and removes the owned directory when the invocation finishes. Concurrent invocations never share a writable Cookie jar, and the configured source path is not replaced with the temporary path.

Because yt-dlp may update a file supplied through `--cookies`, this lease prevents it from writing back to the user's source file. Cleanup runs after success, nonzero exit, runner exception, metadata parse error, cancellation and timeout. A cleanup failure is logged as a redacted warning without failing the download; a later provider startup removes stale application-owned working directories. Browser mode is unchanged and passes only a supported browser identifier through `--cookies-from-browser`.

The application does not display or log Cookie values and does not attempt to bypass browser/operating-system protections. Browser-lock, permission and decryption failures are reported as failures rather than worked around. Cookie files remain sensitive credentials and should be stored and backed up accordingly.

## Logs and diagnostics

The redactor removes Cookie arguments, Authorization values, common token/session assignments, URL credentials, query strings and fragments. Logs roll and expire according to the application's retention settings. Diagnostic export excludes settings files, history, downloads, Cookie data and private paths; it includes only redacted logs and coarse system/dependency state.

## Network connections

- User-entered HTTPS endpoints are contacted only when the user requests metadata or a download.
- Fixed dependency release endpoints are contacted only after the user confirms installation/update/repair.
- Redirects remain HTTPS and are validated against the operation's security policy.

The software does not weaken TLS validation or accept certificate errors.

## Deletion and uninstall

Removing a history entry does not delete the corresponding file. The installer removes program files on uninstall but retains `%LocalAppData%\IDM_UltraV3Pro` by default. The uninstaller can optionally remove `Cache` and `Tools`; it never targets the configured download directory. Users may manually remove remaining config/data/log directories after reviewing them.
