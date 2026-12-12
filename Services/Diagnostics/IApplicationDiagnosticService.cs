namespace IDM_UltraV3Pro.Services.Diagnostics;

public interface IApplicationDiagnosticService
{
    Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default);
}
