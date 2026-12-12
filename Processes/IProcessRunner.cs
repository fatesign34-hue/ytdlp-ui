namespace IDM_UltraV3Pro.Processes;

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(
        ProcessRequest request,
        Action<ProcessOutputLine>? onOutput = null,
        CancellationToken cancellationToken = default);
}
