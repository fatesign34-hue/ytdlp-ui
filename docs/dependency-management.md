# Dependency management

## Policy

Dependency downloads are defined only by the bundled `Resources/dependencies.json`. Remote responses cannot introduce a new executable URL, version or filename. Initial and redirect destinations must pass `TrustedDownloadSourcePolicy`; HTTPS, no URI user information, an approved host and an approved release path are mandatory.

Resolution order is:

1. user-configured absolute executable path;
2. `%LocalAppData%\IDM_UltraV3Pro\Tools\<id>\current`;
3. optional `tools` directory beside the application;
4. the existing process `PATH`;
5. explicit missing status and installation workflow.

The download directory is never searched for executables and the system `PATH` is never modified.

If a configured primary tool fails validation (including the minimum version check) and the managed copy passes, the dependency check and subsequent downloads use the same verified managed executable. This does not overwrite the custom path. Saving settings clears the selection so a corrected path can take priority again.

## Pinned components

| ID | Version | Required | Purpose |
|---|---:|---:|---|
| `yt-dlp` | 2026.12.12 | yes | media metadata and download engine |
| `ffmpeg` / `ffprobe` | 8.1.2 | yes | merge, remux, convert and probe |
| `deno` | 2.8.1 (minimum 2.3.0) | yes | yt-dlp YouTube EJS runtime |
| `aria2` | 1.37.0 | no | optional ordinary-file transfer |

Current yt-dlp documentation recommends Deno as its default external JavaScript runtime. Node is not selected because current yt-dlp requirements are stricter and Deno is the documented default for this use case. The official yt-dlp executable contains the required EJS scripts, so the application manages only Deno itself.

aria2 is not passed to yt-dlp for media manifests. Current yt-dlp guidance identifies native concurrent fragments as the supported media path, and recent security guidance specifically affects aria2c manifest handling. aria2 remains optional for explicit ordinary HTTPS file mode, with connection counts clamped to 1–16 and safe fallback to the built-in HTTP engine.

Exact SHA-256 values, expected lengths, license URLs and source URLs are recorded in the manifest and `THIRD_PARTY_NOTICES.md`.

Use [Gyan's 8.1.2 release](https://github.com/GyanD/codexffmpeg/releases/tag/8.1.2) for the 109,728,040-byte essentials ZIP. The earlier rotating package URL returned HTTP 404; the archive digest is unchanged.

## Installation transaction

`Core/DependencyInstaller.cs` is the public façade; work is split across dependency services.

1. Acquire an in-process operation gate and named cross-process install semaphore.
2. Resolve and validate an existing file by presence, x64 PE architecture, companion executables, version command and minimum version.
3. Use a private `.partial` file. Allow 20 seconds for connection setup and 60 seconds of network inactivity, not a whole-file deadline. Transient failures have a five-attempt budget (2/4/8/16 s backoff). Honor a longer Retry-After up to one minute; return control for longer waits. Refusals such as 403/404, invalid ranges, length conflicts and certificate errors stop immediately. Cancellation stops the batch.
4. Validate the declared length and SHA-256. Authenticode status is recorded when applicable; unsigned upstream files are not silently represented as signed.
5. Extract ZIP archives in an isolated temporary directory. Reject absolute/device paths, `.`/`..`, duplicate case-insensitive destinations, links/reparse points, excessive entries, expanded size and compression ratio.
6. Verify expected executables, x64 architecture and version commands before activation.
7. Check the exact staged version and compare the managed copy before replacement, including repair and offline import. Rename directories under the install lock, then validate again. Restore both prior slots on failure or cancellation; rollback ignores cancellation. Temporary Windows sharing errors get bounded retries. This is not a power-loss transaction.
8. Remove the working directory on return. If transient retries run out with a partial package, save one non-executable checkpoint for that pin. Explicit cancellation does not save a checkpoint.

### Resuming a component

A fresh request always starts at the bundled HTTPS URL. Every redirect is rechecked. Use byte ranges and, when available, a strong ETag for If-Range. Reject incompatible 206 responses, including wrong offsets or mismatched lengths. A complete 200 restarts at byte zero. A 416 discards the prefix and requests a full response within the remaining budget. The final manifest length and SHA-256 are mandatory before cache promotion, extraction or execution.

The managed cache can retain a `.resume` file after a transient failure. The key covers ID, version, URL, SHA-256 and expected length. Loading requires a matching identity, age of at most seven days, valid length and a recomputed prefix digest. This digest detects corruption; **only the bundled full hash establishes integrity**. The application consumes recognized checkpoints on the next online attempt for that pin, not on an offline import. This is not crash recovery. Unknown records are never used or replaced. No redirect URL or HTTP authorization is saved.

“Retry failed tools” acts on failed online items in the current window, not all missing components. Each retry is confirmed and rechecks installed status. Offline failures do not trigger automatic network access.

Downgrades are denied unless a future local manifest explicitly permits one. A downloaded filename never determines the installed version.

## Offline import and repair

The dependency window supports local EXE/ZIP import, retry, repair, cancel and log access. Offline content must match the pinned SHA-256 and validation rules; choosing a local file is not permission to execute arbitrary content. Repair reinstalls the same pinned descriptor and retains the previous valid version for rollback.

Network failure does not block application startup. Media actions remain unavailable until required dependencies validate, while the dependency page and ordinary built-in HTTPS downloads remain accessible.

## Updating the manifest

For each update:

1. review upstream release notes, minimum runtime changes, active security advisories, license and redistributor status;
2. use only an official release or explicitly documented Windows distributor;
3. download the exact asset independently, record byte length and SHA-256, and verify x64/version output;
4. update the allowlist only when the source path genuinely changes;
5. update notices and tests, restore in locked mode, run Release tests and perform a clean install/repair/rollback exercise.
