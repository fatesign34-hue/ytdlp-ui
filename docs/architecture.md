# Architecture

## 3.1.0 download center

`TaskListViewModel` filters a local WPF view; it does not mutate queue order or task lifetime.
`ApplicationPalette` switches a top-level resource dictionary so open windows update in place.
Quick download still enters the existing queue directly. For a single-media preview the same
unqueued task receives metadata, then `MediaSelectionViewModel` applies the chosen streams and
optional outputs only on confirmation. The queue can consume this preflight once within five
minutes if the link and settings revision are unchanged. Retries recheck metadata; soft resume
retains its independent skip path. Filename preview is advisory: the queue checks collisions
again when it reserves a stem, and only the final engine result determines the saved path.

The main window translates a session-only `MediaPreset` into mode and output parameters.
Quick downloads use bounded selectors or sorting preferences, while explicit stream IDs
from the picker take precedence. `StreamRecommendation` ranks only selectable formats in
the active filters. It respects the height ceiling, avoids incompatible WebM pairs, and
weighs included audio, codecs, frame rate and combined transfer size. A manual choice
can differ from the recommendation; an empty match cannot be submitted.

The picker debounces name edits and rejects stale checks. `RequestedOutputStem` is a
sanitized preference, not the collision-resolved preview. The queue checks again at
commit, retaining its original reservation across retry and soft resume. Neither the
media title nor the engine's final path is inferred from this text field. Removing a
finished row releases its in-memory reservation only. Disk collisions, including
partial files, are still checked when a new download reserves a name.

Terminal notifications are deduplicated by attempt on the task. Cancelling a wait
for queue shutdown does not cancel the shared cleanup operation. The activity
recorder drains after workers stop and before the log is disposed.

## Composition and startup

`App.xaml` has no `StartupUri`. `App.OnStartup` acquires the session-local single-instance mutex first. Only the primary process creates the composition root in `App/ApplicationServices.cs`, initializes paths, logging, settings/history/statistics, registers global exception handlers and displays `MainWindow`. `MainWindow` performs an asynchronous dependency status check; missing tools open the dependency manager without preventing the application shell from loading.

The project deliberately uses a small manual composition root instead of adding a runtime dependency-injection package. Interfaces still define testable service boundaries and can be moved to a container later without changing consumers.

```mermaid
flowchart LR
  App["App startup"] --> Paths["IApplicationPathService"]
  App --> Persistence["settings/history/statistics"]
  App --> Dependencies["dependency resolver + installer"]
  App --> Queue["IDownloadQueueService"]
  Queue --> Engines["yt-dlp / direct HTTPS / aria2"]
  Engines --> Runner["IProcessRunner"]
  Engines --> Post["FFmpeg media processor"]
  Queue --> Recorder["history + statistics recorder"]
  Queue --> VM["MainWindowViewModel"]
  VM --> Views["WPF views"]
```

## Boundaries

- `Services/Paths`: separates installation, configuration, state, logs, cache, tools, temp and downloads.
- `Persistence`: versioned UTF-8 JSON, cross-process semaphore, same-volume temporary files, backups, corruption recovery and atomic replacement.
- `Logging`: asynchronous channel-backed rolling logs and centralized sensitive-data redaction.
- `Processes`: one safe process executor for yt-dlp, FFmpeg, ffprobe and aria2; arguments are a list, both pipes are drained concurrently, cancellation kills the process tree.
- `Services/Dependencies`: fixed local manifest, trusted URL policy, retrying HTTPS transfer, SHA-256, PE architecture, Authenticode observation, safe archive extraction, version validation, transactional install and rollback.
- `Downloads`: explicit task state machine, dynamic concurrency gate, cancellable channel queue, engines, structured parsers and FFmpeg post-processing.
- `Services/History` and `Services/Statistics`: exact task timestamps/output paths and once-per-attempt cumulative metrics.
- `ViewModels` and `Views`: commands and presentation are separated from the queue and dependency services; long-running work is asynchronous.

## Task lifecycle

The coordinator is the only component that commits terminal state:

`Created → Queued → Resolving → WaitingForDependency | Downloading ↔ Paused → PostProcessing → Completed | Failed | Cancelled`

Failed/cancelled tasks may return to `Queued` through retry. Engines return a structured `DownloadEngineResult`; they do not independently mark a task complete. The queue emits one terminal event per `(TaskId, RetryCount)`. The recorder captures an immutable `DownloadAttempt` before enqueueing the write. Statistics keep the original task ID for the first attempt and a separate ID on retry; pause/resume shares the same attempt. Existing history and statistics files need no migration.

`YtDlpDownloadEngine` reports `SupportsPause = true` and implements soft pause. A pause request cancels the current yt-dlp invocation, `ProcessRunner` terminates the owned process tree, and the queue preserves `.part` files, the committed output stem and displayed progress. Resume requeues the same `DownloadTask`, reuses that stem, passes yt-dlp `--continue`/`--part`, and skips repeated metadata preflight once a download has started. This is restart-based continuation, not operating-system process suspension; pause is rejected during FFmpeg post-processing.

`DirectHttpDownloadEngine` and `Aria2DownloadEngine` continue to report `SupportsPause = false`. Their UI pause action remains disabled rather than presenting cancellation/retry as a completed pause.

For file-based Cookie authentication, `CookieArgumentProvider` treats the configured path as a read-only source. Each metadata or download invocation receives a unique working copy below `%LocalAppData%\IDM_UltraV3Pro\Temp\Cookies`; the lease cleans its owned directory in `DisposeAsync`, while stale owned directories are removed on later provider startup. Browser Cookie mode keeps its existing `--cookies-from-browser` behavior.

## Data and threading

`DownloadTask` captures the creating synchronization context and marshals property notifications to it. The queue uses `Channel<QueuedDownload>` with tracked workers and a dynamic concurrency gate. Each entry captures its attempt ID and cancellation token, so stale entries cannot remove a retry from the waiting count. Settings changes update the gate and invalidate dependency caches immediately. Application shutdown completes the channel, cancels queued/running tasks, kills owned process trees, drains terminal activity and flushes logs.

Logs and process captures are bounded. Task logs cap retained text; file logs roll at a size limit and expire by retention policy. Events are raised outside persistence locks where practical.
