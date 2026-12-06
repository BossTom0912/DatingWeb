using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.PiggyBank;

public sealed class PiggyBankGoalQuery
{
    public string? Status { get; init; }
    public bool IncludeArchived { get; init; }
    public Guid? CoupleId { get; init; }
    public string? Search { get; init; }
    public string? Keyword { get; init; }
    public string? SortBy { get; init; }
    public string? SortDirection { get; init; }
}

public sealed record CreatePiggyBankGoalRequest(
    string? Name,
    decimal? TargetAmount,
    string? CurrencyCode,
    DateOnly? TargetDate = null);

public sealed record UpdatePiggyBankGoalRequest(
    string? Name,
    decimal? TargetAmount,
    string? CurrencyCode = null,
    DateOnly? TargetDate = null,
    string? ExpectedRowVersion = null);

public sealed record ArchivePiggyBankGoalRequest(
    string? ExpectedRowVersion = null);

public sealed record PiggyBankGoalSummaryResponse(
    Guid Id,
    Guid CoupleId,
    string Name,
    decimal TargetAmount,
    decimal CurrentAmount,
    string CurrencyCode,
    DateOnly? TargetDate,
    string Status,
    Guid CreatedByUserId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string RowVersion,
    Guid? DatePlanId = null,
    string? DatePlanTitle = null,
    string? DatePlanStatus = null);

public sealed record PiggyBankGoalDetailResponse(
    Guid Id,
    Guid CoupleId,
    string Name,
    decimal TargetAmount,
    decimal CurrentAmount,
    string CurrencyCode,
    DateOnly? TargetDate,
    string Status,
    Guid CreatedByUserId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int TransactionCount,
    bool IsCurrencyLocked,
    string RowVersion,
    Guid? DatePlanId = null,
    string? DatePlanTitle = null,
    string? DatePlanStatus = null,
    DateTime? DatePlanCancelledAt = null);

public sealed class PiggyBankTransactionQuery : PagedQuery
{
    public string? Type { get; init; }
    public string? AdjustmentDirection { get; init; }
    public string? Search { get; init; }
}

public sealed record CreatePiggyBankTransactionRequest(
    decimal? Amount,
    string? Type,
    string? AdjustmentDirection = null,
    string? Note = null,
    string? ExpectedRowVersion = null);

public sealed record PiggyBankTransactionResponse(
    Guid Id,
    Guid GoalId,
    Guid UserId,
    string? UserDisplayName,
    decimal Amount,
    string Type,
    string? AdjustmentDirection,
    decimal SignedDelta,
    string? Note,
    DateTime TransactionDate,
    DateTime CreatedAt);

public sealed record PiggyBankTransactionResultResponse(
    Guid GoalId,
    decimal CurrentAmount,
    decimal TargetAmount,
    string CurrencyCode,
    string Status,
    string RowVersion,
    PiggyBankTransactionResponse Transaction);
