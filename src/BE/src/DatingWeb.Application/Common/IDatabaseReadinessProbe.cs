namespace DatingWeb.Application.Common;

public interface IDatabaseReadinessProbe
{
    Task<bool> ProbeAsync(int timeoutSeconds, CancellationToken cancellationToken = default);
}
