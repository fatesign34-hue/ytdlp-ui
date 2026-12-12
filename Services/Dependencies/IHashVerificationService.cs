namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IHashVerificationService
{
    Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken = default);

    Task<bool> VerifySha256Async(
        string filePath,
        string expectedSha256,
        CancellationToken cancellationToken = default);
}
