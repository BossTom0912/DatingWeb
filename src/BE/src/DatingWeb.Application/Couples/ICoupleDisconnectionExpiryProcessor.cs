namespace DatingWeb.Application.Couples;

public interface ICoupleDisconnectionExpiryProcessor
{
    Task<int> ProcessExpiredRequestsAsync(CancellationToken cancellationToken = default);
}
