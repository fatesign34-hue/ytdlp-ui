namespace IDM_UltraV3Pro.Downloads;

public interface ICookieArgumentLease : IAsyncDisposable
{
    IReadOnlyList<string> Arguments { get; }
}
