using System.Security.Cryptography;
using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.PiggyBank;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.PiggyBank;

public sealed class PiggyBankService : IPiggyBankService
{
    private const int MaxListGoalsLimit = 200;
    private const string TransactionOperationName = "PiggyBank.Transaction.Create";
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedGoalSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "name",
        "targetAmount",
        "currentAmount",
        "targetDate",
        "status",
        "createdAt",
        "updatedAt"
    };

    private static readonly HashSet<string> AllowedTransactionSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "transactionDate",
        "createdAt",
        "amount",
        "type"
    };

    private readonly DatingWebDbContext _dbContext;
    private readonly ICoupleAccessGuard _coupleAccessGuard;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IAuditWriter _auditWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly PagingOptions _pagingOptions;
    private readonly PiggyBankOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly ILogger<PiggyBankService> _logger;

    public PiggyBankService(
        DatingWebDbContext dbContext,
        ICoupleAccessGuard coupleAccessGuard,
        ITransactionLockHelper transactionLockHelper,
        IIdempotencyService idempotencyService,
        IAuditWriter auditWriter,
        IDbExceptionMapper dbExceptionMapper,
        PagingOptions pagingOptions,
        IOptions<PiggyBankOptions> options,
        TimeProvider timeProvider,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        IAppSettingReader? appSettingReader = null,
        ILogger<PiggyBankService>? logger = null)
    {
        _dbContext = dbContext;
        _coupleAccessGuard = coupleAccessGuard;
        _transactionLockHelper = transactionLockHelper;
        _idempotencyService = idempotencyService;
        _auditWriter = auditWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _pagingOptions = pagingOptions;
        _options = options.Value;
        _timeProvider = timeProvider;
        _realtimeNotifier = realtimeNotifier;
        _appSettingReader = appSettingReader;
        _logger = logger ?? NullLogger<PiggyBankService>.Instance;
    }

    public async Task<ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>> ListGoalsAsync(
        Guid userId,
        PiggyBankGoalQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.CoupleId == Guid.Empty)
        {
            return ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "coupleId cannot be an empty GUID.",
                "coupleId");
        }

        PiggyBankGoalStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!TryParseGoalStatus(query.Status, out var parsedStatus))
            {
                return ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "status must be one of Active, Completed, Archived.",
                    "status");
            }
            statusFilter = parsedStatus;
        }

        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "createdAt" : query.SortBy.Trim();
        if (!AllowedGoalSortFields.Contains(sortBy))
        {
            return ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortBy must be one of name, targetAmount, currentAmount, targetDate, status, createdAt, updatedAt.",
                "sortBy");
        }

        var sortDirection = string.IsNullOrWhiteSpace(query.SortDirection) ? "desc" : query.SortDirection.Trim();
        if (!IsValidSortDirection(sortDirection))
        {
            return ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortDirection must be asc or desc.",
                "sortDirection");
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            query.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess || !accessResult.CoupleId.HasValue)
        {
            return ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>.Failure(
                accessResult.ErrorStatus ?? ApplicationResultStatus.NotFound,
                accessResult.ErrorCode ?? ErrorCodes.CoupleNotFound,
                accessResult.ErrorMessage ?? "Couple not found.");
        }

        var coupleId = accessResult.CoupleId.Value;

        IQueryable<PiggyBankGoal> goalsQuery = _dbContext.PiggyBankGoals
            .AsNoTracking()
            .Where(g => g.CoupleId == coupleId && !g.IsDeleted);

        if (statusFilter.HasValue)
        {
            goalsQuery = goalsQuery.Where(g => g.Status == statusFilter.Value);
        }
        else if (!query.IncludeArchived)
        {
            goalsQuery = goalsQuery.Where(g => g.Status != PiggyBankGoalStatus.Archived);
        }

        var searchTerm = NormalizeOptional(query.Search ?? query.Keyword);
        if (searchTerm is not null)
        {
            goalsQuery = goalsQuery.Where(g => g.Name.Contains(searchTerm));
        }

        var ascending = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        goalsQuery = ApplyGoalSorting(goalsQuery, sortBy, ascending);

        var goals = await goalsQuery
            .Take(MaxListGoalsLimit)
            .ToListAsync(cancellationToken);
        var linkedPlanIds = goals
            .Where(g => g.DatePlanId.HasValue)
            .Select(g => g.DatePlanId!.Value)
            .Distinct()
            .ToArray();

        var linkedPlanLookup = linkedPlanIds.Length == 0
            ? new Dictionary<Guid, (string Title, string Status)>()
            : await _dbContext.DatePlans
                .AsNoTracking()
                .Where(p => linkedPlanIds.Contains(p.Id) && !p.IsDeleted)
                .Select(p => new { p.Id, p.Title, p.Status })
                .ToDictionaryAsync(
                    p => p.Id,
                    p => (p.Title, p.Status.ToString()),
                    cancellationToken);

        var response = goals
            .Select(g => ToGoalSummaryResponse(
                g,
                g.DatePlanId.HasValue && linkedPlanLookup.TryGetValue(g.DatePlanId.Value, out var info)
                    ? info
                    : null))
            .ToArray();
        return ApplicationResult<IReadOnlyList<PiggyBankGoalSummaryResponse>>.Success(response);
    }

    public async Task<ApplicationResult<PiggyBankGoalDetailResponse>> GetGoalByIdAsync(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken = default)
    {
        if (goalId == Guid.Empty)
        {
            return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
        }

        var goal = await _dbContext.PiggyBankGoals
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == goalId && !g.IsDeleted, cancellationToken);

        if (goal is null)
        {
            return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            goal.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess)
        {
            return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
        }

        var transactionCount = await _dbContext.PiggyBankTransactions
            .AsNoTracking()
            .CountAsync(t => t.GoalId == goal.Id, cancellationToken);

        var linkedPlanInfo = await LoadLinkedDatePlanInfoAsync(goal.DatePlanId, cancellationToken);
        return ApplicationResult<PiggyBankGoalDetailResponse>.Success(
            ToGoalDetailResponse(goal, transactionCount, linkedPlanInfo));
    }

    public async Task<ApplicationResult<PiggyBankGoalDetailResponse>> CreateGoalAsync(
        Guid userId,
        CreatePiggyBankGoalRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateGoalInput(
            request.Name,
            request.TargetAmount,
            request.CurrencyCode,
            currencyRequired: true);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var activeCoupleId = await FindActiveCoupleIdAsync(userId, cancellationToken);
        if (!activeCoupleId.HasValue)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                "Active couple not found.");
        }

        var coupleId = activeCoupleId.Value;
        var input = validated.Value;

        try
        {
            var result = await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    if (!await IsActiveMemberAsync(coupleId, userId, ct))
                    {
                        return ReadOnlyCoupleFailure<PiggyBankGoalDetailResponse>();
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    var goal = PiggyBankGoal.Create(
                        coupleId,
                        input.Name,
                        input.TargetAmount,
                        input.CurrencyCode!,
                        request.TargetDate,
                        userId,
                        now);

                    _dbContext.PiggyBankGoals.Add(goal);

                    _auditWriter.Stage(
                        userId,
                        "PiggyBankGoal.Created",
                        "PiggyBankGoal",
                        goal.Id,
                        null,
                        SerializeGoalAuditSnapshot(goal),
                        eventId: Guid.NewGuid());

                    await PersistGoalChangesAsync(goal, ct);

                    return ApplicationResult<PiggyBankGoalDetailResponse>.Success(
                        ToGoalDetailResponse(goal, transactionCount: 0, linkedPlanInfo: null),
                        ApplicationResultStatus.Created);
                },
                cancellationToken);

            if (result.IsSuccess && result.Value is not null)
            {
                await NotifyPiggyBankChangedAsync(coupleId, "GoalCreated", result.Value.Id);
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<PiggyBankGoalDetailResponse>(ex);
        }
    }

    public async Task<ApplicationResult<PiggyBankGoalDetailResponse>> UpdateGoalAsync(
        Guid userId,
        Guid goalId,
        UpdatePiggyBankGoalRequest request,
        CancellationToken cancellationToken = default)
    {
        if (goalId == Guid.Empty)
        {
            return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
        }

        var rowVersionValidation = ValidateAndDecodeRowVersion(request.ExpectedRowVersion);
        if (!rowVersionValidation.IsSuccess || rowVersionValidation.Value is null)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                rowVersionValidation.Status,
                rowVersionValidation.Error!.Code,
                rowVersionValidation.Error.Message,
                rowVersionValidation.Error.Field);
        }

        var validated = ValidateGoalInput(
            request.Name,
            request.TargetAmount,
            request.CurrencyCode,
            currencyRequired: false);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var authorizedGoal = await LoadGoalCoupleAndAuthorizeMemberAsync<PiggyBankGoalDetailResponse>(
            userId,
            goalId,
            cancellationToken);

        if (!authorizedGoal.IsSuccess)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                authorizedGoal.Status,
                authorizedGoal.Error!.Code,
                authorizedGoal.Error.Message,
                authorizedGoal.Error.Field);
        }

        var coupleId = authorizedGoal.Value;
        var expectedRowVersionBytes = rowVersionValidation.Value;
        var input = validated.Value;

        try
        {
            var result = await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    if (!await IsActiveMemberAsync(coupleId, userId, ct))
                    {
                        return ReadOnlyCoupleFailure<PiggyBankGoalDetailResponse>();
                    }

                    var goal = await AcquireLockedGoalAsync(goalId, coupleId, ct);
                    if (goal is null)
                    {
                        return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
                    }

                    if (!VerifyRowVersionMatches(goal, expectedRowVersionBytes))
                    {
                        return ConcurrencyConflictFailure<PiggyBankGoalDetailResponse>();
                    }

                    if (goal.Status == PiggyBankGoalStatus.Archived)
                    {
                        return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalArchived,
                            "Archived goal cannot be modified.");
                    }

                    var linkedPlanInfo = await LoadLinkedDatePlanInfoAsync(goal.DatePlanId, ct);
                    if (linkedPlanInfo is not null && IsActiveSyncPlanStatus(linkedPlanInfo.Value.Status))
                    {
                        return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalLinkedToActiveDatePlan,
                            "This Piggy Bank goal is synchronized with an active date plan. Edit the date plan instead.");
                    }

                    var transactionCount = await _dbContext.PiggyBankTransactions
                        .AsNoTracking()
                        .CountAsync(t => t.GoalId == goal.Id, ct);

                    var nextCurrencyCode = input.CurrencyCode ?? goal.CurrencyCode;
                    if (transactionCount > 0 && !string.Equals(nextCurrencyCode, goal.CurrencyCode, StringComparison.Ordinal))
                    {
                        return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalCurrencyLocked,
                            "Currency code cannot be changed once transactions exist in the ledger.",
                            "currencyCode");
                    }

                    var allowExistingOverTarget = input.TargetAmount == goal.TargetAmount
                        && await GetAllowOverTargetContributionAsync(ct);
                    if (input.TargetAmount < goal.CurrentAmount && !allowExistingOverTarget)
                    {
                        return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyTargetBelowCurrentAmount,
                            "Goal target amount cannot be lower than the current saved amount.",
                            "targetAmount");
                    }

                    var oldSnapshot = SerializeGoalAuditSnapshot(goal);
                    var now = _timeProvider.GetUtcNow().UtcDateTime;

                    goal.UpdateDetails(
                        input.Name,
                        input.TargetAmount,
                        nextCurrencyCode,
                        request.TargetDate,
                        hasTransactions: transactionCount > 0,
                        now,
                        allowReopenCompletedGoal: false,
                        allowTargetBelowCurrentAmount: allowExistingOverTarget);

                    _dbContext.Entry(goal).Property(g => g.UpdatedAt).IsModified = true;
                    _dbContext.Entry(goal).Property(g => g.RowVersion).OriginalValue = expectedRowVersionBytes;

                    _auditWriter.Stage(
                        userId,
                        "PiggyBankGoal.Updated",
                        "PiggyBankGoal",
                        goal.Id,
                        oldSnapshot,
                        SerializeGoalAuditSnapshot(goal),
                        eventId: Guid.NewGuid());

                    await PersistGoalChangesAsync(goal, ct);

                    return ApplicationResult<PiggyBankGoalDetailResponse>.Success(
                        ToGoalDetailResponse(goal, transactionCount, linkedPlanInfo));
                },
                cancellationToken);

            if (result.IsSuccess && result.Value is not null)
            {
                await NotifyPiggyBankChangedAsync(coupleId, "GoalUpdated", result.Value.Id);
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<PiggyBankGoalDetailResponse>(ex);
        }
    }

    public async Task<ApplicationResult<PiggyBankGoalDetailResponse>> ArchiveGoalAsync(
        Guid userId,
        Guid goalId,
        ArchivePiggyBankGoalRequest request,
        CancellationToken cancellationToken = default)
    {
        if (goalId == Guid.Empty)
        {
            return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
        }

        var rowVersionValidation = ValidateAndDecodeRowVersion(request.ExpectedRowVersion);
        if (!rowVersionValidation.IsSuccess || rowVersionValidation.Value is null)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                rowVersionValidation.Status,
                rowVersionValidation.Error!.Code,
                rowVersionValidation.Error.Message,
                rowVersionValidation.Error.Field);
        }

        var authorizedGoal = await LoadGoalCoupleAndAuthorizeMemberAsync<PiggyBankGoalDetailResponse>(
            userId,
            goalId,
            cancellationToken);

        if (!authorizedGoal.IsSuccess)
        {
            return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                authorizedGoal.Status,
                authorizedGoal.Error!.Code,
                authorizedGoal.Error.Message,
                authorizedGoal.Error.Field);
        }

        var coupleId = authorizedGoal.Value;
        var expectedRowVersionBytes = rowVersionValidation.Value;

        try
        {
            var result = await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    if (!await IsActiveMemberAsync(coupleId, userId, ct))
                    {
                        return ReadOnlyCoupleFailure<PiggyBankGoalDetailResponse>();
                    }

                    var goal = await AcquireLockedGoalAsync(goalId, coupleId, ct);
                    if (goal is null)
                    {
                        return GoalNotFoundFailure<PiggyBankGoalDetailResponse>();
                    }

                    if (!VerifyRowVersionMatches(goal, expectedRowVersionBytes))
                    {
                        return ConcurrencyConflictFailure<PiggyBankGoalDetailResponse>();
                    }

                    if (goal.Status == PiggyBankGoalStatus.Archived)
                    {
                        return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalArchived,
                            "Goal is already archived.");
                    }

                    var linkedPlanInfo = await LoadLinkedDatePlanInfoAsync(goal.DatePlanId, ct);
                    if (linkedPlanInfo is not null && IsActiveSyncPlanStatus(linkedPlanInfo.Value.Status))
                    {
                        return ApplicationResult<PiggyBankGoalDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalLinkedToActiveDatePlan,
                            "Cannot archive a Piggy Bank goal linked to an active date plan. Clear its budget or cancel/archive the date plan first.");
                    }

                    var oldSnapshot = SerializeGoalAuditSnapshot(goal);
                    var now = _timeProvider.GetUtcNow().UtcDateTime;

                    goal.Archive(now);
                    _dbContext.Entry(goal).Property(g => g.UpdatedAt).IsModified = true;
                    _dbContext.Entry(goal).Property(g => g.RowVersion).OriginalValue = expectedRowVersionBytes;

                    _auditWriter.Stage(
                        userId,
                        "PiggyBankGoal.Archived",
                        "PiggyBankGoal",
                        goal.Id,
                        oldSnapshot,
                        SerializeGoalAuditSnapshot(goal),
                        eventId: Guid.NewGuid());

                    await PersistGoalChangesAsync(goal, ct);

                    var transactionCount = await _dbContext.PiggyBankTransactions
                        .AsNoTracking()
                        .CountAsync(t => t.GoalId == goal.Id, ct);

                    return ApplicationResult<PiggyBankGoalDetailResponse>.Success(
                        ToGoalDetailResponse(goal, transactionCount, linkedPlanInfo));
                },
                cancellationToken);

            if (result.IsSuccess && result.Value is not null)
            {
                await NotifyPiggyBankChangedAsync(coupleId, "GoalArchived", result.Value.Id);
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<PiggyBankGoalDetailResponse>(ex);
        }
    }

    public async Task<ApplicationResult<PagedResult<PiggyBankTransactionResponse>>> ListTransactionsAsync(
        Guid userId,
        Guid goalId,
        PiggyBankTransactionQuery query,
        CancellationToken cancellationToken = default)
    {
        if (goalId == Guid.Empty)
        {
            return GoalNotFoundFailure<PagedResult<PiggyBankTransactionResponse>>();
        }

        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<PiggyBankTransactionResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        PiggyBankTransactionType? typeFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Type))
        {
            if (!TryParseTransactionType(query.Type, out var parsedType))
            {
                return ApplicationResult<PagedResult<PiggyBankTransactionResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "type must be one of Contribution, Withdrawal, Adjustment.",
                    "type");
            }
            typeFilter = parsedType;
        }

        PiggyBankAdjustmentDirection? directionFilter = null;
        if (!string.IsNullOrWhiteSpace(query.AdjustmentDirection))
        {
            if (!TryParseAdjustmentDirection(query.AdjustmentDirection, out var parsedDirection))
            {
                return ApplicationResult<PagedResult<PiggyBankTransactionResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "adjustmentDirection must be Increase or Decrease.",
                    "adjustmentDirection");
            }
            directionFilter = parsedDirection;
        }

        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "transactionDate" : query.SortBy.Trim();
        if (!AllowedTransactionSortFields.Contains(sortBy))
        {
            return ApplicationResult<PagedResult<PiggyBankTransactionResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortBy must be one of transactionDate, createdAt, amount, type.",
                "sortBy");
        }

        var sortDirection = string.IsNullOrWhiteSpace(query.SortDirection) ? "desc" : query.SortDirection.Trim();
        if (!IsValidSortDirection(sortDirection))
        {
            return ApplicationResult<PagedResult<PiggyBankTransactionResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortDirection must be asc or desc.",
                "sortDirection");
        }

        var goal = await _dbContext.PiggyBankGoals
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == goalId && !g.IsDeleted, cancellationToken);

        if (goal is null)
        {
            return GoalNotFoundFailure<PagedResult<PiggyBankTransactionResponse>>();
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            goal.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess)
        {
            return GoalNotFoundFailure<PagedResult<PiggyBankTransactionResponse>>();
        }

        IQueryable<PiggyBankTransaction> txQuery = _dbContext.PiggyBankTransactions
            .AsNoTracking()
            .Where(t => t.GoalId == goalId);

        if (typeFilter.HasValue)
        {
            txQuery = txQuery.Where(t => t.Type == typeFilter.Value);
        }

        if (directionFilter.HasValue)
        {
            txQuery = txQuery.Where(t => t.AdjustmentDirection == directionFilter.Value);
        }

        var searchTerm = NormalizeOptional(query.Search ?? query.Keyword);
        if (searchTerm is not null)
        {
            txQuery = txQuery.Where(t => t.Note != null && t.Note.Contains(searchTerm));
        }

        var totalItems = await txQuery.CountAsync(cancellationToken);

        var ascending = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        txQuery = ApplyTransactionSorting(txQuery, sortBy, ascending);

        var pagedTransactions = await txQuery.ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var actorIds = pagedTransactions.Select(t => t.UserId).Distinct().ToArray();
        var displayNamesByUserId = actorIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dbContext.UserProfiles
                .AsNoTracking()
                .Where(p => actorIds.Contains(p.UserId))
                .ToDictionaryAsync(p => p.UserId, p => p.DisplayName, cancellationToken);

        var items = pagedTransactions
            .Select(tx => ToTransactionResponse(
                tx,
                displayNamesByUserId.TryGetValue(tx.UserId, out var displayName) ? displayName : null))
            .ToArray();

        return ApplicationResult<PagedResult<PiggyBankTransactionResponse>>.Success(
            PagedResult<PiggyBankTransactionResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<PiggyBankTransactionOutcome>> CreateTransactionAsync(
        Guid userId,
        Guid goalId,
        string? idempotencyKeyHeader,
        CreatePiggyBankTransactionRequest request,
        string? rawPayloadJson = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKeyHeader))
        {
            return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Idempotency-Key header is required.");
        }

        if (!IdempotencyService.TryParseUuidV4(idempotencyKeyHeader, out _))
        {
            return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Idempotency-Key header must be a valid UUID v4.");
        }

        var validatedTx = ValidateTransactionInput(request);
        if (!validatedTx.IsSuccess || validatedTx.Value is null)
        {
            return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                validatedTx.Status,
                validatedTx.Error!.Code,
                validatedTx.Error.Message,
                validatedTx.Error.Field);
        }

        if (goalId == Guid.Empty)
        {
            return GoalNotFoundFailure<PiggyBankTransactionOutcome>();
        }

        var authorizedGoal = await LoadGoalCoupleAndAuthorizeMemberAsync<PiggyBankTransactionOutcome>(
            userId,
            goalId,
            cancellationToken);

        if (!authorizedGoal.IsSuccess)
        {
            return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                authorizedGoal.Status,
                authorizedGoal.Error!.Code,
                authorizedGoal.Error.Message,
                authorizedGoal.Error.Field);
        }

        var coupleId = authorizedGoal.Value;
        var input = validatedTx.Value;
        var effectivePayloadJson = string.IsNullOrWhiteSpace(rawPayloadJson)
            ? JsonSerializer.Serialize(request, WebJsonOptions)
            : rawPayloadJson;

        var preReplay = await _idempotencyService.CheckOrReplayAsync(
            idempotencyKeyHeader,
            userId,
            TransactionOperationName,
            goalId.ToString(),
            effectivePayloadJson,
            async ct =>
            {
                var guard = await _coupleAccessGuard.CheckAccessAsync(userId, coupleId, CoupleAccessType.Write, ct);
                return !guard.IsSuccess;
            },
            cancellationToken);

        if (preReplay.ErrorStatus.HasValue)
        {
            return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                preReplay.ErrorStatus.Value,
                preReplay.ErrorCode ?? ErrorCodes.CommonConflict,
                preReplay.ErrorMessage ?? "Idempotency check failed.");
        }

        if (preReplay.IsReplay)
        {
            return BuildReplayOutcome(preReplay);
        }

        try
        {
            var result = await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    if (!await IsActiveMemberAsync(coupleId, userId, ct))
                    {
                        return ReadOnlyCoupleFailure<PiggyBankTransactionOutcome>();
                    }

                    var lockedReplay = await _idempotencyService.CheckOrReplayAsync(
                        idempotencyKeyHeader,
                        userId,
                        TransactionOperationName,
                        goalId.ToString(),
                        effectivePayloadJson,
                        _ => Task.FromResult(false),
                        ct);

                    if (lockedReplay.ErrorStatus.HasValue)
                    {
                        return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                            lockedReplay.ErrorStatus.Value,
                            lockedReplay.ErrorCode ?? ErrorCodes.CommonConflict,
                            lockedReplay.ErrorMessage ?? "Idempotency check failed.");
                    }

                    if (lockedReplay.IsReplay)
                    {
                        return BuildReplayOutcome(lockedReplay);
                    }

                    var goal = await AcquireLockedGoalAsync(goalId, coupleId, ct);
                    if (goal is null)
                    {
                        return GoalNotFoundFailure<PiggyBankTransactionOutcome>();
                    }

                    if (!VerifyRowVersionMatches(goal, input.ExpectedRowVersionBytes))
                    {
                        return ConcurrencyConflictFailure<PiggyBankTransactionOutcome>();
                    }

                    if (goal.Status == PiggyBankGoalStatus.Archived)
                    {
                        return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalArchived,
                            "Archived goal cannot receive transactions.");
                    }

                    var signedDelta = PiggyBankTransaction.ComputeSignedDelta(
                        input.Amount,
                        input.Type,
                        input.AdjustmentDirection);

                    var allowCompletedGoalTransaction = await GetAllowCompletedGoalTransactionAsync(ct);
                    if (!allowCompletedGoalTransaction
                        && goal.Status == PiggyBankGoalStatus.Completed
                        && goal.DatePlanId.HasValue
                        && signedDelta < 0m)
                    {
                        var linkedPlanStatus = await LoadLinkedDatePlanInfoAsync(goal.DatePlanId, ct);
                        if (linkedPlanStatus is { Status: DatePlanStatus.Cancelled }
                            || linkedPlanStatus is { Status: DatePlanStatus.Archived, CancelledAt: not null })
                        {
                            allowCompletedGoalTransaction = true;
                        }
                    }

                    if (goal.Status == PiggyBankGoalStatus.Completed && !allowCompletedGoalTransaction)
                    {
                        return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalCompletedTransactionBlocked,
                            "Completed goal cannot receive transactions.");
                    }

                    var newBalance = goal.CurrentAmount + signedDelta;

                    if (newBalance < 0m)
                    {
                        return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyCurrentAmountNegative,
                            "Transaction would make goal current amount negative.",
                            "amount");
                    }

                    if (newBalance > PiggyBankGoal.MaxMoneyAmount)
                    {
                        return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                            ApplicationResultStatus.ValidationError,
                            ErrorCodes.ValidationOutOfRange,
                            "Transaction would exceed maximum supported money amount.",
                            "amount");
                    }

                    var allowOverTarget = await GetAllowOverTargetContributionAsync(ct);

                    if (signedDelta > 0m && newBalance > goal.TargetAmount && !allowOverTarget)
                    {
                        return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyAmountExceedsTarget,
                            "Transaction would cause balance to exceed goal target amount.",
                            "amount");
                    }

                    var previousBalance = goal.CurrentAmount;
                    var previousStatus = goal.Status;
                    var now = _timeProvider.GetUtcNow().UtcDateTime;

                    var transaction = PiggyBankTransaction.Create(
                        goal.Id,
                        userId,
                        input.Amount,
                        input.Type,
                        input.AdjustmentDirection,
                        input.Note,
                        now,
                        now);

                    goal.ApplyTransaction(
                        signedDelta,
                        allowCompletedGoalTransaction,
                        allowOverTarget,
                        now);

                    _dbContext.Entry(goal).Property(g => g.RowVersion).OriginalValue = input.ExpectedRowVersionBytes;
                    _dbContext.PiggyBankTransactions.Add(transaction);

                    _auditWriter.Stage(
                        userId,
                        "PiggyBankTransaction.Created",
                        "PiggyBankTransaction",
                        transaction.Id,
                        JsonSerializer.Serialize(new
                        {
                            GoalId = goal.Id,
                            CurrentAmount = previousBalance,
                            Status = previousStatus.ToString()
                        }),
                        JsonSerializer.Serialize(new
                        {
                            GoalId = goal.Id,
                            TransactionId = transaction.Id,
                            transaction.Amount,
                            Type = transaction.Type.ToString(),
                            AdjustmentDirection = transaction.AdjustmentDirection?.ToString(),
                            SignedDelta = signedDelta,
                            transaction.Note,
                            CurrentAmount = goal.CurrentAmount,
                            Status = goal.Status.ToString()
                        }),
                        eventId: Guid.NewGuid());

                    // Save ledger + goal balance/status/RowVersion inside the open DB transaction first
                    // so goal.RowVersion carries the database-generated new ROWVERSION into both the response and idempotency snapshot.
                    await PersistGoalChangesAsync(goal, ct);

                    var userDisplayName = await _dbContext.UserProfiles
                        .AsNoTracking()
                        .Where(p => p.UserId == userId)
                        .Select(p => p.DisplayName)
                        .FirstOrDefaultAsync(ct);

                    var resultResponse = new PiggyBankTransactionResultResponse(
                        goal.Id,
                        goal.CurrentAmount,
                        goal.TargetAmount,
                        goal.CurrencyCode,
                        goal.Status.ToString(),
                        EncodeRowVersion(goal.RowVersion),
                        ToTransactionResponse(transaction, userDisplayName));

                    var envelopeJson = JsonSerializer.Serialize(
                        ApiResponse<PiggyBankTransactionResultResponse>.Success(resultResponse),
                        WebJsonOptions);

                    _idempotencyService.StageSnapshot(
                        idempotencyKeyHeader!,
                        userId,
                        TransactionOperationName,
                        goal.Id.ToString(),
                        effectivePayloadJson,
                        StatusCodes.Status201Created,
                        envelopeJson);

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<PiggyBankTransactionOutcome>.Success(
                        new PiggyBankTransactionOutcome(resultResponse),
                        ApplicationResultStatus.Created);
                },
                cancellationToken);

            if (result.IsSuccess && result.Value is { IsIdempotentReplay: false })
            {
                await NotifyPiggyBankChangedAsync(coupleId, "TransactionCreated", result.Value.Result.GoalId);
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<PiggyBankTransactionOutcome>(ex);
        }
    }

    private sealed record ValidatedGoalInput(
        string Name,
        decimal TargetAmount,
        string? CurrencyCode);

    private static ApplicationResult<ValidatedGoalInput> ValidateGoalInput(
        string? name,
        decimal? targetAmount,
        string? currencyCode,
        bool currencyRequired)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ApplicationResult<ValidatedGoalInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Goal name is required.",
                "name");
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length > PiggyBankGoal.MaxNameLength)
        {
            return ApplicationResult<ValidatedGoalInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Goal name cannot exceed {PiggyBankGoal.MaxNameLength} characters.",
                "name");
        }

        if (!targetAmount.HasValue)
        {
            return ApplicationResult<ValidatedGoalInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Target amount is required.",
                "targetAmount");
        }

        if (targetAmount.Value <= 0m
            || targetAmount.Value > PiggyBankGoal.MaxMoneyAmount
            || decimal.Round(targetAmount.Value, 2) != targetAmount.Value)
        {
            return ApplicationResult<ValidatedGoalInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.PiggyAmountInvalid,
                "Target amount must be a positive decimal with at most 2 decimal places.",
                "targetAmount");
        }

        string? normalizedCurrency = null;
        if (currencyCode is null)
        {
            if (currencyRequired)
            {
                return ApplicationResult<ValidatedGoalInput>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationRequired,
                    "Currency code is required.",
                    "currencyCode");
            }
        }
        else if (string.IsNullOrWhiteSpace(currencyCode))
        {
            return ApplicationResult<ValidatedGoalInput>.Failure(
                ApplicationResultStatus.ValidationError,
                currencyRequired ? ErrorCodes.ValidationRequired : ErrorCodes.ValidationInvalidFormat,
                "Currency code must be exactly 3 uppercase ASCII letters.",
                "currencyCode");
        }
        else
        {
            var trimmedCurrency = currencyCode.Trim();
            if (trimmedCurrency.Length != PiggyBankGoal.CurrencyCodeLength
                || !trimmedCurrency.All(static c => c is >= 'A' and <= 'Z'))
            {
                return ApplicationResult<ValidatedGoalInput>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Currency code must be exactly 3 uppercase ASCII letters.",
                    "currencyCode");
            }
            normalizedCurrency = trimmedCurrency;
        }

        return ApplicationResult<ValidatedGoalInput>.Success(
            new ValidatedGoalInput(trimmedName, targetAmount.Value, normalizedCurrency));
    }

    private sealed record ValidatedTransactionInput(
        decimal Amount,
        PiggyBankTransactionType Type,
        PiggyBankAdjustmentDirection? AdjustmentDirection,
        string? Note,
        byte[] ExpectedRowVersionBytes);

    private static ApplicationResult<ValidatedTransactionInput> ValidateTransactionInput(
        CreatePiggyBankTransactionRequest request)
    {
        if (!request.Amount.HasValue)
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Transaction amount is required.",
                "amount");
        }

        if (request.Amount.Value <= 0m
            || request.Amount.Value > PiggyBankGoal.MaxMoneyAmount
            || decimal.Round(request.Amount.Value, 2) != request.Amount.Value)
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.PiggyAmountInvalid,
                "Amount must be a positive decimal with at most 2 decimal places.",
                "amount");
        }

        if (string.IsNullOrWhiteSpace(request.Type))
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Transaction type is required.",
                "type");
        }

        if (!TryParseTransactionType(request.Type, out var txType))
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.PiggyTransactionTypeInvalid,
                "Transaction type must be Contribution, Withdrawal, or Adjustment.",
                "type");
        }

        PiggyBankAdjustmentDirection? direction = null;
        if (txType == PiggyBankTransactionType.Adjustment)
        {
            if (string.IsNullOrWhiteSpace(request.AdjustmentDirection))
            {
                return ApplicationResult<ValidatedTransactionInput>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationRequired,
                    "adjustmentDirection is required for Adjustment transactions.",
                    "adjustmentDirection");
            }

            if (!TryParseAdjustmentDirection(request.AdjustmentDirection, out var parsedDirection))
            {
                return ApplicationResult<ValidatedTransactionInput>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "adjustmentDirection must be Increase or Decrease.",
                    "adjustmentDirection");
            }

            direction = parsedDirection;
        }
        else if (!string.IsNullOrWhiteSpace(request.AdjustmentDirection))
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "adjustmentDirection is only allowed for Adjustment transactions.",
                "adjustmentDirection");
        }

        var normalizedNote = NormalizeOptional(request.Note);
        if (txType == PiggyBankTransactionType.Adjustment && normalizedNote is null)
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "A reason note is required for Adjustment transactions.",
                "note");
        }

        if (normalizedNote is not null && normalizedNote.Length > PiggyBankTransaction.MaxNoteLength)
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Note cannot exceed {PiggyBankTransaction.MaxNoteLength} characters.",
                "note");
        }

        var rowVersionValidation = ValidateAndDecodeRowVersion(request.ExpectedRowVersion);
        if (!rowVersionValidation.IsSuccess || rowVersionValidation.Value is null)
        {
            return ApplicationResult<ValidatedTransactionInput>.Failure(
                rowVersionValidation.Status,
                rowVersionValidation.Error!.Code,
                rowVersionValidation.Error.Message,
                rowVersionValidation.Error.Field);
        }

        return ApplicationResult<ValidatedTransactionInput>.Success(new ValidatedTransactionInput(
            request.Amount.Value,
            txType,
            direction,
            normalizedNote,
            rowVersionValidation.Value));
    }

    private static ApplicationResult<byte[]> ValidateAndDecodeRowVersion(string? expectedRowVersion)
    {
        if (string.IsNullOrWhiteSpace(expectedRowVersion))
        {
            return ApplicationResult<byte[]>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "expectedRowVersion is required.",
                "expectedRowVersion");
        }

        var trimmed = expectedRowVersion.Trim();
        var buffer = new byte[trimmed.Length];
        if (!Convert.TryFromBase64String(trimmed, buffer, out var bytesWritten) || bytesWritten == 0)
        {
            return ApplicationResult<byte[]>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "expectedRowVersion must be a valid non-empty Base64 string.",
                "expectedRowVersion");
        }

        return ApplicationResult<byte[]>.Success(buffer[..bytesWritten]);
    }

    private async Task<Guid?> FindActiveCoupleIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await (
            from m in _dbContext.CoupleMembers.AsNoTracking()
            join c in _dbContext.Couples.AsNoTracking() on m.CoupleId equals c.Id
            where m.UserId == userId
                  && m.Status == CoupleMemberStatus.Active
                  && !c.IsDeleted
                  && c.Status == CoupleStatus.Active
            select (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<ApplicationResult<Guid>> LoadGoalCoupleAndAuthorizeMemberAsync<T>(
        Guid userId,
        Guid goalId,
        CancellationToken cancellationToken)
    {
        var goalLookup = await _dbContext.PiggyBankGoals
            .AsNoTracking()
            .Where(g => g.Id == goalId && !g.IsDeleted)
            .Select(g => new { g.Id, g.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (goalLookup is null)
        {
            return ApplicationResult<Guid>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.PiggyGoalNotFound,
                "Piggy bank goal was not found.");
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == goalLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return ApplicationResult<Guid>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.PiggyGoalNotFound,
                "Piggy bank goal was not found.");
        }

        return ApplicationResult<Guid>.Success(goalLookup.CoupleId);
    }

    private Task<bool> IsActiveMemberAsync(Guid coupleId, Guid userId, CancellationToken cancellationToken)
    {
        return _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(
                m => m.CoupleId == coupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active,
                cancellationToken);
    }

    private async Task<PiggyBankGoal?> AcquireLockedGoalAsync(
        Guid goalId,
        Guid expectedCoupleId,
        CancellationToken cancellationToken)
    {
        PiggyBankGoal? goal;
        if (_dbContext.Database.IsSqlServer())
        {
            goal = await _dbContext.PiggyBankGoals
                .FromSqlRaw(
                    "SELECT * FROM app.PiggyBankGoals WITH (UPDLOCK, ROWLOCK) WHERE Id = {0} AND IsDeleted = 0",
                    goalId)
                .SingleOrDefaultAsync(cancellationToken);
        }
        else
        {
            goal = await _dbContext.PiggyBankGoals
                .FirstOrDefaultAsync(g => g.Id == goalId && !g.IsDeleted, cancellationToken);
        }

        if (goal is null || goal.CoupleId != expectedCoupleId)
        {
            return null;
        }

        return goal;
    }

    private static bool VerifyRowVersionMatches(PiggyBankGoal goal, byte[] expectedBytes)
    {
        return goal.RowVersion.Length > 0
            && expectedBytes.Length > 0
            && CryptographicOperations.FixedTimeEquals(goal.RowVersion, expectedBytes);
    }

    private async Task PersistGoalChangesAsync(PiggyBankGoal goal, CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer())
        {
            goal.AdvanceRowVersionForNonSqlProvider();
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private static ApplicationResult<PiggyBankTransactionOutcome> BuildReplayOutcome(IdempotencyReplayResult replay)
    {
        var envelope = string.IsNullOrWhiteSpace(replay.ResponseBodyJson)
            ? null
            : JsonSerializer.Deserialize<ApiResponse<PiggyBankTransactionResultResponse>>(replay.ResponseBodyJson, WebJsonOptions);

        if (envelope?.Data is null)
        {
            return ApplicationResult<PiggyBankTransactionOutcome>.Failure(
                ApplicationResultStatus.InternalServerError,
                ErrorCodes.CommonUnexpectedError,
                "Stored idempotency snapshot could not be read.");
        }

        var normalizedData = envelope.Data with
        {
            Transaction = envelope.Data.Transaction with
            {
                TransactionDate = NormalizeUtc(envelope.Data.Transaction.TransactionDate),
                CreatedAt = NormalizeUtc(envelope.Data.Transaction.CreatedAt)
            }
        };

        return ApplicationResult<PiggyBankTransactionOutcome>.Success(
            new PiggyBankTransactionOutcome(
                normalizedData,
                IsIdempotentReplay: true,
                ReplayStatusCode: replay.StatusCode,
                ReplayBodyJson: replay.ResponseBodyJson));
    }

    private ApplicationResult<T> MapExceptionFailure<T>(Exception ex)
    {
        var status = _dbExceptionMapper.GetStatusCode(ex);
        var error = _dbExceptionMapper.Map(ex, ErrorCodes.PiggyGoalConcurrencyConflict);

        if (status == ApplicationResultStatus.InternalServerError)
        {
            _logger.LogError(ex, "Unexpected error in {ServiceName}.", nameof(PiggyBankService));
        }

        return ApplicationResult<T>.Failure(status, error.Code, error.Message, error.Field);
    }

    private static ApplicationResult<T> GoalNotFoundFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.NotFound,
            ErrorCodes.PiggyGoalNotFound,
            "Piggy bank goal was not found.");
    }

    private static ApplicationResult<T> ReadOnlyCoupleFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.Conflict,
            ErrorCodes.CoupleDisconnectedReadonly,
            "Couple is disconnected, cannot perform write mutations.");
    }

    private static ApplicationResult<T> ConcurrencyConflictFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.Conflict,
            ErrorCodes.PiggyGoalConcurrencyConflict,
            "Goal RowVersion was changed by another concurrent request. Please reload and retry.",
            "expectedRowVersion");
    }

    private static IQueryable<PiggyBankGoal> ApplyGoalSorting(
        IQueryable<PiggyBankGoal> query,
        string sortBy,
        bool ascending)
    {
        return sortBy.ToLowerInvariant() switch
        {
            "name" => ascending
                ? query.OrderBy(g => g.Name).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.Name).ThenByDescending(g => g.Id),
            "targetamount" => ascending
                ? query.OrderBy(g => g.TargetAmount).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.TargetAmount).ThenByDescending(g => g.Id),
            "currentamount" => ascending
                ? query.OrderBy(g => g.CurrentAmount).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.CurrentAmount).ThenByDescending(g => g.Id),
            "targetdate" => ascending
                ? query.OrderBy(g => g.TargetDate).ThenBy(g => g.CreatedAt).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.TargetDate).ThenByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id),
            "status" => ascending
                ? query.OrderBy(g => g.Status).ThenBy(g => g.CreatedAt).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.Status).ThenByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id),
            "updatedat" => ascending
                ? query.OrderBy(g => g.UpdatedAt ?? g.CreatedAt).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.UpdatedAt ?? g.CreatedAt).ThenByDescending(g => g.Id),
            _ => ascending
                ? query.OrderBy(g => g.CreatedAt).ThenBy(g => g.Id)
                : query.OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id)
        };
    }

    private static IQueryable<PiggyBankTransaction> ApplyTransactionSorting(
        IQueryable<PiggyBankTransaction> query,
        string sortBy,
        bool ascending)
    {
        return sortBy.ToLowerInvariant() switch
        {
            "createdat" => ascending
                ? query.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
                : query.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id),
            "amount" => ascending
                ? query.OrderBy(t => t.Amount).ThenByDescending(t => t.TransactionDate).ThenBy(t => t.Id)
                : query.OrderByDescending(t => t.Amount).ThenByDescending(t => t.TransactionDate).ThenByDescending(t => t.Id),
            "type" => ascending
                ? query.OrderBy(t => t.Type).ThenByDescending(t => t.TransactionDate).ThenBy(t => t.Id)
                : query.OrderByDescending(t => t.Type).ThenByDescending(t => t.TransactionDate).ThenByDescending(t => t.Id),
            _ => ascending
                ? query.OrderBy(t => t.TransactionDate).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id)
                : query.OrderByDescending(t => t.TransactionDate).ThenByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
        };
    }

    private static bool IsActiveSyncPlanStatus(DatePlanStatus status)
        => status is DatePlanStatus.Draft or DatePlanStatus.Planned;

    private async Task<(string Title, DatePlanStatus Status, DateTime? CancelledAt)?> LoadLinkedDatePlanInfoAsync(
        Guid? datePlanId,
        CancellationToken cancellationToken)
    {
        if (!datePlanId.HasValue)
        {
            return null;
        }

        var planInfo = await _dbContext.DatePlans
            .AsNoTracking()
            .Where(p => p.Id == datePlanId.Value && !p.IsDeleted)
            .Select(p => new { p.Title, p.Status, p.CancelledAt })
            .FirstOrDefaultAsync(cancellationToken);

        return planInfo is null ? null : (planInfo.Title, planInfo.Status, UtcDateTimeHelper.NormalizeUtc(planInfo.CancelledAt));
    }

    private async Task NotifyPiggyBankChangedAsync(Guid coupleId, string action, Guid goalId)
    {
        if (_realtimeNotifier is null)
        {
            return;
        }

        var memberUserIds = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(m => m.CoupleId == coupleId && m.Status == CoupleMemberStatus.Active)
            .Select(m => m.UserId)
            .ToArrayAsync(CancellationToken.None);

        await _realtimeNotifier.NotifyEventsAsync(
            memberUserIds,
            [RealtimeCoupleEvents.PiggyBankChanged],
            new { coupleId, goalId, action },
            CancellationToken.None);
    }

    private static PiggyBankGoalSummaryResponse ToGoalSummaryResponse(
        PiggyBankGoal goal,
        (string Title, string Status)? linkedPlanInfo = null)
    {
        return new PiggyBankGoalSummaryResponse(
            goal.Id,
            goal.CoupleId,
            goal.Name,
            goal.TargetAmount,
            goal.CurrentAmount,
            goal.CurrencyCode,
            goal.TargetDate,
            goal.Status.ToString(),
            goal.CreatedByUserId,
            NormalizeUtc(goal.CreatedAt),
            NormalizeUtc(goal.UpdatedAt),
            EncodeRowVersion(goal.RowVersion),
            goal.DatePlanId,
            linkedPlanInfo?.Title,
            linkedPlanInfo?.Status);
    }

    private static PiggyBankGoalDetailResponse ToGoalDetailResponse(
        PiggyBankGoal goal,
        int transactionCount,
        (string Title, DatePlanStatus Status, DateTime? CancelledAt)? linkedPlanInfo = null)
    {
        return new PiggyBankGoalDetailResponse(
            goal.Id,
            goal.CoupleId,
            goal.Name,
            goal.TargetAmount,
            goal.CurrentAmount,
            goal.CurrencyCode,
            goal.TargetDate,
            goal.Status.ToString(),
            goal.CreatedByUserId,
            NormalizeUtc(goal.CreatedAt),
            NormalizeUtc(goal.UpdatedAt),
            transactionCount,
            transactionCount > 0,
            EncodeRowVersion(goal.RowVersion),
            goal.DatePlanId,
            linkedPlanInfo?.Title,
            linkedPlanInfo?.Status.ToString(),
            NormalizeUtc(linkedPlanInfo?.CancelledAt));
    }

    private static PiggyBankTransactionResponse ToTransactionResponse(
        PiggyBankTransaction tx,
        string? userDisplayName)
    {
        return new PiggyBankTransactionResponse(
            tx.Id,
            tx.GoalId,
            tx.UserId,
            userDisplayName,
            tx.Amount,
            tx.Type.ToString(),
            tx.AdjustmentDirection?.ToString(),
            tx.GetSignedDelta(),
            tx.Note,
            NormalizeUtc(tx.TransactionDate),
            NormalizeUtc(tx.CreatedAt));
    }

    private static string SerializeGoalAuditSnapshot(PiggyBankGoal goal)
    {
        return JsonSerializer.Serialize(new
        {
            goal.CoupleId,
            goal.DatePlanId,
            goal.Name,
            goal.TargetAmount,
            goal.CurrentAmount,
            goal.CurrencyCode,
            goal.TargetDate,
            Status = goal.Status.ToString()
        });
    }

    private static string EncodeRowVersion(byte[] rowVersion)
    {
        return rowVersion.Length == 0 ? string.Empty : Convert.ToBase64String(rowVersion);
    }

    private static bool TryParseGoalStatus(string raw, out PiggyBankGoalStatus status)
    {
        status = default;
        var trimmed = raw.Trim();
        foreach (var candidate in Enum.GetValues<PiggyBankGoalStatus>())
        {
            if (string.Equals(trimmed, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                status = candidate;
                return true;
            }
        }
        return false;
    }

    private static bool TryParseTransactionType(string raw, out PiggyBankTransactionType txType)
    {
        txType = default;
        var trimmed = raw.Trim();
        foreach (var candidate in Enum.GetValues<PiggyBankTransactionType>())
        {
            if (string.Equals(trimmed, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                txType = candidate;
                return true;
            }
        }
        return false;
    }

    private static bool TryParseAdjustmentDirection(string raw, out PiggyBankAdjustmentDirection direction)
    {
        direction = default;
        var trimmed = raw.Trim();
        foreach (var candidate in Enum.GetValues<PiggyBankAdjustmentDirection>())
        {
            if (string.Equals(trimmed, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                direction = candidate;
                return true;
            }
        }
        return false;
    }

    private static bool IsValidSortDirection(string sortDirection)
    {
        return string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private Task<bool> GetAllowOverTargetContributionAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetBoolAsync(
                AppSettingKeys.PiggyBankAllowOverTargetContribution,
                _options.AllowOverTargetContribution,
                cancellationToken)
            : Task.FromResult(_options.AllowOverTargetContribution);
    }

    private Task<bool> GetAllowCompletedGoalTransactionAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetBoolAsync(
                AppSettingKeys.PiggyBankAllowCompletedGoalTransaction,
                _options.AllowCompletedGoalTransaction,
                cancellationToken)
            : Task.FromResult(_options.AllowCompletedGoalTransaction);
    }

    private static DateTime NormalizeUtc(DateTime value) => UtcDateTimeHelper.NormalizeUtc(value);

    private static DateTime? NormalizeUtc(DateTime? value) => UtcDateTimeHelper.NormalizeUtc(value);
}
