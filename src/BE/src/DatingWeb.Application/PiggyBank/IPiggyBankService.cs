using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.PiggyBank;

namespace DatingWeb.Application.PiggyBank;

public sealed record PiggyBankTransactionOutcome(
    PiggyBankTransactionResultResponse Result,
    bool IsIdempotentReplay = false,
    int ReplayStatusCode = 201,
    string? ReplayBodyJson = null);

public interface IPiggyBankService
{
    Task<ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>> ListGoalsAsync(
        Guid userId,
        PiggyBankGoalQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PiggyBankGoalDetailResponse>> GetGoalByIdAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PiggyBankGoalDetailResponse>> CreateGoalAsync(
        Guid userId,
        CreatePiggyBankGoalRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PiggyBankGoalDetailResponse>> UpdateGoalAsync(
        Guid userId,
        Guid goalId,
        UpdatePiggyBankGoalRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PiggyBankGoalDetailResponse>> ArchiveGoalAsync(
        Guid userId,
        Guid goalId,
        ArchivePiggyBankGoalRequest request,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PagedResult<PiggyBankTransactionResponse>>> ListTransactionsAsync(
        Guid userId,
        Guid goalId,
        PiggyBankTransactionQuery query,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<PiggyBankTransactionOutcome>> CreateTransactionAsync(
        Guid userId,
        Guid goalId,
        string? idempotencyKeyHeader,
        CreatePiggyBankTransactionRequest request,
        string? rawPayloadJson = null,
        CancellationToken cancellationToken = default);
}
