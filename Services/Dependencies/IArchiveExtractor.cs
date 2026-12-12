namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IArchiveExtractor
{
    Task ExtractZipAsync(
        string archivePath,
        string destinationDirectory,
        bool stripSingleRootDirectory,
        CancellationToken cancellationToken = default);
}
