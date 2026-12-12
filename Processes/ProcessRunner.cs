using System.Diagnostics;
using System.Text;
using IDM_UltraV3Pro.Logging;

namespace IDM_UltraV3Pro.Processes;

public sealed class ProcessRunner : IProcessRunner
{
    private readonly ILoggingService? _logging;

    public ProcessRunner(ILoggingService? logging = null)
    {
        _logging = logging;
    }

    public async Task<ProcessResult> RunAsync(
        ProcessRequest request,
        Action<ProcessOutputLine>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);

        if (request.Timeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Process timeout must be greater than zero.");
        }

        DateTimeOffset startTime = DateTimeOffset.Now;
        BoundedTextBuffer standardOutput = new(request.MaximumCapturedCharacters);
        BoundedTextBuffer standardError = new(request.MaximumCapturedCharacters);

        using Process process = new();
        process.StartInfo = CreateStartInfo(request);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!process.Start())
            {
                return CreateStartFailure(
                    startTime,
                    standardOutput,
                    standardError,
                    "Process.Start returned false.",
                    wasCancelled: false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CreateStartFailure(
                startTime,
                standardOutput,
                standardError,
                "Process execution was cancelled before startup.",
                wasCancelled: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            _logging?.Error("ProcessRunner", $"Unable to start process '{Path.GetFileName(request.FileName)}'.", exception);
            return CreateStartFailure(
                startTime,
                standardOutput,
                standardError,
                SensitiveDataRedactor.Redact(exception.Message),
                wasCancelled: false);
        }

        _logging?.Debug(
            "ProcessRunner",
            $"Started '{Path.GetFileName(request.FileName)}' with {request.Arguments.Count} argument(s). PID={process.Id}.");

        Task outputTask = ReadStreamAsync(
            process.StandardOutput,
            ProcessOutputSource.StandardOutput,
            standardOutput,
            onOutput);
        Task errorTask = ReadStreamAsync(
            process.StandardError,
            ProcessOutputSource.StandardError,
            standardError,
            onOutput);

        using CancellationTokenSource? timeoutSource = request.Timeout.HasValue
            ? new CancellationTokenSource(request.Timeout.Value)
            : null;
        using CancellationTokenSource linkedSource = timeoutSource is null
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        bool wasCancelled = false;
        bool timedOut = false;

        try
        {
            await process.WaitForExitAsync(linkedSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = timeoutSource?.IsCancellationRequested == true && !cancellationToken.IsCancellationRequested;
            wasCancelled = cancellationToken.IsCancellationRequested;
            TryKillProcessTree(process);
            await WaitForExitAfterKillAsync(process).ConfigureAwait(false);
        }

        await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false);

        DateTimeOffset endTime = DateTimeOffset.Now;
        int? exitCode = TryGetExitCode(process);
        _logging?.Debug(
            "ProcessRunner",
            $"Process '{Path.GetFileName(request.FileName)}' ended with exit code {exitCode?.ToString() ?? "unavailable"}. " +
            $"Cancelled={wasCancelled}, TimedOut={timedOut}.");

        return new ProcessResult(
            exitCode,
            standardOutput.ToString(),
            standardError.ToString(),
            startTime,
            endTime,
            endTime - startTime,
            wasCancelled,
            timedOut,
            true,
            standardOutput.WasTruncated || standardError.WasTruncated,
            null);
    }

    private static ProcessStartInfo CreateStartInfo(ProcessRequest request)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = request.FileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
        {
            startInfo.WorkingDirectory = Path.GetFullPath(request.WorkingDirectory);
        }

        foreach (string argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in request.EnvironmentVariables)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        return startInfo;
    }

    private static async Task ReadStreamAsync(
        StreamReader reader,
        ProcessOutputSource source,
        BoundedTextBuffer buffer,
        Action<ProcessOutputLine>? callback)
    {
        while (true)
        {
            string? line = await reader.ReadLineAsync().ConfigureAwait(false);
            if (line is null)
            {
                return;
            }

            buffer.AppendLine(line);

            if (callback is not null)
            {
                try
                {
                    callback(new ProcessOutputLine(DateTimeOffset.Now, source, line));
                }
                catch (Exception exception)
                {
                    System.Diagnostics.Debug.WriteLine($"Process output callback failed: {exception}");
                }
            }
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine($"Unable to terminate process tree: {exception.Message}");
        }
    }

    private static async Task WaitForExitAfterKillAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static int? TryGetExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static ProcessResult CreateStartFailure(
        DateTimeOffset startTime,
        BoundedTextBuffer standardOutput,
        BoundedTextBuffer standardError,
        string error,
        bool wasCancelled)
    {
        DateTimeOffset endTime = DateTimeOffset.Now;
        return new ProcessResult(
            null,
            standardOutput.ToString(),
            standardError.ToString(),
            startTime,
            endTime,
            endTime - startTime,
            wasCancelled,
            false,
            false,
            false,
            error);
    }
}
