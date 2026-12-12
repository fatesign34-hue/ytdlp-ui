namespace IDM_UltraV3Pro.Services.Settings;

public sealed record SettingsValidationError(string PropertyName, string Message);

public sealed class SettingsValidationResult
{
    public SettingsValidationResult(IEnumerable<SettingsValidationError> errors)
    {
        Errors = errors.ToArray();
    }

    public IReadOnlyList<SettingsValidationError> Errors { get; }

    public bool IsValid => Errors.Count == 0;

    public string ToDisplayMessage() => string.Join(Environment.NewLine, Errors.Select(error => $"• {error.Message}"));
}
