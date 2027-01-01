using System.Data;
using DatingWeb.Application.Common;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DatingWeb.Infrastructure.Common;

public sealed class TransactionLockHelper : ITransactionLockHelper
{
    private readonly DatingWebDbContext _dbContext;

    public TransactionLockHelper(DatingWebDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AcquireCoupleLockAsync(Guid coupleId, CancellationToken cancellationToken = default)
    {
        if (_dbContext.Database.IsSqlServer())
        {
            var sql = "SELECT Status FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0 AND IsDeleted = 0";
            await _dbContext.Database
                .SqlQueryRaw<byte>(sql, coupleId)
                .ToListAsync(cancellationToken);
        }
    }

    public async Task<ApplicationResult<TResult>> ExecuteWithCoupleLockAsync<TResult>(
        Guid coupleId,
        Func<CancellationToken, Task<ApplicationResult<TResult>>> action,
        CancellationToken cancellationToken = default)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var existingTransaction = _dbContext.Database.CurrentTransaction;
            IDbContextTransaction? transaction = null;

            if (existingTransaction == null)
            {
                transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            }

            try
            {
                // Strict Lock Order 1: Lock app.Couples row first with UPDLOCK, ROWLOCK to serialize against disconnect
                if (_dbContext.Database.IsSqlServer())
                {
                    var sql = "SELECT Status FROM app.Couples WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0 AND IsDeleted = 0";
                    var statuses = await _dbContext.Database
                        .SqlQueryRaw<byte>(sql, coupleId)
                        .ToListAsync(cancellationToken);

                    if (statuses.Count == 0)
                    {
                        return ApplicationResult<TResult>.Failure(
                            ApplicationResultStatus.NotFound,
                            ErrorCodes.CoupleNotFound,
                            "Couple not found.");
                    }

                    if (statuses[0] != (byte)CoupleStatus.Active)
                    {
                        return ApplicationResult<TResult>.Failure(
                            ApplicationResultStatus.Conflict,
                            statuses[0] == (byte)CoupleStatus.Disconnected
                                ? ErrorCodes.CoupleDisconnectedReadonly
                                : ErrorCodes.CoupleNotActive,
                            "Couple is not active or has been disconnected.");
                    }
                }
                else
                {
                    var couple = await _dbContext.Couples.FirstOrDefaultAsync(c => c.Id == coupleId && !c.IsDeleted, cancellationToken);
                    if (couple == null)
                    {
                        return ApplicationResult<TResult>.Failure(
                            ApplicationResultStatus.NotFound,
                            ErrorCodes.CoupleNotFound,
                            "Couple not found.");
                    }
                    if (couple.Status != CoupleStatus.Active)
                    {
                        return ApplicationResult<TResult>.Failure(
                            ApplicationResultStatus.Conflict,
                            couple.Status == CoupleStatus.Disconnected
                                ? ErrorCodes.CoupleDisconnectedReadonly
                                : ErrorCodes.CoupleNotActive,
                            "Couple is not active or has been disconnected.");
                    }
                }

                var result = await action(cancellationToken);

                if (result.IsSuccess)
                {
                    if (transaction != null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }
                }
                else
                {
                    if (transaction != null)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                    }
                }

                return result;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                throw;
            }
            finally
            {
                if (transaction != null)
                {
                    await transaction.DisposeAsync();
                }
            }
        });
    }
}
