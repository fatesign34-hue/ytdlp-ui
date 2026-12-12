namespace IDM_UltraV3Pro.Processes;

public sealed record ProcessOutputLine(
    DateTimeOffset Timestamp,
    ProcessOutputSource Source,
    string Text);
