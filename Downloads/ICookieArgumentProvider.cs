using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

public interface ICookieArgumentProvider
{
    IReadOnlyList<string> GetAvailableBrowsers();

    ValueTask<ICookieArgumentLease> CreateArgumentsAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default);
}
