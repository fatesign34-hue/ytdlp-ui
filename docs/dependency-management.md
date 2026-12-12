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

## Pinned components

| ID | Version | Required | Purpose |
|---|---:|---:|---|
| `yt-dlp` | 2026.06.09 | yes | media metadata and download engine |
| `ffmpeg` / `ffprobe` | 8.1.2 | yes | merge, remux, convert and probe |
| `deno` | 2.8.1 (minimum 2.3.0) | yes | yt-dlp YouTube EJS runtime |
| `aria2` | 1.37.0 | no | optional ordinary-file transfer |

Current yt-dlp documentation recommends Deno as its default external JavaScript runtime. Node is not selected because current yt-dlp requirements are stricter and Deno is the documented default for this use case. The official yt-dlp executable contains the required EJS scripts, so the application manages only Deno itself.

aria2 is not passed to yt-dlp for media manifests. Current yt-dlp guidance identifies native concurrent fragments as the supported media path, and recent security guidance specifically affects aria2c manifest handling. aria2 remains optional for explicit ordinary HTTPS file mode, with connection counts clamped to 1–16 and safe fallback to the built-in HTTP engine.

Exact SHA-256 values, expected lengths, license URLs and source URLs are recorded in the manifest and `THIRD_PARTY_NOTICES.md`.

## Installation transaction

`Core/DependencyInstaller.cs` is the public façade; work is split across dependency services.

1. Acquire an in-process operation gate and named cross-process install semaphore.
2. Resolve and validate an existing file by presence, x64 PE architecture, companion executables, version command and minimum version.
3. Download to a unique `.partial` file with a finite timeout, cancellation, three attempts and exponential backoff.
4. Validate the declared length and SHA-256. Authenticode status is recorded when applicable; unsigned upstream files are not silently represented as signed.
5. Extract ZIP archives in an isolated temporary directory. Reject absolute/device paths, `.`/`..`, duplicate case-insensitive destinations, links/reparse points, excessive entries, expanded size and compression ratio.
6. Verify expected executables, x64 architecture and version commands before activation.
7. Move `current` to `previous`, atomically activate the staged directory, validate again and roll back on failure.
8. Remove partial/staging files on failure and return a structured result containing stage, code, message and validation details.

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
