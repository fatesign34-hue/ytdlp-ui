namespace IDM_UltraV3Pro.Models.Dependencies;

public enum DependencyInstallStage
{
    Waiting,
    Checking,
    Downloading,
    VerifyingHash,
    Extracting,
    VerifyingExecutable,
    Installing,
    RollingBack,
    Completed,
    Failed,
    Cancelled
}
