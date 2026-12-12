namespace IDM_UltraV3Pro.Infrastructure;

public interface IUiDispatcher
{
    bool CheckAccess();

    Task InvokeAsync(Action action, CancellationToken cancellationToken = default);
}
