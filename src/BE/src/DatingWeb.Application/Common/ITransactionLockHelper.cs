namespace DatingWeb.Application.Common;

public interface ITransactionLockHelper
{
    Task AcquireCoupleLockAsync(
        Guid coupleId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<TResult>> ExecuteWithCoupleLockAsync<TResult>(
        Guid coupleId,
        Func<CancellationToken, Task<ApplicationResult<TResult>>> action,
        CancellationToken cancellationToken = default);
}
